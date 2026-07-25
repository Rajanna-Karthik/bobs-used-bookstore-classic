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
    // [PORT-TODO: In ASP.NET Core, AreaRegistration no longer exists. Area routing is configured via
    // endpoint routing in Program.cs. Call AdminAreaRegistration.RegisterArea(endpoints) from your
    // endpoint configuration, e.g.: app.UseEndpoints(endpoints => { AdminAreaRegistration.RegisterArea(endpoints); ... });
    // Additionally, ensure controllers in this area are decorated with [Area("Admin")].]
    public static class AdminAreaRegistration
    {
        public static string AreaName => "Admin";

        public static void RegisterArea(IEndpointRouteBuilder endpoints)
        {
            endpoints.MapControllerRoute(
                name: "Admin_default",
                pattern: "Admin/{controller}/{action}/{id?}",
                defaults: new { action = "Index" },
                constraints: new { area = AreaName });
        }
    }
}
