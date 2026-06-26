using System;
using Amazon.Rekognition;
using Microsoft.AspNetCore.Builder;
using Amazon.S3;
using Autofac;
using Autofac.Extensions.DependencyInjection;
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
using Microsoft.IdentityModel.Tokens;
using NLog;
using NLog.AWS.Logger;
using NLog.Config;
using NLog.Targets;
using NLog.Web;
using Bookstore.Common;
using BobsBookstoreClassic.Data;
using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// ---------------------------------------------------------------------------
// (7) Logging - NLog.Web.AspNetCore bootstrap: initialise an early logger so
//     any startup errors are captured before the host is built.
// ---------------------------------------------------------------------------
var nlogConfig = new LoggingConfiguration();
Target loggingTarget;
if (BookstoreConfiguration.GetSetting("Services/LoggingService") == "aws")
{
    loggingTarget = new AWSTarget { LogGroup = Constants.AppName };
}
else
{
    loggingTarget = new DebuggerTarget();
}
nlogConfig.AddTarget("aws", loggingTarget);
nlogConfig.LoggingRules.Add(new LoggingRule("*", NLog.LogLevel.Info, loggingTarget));
NLog.LogManager.Configuration = nlogConfig;

var logger = NLog.LogManager.GetCurrentClassLogger();
try
{

var builder = WebApplication.CreateBuilder(args);

// Wire NLog.Web.AspNetCore into the ASP.NET Core logging pipeline.
builder.Logging.ClearProviders();
builder.Host.UseNLog();

// ---------------------------------------------------------------------------
// (2) Dependency Injection - migrate DependencyInjectionSetup using Autofac
//     (NOT replaced with default .NET DI container)
// ---------------------------------------------------------------------------
builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());

builder.Host.ConfigureContainer<ContainerBuilder>((context, containerBuilder) =>
{
    // Services
    containerBuilder.RegisterType<BookService>().As<IBookService>();
    containerBuilder.RegisterType<OrderService>().As<IOrderService>();
    containerBuilder.RegisterType<ReferenceDataService>().As<IReferenceDataService>();
    containerBuilder.RegisterType<OfferService>().As<IOfferService>();
    containerBuilder.RegisterType<CustomerService>().As<ICustomerService>();
    containerBuilder.RegisterType<AddressService>().As<IAddressService>();
    containerBuilder.RegisterType<ShoppingCartService>().As<IShoppingCartService>();
    containerBuilder.RegisterType<ImageResizeService>().As<IImageResizeService>();

    // Database context - scoped per HTTP request (InstancePerLifetimeScope = per-request in ASP.NET Core)
    var connectionString = BookstoreConfiguration.GetConnectionString("BookstoreDatabaseConnection");
    containerBuilder.RegisterType<ApplicationDbContext>()
        .WithParameter("connectionString", connectionString)
        .InstancePerLifetimeScope();

    // Repositories
    containerBuilder.RegisterType<CustomerRepository>().As<ICustomerRepository>();
    containerBuilder.RegisterType<AddressRepository>().As<IAddressRepository>();
    containerBuilder.RegisterType<BookRepository>().As<IBookRepository>();
    containerBuilder.RegisterType<OfferRepository>().As<IOfferRepository>();
    containerBuilder.RegisterType<ShoppingCartRepository>().As<IShoppingCartRepository>();
    containerBuilder.RegisterType<OrderRepository>().As<IOrderRepository>();
    containerBuilder.RegisterType<ReferenceDataRepository>().As<IReferenceDataRepository>();

    containerBuilder.RegisterGeneric(typeof(PaginatedList<>)).As(typeof(IPaginatedList<>)).InstancePerLifetimeScope();

    // Conditional AWS / local file-service registrations
    if (BookstoreConfiguration.GetSetting("Services/FileService") == "aws")
    {
        containerBuilder.RegisterType(typeof(AmazonS3Client)).As(typeof(IAmazonS3));
        containerBuilder.RegisterType<S3FileService>().As<IFileService>();
    }
    else
    {
        var webRootPath = builder.Environment.WebRootPath
            ?? System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
        containerBuilder.RegisterInstance(new LocalFileService(webRootPath)).As<IFileService>();
    }

    // Conditional AWS / local image-validation registrations
    if (BookstoreConfiguration.GetSetting("Services/ImageValidationService") == "aws")
    {
        containerBuilder.RegisterType(typeof(AmazonRekognitionClient)).As(typeof(IAmazonRekognition));
        containerBuilder.RegisterType<RekognitionImageValidationService>().As<IImageValidationService>();
    }
    else
    {
        containerBuilder.RegisterType<LocalImageValidationService>().As<IImageValidationService>();
    }

    // Register LocalAuthenticationMiddleware when not using AWS Cognito
    if (BookstoreConfiguration.GetSetting("Services/Authentication") != "aws")
    {
        containerBuilder.RegisterType<LocalAuthenticationMiddleware>();
    }
});

