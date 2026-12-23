using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using SilentRDP.Models;
using SilentRDP.Installer;
using SilentRDP.Updater;

class CoreTest
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    static void Reject<T>(Action action, string name) where T : Exception
    {
        try { action(); }
        catch (T) { Check(true, name); return; }
        throw new Exception(name);
    }

    static int Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "SilentRDP-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string host;
            int port;
            Check(RdpProfile.ParseHostAndPort("[::1]:65535", 3389, out host, out port) && host == "::1" && port == 65535, "IPv6");
            Check(RdpProfile.ParseHostAndPort("pc:1234", 3389, out host, out port) && host == "pc" && port == 1234, "host port");
            foreach (var bad in new[] {"pc:0", "pc:", "pc:65536", "pc:no", "[::1]:0", ":1", "[]", "a::xyz"})
                Check(!RdpProfile.ParseHostAndPort(bad, 3389, out host, out port), "reject " + bad);
            string file = Path.Combine(dir, "profiles.json");
            File.WriteAllText(file, "{\"Profiles\":[{\"Id\":\"old\",\"Host\":\"pc\",\"Port\":3389}]}");
            var cfg = ConfigStore.Read(file);
            var p = cfg.Profiles.Single();
            Check(cfg.AutoConnectOnStartup && !cfg.RestoreTabs && !p.RequireTrustedServer && !p.LockResolution, "legacy settings");
            p.SetPassword("test-only");
            Check(p.GetPassword() == "test-only" && p.EncryptedPassword != "test-only", "DPAPI");
            var original = p.Snapshot();
            p.Host = "other";
            Check(!p.SameConnection(original), "endpoint change");
            p.LockResolution = true;
            Check(p.GetScaleMode() == ScaleMode.SmartScale, "locked size");
            p.EncryptedPassword = "invalid";
            Reject<CryptographicException>(() => p.GetPassword(), "invalid DPAPI");
            Check(p.EncryptedPassword == "invalid", "preserve encrypted value");
            cfg.Profiles.Add(new RdpProfile { Id = "b", Host = "second" });
            cfg.RestoreTabs = true;
            cfg.OpenTabs.AddRange(new[] {"b", "missing", "old", "b"});
            ConfigStore.Write(file, cfg);
            Check(ConfigStore.Read(file + ".bak").Profiles.Count == 1, "backup");
            cfg = ConfigStore.Read(file);
            Check(cfg.StartupProfiles().Select(x => x.Id).SequenceEqual(new[] {"b", "old"}), "restore order");
            cfg.AutoConnectOnStartup = false;
            Check(!cfg.StartupProfiles().Any(), "disable auto connect");
            File.WriteAllText(file, "{}");
            Reject<System.Runtime.Serialization.SerializationException>(() => ConfigStore.Read(file), "invalid configuration");
            Check(File.ReadAllText(file) == "{}", "unchanged after failed load");
            string backup = file + ".old";
            string source = file + ".new";
            File.WriteAllText(source, "abc");
            GitHubUpdater.VerifyInstaller(source, "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
            Reject<InvalidDataException>(() => GitHubUpdater.VerifyInstaller(source, ""), "missing checksum");
            Reject<InvalidDataException>(() => GitHubUpdater.VerifyInstaller(source, new string('0',64)), "bad checksum");
            using (var locked = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Reject<IOException>(() => InstallEngine.CommitPayload(source, file, backup), "locked executable");
                Reject<IOException>(() => ConfigStore.Write(file, cfg), "locked settings");
            }
            Check(File.ReadAllText(file) == "{}", "atomic failure");
            InstallEngine.CommitPayload(source, file, backup);
            Check(File.ReadAllText(file) == "abc" && File.ReadAllText(backup) == "{}", "atomic replacement");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { Directory.Delete(dir, true); }
    }
}
