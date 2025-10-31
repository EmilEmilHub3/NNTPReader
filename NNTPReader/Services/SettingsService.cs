using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace NNTPReader.Services
{
    /// <summary>
    /// Loads and saves application settings to the user's AppData folder.
    /// Used by the ViewModel to persist server, credentials, and favorite groups.
    /// </summary>
    public sealed class SettingsService
    {
        private readonly string _path;

        /// <summary>
        /// Strongly typed settings object used by the rest of the app.
        /// </summary>
        public AppSettings Settings { get; private set; }

        /// <summary>
        /// Creates the settings service and loads settings from disk (if present).
        /// </summary>
        public SettingsService()
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "NNTPReader");

            Directory.CreateDirectory(dir);

            _path = Path.Combine(dir, "settings.json");

            // If file exists, load it; otherwise create default settings.
            Settings = File.Exists(_path)
                ? (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path)) ?? new AppSettings())
                : new AppSettings();
        }

        /// <summary>
        /// Persists current settings to disk as JSON.
        /// </summary>
        public void Save()
        {
            var json = JsonSerializer.Serialize(Settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_path, json);
        }
    }

    /// <summary>
    /// POCO that represents the actual settings (serialized to JSON).
    /// </summary>
    public sealed class AppSettings
    {
        /// <summary>
        /// NNTP server hostname.
        /// </summary>
        public string Server { get; set; } = "news.dotsrc.org";

        /// <summary>
        /// NNTP port to connect to.
        /// </summary>
        public int Port { get; set; } = 563;

        /// <summary>
        /// Whether to use TLS when connecting.
        /// </summary>
        public bool UseTls { get; set; } = true;

        /// <summary>
        /// Username for authenticated servers.
        /// </summary>
        public string Username { get; set; } = string.Empty;

        /// <summary>
        /// Password for authenticated servers.
        /// </summary>
        public string Password { get; set; } = string.Empty;

        /// <summary>
        /// User's favorite newsgroups, shown on demand.
        /// </summary>
        public List<string> FavoriteGroups { get; set; } = new();
    }
}
