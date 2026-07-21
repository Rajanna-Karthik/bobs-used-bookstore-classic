using System.Data.Entity;
using System.Data.Entity.SqlServer;

namespace Bookstore.Data
{
    /// <summary>
    /// Code-based EF6 configuration that replaces the entityFramework section
    /// previously declared in App.config. Registers the SQL Server provider
    /// programmatically so no XML config is required.
    /// </summary>
    public class BookstoreDbConfiguration : DbConfiguration
    {
        public BookstoreDbConfiguration()
        {
            SetProviderServices("System.Data.SqlClient", SqlProviderServices.Instance);
        }
    }
}
