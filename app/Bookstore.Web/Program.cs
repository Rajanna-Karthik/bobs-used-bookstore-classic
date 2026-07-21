using Amazon.Rekognition;
using Amazon.S3;
using Autofac;
using Autofac.Extensions.DependencyInjection;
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
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using NLog;
using NLog.Web;

var builder = WebApplication.CreateBuilder(args);

// ---------------------------------------------------------------------------
// NLog integration
// ---------------------------------------------------------------------------
builder.Logging.ClearProviders();
builder.Host.UseNLog();

// ---------------------------------------------------------------------------
// AWS Systems Manager Parameter Store configuration provider
// Load parameters at runtime when running in AWS mode.
// ---------------------------------------------------------------------------
var servicesSection = builder.Configuration.GetSection("Services");
if (servicesSection["Database"] == "aws" ||
    servicesSection["Authentication"] == "aws" ||
    servicesSection["FileService"] == "aws")
{
    // Amazon.Extensions.Configuration.SystemsManager adds parameters from SSM
    // as configuration values at the path /<AppName>
    builder.Configuration.AddSystemsManager($"/{Constants.AppName}", optional: true, reloadAfter: TimeSpan.FromMinutes(5));
}

// ---------------------------------------------------------------------------
// BookstoreConfiguration singleton (bridges legacy static accessor pattern)
// ---------------------------------------------------------------------------
builder.Services.AddSingleton(sp =>
    new BookstoreConfiguration(sp.GetRequiredService<IConfiguration>()));

// ---------------------------------------------------------------------------
// Autofac DI container
// ---------------------------------------------------------------------------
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

    // File service (S3 or local)
    if (builder.Configuration["Services:FileService"] == "aws")
    {
        containerBuilder.RegisterType<AmazonS3Client>().As<IAmazonS3>().SingleInstance();
        containerBuilder.RegisterType<S3FileService>().As<IFileService>();
    }
    else
    {
        var webRootPath = Path.Combine(builder.Environment.WebRootPath ?? builder.Environment.ContentRootPath, "Content");
        containerBuilder.RegisterInstance(new LocalFileService(webRootPath)).As<IFileService>();
    }

    // Image validation service (Rekognition or local)
    if (builder.Configuration["Services:ImageValidationService"] == "aws")
    {
        containerBuilder.RegisterType<AmazonRekognitionClient>().As<IAmazonRekognition>().SingleInstance();
        containerBuilder.RegisterType<RekognitionImageValidationService>().As<IImageValidationService>();
    }
    else
    {
        containerBuilder.RegisterType<LocalImageValidationService>().As<IImageValidationService>();
    }
});

// ---------------------------------------------------------------------------
// MVC with global filters
// ---------------------------------------------------------------------------
builder.Services.AddControllersWithViews(options =>
{
    // Global authorization filter (equivalent of filters.Add(new AuthorizeAttribute()))
    options.Filters.Add(new AuthorizeFilter());
});

builder.Services.AddHttpContextAccessor();

// ---------------------------------------------------------------------------
// Authentication — OpenIdConnect (Cognito) or Local
// ---------------------------------------------------------------------------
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
        var cognitoSection = builder.Configuration.GetSection("Authentication:Cognito");
        options.ClientId = cognitoSection["LocalClientId"];
        options.MetadataAddress = cognitoSection["MetadataAddress"];
        options.ResponseType = OpenIdConnectResponseType.Code;
        options.SaveTokens = true;
        options.GetClaimsFromUserInfoEndpoint = true;
        options.Scope.Add("openid");
        options.Scope.Add("profile");
        options.Scope.Add("email");

        options.Events = new OpenIdConnectEvents
        {
            OnTokenValidated = async context =>
            {
                // Persist customer details on successful login
                var customerService = context.HttpContext.RequestServices.GetRequiredService<ICustomerService>();
                var identity = context.Principal?.Identity as System.Security.Claims.ClaimsIdentity;
                if (identity != null)
                {
                    var dto = new CreateOrUpdateCustomerDto(
                        identity.FindFirst("sub")?.Value ?? identity.FindFirst("nameidentifier")?.Value ?? string.Empty,
                        identity.Name ?? string.Empty,
                        identity.FindFirst("given_name")?.Value ?? string.Empty,
                        identity.FindFirst("family_name")?.Value ?? string.Empty);
                    await customerService.CreateOrUpdateCustomerAsync(dto);
                }
            }
        };
    });
}
else
{
    // Local authentication — no external IdP required for development
    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie();
}

// ---------------------------------------------------------------------------
// Build the app
// ---------------------------------------------------------------------------
var app = builder.Build();

// Ensure BookstoreConfiguration singleton is initialized early
app.Services.GetRequiredService<BookstoreConfiguration>();

// ---------------------------------------------------------------------------
// Middleware pipeline
// ---------------------------------------------------------------------------
if (!app.Environment.IsDevelopment())
{
    // Application_Error → centralised exception handler
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}
else
{
    app.UseDeveloperExceptionPage();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

// Local authentication middleware (when not using Cognito)
if (app.Configuration["Services:Authentication"] != "aws")
{
    app.UseMiddleware<LocalAuthenticationMiddleware>();
}

app.UseAuthentication();
app.UseAuthorization();

// ---------------------------------------------------------------------------
// Routing — areas + default route
// ---------------------------------------------------------------------------
app.MapControllerRoute(
    name: "areas",
    pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}");

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
