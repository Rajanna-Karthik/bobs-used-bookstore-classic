using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;


namespace Bookstore.Web.Areas
{
    public static class AdminAreaRegistration
    {
        public static void RegisterRoutes(IEndpointRouteBuilder app)
        {
            app.MapControllerRoute(
                name: "Admin_default",
                pattern: "Admin/{controller}/{action}/{id}",
                defaults: new { action = "Index", id = "-1" }
            );
        }
    }
}
