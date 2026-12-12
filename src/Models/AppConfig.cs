using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace SilentRDP.Models
{
    public enum ScaleMode
    {
        AutoRes = 0,
        SmartScale = 1
    }

    [DataContract]
    public class RdpProfile
    {
        [DataMember]
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        [DataMember]
        public string Name { get; set; } = "Рабочий ПК";

        [DataMember]
        public string Host { get; set; } = "";

        [DataMember]
        public int Port { get; set; } = 3389;

        [DataMember]
        public string Username { get; set; } = "";

        [DataMember]
        public string EncryptedPassword { get; set; } = "";

        [DataMember]
        public string PreferredScaleMode { get; set; } = "AutoRes";

        [DataMember]
        public string FixedResolution { get; set; } = ""; // "" = по размеру окна, or "1920x1080"

        public ScaleMode GetScaleMode()
        {
            return string.Equals(PreferredScaleMode, "SmartScale", StringComparison.OrdinalIgnoreCase)
                ? ScaleMode.SmartScale
                : ScaleMode.AutoRes;
        }

        public void SetScaleMode(ScaleMode mode)
        {
            PreferredScaleMode = mode == ScaleMode.SmartScale ? "SmartScale" : "AutoRes";
        }

        public string GetPassword()
        {
            return PasswordVault.Decrypt(EncryptedPassword);
        }

        public void SetPassword(string plain)
        {
            EncryptedPassword = PasswordVault.Encrypt(plain);
        }

        public string DisplayTitle
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Name)) return Name.Trim();
                return string.IsNullOrWhiteSpace(Host) ? "Без имени" : Host.Trim();
            }
        }

        public string EndpointText
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Host)) return "";
                return Port == 3389 || Port <= 0 ? Host.Trim() : $"{Host.Trim()}:{Port}";
            }
        }

        public static void ParseHostAndPort(string rawHost, int fallbackPort, out string cleanHost, out int port)
        {
            cleanHost = (rawHost ?? "").Trim();
            port = fallbackPort > 0 && fallbackPort <= 65535 ? fallbackPort : 3389;

            if (string.IsNullOrEmpty(cleanHost)) return;

            // Support IPv4/hostname with :port (skip bare IPv6 with multiple colons unless bracketed)
            int firstColon = cleanHost.IndexOf(':');
            int lastColon = cleanHost.LastIndexOf(':');
            if (firstColon > 0 && firstColon == lastColon)
            {
                string portPart = cleanHost.Substring(lastColon + 1).Trim();
                int parsed;
                if (int.TryParse(portPart, out parsed) && parsed > 0 && parsed <= 65535)
                {
                    port = parsed;
                    cleanHost = cleanHost.Substring(0, lastColon).Trim();
                }
            }
        }
    }

    [DataContract]
    public class AppConfig
    {
        [DataMember]
        public List<RdpProfile> Profiles { get; set; } = new List<RdpProfile>();

        [DataMember]
        public string LastProfileId { get; set; } = "";

        [DataMember]
        public bool AutoConnectOnStartup { get; set; } = true;

        [DataMember]
        public bool CheckUpdatesOnStartup { get; set; } = true;

        [DataMember]
        public bool PinPill { get; set; } = false;

        [DataMember]
        public bool AutoHideTitleBar { get; set; } = false;

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            Profiles = new List<RdpProfile>();
            LastProfileId = "";
            AutoConnectOnStartup = true;
            CheckUpdatesOnStartup = true;
            WindowX = -1;
            WindowY = -1;
            WindowWidth = 1280;
            WindowHeight = 780;
        }

        [DataMember]
        public int WindowX { get; set; } = -1;

        [DataMember]
        public int WindowY { get; set; } = -1;

        [DataMember]
        public int WindowWidth { get; set; } = 1280;

        [DataMember]
        public int WindowHeight { get; set; } = 780;

        [DataMember]
        public bool WindowMaximized { get; set; } = false;

        public RdpProfile GetLastOrFirstProfile()
        {
            if (Profiles == null || Profiles.Count == 0) return null;
            var match = Profiles.FirstOrDefault(p => p.Id == LastProfileId);
            return match ?? Profiles[0];
        }
    }

    internal static class PasswordVault
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("SilentRDP.DPAPI.v1.Entropy");

        public static string Encrypt(string plainText)
        {
            if (string.IsNullOrEmpty(plainText)) return "";
            try
            {
                byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
                byte[] encrypted = ProtectedData.Protect(plainBytes, Entropy, DataProtectionScope.CurrentUser);
                return Convert.ToBase64String(encrypted);
            }
            catch
            {
                return "";
            }
        }

        public static string Decrypt(string encryptedBase64)
        {
            if (string.IsNullOrWhiteSpace(encryptedBase64)) return "";
            try
            {
                byte[] encrypted = Convert.FromBase64String(encryptedBase64);
                byte[] plainBytes = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plainBytes);
            }
            catch
            {
                return "";
            }
        }
    }

    internal static class ConfigStore
    {
        public static string ConfigDirectory
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(appData, "SilentRDP");
            }
        }

        public static string ConfigFilePath => Path.Combine(ConfigDirectory, "profiles.json");

        public static AppConfig Load()
        {
            try
            {
                if (!File.Exists(ConfigFilePath)) return new AppConfig();
                using (var fs = File.OpenRead(ConfigFilePath))
                {
                    var serializer = new DataContractJsonSerializer(typeof(AppConfig));
                    var cfg = serializer.ReadObject(fs) as AppConfig;
                    if (cfg == null) return new AppConfig();
                    if (cfg.Profiles == null) cfg.Profiles = new List<RdpProfile>();
                    return cfg;
                }
            }
            catch
            {
                return new AppConfig();
            }
        }

        public static void Save(AppConfig config)
        {
            try
            {
                Directory.CreateDirectory(ConfigDirectory);
                string tmp = ConfigFilePath + ".tmp";
                using (var fs = File.Create(tmp))
                {
                    var serializer = new DataContractJsonSerializer(typeof(AppConfig));
                    serializer.WriteObject(fs, config);
                }
                if (File.Exists(ConfigFilePath)) File.Delete(ConfigFilePath);
                File.Move(tmp, ConfigFilePath);
            }
            catch
            {
                // Ignore disk write failure gracefully
            }
        }
    }
}