// ---------------------------------------------------------------------------
// (6) Global filters - migrate FilterConfig.RegisterGlobalFilters
//     HandleErrorAttribute -> built-in exception handler middleware
//     AuthorizeAttribute   -> AuthorizeFilter applied globally
// ---------------------------------------------------------------------------
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add<Microsoft.AspNetCore.Mvc.Filters.ExceptionFilterAttribute>();
    options.Filters.Add(new Microsoft.AspNetCore.Mvc.Authorization.AuthorizeFilter());
});

// ---------------------------------------------------------------------------
// (3) Authentication - migrate Owin cookie + OpenIdConnect to ASP.NET Core
//     Preserves the Cognito-vs-local conditional logic from AuthenticationConfig.cs
// ---------------------------------------------------------------------------
if (BookstoreConfiguration.GetSetting("Services/Authentication") == "aws")
{
    // Cognito / OpenIdConnect path
    builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
    })
    .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, options =>
    {
        options.ClientId = BookstoreConfiguration.GetSetting("Authentication/Cognito/LocalClientId");
        options.MetadataAddress = BookstoreConfiguration.GetSetting("Authentication/Cognito/MetadataAddress");
        options.ResponseType = Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectResponseType.Code;
        options.UsePkce = true; // replaces RedeemCode = true
        options.Scope.Clear();
        options.Scope.Add("openid");
        options.Scope.Add("profile");
        options.UseTokenLifetime = false;
        options.SaveTokens = true;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            NameClaimType = "cognito:username",
            RoleClaimType = "cognito:groups"
        };
        options.Events = new OpenIdConnectEvents
        {
            OnRedirectToIdentityProvider = context =>
            {
                context.ProtocolMessage.RedirectUri = context.Request.GetReturnUrl();
                return System.Threading.Tasks.Task.CompletedTask;
            },
            OnAuthorizationCodeReceived = context =>
            {
                context.TokenEndpointRequest!.RedirectUri = context.Request.GetReturnUrl();
                return System.Threading.Tasks.Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                var service = context.HttpContext.RequestServices.GetRequiredService<ICustomerService>();
                var identity = (ClaimsIdentity)context.Principal!.Identity!;
                var dto = new CreateOrUpdateCustomerDto(
                    identity.GetSub(),
                    identity.Name,
                    identity.FindFirst(c => c.Type.Contains("givenname"))!.Value,
                    identity.FindFirst(c => c.Type.Contains("surname"))!.Value);
                await service.CreateOrUpdateCustomerAsync(dto);
            }
        };
    });
}
else
{
    // Local authentication path - cookie only; LocalAuthenticationMiddleware sets the ClaimsPrincipal
    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme);
}

builder.Services.AddAuthorization();

// ---------------------------------------------------------------------------
// Build the application
// ---------------------------------------------------------------------------
var app = builder.Build();

// ---------------------------------------------------------------------------
// Error handling (previously Application_Error in Global.asax.cs used NLog)
// NLog is already wired via builder.Host.UseNLog(); unhandled exceptions are
// automatically logged by the NLog ASP.NET Core integration.
// ---------------------------------------------------------------------------
if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}
else
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

// ---------------------------------------------------------------------------
// (4) Middleware pipeline - UseRouting -> Auth -> Custom middleware -> Authorization
// ---------------------------------------------------------------------------
app.UseRouting();

app.UseAuthentication();

// (3) LocalAuthenticationMiddleware registered as middleware for the non-AWS path
if (BookstoreConfiguration.GetSetting("Services/Authentication") != "aws")
{
    app.UseMiddleware<LocalAuthenticationMiddleware>();
}

app.UseAuthorization();

// ---------------------------------------------------------------------------
// (5) Area routing - replaces AreaRegistration.RegisterAllAreas() +
//     AdminAreaRegistration.RegisterArea() convention
// ---------------------------------------------------------------------------
app.MapControllerRoute(
    name: "Admin_default",
    pattern: "Admin/{controller=Dashboard}/{action=Index}/{id?}",
    defaults: new { area = "Admin" },
    constraints: null,
    dataTokens: new { area = "Admin" }
);

// (4) Default route - matches RouteConfig.RegisterRoutes pattern
//     "{controller}/{action}/{id}" with defaults Home/Index and optional id
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}"
);

// ---------------------------------------------------------------------------
// (8) BundleConfig - bundle/minification is NOT natively supported in ASP.NET Core.
// TODO: Migrate the following bundles from BundleConfig.cs to a client-side
//       build tool such as LibMan, npm + webpack/esbuild, or WebOptimizer:
//         ~/bundles/jquery        -> jquery-{version}.js
//         ~/bundles/jqueryval     -> jquery.validate*
//         ~/bundles/modernizr     -> modernizr-*
//         ~/bundles/bootstrap     -> bootstrap.js
//         ~/Content/css           -> bootstrap.css + site.css
// ---------------------------------------------------------------------------

app.Run();

}
catch (Exception ex)
{
    logger.Error(ex, "Application stopped due to an unhandled exception during startup.");
    throw;
}
finally
{
    // Flush and close NLog targets before the process exits.
    NLog.LogManager.Shutdown();
}
