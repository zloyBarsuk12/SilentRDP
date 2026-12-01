using System;
using System.Reflection;

namespace SilentRDP
{
    internal static class AppInfo
    {
        public const string AppName = "SilentRDP";
        public const string GitHubOwner = "zloyBarsuk12";
        public const string GitHubRepo = "SilentRDP";
        public const string InstallerAssetName = "SilentRDP-Setup.exe";
        public const string ChecksumsAssetName = "checksums.txt";

        public static string RepoUrl => $"https://github.com/{GitHubOwner}/{GitHubRepo}";
        public static string LatestReleaseApiUrl => $"https://api.github.com/repos/{GitHubOwner}/{GitHubRepo}/releases/latest";

        public static string CurrentVersion
        {
            get
            {
                try
                {
                    var asm = Assembly.GetExecutingAssembly();
                    var infoAttr = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                        asm, typeof(AssemblyInformationalVersionAttribute));
                    if (infoAttr != null && !string.IsNullOrWhiteSpace(infoAttr.InformationalVersion))
                    {
                        return infoAttr.InformationalVersion.Trim();
                    }
                    var v = asm.GetName().Version;
                    if (v != null)
                    {
                        return $"{v.Major}.{v.Minor}.{v.Build}";
                    }
                }
                catch { }
                return "1.0.0";
            }
        }
    }
}
