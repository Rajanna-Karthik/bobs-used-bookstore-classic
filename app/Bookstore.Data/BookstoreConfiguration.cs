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

        public BookstoreConfiguration(IConfiguration configuration)
        {
            // Load app settings from IConfiguration (supports appsettings.json, environment variables, etc.)
            foreach (var kvp in configuration.AsEnumerable())
            {
                if (kvp.Value != null)
                {
                    _appSettings[kvp.Key] = kvp.Value;
                }
            }

            // Environment variables override (IConfiguration with environment variable provider already handles this,
            // but we preserve the explicit override pattern for any keys set via Environment.GetEnvironmentVariable)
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
            foreach (var child in connectionStringsSection.GetChildren())
            {
                _connectionStrings[child.Key] = child.Value;
            }

            _instance = this;
        }

        public static void AddSetting(string key, string value)
        {
            _instance._appSettings[key] = value;
        }

        public static string GetSetting(string key)
        {
            return _instance._appSettings[key];
        }

        public static T GetSetting<T>(string key)
        {
            var value = _instance._appSettings[key];
            return (T)Convert.ChangeType(value, typeof(T));
        }

        public static void AddConnectionString(string key, string value)
        {
            _instance._connectionStrings[key] = value;
        }

        public static string GetConnectionString(string key)
        {
            return _instance._connectionStrings[key];
        }
    }
}
