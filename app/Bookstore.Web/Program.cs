using Amazon.Rekognition;
using Amazon.S3;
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
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using NLog;
using NLog.Web;

var logger = LogManager.Setup().LoadConfigurationFromAppSettings().GetCurrentClassLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    // ──────────────────────────────────────────────────────────────────────────
    // Logging — NLog.Web.AspNetCore replaces legacy NLog programmatic config
    // ──────────────────────────────────────────────────────────────────────────
    builder.Logging.ClearProviders();
    builder.Host.UseNLog();

    // ──────────────────────────────────────────────────────────────────────────
    // Configuration — AWS Systems Manager Parameter Store integration
    // ──────────────────────────────────────────────────────────────────────────
    var configuration = builder.Configuration;

    // If running against AWS services, load parameters from SSM Parameter Store
    if (configuration.GetValue<string>("Services:Database") == "aws" ||
        configuration.GetValue<string>("Services:Authentication") == "aws" ||
        configuration.GetValue<string>("Services:FileService") == "aws")
    {
        var rootPath = "/" + Constants.AppName;
        builder.Configuration.AddSystemsManager(rootPath, optional: true, reloadAfter: TimeSpan.FromMinutes(5));
    }

    // Register BookstoreConfiguration as a singleton for legacy code that still references it
    builder.Services.AddSingleton(sp =>
    {
        var config = sp.GetRequiredService<IConfiguration>();
        return new BookstoreConfiguration(config);
    });

    // ──────────────────────────────────────────────────────────────────────────
    // Dependency Injection — replaces Autofac registrations
    // ──────────────────────────────────────────────────────────────────────────
    var connectionString = configuration.GetConnectionString("BookstoreDatabaseConnection");
    builder.Services.AddDbContext<ApplicationDbContext>(options =>
        options.UseSqlServer(connectionString), ServiceLifetime.Scoped);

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

    // Generic types
    builder.Services.AddScoped(typeof(IPaginatedList<>), typeof(PaginatedList<>));

    // File service — S3 or local depending on configuration
    if (configuration.GetValue<string>("Services:FileService") == "aws")
    {
        builder.Services.AddAWSService<IAmazonS3>();
        builder.Services.AddScoped<IFileService, S3FileService>();
    }
    else
    {
        builder.Services.AddScoped<IFileService>(sp =>
        {
            var env = sp.GetRequiredService<IWebHostEnvironment>();
            var webRootPath = Path.Combine(env.ContentRootPath, "wwwroot");
            return new LocalFileService(webRootPath);
        });
    }

    // Image validation service — Rekognition or local
    if (configuration.GetValue<string>("Services:ImageValidationService") == "aws")
    {
        builder.Services.AddAWSService<IAmazonRekognition>();
        builder.Services.AddScoped<IImageValidationService, RekognitionImageValidationService>();
    }
    else
    {
        builder.Services.AddScoped<IImageValidationService, LocalImageValidationService>();
    }

    builder.Services.AddHttpContextAccessor();

    // ──────────────────────────────────────────────────────────────────────────
    // Authentication — OpenID Connect + Cookies for Cognito, or local fallback
    // ──────────────────────────────────────────────────────────────────────────
    if (configuration.GetValue<string>("Services:Authentication") == "aws")
    {
        builder.Services.AddAuthentication(options =>
        {
            options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
        })
        .AddCookie()
        .AddOpenIdConnect(options =>
        {
            options.ResponseType = OpenIdConnectResponseType.Code;
            options.MetadataAddress = configuration["Authentication:Cognito:MetadataAddress"] ?? string.Empty;
            options.ClientId = configuration["Authentication:Cognito:LocalClientId"] ?? string.Empty;
            options.SaveTokens = true;
            options.GetClaimsFromUserInfoEndpoint = true;
            options.Scope.Add("openid");
            options.Scope.Add("profile");
            options.Events = new OpenIdConnectEvents
            {
                OnTokenValidated = async context =>
                {
                    var customerService = context.HttpContext.RequestServices.GetRequiredService<ICustomerService>();
                    var identity = context.Principal?.Identity as System.Security.Claims.ClaimsIdentity;
                    if (identity != null)
                    {
                        var sub = identity.FindFirst("sub")?.Value ?? identity.FindFirst("nameidentifier")?.Value ?? string.Empty;
                        var name = identity.Name ?? string.Empty;
                        var givenName = identity.FindFirst("given_name")?.Value ?? string.Empty;
                        var familyName = identity.FindFirst("family_name")?.Value ?? string.Empty;
                        var dto = new CreateOrUpdateCustomerDto(sub, name, givenName, familyName);
                        await customerService.CreateOrUpdateCustomerAsync(dto);
                    }
                }
            };
        });
    }
    else
    {
        // Local authentication fallback for development — no external IdP required
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie();
    }

    // ──────────────────────────────────────────────────────────────────────────
    // MVC — replaces FilterConfig, RouteConfig, BundleConfig registrations
    // ──────────────────────────────────────────────────────────────────────────
    builder.Services.AddControllersWithViews(options =>
    {
        // Global authorize filter — equivalent to FilterConfig adding AuthorizeAttribute
        options.Filters.Add(new Microsoft.AspNetCore.Mvc.Authorization.AuthorizeFilter());
    });

    var app = builder.Build();

    // ──────────────────────────────────────────────────────────────────────────
    // Middleware pipeline
    // ──────────────────────────────────────────────────────────────────────────

    // Application_Error → centralized exception handler
    if (app.Environment.IsDevelopment())
    {
        app.UseDeveloperExceptionPage();
    }
    else
    {
        app.UseExceptionHandler(errApp => errApp.Run(async ctx =>
        {
            var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
            if (ex is not null)
            {
                var errorLogger = ctx.RequestServices.GetRequiredService<ILogger<Program>>();
                errorLogger.LogError(ex, "Unhandled exception");
            }
            ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
            ctx.Response.Redirect("/Home/Error");
        }));
        app.UseHsts();
    }

    app.UseHttpsRedirection();
    app.UseStaticFiles();

    app.UseRouting();

    // Local authentication middleware (development fallback) — must be before UseAuthorization
    if (configuration.GetValue<string>("Services:Authentication") != "aws")
    {
        app.UseMiddleware<LocalAuthenticationMiddleware>();
    }

    app.UseAuthentication();
    app.UseAuthorization();

    // ──────────────────────────────────────────────────────────────────────────
    // Endpoint routing — replaces RouteConfig.RegisterRoutes and AreaRegistration
    // ──────────────────────────────────────────────────────────────────────────
    app.MapControllerRoute(
        name: "areas",
        pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}");

    app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Home}/{action=Index}/{id?}");

    app.Run();
}
catch (Exception ex)
{
    logger.Error(ex, "Application stopped because of an exception");
    throw;
}
finally
{
    LogManager.Shutdown();
}
