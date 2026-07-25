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
using Bookstore.Web.Areas;
using Bookstore.Web.Helpers;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using NLog;
using NLog.Web;

var logger = LogManager.Setup()
    .LoadConfigurationFromAppSettings()
    .GetCurrentClassLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    // -----------------------------------------------------------------
    // Configuration: use AWS Systems Manager Parameter Store when running
    // in AWS (replaces the manual ConfigurationSetup.cs approach).
    // -----------------------------------------------------------------
    var servicesSection = builder.Configuration.GetSection("Services");
    bool useAwsDatabase = servicesSection["Database"] == "aws";
    bool useAwsAuth = servicesSection["Authentication"] == "aws";
    bool useAwsFiles = servicesSection["FileService"] == "aws";
    bool useAwsLogging = servicesSection["LoggingService"] == "aws";

    if (useAwsDatabase || useAwsAuth || useAwsFiles)
    {
        var ssmPath = $"/{Constants.AppName}";
        builder.Configuration.AddSystemsManager(configureSource =>
        {
            configureSource.Path = ssmPath;
            configureSource.Optional = true;
            configureSource.ReloadAfter = TimeSpan.FromMinutes(5);
        });
    }

    // Initialize the legacy BookstoreConfiguration singleton so existing
    // service/repository code continues to work without modification.
    BookstoreConfiguration.Initialize(builder.Configuration);

    // -----------------------------------------------------------------
    // NLog
    // -----------------------------------------------------------------
    builder.Logging.ClearProviders();
    builder.Host.UseNLog();

    // -----------------------------------------------------------------
    // Autofac DI container
    // -----------------------------------------------------------------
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

        // File service (S3 in AWS, local on dev)
        if (useAwsFiles)
        {
            containerBuilder.RegisterType<AmazonS3Client>().As<IAmazonS3>().InstancePerLifetimeScope();
            containerBuilder.RegisterType<S3FileService>().As<IFileService>();
        }
        else
        {
            containerBuilder.Register(ctx =>
            {
                var env = ctx.Resolve<IWebHostEnvironment>();
                var webRootPath = env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot");
                return new LocalFileService(webRootPath);
            }).As<IFileService>().InstancePerLifetimeScope();
        }

        // Image validation service (Rekognition in AWS, local on dev)
        if (builder.Configuration["Services:ImageValidationService"] == "aws")
        {
            containerBuilder.RegisterType<AmazonRekognitionClient>().As<IAmazonRekognition>().InstancePerLifetimeScope();
            containerBuilder.RegisterType<RekognitionImageValidationService>().As<IImageValidationService>();
        }
        else
        {
            containerBuilder.RegisterType<LocalImageValidationService>().As<IImageValidationService>();
        }
    });

    // -----------------------------------------------------------------
    // MVC + Filters
    // -----------------------------------------------------------------
    builder.Services.AddControllersWithViews(options =>
    {
        // Global authorize filter (replaces FilterConfig global AuthorizeAttribute)
        options.Filters.Add(new Microsoft.AspNetCore.Mvc.Authorization.AuthorizeFilter());
    });

    builder.Services.AddHttpContextAccessor();

    // -----------------------------------------------------------------
    // Authentication: dual-mode (local dev bypass vs Cognito OIDC)
    // -----------------------------------------------------------------
    if (useAwsAuth)
    {
        var cognitoSection = builder.Configuration.GetSection("Authentication:Cognito");

        builder.Services.AddAuthentication(options =>
        {
            options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
        })
        .AddCookie()
        .AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, options =>
        {
            options.ResponseType = OpenIdConnectResponseType.Code;
            options.MetadataAddress = cognitoSection["MetadataAddress"]!;
            options.ClientId = cognitoSection["LocalClientId"]!;
            options.SaveTokens = true;
            options.GetClaimsFromUserInfoEndpoint = true;
            options.Scope.Clear();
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
        // Local dev: no real auth scheme, use the LocalAuthenticationMiddleware
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie();
    }

    builder.Services.AddAuthorization();

    // -----------------------------------------------------------------
    // Build the app
    // -----------------------------------------------------------------
    var app = builder.Build();

    // -----------------------------------------------------------------
    // Middleware pipeline
    // -----------------------------------------------------------------
    if (!app.Environment.IsDevelopment())
    {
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

    // Local dev authentication middleware (bypasses real OIDC)
    if (!useAwsAuth)
    {
        app.UseMiddleware<LocalAuthenticationMiddleware>();
    }

    app.UseAuthentication();
    app.UseAuthorization();

    // -----------------------------------------------------------------
    // Endpoint routing (replaces RouteConfig + AreaRegistration)
    // -----------------------------------------------------------------
    app.MapControllerRoute(
        name: "Admin_default",
        pattern: "Admin/{controller}/{action}/{id?}",
        defaults: new { area = "Admin", action = "Index" });

    app.MapControllerRoute(
        name: "default",
        pattern: "{controller=Home}/{action=Index}/{id?}");

    app.Run();
}
catch (Exception ex)
{
    logger.Error(ex, "Application stopped due to an unhandled exception.");
    throw;
}
finally
{
    LogManager.Shutdown();
}
