using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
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

        [DataMember] public bool LockResolution { get; set; }
        [DataMember] public bool RequireTrustedServer { get; set; }

        [DataMember] public bool RedirectMicrophone { get; set; }
        [DataMember] public bool PlayRemoteAudio { get; set; }
        [DataMember] public bool RedirectSmartCards { get; set; }

        [DataMember(EmitDefaultValue = false)] private string DeviceConsent;

        private byte[] ConsentScope()
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write("SilentRDP.devices.v1.clipboard");
                writer.Write(Id ?? "");
                writer.Write(Host ?? "");
                writer.Write(Port);
                writer.Write(Username ?? "");
                writer.Write(RequireTrustedServer);
                writer.Write(RedirectMicrophone);
                writer.Write(RedirectSmartCards);
                writer.Write(PlayRemoteAudio);
                return stream.ToArray();
            }
        }

        internal bool HasDeviceConsent()
        {
            if (string.IsNullOrEmpty(DeviceConsent) || !(RedirectMicrophone || RedirectSmartCards)) return false;
            try
            {
                var data = ProtectedData.Unprotect(Convert.FromBase64String(DeviceConsent),
                    ConsentScope(), DataProtectionScope.CurrentUser);
                return data.Length == 1 && data[0] == 1;
            }
            catch (CryptographicException) { return false; }
            catch (FormatException) { return false; }
        }

        internal void RememberDevices(bool allow)
        {
            DeviceConsent = allow && (RedirectMicrophone || RedirectSmartCards)
                ? Convert.ToBase64String(ProtectedData.Protect(new byte[] { 1 }, ConsentScope(), DataProtectionScope.CurrentUser))
                : null;
        }

        internal bool AskAboutDevices => (RedirectMicrophone || RedirectSmartCards) && !HasDeviceConsent();

        internal uint AudioMode => PlayRemoteAudio ? 0u : 2u;

        public RdpProfile Snapshot() => (RdpProfile)MemberwiseClone();

        public bool SameConnection(RdpProfile other)
        {
            return other != null && string.Equals(Host, other.Host, StringComparison.OrdinalIgnoreCase)
                && Port == other.Port && Username == other.Username && EncryptedPassword == other.EncryptedPassword
                && FixedResolution == other.FixedResolution && LockResolution == other.LockResolution
                && RequireTrustedServer == other.RequireTrustedServer
                && RedirectMicrophone == other.RedirectMicrophone
                && PlayRemoteAudio == other.PlayRemoteAudio
                && RedirectSmartCards == other.RedirectSmartCards;
        }

        public ScaleMode GetScaleMode()
        {
            return LockResolution || string.Equals(PreferredScaleMode, "SmartScale", StringComparison.OrdinalIgnoreCase)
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
                if (Port == 3389 || Port <= 0) return Host.Trim();
                return Host.Contains(":") ? $"[{Host.Trim()}]:{Port}" : $"{Host.Trim()}:{Port}";
            }
        }

        public static bool ParseHostAndPort(string rawHost, int fallbackPort, out string cleanHost, out int port)
        {
            cleanHost = (rawHost ?? "").Trim();
            port = fallbackPort;
            if (cleanHost.Length == 0 || port < 1 || port > 65535) return false;
            if (cleanHost.StartsWith("["))
            {
                int end = cleanHost.IndexOf(']');
                if (end < 2) return false;
                string rest = cleanHost.Substring(end + 1);
                cleanHost = cleanHost.Substring(1, end - 1);
                if (rest.Length > 0 && (!rest.StartsWith(":") || !ValidPort(rest.Substring(1), out port))) return false;
                return IsIPv6(cleanHost);
            }
            int colon = cleanHost.IndexOf(':');
            if (colon >= 0)
            {
                if (colon != cleanHost.LastIndexOf(':')) return IsIPv6(cleanHost);
                if (!ValidPort(cleanHost.Substring(colon + 1), out port)) return false;
                cleanHost = cleanHost.Substring(0, colon).Trim();
            }
            return cleanHost.Length > 0 && !cleanHost.Any(char.IsWhiteSpace) && cleanHost.IndexOfAny(new[] {'[', ']'}) < 0;
        }

        private static bool IsIPv6(string host)
        {
            IPAddress ip;
            return IPAddress.TryParse(host, out ip) && ip.AddressFamily == AddressFamily.InterNetworkV6;
        }

        public static bool ValidPort(string value, out int port)
        {
            return int.TryParse(value, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out port) && port > 0 && port <= 65535;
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

        [DataMember] public bool RestoreTabs { get; set; }
        [DataMember] public bool Diagnostics { get; set; }
        [DataMember] public List<string> OpenTabs { get; set; } = new List<string>();

        public IEnumerable<RdpProfile> StartupProfiles()
        {
            if (!AutoConnectOnStartup) yield break;
            if (RestoreTabs)
            {
                foreach (string id in (OpenTabs ?? new List<string>()).Distinct())
                {
                    var p = Profiles.FirstOrDefault(x => x.Id == id);
                    if (p != null) yield return p;
                }
                yield break;
            }
            var last = GetLastOrFirstProfile();
            if (last != null) yield return last;
        }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            OpenTabs = new List<string>();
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
            catch (Exception ex)
            {
                throw new CryptographicException("Не удалось обработать пароль Windows DPAPI.", ex);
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
            catch (Exception ex)
            {
                throw new CryptographicException("Не удалось обработать пароль Windows DPAPI.", ex);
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

        public static AppConfig Load() => Read(ConfigFilePath);

        internal static AppConfig Read(string path)
        {
            try
            {
                using (var fs = File.OpenRead(path))
                {
                    var cfg = new DataContractJsonSerializer(typeof(AppConfig)).ReadObject(fs) as AppConfig;
                    if (cfg?.Profiles == null || cfg.Profiles.Any(p => p == null || string.IsNullOrWhiteSpace(p.Id)) ||
                        cfg.Profiles.Select(p => p.Id).Distinct().Count() != cfg.Profiles.Count)
                        throw new SerializationException("Повреждён список компьютеров.");
                    return cfg;
                }
            }
            catch (FileNotFoundException) { return new AppConfig(); }
            catch (DirectoryNotFoundException) { return new AppConfig(); }
        }

        public static bool Save(AppConfig config)
        {
            try { Write(ConfigFilePath, config); return true; }
            catch (Exception ex)
            {
                System.Windows.Forms.MessageBox.Show("Не удалось сохранить профили. " + ex.Message, "SilentRDP");
                return false;
            }
        }

        internal static void Write(string path, AppConfig config)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    new DataContractJsonSerializer(typeof(AppConfig)).WriteObject(fs, config);
                    fs.Flush(true);
                }
                if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
                else File.Move(tmp, path);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}
