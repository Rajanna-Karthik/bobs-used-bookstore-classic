using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;

namespace BobsBookstoreClassic.Data
{
    public sealed class BookstoreConfiguration
    {
        private static readonly Lazy<BookstoreConfiguration> Lazy = new Lazy<BookstoreConfiguration>(() => new BookstoreConfiguration());
        private static BookstoreConfiguration Instance => Lazy.Value;

        private static IConfiguration _configuration;

        private readonly Dictionary<string, string> _appSettings = new Dictionary<string, string>();
        private readonly Dictionary<string, string> _connectionStrings = new Dictionary<string, string>();

        /// <summary>
        /// Initializes the configuration source. Call this at application startup
        /// (e.g. in Program.cs / Startup) to wire up the ASP.NET Core IConfiguration.
        /// </summary>
        public static void Initialize(IConfiguration configuration)
        {
            _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));

            // Pre-populate settings from IConfiguration so the lazy singleton picks them up
            var instance = Instance;
            foreach (var kvp in configuration.AsEnumerable())
            {
                if (kvp.Value != null)
                {
                    instance._appSettings[kvp.Key] = kvp.Value;
                }
            }

            // Environment variables override configuration values
            foreach (var key in instance._appSettings.Keys.ToList())
            {
                var envValue = Environment.GetEnvironmentVariable(key);
                if (envValue != null)
                {
                    instance._appSettings[key] = envValue;
                }
            }

            // Load connection strings from the "ConnectionStrings" section
            var connectionStringsSection = configuration.GetSection("ConnectionStrings");
            foreach (var child in connectionStringsSection.GetChildren())
            {
                instance._connectionStrings[child.Key] = child.Value;
            }
        }

        private BookstoreConfiguration()
        {
            // If Initialize has already been called with an IConfiguration, settings
            // are populated there. Otherwise fall back to environment variables only.
            if (_configuration != null)
            {
                return;
            }

            // Fallback: when no IConfiguration is provided yet, environment variables
            // can still be used via AddSetting / AddConnectionString by callers.
        }

        public static void AddSetting(string key, string value)
        {
            Instance._appSettings[key] = value;
        }

        public static string GetSetting(string key)
        {
            return Instance._appSettings[key];
        }

        public static T GetSetting<T>(string key)
        {
            var value = Instance._appSettings[key];
            return (T)Convert.ChangeType(value, typeof(T));
        }

        public static void AddConnectionString(string key, string value)
        {
            Instance._connectionStrings[key] = value;
        }

        public static string GetConnectionString(string key)
        {
            return Instance._connectionStrings[key];
        }
    }
}
