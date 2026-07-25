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
    /// <summary>
    /// Replaces the MVC5 AreaRegistration for the Admin area.
    /// In ASP.NET Core, area routes are registered via endpoint routing in Program.cs.
    /// Call <see cref="RegisterArea"/> from your endpoint configuration.
    /// </summary>
    public static class AdminAreaRegistration
    {
        public static string AreaName => "Admin";

        // [PORT-TODO: Call AdminAreaRegistration.RegisterArea(endpoints) from Program.cs endpoint routing configuration]
        public static void RegisterArea(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapAreaControllerRoute(
                name: "Admin_default",
                areaName: "Admin",
                pattern: "Admin/{controller}/{action}/{id?}",
                defaults: new { action = "Index" });
        }
    }
}
