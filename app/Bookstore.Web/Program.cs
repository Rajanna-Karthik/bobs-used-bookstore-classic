using Amazon.Rekognition;
using Amazon.S3;
using Amazon.SimpleSystemsManagement;
using Amazon.SimpleSystemsManagement.Model;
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

var builder = WebApplication.CreateBuilder(args);

// --- NLog Integration ---
builder.Logging.ClearProviders();
builder.Host.UseNLog();

// --- Configuration: Initialize BookstoreConfiguration from appsettings.json ---
var bookstoreConfig = new BookstoreConfiguration(builder.Configuration);

// --- Configuration: Load settings from AWS SSM Parameter Store when services are set to "aws" ---
var rootPath = "/" + Constants.AppName;

if (builder.Configuration["Services:Database"] == "aws")
{
    using var ssmClient = new AmazonSimpleSystemsManagementClient();
    var request = new GetParameterRequest { Name = $"{rootPath}/Database/ConnectionStrings/BookstoreDatabaseConnection" };
    var response = await ssmClient.GetParameterAsync(request);
    BookstoreConfiguration.AddSetting(
        response.Parameter.Name.Replace($"{rootPath}/Database/", string.Empty),
        response.Parameter.Value);
}

if (builder.Configuration["Services:Authentication"] == "aws")
{
    using var ssmClient = new AmazonSimpleSystemsManagementClient();
    var request = new GetParametersByPathRequest { Path = $"{rootPath}/Authentication/", Recursive = true };
    var response = await ssmClient.GetParametersByPathAsync(request);
    foreach (var parameter in response.Parameters)
    {
        BookstoreConfiguration.AddSetting(
            parameter.Name.Replace($"{rootPath}/", string.Empty),
            parameter.Value);
    }
}

if (builder.Configuration["Services:FileService"] == "aws")
{
    using var ssmClient = new AmazonSimpleSystemsManagementClient();
    var request = new GetParametersByPathRequest { Path = $"{rootPath}/Files/", Recursive = true };
    var response = await ssmClient.GetParametersByPathAsync(request);
    foreach (var parameter in response.Parameters)
    {
        BookstoreConfiguration.AddSetting(
            parameter.Name.Replace($"{rootPath}/", string.Empty),
            parameter.Value);
    }
}

// --- Services: MVC ---
builder.Services.AddControllersWithViews();

// --- Services: HttpContextAccessor ---
builder.Services.AddHttpContextAccessor();

// --- Services: EF Core DbContext ---
var connectionString = BookstoreConfiguration.GetConnectionString("BookstoreDatabaseConnection");
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(connectionString));

// --- Services: Domain & Data layer (replaces Autofac registrations) ---
builder.Services.AddScoped<IBookService, BookService>();
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddScoped<IReferenceDataService, ReferenceDataService>();
builder.Services.AddScoped<IOfferService, OfferService>();
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<IAddressService, AddressService>();
builder.Services.AddScoped<IShoppingCartService, ShoppingCartService>();
builder.Services.AddScoped<IImageResizeService, ImageResizeService>();
builder.Services.AddScoped<ICustomerRepository, CustomerRepository>();
builder.Services.AddScoped<IAddressRepository, AddressRepository>();
builder.Services.AddScoped<IBookRepository, BookRepository>();
builder.Services.AddScoped<IOfferRepository, OfferRepository>();
builder.Services.AddScoped<IShoppingCartRepository, ShoppingCartRepository>();
builder.Services.AddScoped<IOrderRepository, OrderRepository>();
builder.Services.AddScoped<IReferenceDataRepository, ReferenceDataRepository>();
builder.Services.AddScoped(typeof(IPaginatedList<>), typeof(PaginatedList<>));

// --- Services: File Service (S3 or local) ---
if (builder.Configuration["Services:FileService"] == "aws")
{
    builder.Services.AddAWSService<IAmazonS3>();
    builder.Services.AddScoped<IFileService, S3FileService>();
}
else
{
    builder.Services.AddSingleton<IFileService>(sp =>
    {
        var env = sp.GetRequiredService<IWebHostEnvironment>();
        return new LocalFileService(Path.Combine(env.WebRootPath, "Content"));
    });
}

// --- Services: Image Validation Service (Rekognition or local) ---
if (builder.Configuration["Services:ImageValidationService"] == "aws")
{
    builder.Services.AddAWSService<IAmazonRekognition>();
    builder.Services.AddScoped<IImageValidationService, RekognitionImageValidationService>();
}
else
{
    builder.Services.AddScoped<IImageValidationService, LocalImageValidationService>();
}

// --- Services: Authentication (Cognito OpenID Connect or local) ---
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
        options.ResponseType = OpenIdConnectResponseType.Code;
        options.MetadataAddress = BookstoreConfiguration.GetSetting("Authentication/Cognito/MetadataAddress");
        options.ClientId = BookstoreConfiguration.GetSetting("Authentication/Cognito/LocalClientId");
        options.SaveTokens = true;
        options.GetClaimsFromUserInfoEndpoint = true;
        options.Scope.Add("openid");
        options.Scope.Add("profile");
        options.Events = new OpenIdConnectEvents
        {
            OnTokenValidated = context =>
            {
                // Map Cognito claims to standard claims if needed
                return Task.CompletedTask;
            }
        };
    });
}
else
{
    // Local authentication uses a custom middleware (registered below in the pipeline)
    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie();
}

var app = builder.Build();

// --- Middleware Pipeline ---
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

app.UseAuthentication();

// Local authentication middleware (simulates user when not using Cognito)
if (app.Configuration["Services:Authentication"] != "aws")
{
    app.UseMiddleware<LocalAuthenticationMiddleware>();
}

app.UseAuthorization();

// --- Routing: default MVC convention route (replaces RouteConfig.RegisterRoutes) ---
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
