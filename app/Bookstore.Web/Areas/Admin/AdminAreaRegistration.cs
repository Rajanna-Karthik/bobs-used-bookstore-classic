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
    // [PORT-TODO: AreaRegistration does not exist in ASP.NET Core. Areas are discovered by convention —
    // controllers use [Area("Admin")] attribute and the route is registered in Program.cs via
    // app.MapControllerRoute(name: "Admin_default", pattern: "Admin/{controller=Home}/{action=Index}/{id?}").
    // Remove this class once the route is configured in Program.cs.]
    public static class AdminAreaRegistration
    {
        public static string AreaName => "Admin";

        public static void RegisterArea(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder endpoints)
        {
            // [PORT-TODO: Move this route registration to Program.cs endpoint routing:
            // app.MapControllerRoute(
            //     name: "Admin_default",
            //     pattern: "Admin/{controller}/{action}/{id?}",
            //     defaults: new { action = "Index" });
            // Ensure Admin area controllers are decorated with [Area("Admin")].]
            endpoints.MapControllerRoute(
                name: "Admin_default",
                pattern: "Admin/{controller}/{action}/{id?}",
                defaults: new { action = "Index" });
        }
    }
}
