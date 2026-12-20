using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SilentRDP.Models;

namespace SilentRDP.Rdp
{
    public enum RdpConnectionState
    {
        Disconnected,
        Connecting,
        Connected,
        Reconnecting
    }

    public sealed class RdpHostControl : AxHost
    {
        private IMsRdpClient9 _client;
        private ConnectionPointCookie _cookie;
        private EventSink _sink;
        private readonly Timer _resizeDebounceTimer;
        private readonly Timer _postLoginResizeTimer;
        private readonly Timer _pendingConnectFallbackTimer;
        private readonly Timer _wakeRefreshTimer;

        private ScaleMode _scaleMode = ScaleMode.AutoRes;
        private RdpConnectionState _state = RdpConnectionState.Disconnected;
        private RdpProfile _pendingConnectProfile;
        private int _lastAppliedWidth;
        private int _lastAppliedHeight;
        private uint _lastAppliedScaleFactor;
        private bool _loginCompleted;
        private bool _intentionalDisconnect;
        private bool _hasFixedInitialResolution;

        public event Action<RdpConnectionState, string> StateChanged;
        public event Action<int, int> RemoteSizeChanged;

        public RdpConnectionState ConnectionState => _state;
        public ScaleMode ScaleMode => _scaleMode;
        public bool IsActiveTab { get; set; } = true;
        public int CurrentRemoteWidth { get; private set; }
        public int CurrentRemoteHeight { get; private set; }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // WS_CLIPSIBLINGS lets multiple live RDP sessions stack cleanly in Z-order
                // so switching tabs is an instant BringToFront() with zero SW_HIDE redraws!
                cp.Style |= NativeMethods.WS_CLIPSIBLINGS | NativeMethods.WS_CLIPCHILDREN;
                return cp;
            }
        }

        public RdpHostControl() : base(RdpClsids.MsRdpClient9NotSafeForScripting)
        {
            _resizeDebounceTimer = new Timer { Interval = 280 };
            _resizeDebounceTimer.Tick += (s, e) =>
            {
                _resizeDebounceTimer.Stop();
                TryApplyDynamicResolution(force: false);
            };

            _postLoginResizeTimer = new Timer { Interval = 550 };
            _postLoginResizeTimer.Tick += (s, e) =>
            {
                _postLoginResizeTimer.Stop();
                if (_scaleMode == ScaleMode.AutoRes && !_hasFixedInitialResolution)
                {
                    TryApplyDynamicResolution(force: true);
                }
            };

            _pendingConnectFallbackTimer = new Timer { Interval = 1800 };
            _pendingConnectFallbackTimer.Tick += (s, e) =>
            {
                if (_pendingConnectProfile == null)
                {
                    _pendingConnectFallbackTimer.Stop();
                    return;
                }
                short conn = 0;
                try { if (_client != null) conn = _client.Connected; } catch { }
                if (conn == 0)
                {
                    _pendingConnectFallbackTimer.Stop();
                    var next = _pendingConnectProfile;
                    _pendingConnectProfile = null;
                    _intentionalDisconnect = false;
                    ConnectProfile(next);
                }
            };

            _wakeRefreshTimer = new Timer { Interval = 160 };
            _wakeRefreshTimer.Tick += (s, e) =>
            {
                _wakeRefreshTimer.Stop();
                PerformWakeRefreshNow();
            };
        }

        protected override void AttachInterfaces()
        {
            try
            {
                _client = (IMsRdpClient9)GetOcx();
            }
            catch
            {
                _client = null;
            }
        }

        protected override void CreateSink()
        {
            try
            {
                _sink = new EventSink(this);
                _cookie = new ConnectionPointCookie(GetOcx(), _sink, typeof(IMsTscAxEvents));
            }
            catch
            {
                _cookie = null;
            }
        }

        protected override void DetachSink()
        {
            try
            {
                if (_cookie != null)
                {
                    _cookie.Disconnect();
                    _cookie = null;
                }
            }
            catch
            {
                // Ignore cleanup error on shutdown
            }
            _sink = null;
        }

        public void SetScaleMode(ScaleMode mode)
        {
            bool changed = _scaleMode != mode;
            _scaleMode = mode;
            EnsureSmartSizingEnabled();

            if (!changed) return;

            if (_scaleMode == ScaleMode.AutoRes)
            {
                _hasFixedInitialResolution = false;
                if (_state == RdpConnectionState.Connected && _loginCompleted)
                {
                    TryApplyDynamicResolution(force: false);
                }
            }
            else
            {
                _resizeDebounceTimer.Stop();
            }
        }

        public void ConnectProfile(RdpProfile profile)
        {
            if (profile == null) return;

            if (!IsHandleCreated)
            {
                CreateControl();
            }

            if (_client == null)
            {
                try { _client = (IMsRdpClient9)GetOcx(); } catch { }
            }

            if (_client == null)
            {
                SetState(RdpConnectionState.Disconnected, "Не удалось инициализировать встроенный RDP-движок Windows (mstscax.dll).");
                return;
            }

            string cleanHost;
            int port;
            RdpProfile.ParseHostAndPort(profile.Host, profile.Port, out cleanHost, out port);
            if (string.IsNullOrWhiteSpace(cleanHost))
            {
                SetState(RdpConnectionState.Disconnected, "Укажите IP-адрес или имя компьютера.");
                return;
            }

            _pendingConnectFallbackTimer.Stop();
            _pendingConnectProfile = null;

            try
            {
                if (_client.Connected != 0)
                {
                    // mstscax.dll Disconnect() is asynchronous; queue target profile until OnDisconnected completes
                    _pendingConnectProfile = profile;
                    _intentionalDisconnect = true;
                    SetState(RdpConnectionState.Connecting, $"Переключение на {profile.DisplayTitle} ({cleanHost})...");
                    _client.Disconnect();
                    _pendingConnectFallbackTimer.Start();
                    return;
                }
            }
            catch { }

            _intentionalDisconnect = false;
            _loginCompleted = false;
            _scaleMode = profile.GetScaleMode();

            try
            {
                _client.Server = cleanHost;

                // Split DOMAIN\user if present
                string rawUser = (profile.Username ?? "").Trim();
                string domain = "";
                string user = rawUser;
                int slashIdx = rawUser.IndexOf('\\');
                if (slashIdx > 0 && slashIdx < rawUser.Length - 1)
                {
                    domain = rawUser.Substring(0, slashIdx).Trim();
                    user = rawUser.Substring(slashIdx + 1).Trim();
                }

                _client.Domain = domain;
                _client.UserName = user;

                // Determine initial desktop resolution (clamped to Windows single-monitor RDP max 4096x2048)
                int targetW, targetH;
                _hasFixedInitialResolution = TryParseResolution(profile.FixedResolution, out targetW, out targetH);
                if (!_hasFixedInitialResolution)
                {
                    ClampRdpSingleMonitorResolution(Math.Max(Width, 800), Math.Max(Height, 600), out targetW, out targetH);
                }
                else
                {
                    ClampRdpSingleMonitorResolution(targetW, targetH, out targetW, out targetH);
                }

                _client.DesktopWidth = targetW;
                _client.DesktopHeight = targetH;
                _client.ColorDepth = 32;
                _lastAppliedWidth = targetW;
                _lastAppliedHeight = targetH;
                _lastAppliedScaleFactor = NativeMethods.GetValidRdpDesktopScaleFactor(NativeMethods.GetWindowDpiSafe(Handle));
                CurrentRemoteWidth = targetW;
                CurrentRemoteHeight = targetH;

                string password = profile.GetPassword();
                bool hasPassword = !string.IsNullOrEmpty(password);

                IMsRdpClientAdvancedSettings8 adv = _client.AdvancedSettings9;
                adv.RDPPort = port;
                adv.ClearTextPassword = password ?? "";

                // Silent connection without popups when password is saved; keep NLA enabled for modern Windows hosts
                adv.EnableCredSspSupport = true;
                adv.NegotiateSecurityLayer = true;
                adv.AuthenticationLevel = 0; // Suppress untrusted certificate dialogs
                adv.DisplayConnectionBar = false;
                adv.GrabFocusOnConnect = true;
                adv.EnableAutoReconnect = true;
                adv.MaxReconnectAttempts = 20;
                adv.SmartSizing = true; // Always smooth scaling during resize
                adv.NetworkConnectionType = 6; // LAN profile for crisp font rendering & speed

                // Strictly clipboard ONLY; disable audio, drives, printers, ports, devices
                adv.RedirectClipboard = true;
                adv.RedirectDrives = false;
                adv.RedirectPrinters = false;
                adv.RedirectPorts = false;
                adv.RedirectSmartCards = false;
                adv.RedirectDevices = false;
                adv.RedirectPOSDevices = false;
                adv.RedirectDirectX = false;
                adv.AudioRedirectionMode = 2; // 2 = Do not play audio
                adv.AudioCaptureRedirectionMode = false;

                // Keep RDP strictly embedded inside our single window (never pop out into a standalone mstsc window)
                try { _client.FullScreen = false; } catch { }

                // Keep Windows hotkeys working naturally while focused in remote desktop
                try
                {
                    var sec = _client.SecuredSettings2;
                    if (sec != null)
                    {
                        sec.FullScreen = 0;
                        sec.AudioRedirectionMode = 2;
                        sec.KeyboardHookMode = 2; // Apply Windows key combos only in fullscreen, or 1 = on remote
                    }
                }
                catch { }

                // Suppress any non-scriptable security/credential prompt dialogs
                try
                {
                    var ns5 = GetOcx() as IMsRdpClientNonScriptable5;
                    if (ns5 != null)
                    {
                        SafeCall(() => ns5.put_UIParentWindowHandle(Handle));
                        SafeCall(() => ns5.put_ShowRedirectionWarningDialog(false));
                        SafeCall(() => ns5.put_PromptForCredentials(!hasPassword));
                        SafeCall(() => ns5.put_NegotiateSecurityLayer(true));
                        SafeCall(() => ns5.put_EnableCredSspSupport(true));
                        SafeCall(() => ns5.put_RedirectDynamicDrives(false));
                        SafeCall(() => ns5.put_RedirectDynamicDevices(false));
                        SafeCall(() => ns5.put_WarnAboutSendingCredentials(false));
                        SafeCall(() => ns5.put_WarnAboutClipboardRedirection(false));
                        SafeCall(() => ns5.put_WarnAboutPrinterRedirection(false));
                        SafeCall(() => ns5.put_PromptForCredsOnClient(!hasPassword));
                        SafeCall(() => ns5.put_DisableConnectionBar(true));
                        SafeCall(() => ns5.put_WarnAboutDirectXRedirection(false));
                        SafeCall(() => ns5.put_AllowPromptingForCredentials(!hasPassword));
                    }
                }
                catch { }

                SetState(RdpConnectionState.Connecting, $"Подключение к {profile.DisplayTitle} ({cleanHost})...");
                _client.Connect();
            }
            catch (Exception ex)
            {
                SetState(RdpConnectionState.Disconnected, "Ошибка запуска подключения: " + ex.Message);
            }
        }

        public void DisconnectSafe()
        {
            _resizeDebounceTimer.Stop();
            _postLoginResizeTimer.Stop();
            _pendingConnectFallbackTimer.Stop();
            _wakeRefreshTimer.Stop();
            _pendingConnectProfile = null;
            _intentionalDisconnect = true;
            _loginCompleted = false;

            try
            {
                if (_client != null && _client.Connected != 0)
                {
                    _client.Disconnect();
                }
            }
            catch { }

            SetState(RdpConnectionState.Disconnected, "Отключено");
        }

        public void ScheduleResizeSync(bool userInitiated = false)
        {
            EnsureSmartSizingEnabled();
            if (!IsActiveTab) return;
            if (userInitiated)
            {
                _hasFixedInitialResolution = false;
            }
            if (_scaleMode != ScaleMode.AutoRes || _hasFixedInitialResolution) return;
            if (_state != RdpConnectionState.Connected || !_loginCompleted) return;
            if (Width < 200 || Height < 200) return;

            // Avoid scheduling any remote display mode-set when resolution & DPI are already exact
            int targetW, targetH;
            ClampRdpSingleMonitorResolution(Width, Height, out targetW, out targetH);
            uint dpi = IsHandleCreated ? NativeMethods.GetWindowDpiSafe(Handle) : 96;
            uint desktopScale = NativeMethods.GetValidRdpDesktopScaleFactor(dpi);
            if (targetW == _lastAppliedWidth && targetH == _lastAppliedHeight && desktopScale == _lastAppliedScaleFactor)
            {
                return;
            }

            _resizeDebounceTimer.Stop();
            _resizeDebounceTimer.Start();
        }

        public void WakeAndRefreshDisplay()
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (Width < 200 || Height < 200) return;

            EnsureSmartSizingEnabled();
            NativeMethods.ForceRedrawTree(Handle);
            Invalidate(true);

            _wakeRefreshTimer.Stop();
            _wakeRefreshTimer.Start();
        }

        private void PerformWakeRefreshNow()
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (Width < 200 || Height < 200) return;

            EnsureSmartSizingEnabled();

            try
            {
                if (_client != null && _state == RdpConnectionState.Connected && _loginCompleted && _client.Connected == 1)
                {
                    // Resume display updates after OS minimize/restore without forcing a display mode-set if size didn't change
                    try { _client.SyncSessionDisplaySettings(); } catch { }

                    if (_scaleMode == ScaleMode.AutoRes && !_hasFixedInitialResolution)
                    {
                        TryApplyDynamicResolution(force: false);
                    }
                    else
                    {
                        EnsureSmartSizingEnabled();
                    }
                }
            }
            catch { }

            NativeMethods.ForceRedrawTree(Handle);
            Invalidate(true);
            Update();
        }

        protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
        {
            // Never collapse mstscax.dll ActiveX surface to 0x0 during window minimize (prevents black screen on restore)
            if ((width < 100 || height < 100) && Width >= 100 && Height >= 100)
            {
                return;
            }
            base.SetBoundsCore(x, y, width, height, specified);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Width < 200 || Height < 200) return;
            ScheduleResizeSync();
        }

        private void EnsureSmartSizingEnabled()
        {
            try
            {
                if (_client != null)
                {
                    _client.AdvancedSettings9.SmartSizing = true;
                }
            }
            catch { }
        }

        private void TryApplyDynamicResolution(bool force)
        {
            if (_client == null || _state != RdpConnectionState.Connected || !_loginCompleted) return;
            if (Width < 200 || Height < 200) return;

            int newW, newH;
            ClampRdpSingleMonitorResolution(Width, Height, out newW, out newH);
            uint dpi = NativeMethods.GetWindowDpiSafe(Handle);
            uint desktopScale = NativeMethods.GetValidRdpDesktopScaleFactor(dpi);

            if (!force && newW == _lastAppliedWidth && newH == _lastAppliedHeight && desktopScale == _lastAppliedScaleFactor)
            {
                return;
            }

            try
            {
                if (_client.Connected != 1) return;

                uint physW = (uint)Math.Max(1, Math.Min(10000, Math.Round(newW * 25.4 / dpi)));
                uint physH = (uint)Math.Max(1, Math.Min(10000, Math.Round(newH * 25.4 / dpi)));

                _client.UpdateSessionDisplaySettings(
                    (uint)newW,
                    (uint)newH,
                    physW,
                    physH,
                    0, // ORIENTATION_LANDSCAPE
                    desktopScale,
                    100 // Valid device scale factor (100/140/180)
                );

                _lastAppliedWidth = newW;
                _lastAppliedHeight = newH;
                _lastAppliedScaleFactor = desktopScale;
                CurrentRemoteWidth = newW;
                CurrentRemoteHeight = newH;
                EnsureSmartSizingEnabled();
                RemoteSizeChanged?.Invoke(newW, newH);
            }
            catch
            {
                // Older remote hosts may not support dynamic resolution; SmartSizing stays active smoothly.
            }
        }

        private void SetState(RdpConnectionState state, string message)
        {
            _state = state;
            if (IsHandleCreated && InvokeRequired)
            {
                BeginInvoke(new Action(() => StateChanged?.Invoke(state, message)));
            }
            else
            {
                StateChanged?.Invoke(state, message);
            }
        }

        private void HandleOnConnecting()
        {
            SetState(RdpConnectionState.Connecting, "Установка соединения...");
        }

        private void HandleOnConnected()
        {
            SetState(RdpConnectionState.Connected, "Подключено");
            EnsureSmartSizingEnabled();
        }

        private void HandleOnLoginComplete()
        {
            _loginCompleted = true;
            SetState(RdpConnectionState.Connected, "Сессия активна");
            EnsureSmartSizingEnabled();
            if (_scaleMode == ScaleMode.AutoRes && !_hasFixedInitialResolution)
            {
                _postLoginResizeTimer.Stop();
                _postLoginResizeTimer.Start();
            }
        }

        private void HandleOnDisconnected(int discReason)
        {
            _resizeDebounceTimer.Stop();
            _postLoginResizeTimer.Stop();
            _pendingConnectFallbackTimer.Stop();
            _loginCompleted = false;

            if (_pendingConnectProfile != null)
            {
                var next = _pendingConnectProfile;
                _pendingConnectProfile = null;
                _intentionalDisconnect = false;
                if (IsHandleCreated)
                {
                    BeginInvoke(new Action(() => ConnectProfile(next)));
                }
                return;
            }

            if (_intentionalDisconnect || discReason == 1 || discReason == 2 || discReason == 3)
            {
                _intentionalDisconnect = false;
                SetState(RdpConnectionState.Disconnected, "Сессия завершена");
                return;
            }

            string reasonText = DescribeDisconnectReason(discReason);
            SetState(RdpConnectionState.Disconnected, reasonText);
        }

        private void HandleOnAutoReconnecting(int attempt)
        {
            SetState(RdpConnectionState.Reconnecting, $"Переподключение (попытка {attempt})...");
        }

        private void HandleOnAutoReconnected()
        {
            _loginCompleted = true;
            SetState(RdpConnectionState.Connected, "Соединение восстановлено");
            EnsureSmartSizingEnabled();
            if (_scaleMode == ScaleMode.AutoRes && !_hasFixedInitialResolution)
            {
                _postLoginResizeTimer.Stop();
                _postLoginResizeTimer.Start();
            }
        }

        private void HandleOnLogonError(int lError)
        {
            if (lError == -2 || lError == -3 || lError == -5)
            {
                SetState(RdpConnectionState.Connecting, "Авторизация на удалённом ПК...");
            }
        }

        private void HandleOnRemoteSizeChange(int w, int h)
        {
            CurrentRemoteWidth = w;
            CurrentRemoteHeight = h;
            RemoteSizeChanged?.Invoke(w, h);
        }

        private string DescribeDisconnectReason(int reason)
        {
            switch (reason)
            {
                case 260:
                case 516:
                    return "Не удалось подключиться: компьютер недоступен или порт RDP закрыт.";
                case 264:
                    return "Превышено время ожидания подключения.";
                case 2055:
                case 2825:
                    return "Ошибка входа (NLA): проверьте логин и пароль в профиле.";
                case 2308:
                    return "Соединение с удалённым ПК прервано.";
                case 3334:
                    return "Сессия была перехвачена другим подключением.";
                default:
                    try
                    {
                        string native = _client?.GetErrorDescription((uint)reason, 0);
                        if (!string.IsNullOrWhiteSpace(native))
                            return $"{native.Trim()} (код {reason})";
                    }
                    catch { }
                    return $"Соединение закрыто (код {reason}).";
            }
        }

        private static bool TryParseResolution(string text, out int w, out int h)
        {
            w = 0; h = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string[] parts = text.ToLowerInvariant().Split('x');
            if (parts.Length != 2) return false;
            if (int.TryParse(parts[0].Trim(), out w) && int.TryParse(parts[1].Trim(), out h))
            {
                w = ClampEven(w);
                h = ClampEven(h);
                return w >= 640 && h >= 480;
            }
            return false;
        }

        public static void ClampRdpSingleMonitorResolution(int rawW, int rawH, out int outW, out int outH)
        {
            // Windows single-monitor RDP virtual display caps width at 4096 and height at 2048.
            // On ultrawide monitors (e.g. 5120x1440), sending >4096 causes a black screen on the remote host.
            // Scaling proportionally preserves exact window aspect ratio while SmartSizing fills the window seamlessly.
            const int MaxRdpWidth = 4096;
            const int MaxRdpHeight = 2048;

            double w = Math.Max(200, rawW);
            double h = Math.Max(200, rawH);

            double scale = 1.0;
            if (w > MaxRdpWidth) scale = Math.Min(scale, MaxRdpWidth / w);
            if (h > MaxRdpHeight) scale = Math.Min(scale, MaxRdpHeight / h);

            outW = ClampEven((int)Math.Round(w * scale), MaxRdpWidth);
            outH = ClampEven((int)Math.Round(h * scale), MaxRdpHeight);
        }

        private static int ClampEven(int value, int max = 4096)
        {
            int clamped = Math.Max(200, Math.Min(max, value));
            return clamped & ~1;
        }

        private static void SafeCall(Action action)
        {
            try { action(); } catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _resizeDebounceTimer.Dispose();
                _postLoginResizeTimer.Dispose();
                _pendingConnectFallbackTimer.Dispose();
                _wakeRefreshTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        [ComVisible(true)]
        [ClassInterface(ClassInterfaceType.None)]
        public sealed class EventSink : IMsTscAxEvents
        {
            private readonly RdpHostControl _owner;

            public EventSink(RdpHostControl owner)
            {
                _owner = owner;
            }

            public void OnConnecting() => _owner.HandleOnConnecting();
            public void OnConnected() => _owner.HandleOnConnected();
            public void OnLoginComplete() => _owner.HandleOnLoginComplete();
            public void OnDisconnected(int discReason) => _owner.HandleOnDisconnected(discReason);
            public void OnEnterFullScreenMode() { }
            public void OnLeaveFullScreenMode() { }
            public void OnFatalError(int errorCode) => _owner.HandleOnDisconnected(errorCode);
            public void OnRemoteDesktopSizeChange(int width, int height) => _owner.HandleOnRemoteSizeChange(width, height);
            public void OnConfirmClose(ref bool pfAllowClose) { pfAllowClose = true; }
            public void OnAutoReconnecting(int disconnectReason, int attemptCount, ref int pContinueStatus)
            {
                pContinueStatus = 1; // autoReconnectContinueAutomatic
                _owner.HandleOnAutoReconnecting(attemptCount);
            }
            public void OnLogonError(int lError) => _owner.HandleOnLogonError(lError);
            public void OnAutoReconnected() => _owner.HandleOnAutoReconnected();
        }
    }
}
