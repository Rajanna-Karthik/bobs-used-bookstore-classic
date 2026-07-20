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
    // [PORT-TODO: move to Program.cs — call AdminAreaRegistration.MapAreaRoutes(app) after app.MapControllerRoute for the default route]
    public static class AdminAreaRegistration
    {
        public static string AreaName => "Admin";

        public static void MapAreaRoutes(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapControllerRoute(
                name: "Admin_default",
                pattern: "Admin/{controller}/{action}/{id?}",
                defaults: new { area = "Admin", action = "Index" });
        }
    }
}
