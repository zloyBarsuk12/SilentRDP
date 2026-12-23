using System;
using System.Reflection;
using System.Windows.Forms;
using SilentRDP.Models;
using SilentRDP.Rdp;
using SilentRDP.UI;

class RestoreTest
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
    static FieldInfo Field(object o, string name) => o.GetType().GetField(name, Flags);
    static object Call(object o, string name, params object[] args) =>
        o.GetType().GetMethod(name, Flags).Invoke(o, args);
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }

    [STAThread]
    static int Main()
    {
        try
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            var config = new AppConfig { AutoConnectOnStartup = false, CheckUpdatesOnStartup = false };
            var first = new RdpProfile { Host = "offline" };
            config.Profiles.Add(first);
            using (var form = new MainForm(config) { ShowInTaskbar = false, Opacity = 0 })
            {
                form.Show();
                Application.DoEvents();
                var host = (RdpHostControl)Call(form, "GetOrCreateSession", first);
                Field(form, "_activeRdp").SetValue(form, host);
                Check(Field(host, "_cookie").GetValue(host) != null, "ActiveX event sink");
                var client = (IMsRdpClient9)Field(host, "_client").GetValue(host);
                foreach (uint level in new uint[] { 1, 2 })
                {
                    client.AdvancedSettings9.AuthenticationLevel = level;
                    Check(client.AdvancedSettings9.AuthenticationLevel == level, "authentication " + level);
                }
                host.IsActiveTab = true;
                host.BringToFront();
                Field(host, "_state").SetValue(host, RdpConnectionState.Connected);
                Field(host, "_loginCompleted").SetValue(host, true);
                var timer = (Timer)Field(host, "_resizeDebounceTimer").GetValue(host);
                Action remember = () => {
                    int w, h;
                    RdpHostControl.ClampRdpSingleMonitorResolution(host.Width, host.Height, out w, out h);
                    Field(host, "_lastAppliedWidth").SetValue(host, w);
                    Field(host, "_lastAppliedHeight").SetValue(host, h);
                    Field(host, "_lastAppliedScaleFactor").SetValue(host,
                        SilentRDP.NativeMethods.GetValidRdpDesktopScaleFactor(SilentRDP.NativeMethods.GetWindowDpiSafe(host.Handle)));
                    host.CancelResizeSync();
                };
                foreach (var state in new[] {FormWindowState.Normal, FormWindowState.Maximized, FormWindowState.Normal})
                for (int cycle = 0; cycle < 3; cycle++)
                {
                    form.WindowState = state;
                    if (state == FormWindowState.Normal && cycle == 2) Call(form, "ToggleFullscreen");
                    Application.DoEvents();
                    remember();
                    var size = host.Size;
                    var bounds = form.Bounds;
                    Check(size.Width >= 200 && host.Visible, "visible ActiveX");
                    Call(form, "MinimizeWindowNative");
                    Application.DoEvents();
                    Check(!timer.Enabled && size == host.Size && !host.CanResizeSession(), "minimize " + state);
                    SilentRDP.NativeMethods.ShowWindow(form.Handle, SilentRDP.NativeMethods.SW_RESTORE);
                    Application.DoEvents();
                    Check(form.Bounds == bounds && form.WindowState == state, "window placement");
                    Check(!timer.Enabled && size == host.Size && host.CanResizeSession(), "restore " + state);
                    if (state == FormWindowState.Normal && cycle == 2) Call(form, "ToggleFullscreen");
                }
                form.WindowState = FormWindowState.Normal;
                remember();
                Call(form, "OnResizeBegin", EventArgs.Empty);
                form.Width += 42;
                Check(!timer.Enabled, "during drag");
                Call(form, "OnResizeEnd", EventArgs.Empty);
                Check(timer.Enabled, "after drag");
                host.IsActiveTab = false;
                var old = host.Size;
                form.Width += 10;
                Check(!(bool)Call(host, "CanApplyResolution") && old == host.Size, "inactive tab");
                host.IsActiveTab = true;
                host.SetScaleMode(ScaleMode.SmartScale);
                host.ScheduleResizeSync();
                Check(!timer.Enabled, "Smart");
                host.SetScaleMode(ScaleMode.AutoRes);
                Field(host, "_hasFixedInitialResolution").SetValue(host, true);
                host.ScheduleResizeSync();
                Check(!timer.Enabled, "fixed initial size");
                var sink = (RdpHostControl.EventSink)Field(host, "_sink").GetValue(host);
                sink.OnRemoteDesktopSizeChange(1600, 900);
                Check(host.CurrentRemoteWidth == 1600 && host.CurrentRemoteHeight == 900, "remote resize event");
                int status = 0;
                sink.OnAutoReconnecting(0, 1, ref status);
                Check(host.ConnectionState == RdpConnectionState.Reconnecting, "reconnecting");
                sink.OnAutoReconnected();
                Check(host.ConnectionState == RdpConnectionState.Connected, "reconnected");
                var overlay = (SilentRDP.UI.ProfilesOverlayForm)Field(form, "_overlay").GetValue(form);
                var second = new RdpProfile { Host = "offline2" };
                config.Profiles.Add(second);
                var other = (RdpHostControl)Call(form, "GetOrCreateSession", second);
                Field(other, "_state").SetValue(other, RdpConnectionState.Connected);
                Field(other, "<ConnectionProfile>k__BackingField").SetValue(other, second.Snapshot());
                Field(host, "<ConnectionProfile>k__BackingField").SetValue(host, first.Snapshot());
                Call(form, "CycleTab", 1);
                Check(Field(form, "_activeRdp").GetValue(form) == other, "next tab");
                Call(form, "CycleTab", -1);
                Check(Field(form, "_activeRdp").GetValue(form) == host, "previous tab");
                config.Profiles.Remove(first);
                Call(form, "ForgetConnection", first.Id);
                Check(Field(form, "_activeRdp").GetValue(form) == other, "delete active");
                config.Profiles.Remove(second);
                Call(form, "ForgetConnection", second.Id);
                Check(Field(form, "_currentProfile").GetValue(form) == null, "delete last");
                form.Size = new System.Drawing.Size(640, 420);
                overlay.SyncBoundsToHost();
                Call(overlay, "AddNewProfile");
                Check(config.Profiles.Count == 0 && overlay.AutoScroll, "draft and small editor");
            }
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
