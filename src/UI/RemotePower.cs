using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using SilentRDP.Models;
using SilentRDP.Rdp;

namespace SilentRDP.UI
{
    internal static class Power
    {
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool InitiateSystemShutdownExW(string machine, string message,
            uint timeout, bool force, bool reboot, uint reason);

        internal static string Command(bool reboot, bool force)
        {
            return @"%SystemRoot%\System32\shutdown.exe " + (reboot ? "/r" : "/s") + " /t 0" + (force ? " /f" : "");
        }

        internal static bool ValidRemote(string host)
        {
            if (string.IsNullOrWhiteSpace(host) || host.TrimEnd('.').Length == 0) return false;
            if (host.StartsWith(".") || host.Contains("..")) return false;
            var name = host.TrimEnd('.').Split('.')[0];
            if (name.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                name.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return false;
            IPAddress ip;
            if (IPAddress.TryParse(host, out ip))
                return ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip)
                    && !ip.Equals(IPAddress.Any) && !ip.Equals(IPAddress.Broadcast);
            return Uri.CheckHostName(host) == UriHostNameType.Dns;
        }

        internal static void Request(string host, bool reboot, bool force)
        {
            if (!ValidRemote(host)) throw new ArgumentException("Для RPC укажите удалённый DNS-адрес или IPv4.");
            var local = Dns.GetHostAddresses(Dns.GetHostName());
            var targets = Dns.GetHostAddresses(host);
            if (targets.Length == 0) throw new ArgumentException("Не найден адрес узла.");
            foreach (var ip in targets)
                if (IPAddress.IsLoopback(ip) || Array.IndexOf(local, ip) >= 0)
                    throw new ArgumentException("RPC для локального компьютера запрещён.");
            if (!InitiateSystemShutdownExW(@"\\" + host, null, 0, force, reboot, 0x80040001))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        // Separate timing and network I/O so tests never have to open an RDP session.
        internal static async Task<string> Recover(Func<bool> valid, Func<RdpConnectionState> state,
            Func<Task<bool>> ready, Func<int, Task> delay, Func<long> time, Action waiting, Action connect)
        {
            long start = time();
            while (valid() && state() == RdpConnectionState.Connected && time() - start < 120000)
                await delay(500);
            if (!valid() || state() == RdpConnectionState.Connected) return null;
            start = time();
            while (valid() && time() - start < 300000)
            {
                if (state() == RdpConnectionState.Connected) return null;
                // Let native mstscax auto-recovery finish before attempting a new login.
                if (state() == RdpConnectionState.Disconnected)
                {
                    waiting();
                    if (time() - start >= 15000 && await ready())
                    {
                        if (valid() && time() - start < 300000 && state() == RdpConnectionState.Disconnected)
                            connect();
                        return null;
                    }
                }
                await delay(5000);
            }
            return valid() ? "Истекло время ожидания RDP" : null;
        }

        internal static async Task<bool> Ready(string host, int port)
        {
            using (var socket = new TcpClient(host.Contains(":") ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork))
            {
                try
                {
                    var connect = socket.ConnectAsync(host, port);
                    if (await Task.WhenAny(connect, Task.Delay(3000)) != connect) return false;
                    await connect;
                    return true;
                }
                catch (SocketException) { return false; }
                catch (ArgumentException) { return false; }
            }
        }
    }

    public sealed partial class MainForm
    {
        private readonly Dictionary<RdpHostControl, object> _waiting = new Dictionary<RdpHostControl, object>();
        private readonly Dictionary<RdpHostControl, object> _sending = new Dictionary<RdpHostControl, object>();

