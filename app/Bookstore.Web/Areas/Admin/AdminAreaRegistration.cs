namespace Bookstore.Web.Areas
{
    // [PORT-TODO: AreaRegistration has no ASP.NET Core equivalent. Move this area route to endpoint routing in Program.cs:
    //   app.MapControllerRoute(name: "Admin_default", pattern: "Admin/{controller}/{action}/{id?}", defaults: new { action = "Index" });
    // Then delete this file.]

    public static class AdminAreaRegistration
    {
        public const string AreaName = "Admin";
    }
}
