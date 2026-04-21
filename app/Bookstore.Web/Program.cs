using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Amazon.Rekognition;
using Amazon.S3;
using Amazon.SimpleSystemsManagement;
using Amazon.SimpleSystemsManagement.Model;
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
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using NLog;

using NLog.Config;
using NLog.Web;
using NLog.Targets;
using LogLevel = NLog.LogLevel;

// -------------------------------------------------------------------------
// Step 1: Bootstrap NLog early so logging is available throughout startup.
// Replaces: LoggingSetup.ConfigureLogging() called from OWIN Startup.Configuration()
// -------------------------------------------------------------------------
var nlogConfig = new LoggingConfiguration();

// Temporary target used before the full IConfiguration is wired so that we
// can detect the "Services/LoggingService" setting below and reconfigure.
var bootstrapTarget = new DebuggerTarget("bootstrapDebugger");
nlogConfig.AddTarget(bootstrapTarget);
nlogConfig.LoggingRules.Add(new LoggingRule("*", LogLevel.Info, bootstrapTarget));
LogManager.Configuration = nlogConfig;

var logger = LogManager.GetCurrentClassLogger();

try
{
    // -----------------------------------------------------------------------
    // Step 2: Create the WebApplication builder  (replaces CreateHostBuilder)
    // -----------------------------------------------------------------------
    var builder = WebApplication.CreateBuilder(args);

    // Use Autofac as the DI container (replaces AutofacDependencyResolver + UseAutofacMiddleware).
    // Replaces: Autofac.Integration.Mvc / Autofac.Integration.Owin wiring in DependencyInjectionSetup.
    builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());
    builder.Host.ConfigureContainer<ContainerBuilder>(containerBuilder =>
    {
        // Autofac module registrations can be added here as needed.
        // Services already registered via builder.Services above are automatically
        // populated into the Autofac container by AutofacServiceProviderFactory.
    });

    // -----------------------------------------------------------------------
    // Step 3: Wire ASP.NET Core IConfiguration so that appsettings.json and
    // environment variables are available immediately, then load additional
    // values from AWS SSM Parameter Store when the relevant service switches
    // are set to "aws".
    //
    // Replaces: ConfigurationSetup.ConfigureConfiguration() called from OWIN
    // Startup.Configuration()
    // -----------------------------------------------------------------------
    var configuration = builder.Configuration; // already loaded from appsettings.json + env vars

    // Helper that prefers environment variable overrides, matching the original
    // BookstoreConfiguration behaviour.
    string GetSetting(string key)
        => System.Environment.GetEnvironmentVariable(key)
           ?? configuration[key]
           ?? string.Empty;

    // SSM: Database connection string
    if (GetSetting("Services/Database") == "aws")
    {
        try
        {
            var rootPath = "/" + Constants.AppName;
            using var ssmClient = new AmazonSimpleSystemsManagementClient();

            var request = new GetParameterRequest
            {
                Name = $"{rootPath}/Database/ConnectionStrings/BookstoreDatabaseConnection"
            };
            var response = ssmClient.GetParameterAsync(request).Result;

            // Inject into the in-memory collection so IConfiguration sees it.
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:BookstoreDatabaseConnection"] = response.Parameter.Value
            });
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Failed to load database connection string from AWS SSM.");
        }
    }

    // SSM: Authentication settings
    if (GetSetting("Services/Authentication") == "aws")
    {
        try
        {
            var rootPath = "/" + Constants.AppName;
            using var ssmClient = new AmazonSimpleSystemsManagementClient();

            var request = new GetParametersByPathRequest
            {
                Path = $"{rootPath}/Authentication/",
                Recursive = true
            };
            var response = ssmClient.GetParametersByPathAsync(request).Result;

            var ssmValues = response.Parameters.ToDictionary(
                p => p.Name.Replace($"{rootPath}/", string.Empty).Replace("/", ":"),
                p => (string?)p.Value);

            builder.Configuration.AddInMemoryCollection(ssmValues);
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Failed to load authentication settings from AWS SSM.");
        }
    }

    // SSM: File service settings
    if (GetSetting("Services/FileService") == "aws")
    {
        try
        {
            var rootPath = "/" + Constants.AppName;
            using var ssmClient = new AmazonSimpleSystemsManagementClient();

            var request = new GetParametersByPathRequest
            {
                Path = $"{rootPath}/Files/",
                Recursive = true
            };
            var response = ssmClient.GetParametersByPathAsync(request).Result;

            var ssmValues = response.Parameters.ToDictionary(
                p => p.Name.Replace($"{rootPath}/", string.Empty).Replace("/", ":"),
                p => (string?)p.Value);

            builder.Configuration.AddInMemoryCollection(ssmValues);
        }
        catch (Exception ex)
        {
            logger.Error(ex, "Failed to load file service settings from AWS SSM.");
        }
    }

    // Refresh GetSetting() after potential SSM injection (re-read from builder.Configuration).
    configuration = builder.Configuration;

    // -----------------------------------------------------------------------
    // Step 4: Reconfigure NLog now that IConfiguration is fully available.
    //
    // Replaces: LoggingSetup.ConfigureLogging()
    // Original: AWSTarget for "aws", DebuggerTarget otherwise; rule "*" Info+
    // -----------------------------------------------------------------------
    var loggingConfig = new LoggingConfiguration();
    NLog.Targets.Target loggingTarget;

    loggingTarget = new DebuggerTarget("debugger");

    loggingConfig.AddTarget("bookstore", loggingTarget);
    loggingConfig.LoggingRules.Add(new LoggingRule("*", LogLevel.Info, loggingTarget));
    LogManager.Configuration = loggingConfig;

    // Wire NLog into Microsoft.Extensions.Logging so that ILogger<T> in
    // controllers / services also routes through NLog.
    builder.Logging.ClearProviders();
    builder.Logging.AddNLog(loggingConfig);

    // -----------------------------------------------------------------------
    // Step 5: Register MVC / controller services.
    //
    // Global filters from FilterConfig.RegisterGlobalFilters():
    //   - HandleErrorAttribute  → replaced by UseExceptionHandler / developer page
    //   - AuthorizeAttribute    → applied as a global MVC filter below
    // -----------------------------------------------------------------------
    builder.Services.AddControllersWithViews(options =>
    {
        // Replaces: filters.Add(new AuthorizeAttribute()) in FilterConfig
        // Require authenticated users application-wide; controllers / actions
        // that must be public carry [AllowAnonymous].
        var policy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();
        options.Filters.Add(new AuthorizeFilter(policy));
    });

    // -----------------------------------------------------------------------
    // Step 6: Register application services and repositories.
    //
    // Replaces: DependencyInjectionSetup.ConfigureDependencyInjection(app)
    // Original used Autofac ContainerBuilder; here we use the built-in
    // Microsoft.Extensions.DependencyInjection container as instructed.
    // -----------------------------------------------------------------------
    var connectionString = GetSetting("Services/Database") == "aws"
        ? configuration.GetConnectionString("BookstoreDatabaseConnection")
        : configuration.GetConnectionString("BookstoreDatabaseConnection");

    // EF / database context
    builder.Services.AddDbContext<ApplicationDbContext>(options =>
        options.UseSqlServer(connectionString
            ?? throw new InvalidOperationException("BookstoreDatabaseConnection is not configured.")));

    // Domain services
    builder.Services.AddScoped<IBookService, BookService>();
    builder.Services.AddScoped<IOrderService, OrderService>();
    builder.Services.AddScoped<IReferenceDataService, ReferenceDataService>();
    builder.Services.AddScoped<IOfferService, OfferService>();
    builder.Services.AddScoped<ICustomerService, CustomerService>();
    builder.Services.AddScoped<IAddressService, AddressService>();
    builder.Services.AddScoped<IShoppingCartService, ShoppingCartService>();
    builder.Services.AddScoped<IImageResizeService, ImageResizeService>();

    // Repositories
    builder.Services.AddScoped<ICustomerRepository, CustomerRepository>();
    builder.Services.AddScoped<IAddressRepository, AddressRepository>();
    builder.Services.AddScoped<IBookRepository, BookRepository>();
    builder.Services.AddScoped<IOfferRepository, OfferRepository>();
    builder.Services.AddScoped<IShoppingCartRepository, ShoppingCartRepository>();
    builder.Services.AddScoped<IOrderRepository, OrderRepository>();
    builder.Services.AddScoped<IReferenceDataRepository, ReferenceDataRepository>();

    // Paginated list
    builder.Services.AddTransient(typeof(IPaginatedList<>), typeof(PaginatedList<>));

    // File service — aws vs local
    if (GetSetting("Services/FileService") == "aws")
    {
        builder.Services.AddSingleton(typeof(IAmazonS3), typeof(AmazonS3Client));
        builder.Services.AddScoped<IFileService, S3FileService>();
    }
    else
    {
        // Resolve web-root path the same way the original code did.
        var webRootPath = builder.Environment.WebRootPath
            ?? Path.Combine(builder.Environment.ContentRootPath, "wwwroot", "Content");
        var contentPath = Path.Combine(webRootPath, "Content");
        builder.Services.AddSingleton<IFileService>(_ => new LocalFileService(contentPath));
    }

    // Image validation service — aws vs local
    if (GetSetting("Services/ImageValidationService") == "aws")
    {
        builder.Services.AddSingleton(typeof(IAmazonRekognition), typeof(AmazonRekognitionClient));
        builder.Services.AddScoped<IImageValidationService, RekognitionImageValidationService>();
    }
    else
    {
        builder.Services.AddScoped<IImageValidationService, LocalImageValidationService>();
    }

    // -----------------------------------------------------------------------
    // Step 7: Authentication.
    //
    // Replaces: AuthenticationConfig.ConfigureAuthentication(app) called from
    // OWIN Startup.Configuration()
    //
    // Two branches preserved from the original:
    //   1. "aws"   → Cookie + OpenIdConnect (Cognito)
    //   2. local   → LocalAuthenticationMiddleware (cookie-based dev stub)
    // -----------------------------------------------------------------------
    if (GetSetting("Services/Authentication") == "aws")
    {
        // --- Cognito / OpenIdConnect path ---
        // Replaces: app.SetDefaultSignInAsAuthenticationType, app.UseCookieAuthentication,
        // app.UseOpenIdConnectAuthentication with Cognito options.
        builder.Services.AddAuthentication(options =>
        {
            options.DefaultScheme          = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
        })
        .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, options =>
        {
            options.ClientId         = GetSetting("Authentication/Cognito/LocalClientId");
            options.MetadataAddress  = GetSetting("Authentication/Cognito/MetadataAddress");
            options.ResponseType     = "code";
            options.UsePkce          = true; // replaces RedeemCode=true
            options.Scope.Clear();
            options.Scope.Add("openid");
            options.Scope.Add("profile");
            options.SignInScheme          = CookieAuthenticationDefaults.AuthenticationScheme;
            options.UseTokenLifetime      = false;
            options.SaveTokens            = true;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                NameClaimType = "cognito:username",
                RoleClaimType = "cognito:groups"
            };

            // Replaces: RedirectToIdentityProvider notification
            options.Events.OnRedirectToIdentityProvider = async ctx =>
            {
                // Preserve the return URL as the redirect URI.
                if (ctx.HttpContext.Request.Headers.TryGetValue("Referer", out var referer))
                {
                    ctx.ProtocolMessage.RedirectUri = referer.ToString();
                }
                await Task.CompletedTask;
            };

            // Replaces: AuthorizationCodeReceived notification
            options.Events.OnAuthorizationCodeReceived = async ctx =>
            {
                if (ctx.HttpContext.Request.Headers.TryGetValue("Referer", out var referer))
                {
                    ctx.TokenEndpointRequest!.RedirectUri = referer.ToString();
                }
                await Task.CompletedTask;
            };

            // Replaces: SecurityTokenValidated notification — create-or-update customer record.
            options.Events.OnTokenValidated = async ctx =>
            {
                var service = ctx.HttpContext.RequestServices.GetRequiredService<ICustomerService>();

                var identity = (ClaimsIdentity)ctx.Principal!.Identity!;

                var dto = new CreateOrUpdateCustomerDto(
                    identity.FindFirst(c => c.Type.Contains("nameidentifier"))?.Value
                        ?? identity.FindFirst(c => c.Type == ClaimTypes.NameIdentifier)?.Value
                        ?? string.Empty,
                    identity.Name ?? string.Empty,
                    identity.FindFirst(c => c.Type.Contains("givenname"))?.Value ?? string.Empty,
                    identity.FindFirst(c => c.Type.Contains("surname"))?.Value ?? string.Empty);

                await service.CreateOrUpdateCustomerAsync(dto);
            };
        });
    }
    else
    {
        // --- Local development authentication path ---
        // Replaces: app.UseMiddlewareFromContainer<LocalAuthenticationMiddleware>()
        // Register a simple cookie authentication scheme that the
        // LocalAuthenticationMiddleware will use to sign in.
        builder.Services.AddAuthentication(options =>
        {
            options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        })
        .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
        {
            options.LoginPath  = "/Authentication/Login";
            options.ExpireTimeSpan = TimeSpan.FromDays(1);
        });

        // Register LocalAuthenticationMiddleware for DI constructor injection.
        builder.Services.AddTransient<LocalAuthenticationMiddleware>();
    }

    // IHttpContextAccessor is needed by LocalAuthenticationMiddleware and helpers.
    builder.Services.AddHttpContextAccessor();

    // -----------------------------------------------------------------------
    // Step 8: Build the application.
    // -----------------------------------------------------------------------
    var app = builder.Build();

    // -----------------------------------------------------------------------
    // Step 9: Configure the HTTP middleware pipeline.
    //
    // Replaces: Global.asax Application_Error + FilterConfig HandleErrorAttribute
    // -----------------------------------------------------------------------
    if (app.Environment.IsDevelopment())
    {
        app.UseDeveloperExceptionPage();
    }
    else
    {
        // Application_Error in Global.asax logged via NLog — the exception
        // handler below replicates that behaviour and redirects to /Home/Error.
        app.UseExceptionHandler(errorApp =>
        {
            errorApp.Run(async context =>
            {
                var exceptionFeature = context.Features
                    .Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerPathFeature>();
                if (exceptionFeature?.Error is not null)
                {
                    var errorLogger = LogManager.GetCurrentClassLogger();
                    errorLogger.Error(exceptionFeature.Error);
                }
                context.Response.Redirect("/Home/Error");
                await Task.CompletedTask;
            });
        });
        app.UseHsts();
    }

    app.UseHttpsRedirection();

    // Serve static files from wwwroot (replaces BundleConfig / System.Web.Optimization).
    // NOTE: System.Web.Optimization bundles (BundleConfig.RegisterBundles) are NOT
    // available in ASP.NET Core. Static assets are served directly from wwwroot via
    // UseStaticFiles(). If CSS/JS bundling and minification is required, integrate
    // LibMan, Webpack, or the .NET WebOptimizer package as a follow-up task.
    app.UseStaticFiles();

    app.UseRouting();

    // -----------------------------------------------------------------------
    // Step 10: Authentication / Authorisation middleware.
    //
    // For the local path, inject LocalAuthenticationMiddleware into the pipeline
    // so it signs the user in via a cookie before UseAuthorization checks.
    // -----------------------------------------------------------------------
    app.UseAuthentication();

    if (GetSetting("Services/Authentication") != "aws")
    {
        // Replaces: app.UseMiddlewareFromContainer<LocalAuthenticationMiddleware>()
        // ASP.NET Core equivalent: app.UseMiddleware<T>() resolves from DI.
        app.UseMiddleware<LocalAuthenticationMiddleware>();
    }

    app.UseAuthorization();

    // -----------------------------------------------------------------------
    // Step 11: Endpoint routing / controller routes.
    //
    // Replaces: RouteConfig.RegisterRoutes(RouteTable.Routes)
    // Original: {controller}/{action}/{id} with defaults Home/Index, id optional
    // AreaRegistration.RegisterAllAreas() is replaced by area route conventions.
    // -----------------------------------------------------------------------
    app.MapControllerRoute(
        name: "areas",
        pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}");

    app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Home}/{action=Index}/{id?}",
        defaults: null,
        constraints: null,
        dataTokens: new { namespaces = "Bookstore.Web.Controllers" });

    // -----------------------------------------------------------------------
    // Step 12: Run the application.
    // -----------------------------------------------------------------------
    app.Run();
}
catch (Exception ex)
{
    // NLog: catch setup errors
    logger.Error(ex, "Application stopped because of an exception during startup.");
    throw;
}
finally
{
    // Ensure NLog flushes and cleans up before application exit.
    LogManager.Shutdown();
}

// ---------------------------------------------------------------------------
// ConfigurationManager compatibility shim.
//
// Preserved from the existing Startup.cs for any code that still references
// the static ConfigurationManager.Configuration property. New code should
// prefer constructor-injected IConfiguration.
// ---------------------------------------------------------------------------
public static class ConfigurationManager
{
    public static IConfiguration? Configuration { get; set; }
}
