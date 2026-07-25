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
        private static BookstoreConfiguration _instance;

        private readonly Dictionary<string, string> _appSettings = new Dictionary<string, string>();
        private readonly Dictionary<string, string> _connectionStrings = new Dictionary<string, string>();

        private static BookstoreConfiguration Instance
        {
            get
            {
                if (_instance == null)
                {
                    throw new InvalidOperationException(
                        "BookstoreConfiguration has not been initialized. Call BookstoreConfiguration.Initialize(IConfiguration) at startup.");
                }
                return _instance;
            }
        }

        private BookstoreConfiguration(IConfiguration configuration)
        {
            // Load app settings from the configuration (e.g., appsettings.json "AppSettings" section or root keys)
            var appSettingsSection = configuration.GetSection("AppSettings");
            if (appSettingsSection.Exists())
            {
                foreach (var child in appSettingsSection.GetChildren())
                {
                    _appSettings[child.Key] = child.Value;
                }
            }

            // Override with environment variables if present
            foreach (var key in _appSettings.Keys.ToList())
            {
                var envValue = Environment.GetEnvironmentVariable(key);
                if (envValue != null)
                {
                    _appSettings[key] = envValue;
                }
            }

            // Load connection strings from the "ConnectionStrings" section
            var connectionStringsSection = configuration.GetSection("ConnectionStrings");
            if (connectionStringsSection.Exists())
            {
                foreach (var child in connectionStringsSection.GetChildren())
                {
                    _connectionStrings[child.Key] = child.Value;
                }
            }
        }

        /// <summary>
        /// Initializes the singleton instance with an IConfiguration source.
        /// Call this once at application startup (e.g., in Program.cs or DI setup).
        /// </summary>
        public static void Initialize(IConfiguration configuration)
        {
            _instance = new BookstoreConfiguration(configuration);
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
