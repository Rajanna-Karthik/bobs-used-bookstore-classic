using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace Bookstore.Web.Areas
{
    // [PORT-TODO: ASP.NET Core does not have AreaRegistration. Call AdminAreaRegistration.RegisterArea(endpoints) from Program.cs endpoint routing configuration.]
    public static class AdminAreaRegistration
    {
        public static string AreaName => "Admin";

        public static void RegisterArea(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapControllerRoute(
                name: "Admin_default",
                pattern: "Admin/{controller}/{action}/{id?}",
                defaults: new { action = "Index" },
                constraints: null,
                dataTokens: new { area = "Admin" });
        }
    }
}
