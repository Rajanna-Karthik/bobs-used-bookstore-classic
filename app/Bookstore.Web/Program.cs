using Amazon.Rekognition;
using Amazon.S3;
using Autofac;
using Autofac.Extensions.DependencyInjection;
using BobsBookstoreClassic.Data;
using Bookstore.Common;
using Bookstore.Data;
using Bookstore.Data.FileServices;
using Bookstore.Data.ImageResizeService;
using Bookstore.Data.ImageValidationServices;
using Bookstore.Data.Repositories;
using Bookstore.Domain;
using Bookstore.Domain.Addresses;
using Bookstore.Domain.Books;
using Bookstore.Domain.Carts;
using Bookstore.Domain.Customers;
using Bookstore.Domain.Offers;
using Bookstore.Domain.Orders;
using Bookstore.Domain.ReferenceData;
using Bookstore.Web.Helpers;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using NLog;
using NLog.Web;

var builder = WebApplication.CreateBuilder(args);

// -------------------------------------------------------------------
// NLog integration
// -------------------------------------------------------------------
builder.Logging.ClearProviders();
builder.Host.UseNLog();

// -------------------------------------------------------------------
// AWS Systems Manager Parameter Store configuration
// -------------------------------------------------------------------
if (builder.Configuration["Services:Authentication"] == "aws" ||
    builder.Configuration["Services:Database"] == "aws" ||
    builder.Configuration["Services:FileService"] == "aws")
{
    builder.Configuration.AddSystemsManager($"/{Constants.AppName}");
}

// -------------------------------------------------------------------
// Autofac DI container
// -------------------------------------------------------------------
builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());
builder.Host.ConfigureContainer<ContainerBuilder>(containerBuilder =>
{
    // Domain services
    containerBuilder.RegisterType<BookService>().As<IBookService>();
    containerBuilder.RegisterType<OrderService>().As<IOrderService>();
    containerBuilder.RegisterType<ReferenceDataService>().As<IReferenceDataService>();
    containerBuilder.RegisterType<OfferService>().As<IOfferService>();
    containerBuilder.RegisterType<CustomerService>().As<ICustomerService>();
    containerBuilder.RegisterType<AddressService>().As<IAddressService>();
    containerBuilder.RegisterType<ShoppingCartService>().As<IShoppingCartService>();
    containerBuilder.RegisterType<ImageResizeService>().As<IImageResizeService>();

    // Data access
    var connectionString = builder.Configuration.GetConnectionString("BookstoreDatabaseConnection");
    containerBuilder.RegisterType<ApplicationDbContext>()
        .WithParameter("connectionString", connectionString!)
        .InstancePerLifetimeScope();

    containerBuilder.RegisterType<CustomerRepository>().As<ICustomerRepository>();
    containerBuilder.RegisterType<AddressRepository>().As<IAddressRepository>();
    containerBuilder.RegisterType<BookRepository>().As<IBookRepository>();
    containerBuilder.RegisterType<OfferRepository>().As<IOfferRepository>();
    containerBuilder.RegisterType<ShoppingCartRepository>().As<IShoppingCartRepository>();
    containerBuilder.RegisterType<OrderRepository>().As<IOrderRepository>();
    containerBuilder.RegisterType<ReferenceDataRepository>().As<IReferenceDataRepository>();
    containerBuilder.RegisterGeneric(typeof(PaginatedList<>)).As(typeof(IPaginatedList<>)).InstancePerLifetimeScope();

    // File service (AWS S3 or local)
    if (builder.Configuration["Services:FileService"] == "aws")
    {
        containerBuilder.RegisterType<AmazonS3Client>().As<IAmazonS3>();
        containerBuilder.RegisterType<S3FileService>().As<IFileService>();
    }
    else
    {
        var webRootPath = Path.Combine(builder.Environment.ContentRootPath, "wwwroot");
        containerBuilder.RegisterInstance(new LocalFileService(webRootPath)).As<IFileService>();
    }

    // Image validation service (AWS Rekognition or local)
    if (builder.Configuration["Services:ImageValidationService"] == "aws")
    {
        containerBuilder.RegisterType<AmazonRekognitionClient>().As<IAmazonRekognition>();
        containerBuilder.RegisterType<RekognitionImageValidationService>().As<IImageValidationService>();
    }
    else
    {
        containerBuilder.RegisterType<LocalImageValidationService>().As<IImageValidationService>();
    }

    // BookstoreConfiguration (instance-based, wrapping IConfiguration)
    containerBuilder.Register(ctx =>
    {
        var config = ctx.Resolve<IConfiguration>();
        return new BookstoreConfiguration(config);
    }).AsSelf().SingleInstance();
});

// -------------------------------------------------------------------
// MVC services
// -------------------------------------------------------------------
builder.Services.AddControllersWithViews(options =>
{
    // Global authorization filter — equivalent to FilterConfig adding AuthorizeAttribute
    options.Filters.Add(new Microsoft.AspNetCore.Mvc.Authorization.AuthorizeFilter());
});

builder.Services.AddHttpContextAccessor();

// -------------------------------------------------------------------
// Authentication (AWS Cognito OpenID Connect or local middleware)
// -------------------------------------------------------------------
if (builder.Configuration["Services:Authentication"] == "aws")
{
    builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
    })
    .AddCookie()
    .AddOpenIdConnect(options =>
    {
        options.MetadataAddress = builder.Configuration["Authentication:Cognito:MetadataAddress"]!;
        options.ClientId = builder.Configuration["Authentication:Cognito:LocalClientId"];
        options.ResponseType = builder.Configuration["Authentication:Cognito:ResponseType"] ?? OpenIdConnectResponseType.Code;
        options.CallbackPath = builder.Configuration["Authentication:Cognito:CallbackPath"] ?? "/signin-oidc";
        options.SaveTokens = true;

        var scopes = (builder.Configuration["Authentication:Cognito:Scope"] ?? "openid profile email").Split(' ');
        options.Scope.Clear();
        foreach (var scope in scopes)
        {
            options.Scope.Add(scope);
        }

        options.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
        {
            ValidateIssuer = true
        };
    });
}
else
{
    // Local authentication — no OIDC, uses middleware below
    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie();
}

// -------------------------------------------------------------------
// Build the app
// -------------------------------------------------------------------
var app = builder.Build();

// -------------------------------------------------------------------
// Middleware pipeline
// -------------------------------------------------------------------
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

// Local authentication middleware (when not using AWS Cognito)
if (app.Configuration["Services:Authentication"] != "aws")
{
    app.UseMiddleware<LocalAuthenticationMiddleware>();
}

// -------------------------------------------------------------------
// Endpoint routing
// -------------------------------------------------------------------
app.MapControllerRoute(
    name: "Admin_default",
    pattern: "Admin/{controller}/{action=Index}/{id?}");

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
