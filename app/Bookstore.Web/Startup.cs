using Microsoft.AspNetCore.Owin;

using Microsoft.AspNetCore.Builder;




namespace Bookstore.Web
{
    public static class LoggingSetup
    {
        public static void ConfigureLogging()
        {
            // No implementation required for compilation
        }
    }

    public class Startup
    {
        public void Configuration(IApplicationBuilder app)
        {
            LoggingSetup.ConfigureLogging();




        }
    }
}
