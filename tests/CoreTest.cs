using System;
using System.IO;
using System.Threading.Tasks;
using SilentRDP.UI;
using SilentRDP.Rdp;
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

    static void CheckPower()
    {
        Check(Power.Command(true, false).EndsWith(" /r /t 0"), "normal reboot");
        Check(Power.Command(true, true).EndsWith(" /r /t 0 /f"), "force reboot");
        Check(Power.Command(false, false).EndsWith(" /s /t 0"), "shutdown");
        foreach (var target in new[] {"", ".", "localhost", "127.0.0.1", "::1", "0.0.0.0", "a:3389", Environment.MachineName})
            Check(!Power.ValidRemote(target), "reject local or invalid RPC target");
        Check(Power.ValidRemote("pc.example.org") && Power.ValidRemote("192.0.2.1"), "remote target");
        foreach (var mode in new[] {"normal", "cancel", "timeout", "native", "stay", "cancel during probe"})
        {
            long now = 0;
            int attempts = 0, probes = 0;
            bool valid = true;
            var result = Power.Recover(() => valid,
                () => mode == "stay" || now < 1000 || (mode == "native" && now >= 21000)
                    ? RdpConnectionState.Connected : mode == "native" ? RdpConnectionState.Reconnecting : RdpConnectionState.Disconnected,
                () => {
                    probes++;
                    if (mode == "cancel during probe") valid = false;
                    return Task.FromResult(mode == "cancel during probe" || (mode == "normal" && probes >= 3));
                },
                ms => { now += ms; if (now >= 6000 && mode == "cancel") valid = false; return Task.CompletedTask; },
                () => now, () => {}, () => attempts++).GetAwaiter().GetResult();
            Check(attempts == (mode == "normal" ? 1 : 0) && (result != null) == (mode == "timeout")
                && (mode != "normal" || (probes == 3 && now >= 26000))
                && (mode != "native" || probes == 0), "recovery " + mode);
        }
    }

    static int Main()
    {
        CheckPower();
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
            Check(!p.RedirectMicrophone && !p.PlayRemoteAudio && !p.RedirectSmartCards && p.AudioMode == 2, "legacy devices disabled");
            for (int mask = 0; mask < 8; mask++)
            {
                var copy = p.Snapshot();
                copy.RedirectMicrophone = (mask & 1) != 0;
                copy.PlayRemoteAudio = (mask & 2) != 0;
                copy.RedirectSmartCards = (mask & 4) != 0;
                Check(copy.SameConnection(p) == (mask == 0) && copy.AudioMode == ((mask & 2) != 0 ? 0u : 2u), "device reconnect " + mask);
                var pair = new AppConfig();
                copy.Id = "devices";
                pair.Profiles.Add(copy);
                pair.Profiles.Add(p);
                string settings = Path.Combine(dir, "devices.json");
                ConfigStore.Write(settings, pair);
                var restored = ConfigStore.Read(settings);
                Check(restored.Profiles.Single(x => x.Id == "devices").SameConnection(copy)
                    && restored.Profiles.Single(x => x.Id == p.Id).SameConnection(p), "device settings per profile " + mask);
            }
            var consent = p.Snapshot();
            consent.RedirectMicrophone = true;
            Check(consent.AskAboutDevices, "existing microphone asks");
            consent.RememberDevices(true);
            Check(!consent.AskAboutDevices && consent.RedirectMicrophone, "remember microphone");
            var consentConfig = new AppConfig();
            consentConfig.Profiles.Add(consent);
            string consentFile = Path.Combine(dir, "consent.json");
            ConfigStore.Write(consentFile, consentConfig);
            Check(!ConfigStore.Read(consentFile).Profiles.Single().AskAboutDevices, "persist consent");
            foreach (var change in new Action<RdpProfile>[] {
                x => x.Id = "new", x => x.Host = "other", x => x.Port++,
                x => x.Username = "other", x => x.RedirectSmartCards = true,
                x => x.PlayRemoteAudio = true, x => x.RequireTrustedServer = true })
            {
                var changed = consent.Snapshot();
                change(changed);
                Check(changed.AskAboutDevices, "changed scope asks again");
            }
            consent.RememberDevices(false);
            Check(consent.AskAboutDevices, "revoke device consent");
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
