using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;

namespace Bookstore.Data
{
    public sealed class BookstoreConfiguration
    {
        private static BookstoreConfiguration _instance;

        private readonly Dictionary<string, string> _appSettings = new Dictionary<string, string>();
        private readonly Dictionary<string, string> _connectionStrings = new Dictionary<string, string>();

        /// <summary>
        /// Creates a new BookstoreConfiguration backed by the supplied IConfiguration.
        /// Register this class as a singleton in DI and inject IConfiguration.
        /// </summary>
        public BookstoreConfiguration(IConfiguration configuration)
        {
            if (configuration == null)
                throw new ArgumentNullException(nameof(configuration));

            // Load app settings from IConfiguration (equivalent of AppSettings section)
            var appSettingsSection = configuration.GetSection("AppSettings");
            foreach (var child in appSettingsSection.GetChildren())
            {
                _appSettings[child.Key] = child.Value;
            }

            // Environment variables override configuration values
            foreach (var key in _appSettings.Keys.ToList())
            {
                var envValue = Environment.GetEnvironmentVariable(key);
                if (envValue != null)
                {
                    _appSettings[key] = envValue;
                }
            }

            // Load connection strings from IConfiguration
            var connectionStringsSection = configuration.GetSection("ConnectionStrings");
            foreach (var child in connectionStringsSection.GetChildren())
            {
                _connectionStrings[child.Key] = child.Value;
            }

            // Set as the singleton instance for static accessor compatibility
            _instance = this;
        }

        /// <summary>
        /// Gets the singleton instance. Prefer constructor injection of BookstoreConfiguration
        /// over using this property directly.
        /// </summary>
        public static BookstoreConfiguration Instance =>
            _instance ?? throw new InvalidOperationException(
                "BookstoreConfiguration has not been initialized. Register it as a singleton in DI.");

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
