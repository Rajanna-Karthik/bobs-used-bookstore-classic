using Microsoft.AspNetCore.Owin;

using Microsoft.AspNetCore.Builder;




namespace Bookstore.Web
{
    public class Startup
    {
        public void Configure(IApplicationBuilder app)
        {
            ConfigureConfiguration();


        }

        private static void ConfigureConfiguration()
        {
            // Move configuration logic here if needed
        }
    }
}
