using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Builder;


namespace Bookstore.Web.Areas
{
    public class AdminAreaRegistration
    {
        public string AreaName
        {
            get
            {
                return "Admin";
            }
        }
    }
}
