using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace SilentRDP.Updater
{
    public sealed class UpdateInfo
    {
        public string Version { get; set; }
        public string TagName { get; set; }
        public string ReleaseUrl { get; set; }
        public string ReleaseNotes { get; set; }
        public string InstallerDownloadUrl { get; set; }
        public string ChecksumsDownloadUrl { get; set; }
        public long InstallerSizeBytes { get; set; }
    }

    internal static class GitHubUpdater
    {
        [DataContract]
        private sealed class GitHubReleaseDto
        {
            [DataMember(Name = "tag_name")]
            public string TagName { get; set; }

            [DataMember(Name = "html_url")]
            public string HtmlUrl { get; set; }

            [DataMember(Name = "body")]
            public string Body { get; set; }

            [DataMember(Name = "draft")]
            public bool Draft { get; set; }

            [DataMember(Name = "prerelease")]
            public bool Prerelease { get; set; }

            [DataMember(Name = "assets")]
            public List<GitHubAssetDto> Assets { get; set; }
        }

        [DataContract]
        private sealed class GitHubAssetDto
        {
            [DataMember(Name = "name")]
            public string Name { get; set; }

            [DataMember(Name = "browser_download_url")]
            public string BrowserDownloadUrl { get; set; }

            [DataMember(Name = "size")]
            public long Size { get; set; }
        }

        static GitHubUpdater()
        {
            try
            {
                // Ensure TLS 1.2 is enabled on .NET Framework 4.8 for GitHub API/CDN
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch { }
        }

        public static Task<UpdateInfo> CheckForUpdateAsync()
        {
            return Task.Run(() =>
            {
                var req = (HttpWebRequest)WebRequest.Create(AppInfo.LatestReleaseApiUrl);
                req.Method = "GET";
                req.UserAgent = $"{AppInfo.AppName}/{AppInfo.CurrentVersion}";
                req.Accept = "application/vnd.github+json";
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;

                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var stream = resp.GetResponseStream())
                {
                    if (stream == null) return null;
                    var serializer = new DataContractJsonSerializer(typeof(GitHubReleaseDto));
                    var release = serializer.ReadObject(stream) as GitHubReleaseDto;
                    if (release == null || release.Draft || string.IsNullOrWhiteSpace(release.TagName))
                    {
                        return null;
                    }

                    Version remoteVer, localVer;
                    if (!TryParseSemVer(release.TagName, out remoteVer) || !TryParseSemVer(AppInfo.CurrentVersion, out localVer))
                    {
                        return null;
                    }

                    if (remoteVer <= localVer)
                    {
                        return null;
                    }

                    var assets = release.Assets ?? new List<GitHubAssetDto>();
                    var setupAsset = assets.FirstOrDefault(a =>
                        string.Equals(a.Name, AppInfo.InstallerAssetName, StringComparison.OrdinalIgnoreCase));
                    if (setupAsset == null || string.IsNullOrWhiteSpace(setupAsset.BrowserDownloadUrl))
                    {
                        return null;
                    }

                    var checksumAsset = assets.FirstOrDefault(a =>
                        string.Equals(a.Name, AppInfo.ChecksumsAssetName, StringComparison.OrdinalIgnoreCase));

                    if (string.IsNullOrWhiteSpace(checksumAsset?.BrowserDownloadUrl))
                        throw new InvalidDataException("В релизе отсутствует checksums.txt.");

                    return new UpdateInfo
                    {
                        Version = $"{remoteVer.Major}.{remoteVer.Minor}.{remoteVer.Build}",
                        TagName = release.TagName.Trim(),
                        ReleaseUrl = release.HtmlUrl ?? AppInfo.RepoUrl,
                        ReleaseNotes = release.Body ?? "",
                        InstallerDownloadUrl = setupAsset.BrowserDownloadUrl,
                        ChecksumsDownloadUrl = checksumAsset?.BrowserDownloadUrl ?? "",
                        InstallerSizeBytes = setupAsset.Size
                    };
                }
            });
        }

        public static Task<string> DownloadInstallerAsync(UpdateInfo update, Action<int> onProgressPercent)
        {
            return Task.Run(() =>
            {
                if (update == null || string.IsNullOrWhiteSpace(update.InstallerDownloadUrl))
                {
                    throw new InvalidOperationException("Нет ссылки на установщик обновления.");
                }

                if (string.IsNullOrWhiteSpace(update.ChecksumsDownloadUrl))
                    throw new InvalidDataException("Не указана контрольная сумма обновления.");
                string tempDir = Path.Combine(Path.GetTempPath(), "SilentRDP-Updates", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempDir);
                string filePath = Path.Combine(tempDir, $"SilentRDP-Setup-{update.Version}.exe");
                if (File.Exists(filePath))
                {
                    try { File.Delete(filePath); } catch { }
                }

                var req = (HttpWebRequest)WebRequest.Create(update.InstallerDownloadUrl);
                req.Method = "GET";
                req.UserAgent = $"{AppInfo.AppName}/{AppInfo.CurrentVersion}";
                req.Timeout = 20000;
                req.ReadWriteTimeout = 30000;

                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var src = resp.GetResponseStream())
                using (var dst = File.Create(filePath))
                {
                    if (src == null) throw new IOException("Пустой ответ от сервера GitHub.");
                    long total = resp.ContentLength > 0 ? resp.ContentLength : update.InstallerSizeBytes;
                    byte[] buffer = new byte[32768];
                    long downloaded = 0;
                    int lastPct = -1;
                    int read;
                    while ((read = src.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        dst.Write(buffer, 0, read);
                        downloaded += read;
                        if (total > 0 && onProgressPercent != null)
                        {
                            int pct = (int)Math.Min(100, Math.Round(downloaded * 100.0 / total));
                            if (pct != lastPct)
                            {
                                lastPct = pct;
                                onProgressPercent(pct);
                            }
                        }
                    }
                }

                string expected = TryFetchExpectedSha256(update.ChecksumsDownloadUrl, AppInfo.InstallerAssetName);
                try { VerifyInstaller(filePath, expected); }
                catch { File.Delete(filePath); throw; }
                return filePath;
            });
        }

        internal static void VerifyInstaller(string path, string expected)
        {
            if (string.IsNullOrWhiteSpace(expected) ||
                !string.Equals(expected, ComputeFileSha256(path), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Не удалось подтвердить SHA-256 обновления.");
        }

        public static void LaunchInstallerForSelfUpdate(string installerPath, string currentExePath)
        {
            int pid = Process.GetCurrentProcess().Id;
            string args = $"--update --pid {pid} --target \"{currentExePath}\"";
            using (var installer = Process.Start(new ProcessStartInfo
            {
                FileName = installerPath,
                Arguments = args,
                UseShellExecute = false
            }))
            {
                if (installer == null || installer.WaitForExit(300))
                    throw new IOException("Не удалось запустить установщик обновления.");
            }
        }

        public static bool TryParseSemVer(string raw, out Version version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            string cleaned = raw.Trim();
            if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned.Substring(1);
            }
            int dashIdx = cleaned.IndexOf('-');
            if (dashIdx > 0) cleaned = cleaned.Substring(0, dashIdx);
            int plusIdx = cleaned.IndexOf('+');
            if (plusIdx > 0) cleaned = cleaned.Substring(0, plusIdx);

            string[] parts = cleaned.Split('.');
            int major = 0, minor = 0, patch = 0;
            if (parts.Length < 2) return false;
            if (!int.TryParse(parts[0], out major)) return false;
            if (!int.TryParse(parts[1], out minor)) return false;
            if (parts.Length >= 3) int.TryParse(parts[2], out patch);

            version = new Version(major, minor, patch);
            return true;
        }

        private static string TryFetchExpectedSha256(string url, string fileName)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.UserAgent = $"{AppInfo.AppName}/{AppInfo.CurrentVersion}";
                req.Timeout = 10000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        string trimmed = line.Trim();
                        if (string.IsNullOrEmpty(trimmed)) continue;
                        // Format: "<sha256>  SilentRDP-Setup.exe" or "<sha256> *SilentRDP-Setup.exe"
                        var tokens = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (tokens.Length >= 2)
                        {
                            string name = tokens[tokens.Length - 1].TrimStart('*');
                            if (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase))
                            {
                                return tokens[0].Trim();
                            }
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        private static string ComputeFileSha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(fs);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
