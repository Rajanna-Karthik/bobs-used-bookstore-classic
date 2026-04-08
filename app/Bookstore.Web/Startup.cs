
using System;
using Bookstore.Data;
using Bookstore.Data.FileServices;
using Bookstore.Data.ImageResizeService;
using Bookstore.Data.ImageValidationServices;
using Bookstore.Data.Repositories;
using Bookstore.Domain.Addresses;
using Bookstore.Domain.Books;
using Bookstore.Domain.Carts;
using Bookstore.Domain.Customers;
using Bookstore.Domain.Offers;
using Bookstore.Domain.Orders;
using Bookstore.Domain.ReferenceData;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Bookstore.Web
{
    public class Startup
    {
        public Startup(IConfiguration configuration)
        {
            Configuration = configuration;
        }

        public IConfiguration Configuration { get; }

        public void ConfigureServices(IServiceCollection services)
        {
            services.AddControllersWithViews();

            // Register EF Core DbContext
            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseSqlServer(Configuration.GetConnectionString("BookstoreDatabaseConnection")));

            // Register repositories
            services.AddScoped<IAddressRepository, AddressRepository>();
            services.AddScoped<IBookRepository, BookRepository>();
            services.AddScoped<ICustomerRepository, CustomerRepository>();
            services.AddScoped<IOfferRepository, OfferRepository>();
            services.AddScoped<IOrderRepository, OrderRepository>();
            services.AddScoped<IReferenceDataRepository, ReferenceDataRepository>();
            services.AddScoped<IShoppingCartRepository, ShoppingCartRepository>();

            // Register domain services
            services.AddScoped<IAddressService, AddressService>();
            services.AddScoped<IBookService, BookService>();
            services.AddScoped<ICustomerService, CustomerService>();
            services.AddScoped<IOfferService, OfferService>();
            services.AddScoped<IOrderService, OrderService>();
            services.AddScoped<IReferenceDataService, ReferenceDataService>();
            services.AddScoped<IShoppingCartService, ShoppingCartService>();

            // Register infrastructure services
            services.AddScoped<Bookstore.Domain.IImageResizeService, ImageResizeService>();

            var authService = Configuration["Services/Authentication"];
            var fileService = Configuration["Services/FileService"];
            var imageValidationService = Configuration["Services/ImageValidationService"];

            if (fileService == "aws")
            {
                services.AddAWSService<Amazon.S3.IAmazonS3>();
                services.AddScoped<Bookstore.Domain.IFileService, S3FileService>();
            }
            else
            {
                services.AddScoped<Bookstore.Domain.IFileService>(sp =>
                    new LocalFileService(
                        sp.GetRequiredService<IWebHostEnvironment>().WebRootPath));
            }

            if (imageValidationService == "aws")
            {
                services.AddScoped<Amazon.Rekognition.IAmazonRekognition>(sp =>
                    new Amazon.Rekognition.AmazonRekognitionClient());
                services.AddScoped<Bookstore.Domain.IImageValidationService, RekognitionImageValidationService>();
            }
            else
            {
                services.AddScoped<Bookstore.Domain.IImageValidationService,
                    Bookstore.Data.ImageValidationServices.LocalImageValidationService>();
            }

            if (authService == "aws")
            {
                services.AddAuthentication(options =>
                {
                    options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                    options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
                })
                .AddCookie()
                .AddOpenIdConnect(options =>
                {
                    options.MetadataAddress = Configuration["Authentication/Cognito/MetadataAddress"];
                    options.ClientId = Configuration["Authentication/Cognito/AppRunnerClientId"];
                    options.ResponseType = Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectResponseType.Code;
                    options.SaveTokens = true;
                    options.GetClaimsFromUserInfoEndpoint = true;
                    options.CallbackPath = "/signin-oidc";
                });
            }
            else
            {
                services.AddAuthentication(options =>
                {
                    options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                })
                .AddCookie();
            }

            services.AddHttpContextAccessor();
        }

        public void Configure(IApplicationBuilder app, IWebHostEnvironment env, ApplicationDbContext dbContext)
        {
            // Ensure database is created and seeded
            BookstoreDbInitializer.Initialize(dbContext);

            if (env.IsDevelopment())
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

            app.UseRouting();

            app.UseAuthentication();
            app.UseAuthorization();

            var authService = Configuration["Services/Authentication"];
            if (authService != "aws")
            {
                // Use custom local authentication middleware for non-AWS environments
                app.UseMiddleware<Bookstore.Web.Helpers.LocalAuthenticationMiddleware>();
            }

            app.UseEndpoints(endpoints =>
            {
                endpoints.MapControllerRoute(
                    name: "areas",
                    pattern: "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}");
                endpoints.MapControllerRoute(
                    name: "default",
                    pattern: "{controller=Home}/{action=Index}/{id?}");
            });
        }
    }

    public class ConfigurationManager
    {
        public static IConfiguration Configuration { get; set; }
    }
}