        private void ShowPower(Control anchor)
        {
            var s = _activeRdp;
            var p = s?.ConnectionProfile;
            var menu = new ContextMenuStrip();
            var floating = anchor.FindForm() as FloatingPillForm;
            floating?.PowerMenuOpen(true);
            menu.Closed += (sender, args) => {
                floating?.PowerMenuOpen(false);
                if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(menu.Dispose));
            };
            menu.Items.Add(p?.EndpointText ?? "Нет подключения").Enabled = false;
            menu.Items.Add("Переподключить", null, (sender, e) => {
                if (_activeRdp == s && _currentProfile != null) SwitchToProfile(_currentProfile, true);
            }).Enabled = _currentProfile != null;
            bool live = s != null && s.ConnectionState == RdpConnectionState.Connected;
            menu.Items.Add("Ctrl + Alt + Del", null, (sender, e) => {
                if (_activeRdp != s || s.ConnectionProfile != p) return;
                try { s.RemoteKeys(0x1d, 0x38, 0x153); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message); }
            }).Enabled = live;
            if (s != null && _waiting.ContainsKey(s))
                menu.Items.Add("Отменить автоподключение", null, (sender, e) => {
                    _waiting.Remove(s);
                    if (_activeRdp == s) _lblStatusDetail.Text = "Автоподключение отменено";
                });
            menu.Items.Add(new ToolStripSeparator());
            foreach (bool rpc in new[] {false, true})
            {
                var group = new ToolStripMenuItem(rpc ? "Через Windows RPC" : "Через сеанс RDP");
                group.Enabled = p != null && (rpc || live) && !_sending.ContainsKey(s) && !_waiting.ContainsKey(s);
                group.DropDownItems.Add("Перезагрузить…", null, (a,b) => Operate(s,p,rpc,true,false));
                group.DropDownItems.Add("Перезагрузить принудительно…", null, (a,b) => Operate(s,p,rpc,true,true));
                group.DropDownItems.Add("Выключить…", null, (a,b) => Operate(s,p,rpc,false,false));
                menu.Items.Add(group);
            }
            menu.Show(anchor, new Point(0, anchor.Height));
        }

        private async void Operate(RdpHostControl s, RdpProfile p, bool rpc, bool reboot, bool force)
        {
            string host;
            int port;
            if (p == null || _waiting.ContainsKey(s) || s != _activeRdp || s.ConnectionProfile != p ||
                !RdpProfile.ParseHostAndPort(p.Host, p.Port, out host, out port) || _sending.ContainsKey(s)) return;
            object request = new object();
            _sending.Add(s, request);
            try
            {
                string cmd = Power.Command(reboot, force);
                string method = rpc
                    ? "Windows RPC → " + host + " от имени " + Environment.UserDomainName + "\\" + Environment.UserName +
                      ". Порт RDP не используется. При NAT проверьте, что это нужный компьютер."
                    : "Команда будет скопирована в буфер обмена. В удалённом окне «Выполнить» нажмите Ctrl+V, проверьте команду и нажмите Enter.\n" + cmd;
                string warning = force ? "Приложения будут закрыты принудительно. Несохранённые данные могут быть потеряны."
                                       : "Операция затронет всех пользователей. Сохраните работу.";
                if (MessageBox.Show(this, p.DisplayTitle + "  ·  " + p.EndpointText + "\n\n" + method + "\n\n" + warning +
                    (reboot ? "\nПосле разрыва сеанса SilentRDP попробует подключиться снова." : ""),
                    reboot ? (force ? "Принудительно перезагрузить?" : "Перезагрузить?") : "Выключить?",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes ||
                    s != _activeRdp || s.IsDisposed || s.ConnectionProfile != p) return;
                if (rpc) await Task.Run(() => Power.Request(host, reboot, force));
                else
                {
                    Clipboard.SetText(cmd);
                    s.Focus();
                    s.RemoteKeys(0x15b, 0x13);
                }
                if (!IsDisposed && !s.IsDisposed && s.ConnectionProfile == p && reboot)
                {
                    _sending.Remove(s);
                    await WaitForRestart(s, p, host, port);
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed) MessageBox.Show(this, p.EndpointText + "\n" + ex.Message +
                    (rpc ? "\nПроверьте доступность RPC и право удалённого завершения работы." : ""),
                    "SilentRDP", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally { if (_sending.ContainsKey(s) && _sending[s] == request) _sending.Remove(s); }
        }

        private async Task WaitForRestart(RdpHostControl s, RdpProfile p, string host, int port)
        {
            var token = new object();
            _waiting[s] = token;
            Func<bool> valid = () => !IsDisposed && !s.IsDisposed && _waiting.ContainsKey(s) &&
                _waiting[s] == token && s.ConnectionProfile == p && p.SameConnection(_config.Profiles.Find(x => x.Id == p.Id));
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var result = await Power.Recover(valid, () => s.ConnectionState, () => Power.Ready(host, port),
                    Task.Delay, () => watch.ElapsedMilliseconds,
                    () => { if (_activeRdp == s) _lblStatusDetail.Text = "Ожидание RDP после перезагрузки…"; },
                    () => {
                        _waiting.Remove(s);
                        if (_activeRdp == s) SwitchToProfile(_currentProfile, true);
                        else s.ConnectProfile(p);
                    });
                if (valid() && _activeRdp == s && result != null) _lblStatusDetail.Text = result;
            }
            finally { if (_waiting.ContainsKey(s) && _waiting[s] == token) _waiting.Remove(s); }
        }
    }
}
