using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Mvc;

namespace Bookstore.Web.Areas
{
    // [PORT-TODO: ASP.NET Core does not have AreaRegistration. Area routing is configured via
    // endpoint routing in Program.cs (e.g. app.MapControllerRoute("Admin_default", "Admin/{controller}/{action}/{id}",
    // defaults: new { action = "Index" }, constraints: null).RequireAuthorization())
    // and controllers are decorated with [Area("Admin")]. Move this route to Program.cs and delete this class.]
    public static class AdminAreaRegistration
    {
        public static string AreaName => "Admin";

        /// <summary>
        /// Registers the Admin area route. In ASP.NET Core, call this from Program.cs endpoint routing.
        /// </summary>
        public static void RegisterArea(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder endpoints)
        {
            // [PORT-TODO: Move this route registration to Program.cs endpoint routing configuration.
            // Example: endpoints.MapControllerRoute("Admin_default", "Admin/{controller}/{action}/{id}",
            //     defaults: new { controller = "Home", action = "Index", id = (string?)null });
            // Ensure Admin controllers are decorated with [Area("Admin")].]
            endpoints.MapControllerRoute(
                name: "Admin_default",
                pattern: "Admin/{controller}/{action}/{id?}",
                defaults: new { action = "Index" });
        }
    }
}
