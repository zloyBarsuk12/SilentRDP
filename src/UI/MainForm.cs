using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using SilentRDP.Models;
using SilentRDP.Rdp;
using SilentRDP.Updater;

namespace SilentRDP.UI
{
    public sealed partial class MainForm : Form, IMessageFilter
    {
        private const int ResizeEdgeGrip = 6;
        private const int CornerResizeGrip = 14;

        private readonly AppConfig _config;
        private readonly TitleBarPanel _titleBar;
        private readonly Panel _viewportPanel;
        private readonly Dictionary<string, RdpHostControl> _sessions = new Dictionary<string, RdpHostControl>();
        private readonly List<string> _tabOrder = new List<string>();
        private RdpHostControl _activeRdp;
        private readonly Panel _statusBackdrop;
        private readonly Label _lblStatusTitle;
        private readonly Label _lblStatusDetail;
        private readonly ModernButton _btnQuickConnect;
        private readonly ModernButton _btnOpenProfiles;

        private FloatingPillForm _pill;
        private ProfilesOverlayForm _overlay;

        private RdpProfile _currentProfile;
        private UpdateInfo _availableUpdate;
        private bool _isUpdating;
        private bool _isFullscreen;
        private bool _inSizeMove;
        private Rectangle _restoreBounds;
        private Rectangle _trackedNormalBounds;
        private FormWindowState _restoreWindowState;
        private FormWindowState _lastAppliedWindowState = FormWindowState.Normal;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // Explicitly strip WS_CAPTION so Windows 11 DWM can NEVER paint a black native caption bar over TitleBarPanel!
                cp.Style &= ~NativeMethods.WS_CAPTION;
                if (!_isFullscreen)
                {
                    cp.Style |= NativeMethods.WS_THICKFRAME | NativeMethods.WS_MINIMIZEBOX | NativeMethods.WS_MAXIMIZEBOX | NativeMethods.WS_SYSMENU;
                }
                return cp;
            }
        }

        private bool _restoringWindow;

        protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
        {
            // Windows has already restored the window. Form.RestoreWindowBoundsIfNecessary
            // can add WS_THICKFRAME again even though WM_NCCALCSIZE removes that frame.
            if (_restoringWindow && WindowState == FormWindowState.Normal &&
                Size == _trackedNormalBounds.Size && width > Width && width - Width == height - Height &&
                width - Width <= 2 * NativeMethods.GetResizeBorderX(Handle) &&
                x == Left && y == Top)
            {
                width = Width;
                height = Height;
            }
            base.SetBoundsCore(x, y, width, height, specified);
        }

        public MainForm(AppConfig config)
        {
            _config = config;

            Text = "SilentRDP";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.BgWindow;
            MinimumSize = new Size(640, 420);
            Padding = new Padding(5, 0, 5, 5);
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);

            RestoreSavedBounds();

            // Compact 30px integrated top titlebar (inline session tabs on left; entire middle drags natively!)
            _titleBar = new TitleBarPanel();
            _titleBar.ScaleModeSelected += OnScaleModeSelected;
            _titleBar.ProfileQuickSelected += p => SwitchToProfile(p, forceReconnect: false);
            _titleBar.TabSelected += id =>
            {
                var p = _config.Profiles.FirstOrDefault(x => x.Id == id);
                if (p != null) SwitchToProfile(p, forceReconnect: false);
            };
            _titleBar.TabCloseClicked += CloseTabByProfileId;
            _titleBar.DisconnectActiveClicked += DisconnectActiveSession;
            _titleBar.PowerClicked += ShowPower;
            _titleBar.ReconnectClicked += () =>
            {
                if (_currentProfile != null) SwitchToProfile(_currentProfile, forceReconnect: true);
                else OpenProfilesOverlay();
            };
            _titleBar.UpdateClicked += TriggerAvailableUpdate;
            _titleBar.SettingsClicked += OpenProfilesOverlay;
            _titleBar.HideBarClicked += () =>
            {
                _config.AutoHideTitleBar = true;
                ConfigStore.Save(_config);
                ApplyChromeMode();
                _activeRdp?.ScheduleResizeSync();
            };
            _titleBar.FullscreenToggled += ToggleFullscreen;
            _titleBar.MinimizeClicked += MinimizeWindowNative;
            _titleBar.MaximizeToggled += ToggleMaximize;
            _titleBar.CloseClicked += () => Close();

            // Status / Welcome backdrop shown when disconnected
            _statusBackdrop = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.BgWindow
            };
            _statusBackdrop.MouseDown += Backdrop_MouseDown;

            var centerBox = new Panel
            {
                Size = new Size(460, 190),
                BackColor = Theme.BgSurface,
                Anchor = AnchorStyles.None
            };
            centerBox.Paint += (s, e) =>
            {
                using (var pen = new Pen(Theme.Border, 1f))
                    e.Graphics.DrawRectangle(pen, 0, 0, centerBox.Width - 1, centerBox.Height - 1);
            };

            _lblStatusTitle = new Label
            {
                Text = "SilentRDP",
                Font = Theme.FontBold(14f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(24, 24),
                Size = new Size(412, 28),
                TextAlign = ContentAlignment.MiddleCenter
            };
            _lblStatusDetail = new Label
            {
                Text = "Добавьте рабочий компьютер по IP для мгновенного подключения.",
                Font = Theme.FontRegular(9.5f),
                ForeColor = Theme.TextSecondary,
                Location = new Point(24, 62),
                Size = new Size(412, 46),
                TextAlign = ContentAlignment.MiddleCenter
            };

            _btnQuickConnect = new ModernButton
            {
                Text = "Подключиться",
                Size = new Size(156, 36),
                Location = new Point(66, 126),
                NormalColor = Theme.Primary,
                HoverColor = Theme.PrimaryHover,
                DrawBorder = false,
                ForeColor = Color.White,
                Font = Theme.FontMedium(9.5f)
            };
            _btnQuickConnect.Click += (s, e) =>
            {
                var target = _currentProfile ?? _config.GetLastOrFirstProfile();
                if (target != null) SwitchToProfile(target, forceReconnect: true);
                else OpenProfilesOverlay();
            };

            _btnOpenProfiles = new ModernButton
            {
                Text = "⚙ Компьютеры",
                Size = new Size(156, 36),
                Location = new Point(236, 126),
                NormalColor = Theme.BgCard,
                HoverColor = Theme.BgHover,
                BorderColor = Theme.Border
            };
            _btnOpenProfiles.Click += (s, e) => OpenProfilesOverlay();

            centerBox.Controls.AddRange(new Control[] { _lblStatusTitle, _lblStatusDetail, _btnQuickConnect, _btnOpenProfiles });
            _statusBackdrop.Controls.Add(centerBox);
            _statusBackdrop.Resize += (s, e) =>
            {
                centerBox.Location = new Point((_statusBackdrop.Width - centerBox.Width) / 2, (_statusBackdrop.Height - centerBox.Height) / 2);
            };

            // Native Windows RDP ActiveX controls isolated inside _viewportPanel (one live session per profile!)
            _viewportPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.BgWindow,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };

            _viewportPanel.Controls.Add(_statusBackdrop);

            // WinForms lays out docked controls from highest Controls index down to 0:
            // _titleBar (index 1, DockStyle.Top) claims top 30px first; _viewportPanel (index 0, DockStyle.Fill) gets the rest.
            Controls.Add(_viewportPanel);
            Controls.Add(_titleBar);
            _statusBackdrop.BringToFront();

            Load += MainForm_Load;
            Shown += MainForm_Shown;
            Activated += (s, e) =>
            {
                if (_titleBar.Visible) _titleBar.Invalidate(true);
            };
            Move += (s, e) =>
            {
                if (!_isFullscreen && WindowState == FormWindowState.Normal &&
                    IsHandleCreated && !NativeMethods.IsZoomed(Handle) && !NativeMethods.IsIconic(Handle))
                {
                    _trackedNormalBounds = Bounds;
                }
                SyncOverlays();
            };
            Resize += (s, e) =>
            {
                FormWindowState prevState = _lastAppliedWindowState;
                bool stateChanged = WindowState != prevState;
                if (stateChanged)
                {
                    _lastAppliedWindowState = WindowState;

                    if (WindowState == FormWindowState.Minimized)
                    {
                        _activeRdp?.CancelResizeSync();
                        return;
                    }

                    bool restoredFromMinimized = prevState == FormWindowState.Minimized;

                    ApplyChromeMode();
                    ApplyWindowFrameAttributes();
                    _activeRdp?.ScheduleResizeSync();

                    if (restoredFromMinimized)
                    {
                        // Let Windows restore the original placement. Queue one local paint
                        // after layout without changing the server's display configuration.
                        _activeRdp?.RequestLocalRepaint();
                        if (_activeRdp != null && _activeRdp.ConnectionState == RdpConnectionState.Connected && (_overlay == null || !_overlay.Visible))
                        {
                            _activeRdp.Focus();
                        }
                    }
                }

                if (!_isFullscreen && WindowState == FormWindowState.Normal &&
                    IsHandleCreated && !NativeMethods.IsZoomed(Handle) && !NativeMethods.IsIconic(Handle))
                {
                    _trackedNormalBounds = Bounds;
                }

                if (WindowState != FormWindowState.Minimized)
                {
                    UpdateChromeState();
                    SyncOverlays();
                }
            };
            Size beforeMove = Size.Empty;
            ResizeBegin += (s, e) =>
            {
                beforeMove = ClientSize;
                _inSizeMove = true;
                _activeRdp?.CancelResizeSync();
            };
            ResizeEnd += (s, e) =>
            {
                _inSizeMove = false;
                _activeRdp?.ScheduleResizeSync(userInitiated: beforeMove != ClientSize);
            };
            FormClosing += MainForm_FormClosing;
        }

        private void RestoreSavedBounds()
        {
            int w = Math.Max(640, _config.WindowWidth);
            int h = Math.Max(420, _config.WindowHeight);
            var screen = Screen.PrimaryScreen.WorkingArea;

            if (_config.WindowX >= 0 && _config.WindowY >= 0)
            {
                var savedRect = new Rectangle(_config.WindowX, _config.WindowY, w, h);
                bool visibleOnAnyScreen = false;
                foreach (var sc in Screen.AllScreens)
                {
                    if (sc.WorkingArea.IntersectsWith(savedRect))
                    {
                        visibleOnAnyScreen = true;
                        break;
                    }
                }
                if (visibleOnAnyScreen)
                {
                    Bounds = savedRect;
                }
                else
                {
                    Bounds = new Rectangle(screen.Left + (screen.Width - w) / 2, screen.Top + (screen.Height - h) / 2, w, h);
                }
            }
            else
            {
                Bounds = new Rectangle(screen.Left + (screen.Width - w) / 2, screen.Top + (screen.Height - h) / 2, w, h);
            }

            _trackedNormalBounds = Bounds;

            if (_config.WindowMaximized)
            {
                WindowState = FormWindowState.Maximized;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyWindowFrameAttributes();
        }

        private void ApplyWindowFrameAttributes()
        {
            if (!IsHandleCreated) return;

            // Never call DwmExtendFrameIntoClientArea on a WinForms GDI window hosting ActiveX:
            // DWM composites alpha=0 GDI pixels as solid black over TitleBarPanel on maximize/restore.
            if (_isFullscreen || WindowState == FormWindowState.Maximized)
            {
                NativeMethods.ApplyDarkRoundedWindow(Handle, NativeMethods.DWMWCP_DONOTROUND, null);
            }
            else
            {
                NativeMethods.ApplyDarkRoundedWindow(Handle, NativeMethods.DWMWCP_ROUND, Theme.Border);
            }

            _titleBar?.ApplyDpi(NativeMethods.GetWindowDpiSafe(Handle));
        }

        private void MainForm_Load(object sender, EventArgs e)
        {
            _lastAppliedWindowState = WindowState;
            ApplyWindowFrameAttributes();

            _pill = new FloatingPillForm(this, _config.PinPill);
            _pill.ScaleModeSelected += OnScaleModeSelected;
            _pill.ProfileQuickSelected += p => SwitchToProfile(p, forceReconnect: false);
            _pill.DisconnectActiveClicked += DisconnectActiveSession;
            _pill.PowerClicked += ShowPower;
            _pill.ReconnectClicked += () =>
            {
                if (_currentProfile != null) SwitchToProfile(_currentProfile, forceReconnect: true);
                else OpenProfilesOverlay();
            };
            _pill.UpdateClicked += TriggerAvailableUpdate;
            _pill.SettingsClicked += OpenProfilesOverlay;
            _pill.PinToggled += pinned =>
            {
                if (_isFullscreen)
                {
                    _config.PinPill = pinned;
                    ConfigStore.Save(_config);
                }
                else
                {
                    // In windowed mode, clicking 📌 on the pill restores the integrated 30px titlebar
                    _config.AutoHideTitleBar = false;
                    ConfigStore.Save(_config);
                    ApplyChromeMode();
                    _activeRdp?.ScheduleResizeSync();
                }
            };
            _pill.FullscreenToggled += ToggleFullscreen;
            _pill.MinimizeClicked += MinimizeWindowNative;
            _pill.CloseClicked += () => Close();

            _overlay = new ProfilesOverlayForm(this, _config);
            _overlay.ConnectRequested += (p, forceReconnect) => SwitchToProfile(p, forceReconnect);
            _overlay.ProfileDeleted += ForgetConnection;
            _overlay.ConnectionEdited += ForgetConnection;
            _overlay.ConfigChanged += () =>
            {
                if (_currentProfile != null)
                {
                    _currentProfile = _config.Profiles.Find(p => p.Id == _currentProfile.Id);
                    if (_currentProfile != null)
                    {
                        _activeRdp?.SetScaleMode(_currentProfile.GetScaleMode());
                        Text = $"SilentRDP — {_currentProfile.DisplayTitle}";
                    }
                }
                SyncProfileLists();
                UpdateChromeState();
                UpdateDiagnostics();
            };
            _overlay.InstallUpdateRequested += BeginSelfUpdate;
            _overlay.VisibleChanged += (s, ev) => ApplyChromeMode();

            ApplyChromeMode();
        }

        private void MainForm_Shown(object sender, EventArgs e)
        {
            SyncProfileLists();
            ApplyChromeMode();

            Application.AddMessageFilter(this);
            Disposed += (s, args) => { Application.RemoveMessageFilter(this); _heartbeat.Dispose(); };
            UpdateDiagnostics();
            var initial = _config.GetLastOrFirstProfile();
            var startup = _config.StartupProfiles().ToList();
            if (startup.Count > 0)
            {
                string activeId = _config.LastProfileId;
                foreach (var p in startup) SwitchToProfile(p, false);
                var preferred = startup.Find(p => p.Id == activeId);
                if (preferred != null && preferred != _currentProfile) SwitchToProfile(preferred, false);
            }
            else if (initial == null)
            {
                OpenProfilesOverlay();
            }
            else
            {
                _currentProfile = initial;
                _lblStatusTitle.Text = initial.DisplayTitle;
                _lblStatusDetail.Text = $"{initial.EndpointText} — нажмите «Подключиться»";
                SyncProfileLists();
                UpdateChromeState();
            }

            if (_config.CheckUpdatesOnStartup)
            {
                CheckUpdatesSilentlyAsync();
            }
        }

        private void ApplyChromeMode()
        {
            bool useIntegratedBar = !_isFullscreen && !_config.AutoHideTitleBar;
            bool maximized = WindowState == FormWindowState.Maximized;

            Padding = (_isFullscreen || maximized)
                ? Padding.Empty
                : (useIntegratedBar ? new Padding(5, 0, 5, 5) : new Padding(5, ResizeEdgeGrip, 5, 5));

            _titleBar.Visible = useIntegratedBar;
            if (useIntegratedBar && Controls.Count >= 2 && Controls.GetChildIndex(_titleBar, false) != Controls.Count - 1)
            {
                // Keep _titleBar at highest Controls index so WinForms DefaultLayout always docks Top before _viewportPanel Fill
                _titleBar.SendToBack();
            }

            PerformLayout();
            if (useIntegratedBar)
            {
                _titleBar.ForceRepaintAll();
            }

            if (_pill != null && !_pill.IsDisposed)
            {
                bool overlayOpen = _overlay != null && _overlay.Visible;
                _pill.Suppressed = useIntegratedBar || overlayOpen;
                if (_pill.Suppressed) _pill.Hide();
                else _pill.SyncToHost();
            }
        }

        private HashSet<string> GetLiveProfileIds()
        {
            var live = new HashSet<string>();
            foreach (var kv in _sessions)
            {
                if (kv.Value != null && !kv.Value.IsDisposed && kv.Value.ConnectionState != RdpConnectionState.Disconnected)
                {
                    live.Add(kv.Key);
                }
            }
            return live;
        }

        private void SyncProfileLists()
        {
            string activeId = _currentProfile?.Id ?? _config.LastProfileId;
            var liveIds = GetLiveProfileIds();
            _titleBar?.SetProfiles(_config.Profiles, activeId, liveIds);
            _pill?.SetProfiles(_config.Profiles, activeId, liveIds);
            SyncTabsBar();
        }

        private void SyncTabsBar()
        {
            if (_titleBar == null || _titleBar.IsDisposed) return;

            var tabs = new List<SessionTabInfo>();
            var added = new HashSet<string>();

            // Keep open session tabs in stable creation order
            foreach (string id in _tabOrder.ToList())
            {
                var prof = _config.Profiles.FirstOrDefault(p => p.Id == id);
                RdpHostControl sess;
                if (prof == null || !_sessions.TryGetValue(id, out sess) || sess == null || sess.IsDisposed)
                {
                    _tabOrder.Remove(id);
                    continue;
                }
                added.Add(id);
                tabs.Add(new SessionTabInfo
                {
                    ProfileId = prof.Id,
                    Title = prof.DisplayTitle,
                    Endpoint = prof.EndpointText,
                    State = sess.ConnectionState,
                    IsActive = _currentProfile != null && _currentProfile.Id == prof.Id
                });
            }

            // If no active sessions yet, show the current/last profile as a single tab so the user sees it immediately
            if (tabs.Count == 0 && _currentProfile != null)
            {
                tabs.Add(new SessionTabInfo
                {
                    ProfileId = _currentProfile.Id,
                    Title = _currentProfile.DisplayTitle,
                    Endpoint = _currentProfile.EndpointText,
                    State = RdpConnectionState.Disconnected,
                    IsActive = true
                });
            }

            _titleBar.SetTabs(tabs);
        }

        private void UpdateChromeState()
        {
            string title = _currentProfile?.DisplayTitle ?? "Нет подключения";
            ScaleMode mode = _currentProfile != null
                ? _currentProfile.GetScaleMode()
                : (_activeRdp != null ? _activeRdp.ScaleMode : ScaleMode.AutoRes);
            RdpConnectionState state = _activeRdp != null ? _activeRdp.ConnectionState : RdpConnectionState.Disconnected;
            _titleBar?.UpdateState(state, title, mode, WindowState == FormWindowState.Maximized);
            _pill?.UpdateState(state, title, mode, _isFullscreen);
        }

        private void TriggerAvailableUpdate()
        {
            if (_availableUpdate != null)
            {
                OpenProfilesOverlay();
                BeginSelfUpdate(_availableUpdate);
            }
        }

        private async void CheckUpdatesSilentlyAsync()
        {
            try
            {
                await Task.Delay(3500);
                if (IsDisposed) return;

                var update = await GitHubUpdater.CheckForUpdateAsync();
                if (IsDisposed || update == null) return;

                _availableUpdate = update;
                _titleBar?.SetUpdateAvailable(update.Version);
                _pill?.SetUpdateAvailable(update.Version);
                _overlay?.SetUpdateAvailable(update);
            }
            catch
            {
                // Never bother the user if offline or rate-limited
            }
        }

        private async void BeginSelfUpdate(UpdateInfo update)
        {
            if (update == null || _isUpdating) return;
            _isUpdating = true;
            _overlay?.SetUpdateProgress("Загрузка 0%...", true);

            try
            {
                string installerPath = await GitHubUpdater.DownloadInstallerAsync(update, pct =>
                {
                    if (!IsDisposed)
                    {
                        BeginInvoke(new Action(() => _overlay?.SetUpdateProgress($"Загрузка {pct}%...", true)));
                    }
                });

                if (IsDisposed) return;

                _overlay?.SetUpdateProgress("Перезапуск...", true);
                GitHubUpdater.LaunchInstallerForSelfUpdate(installerPath, Application.ExecutablePath);
                Application.Exit();
            }
            catch (Exception ex)
            {
                _isUpdating = false;
                if (!IsDisposed)
                {
                    _overlay?.SetUpdateProgress($"⬇ Обновить до v{update.Version}", false);
                    _lblStatusDetail.Text = "Ошибка обновления: " + ex.Message;
                }
            }
        }

        private RdpHostControl GetOrCreateSession(RdpProfile profile)
        {
            RdpHostControl session;
            if (_sessions.TryGetValue(profile.Id, out session) && session != null && !session.IsDisposed)
            {
                return session;
            }

            string profileId = profile.Id;
            session = new RdpHostControl();
            session.CanResizeSession = () => !_inSizeMove && WindowState != FormWindowState.Minimized &&
                IsHandleCreated && !NativeMethods.IsIconic(Handle);
            ((System.ComponentModel.ISupportInitialize)session).BeginInit();
            session.Dock = DockStyle.Fill;
            session.Visible = true;
            session.IsActiveTab = false;
            session.Diagnostic = LogDiagnostic;
            session.RemoteSizeChanged += (w, h) => { if (session == _activeRdp) UpdateDisplayInfo(); };
            session.StateChanged += (st, msg) =>
            {
                RdpHostControl current;
                if (_sessions.TryGetValue(profileId, out current) && current == session)
                    OnSessionStateChanged(profileId, st, msg);
            };
            _viewportPanel.Controls.Add(session);
            ((System.ComponentModel.ISupportInitialize)session).EndInit();

            _sessions[profileId] = session;
            if (!_tabOrder.Contains(profileId))
            {
                _tabOrder.Add(profileId);
            }
            return session;
        }

        private void SwitchToProfile(RdpProfile profile, bool forceReconnect)
        {
            if (profile == null) return;

            var prevSession = _activeRdp;
            var targetSession = GetOrCreateSession(profile);

            if (prevSession != null && prevSession != targetSession && !prevSession.IsDisposed)
            {
                // Keep previous session Visible=true in Z-order behind the active tab (WS_CLIPSIBLINGS)
                // so mstscax.dll NEVER receives SW_HIDE and NEVER discards its live frame buffer!
                prevSession.IsActiveTab = false;
                prevSession.CancelResizeSync();
            }

            _currentProfile = profile;
            _activeRdp = targetSession;
            targetSession.IsActiveTab = true;
            _config.LastProfileId = profile.Id;
            ConfigStore.Save(_config);

            Text = $"SilentRDP — {profile.DisplayTitle}";

            bool alreadyLive = !forceReconnect && profile.SameConnection(targetSession.ConnectionProfile) &&
                (targetSession.ConnectionState == RdpConnectionState.Connected ||
                 targetSession.ConnectionState == RdpConnectionState.Connecting ||
                 targetSession.ConnectionState == RdpConnectionState.Reconnecting);

            if (!forceReconnect && _waiting.ContainsKey(targetSession) && profile.SameConnection(targetSession.ConnectionProfile)
                && targetSession.ConnectionState == RdpConnectionState.Disconnected)
            {
                OnSessionStateChanged(profile.Id, RdpConnectionState.Disconnected, "Ожидание RDP после перезагрузки…");
                return;
            }
            if (!alreadyLive) _waiting.Remove(targetSession);
            if (alreadyLive)
            {
                // Instant Z-order swap (<1ms): ZERO SW_HIDE, ZERO RDW_ERASE, ZERO forced display mode-set!
                _statusBackdrop.Visible = false;
                if (!targetSession.Visible)
                {
                    targetSession.Visible = true;
                }
                if (_viewportPanel.ClientSize.Width >= 200 && _viewportPanel.ClientSize.Height >= 200 &&
                    targetSession.Size != _viewportPanel.ClientSize)
                {
                    targetSession.Bounds = _viewportPanel.ClientRectangle;
                }
                targetSession.BringToFront();

                if (targetSession.ScaleMode != profile.GetScaleMode())
                {
                    targetSession.SetScaleMode(profile.GetScaleMode());
                }
                // Only syncs resolution if the window actually changed size while on another tab (otherwise no-op!)
                targetSession.ScheduleResizeSync(userInitiated: false);

                SyncProfileLists();
                UpdateChromeState();
                if (targetSession.ConnectionState == RdpConnectionState.Connected && (_overlay == null || !_overlay.Visible))
                {
                    targetSession.Focus();
                }
                return;
            }

            // First connection, previously disconnected, or explicit reconnect (↻)
            _statusBackdrop.Visible = false;
            if (!targetSession.Visible)
            {
                targetSession.Visible = true;
            }
            if (_viewportPanel.ClientSize.Width >= 200 && _viewportPanel.ClientSize.Height >= 200)
            {
                targetSession.Bounds = _viewportPanel.ClientRectangle;
            }
            targetSession.BringToFront();
            if (!targetSession.IsHandleCreated)
            {
                targetSession.CreateControl();
            }

            SyncProfileLists();
            _titleBar.UpdateState(RdpConnectionState.Connecting, profile.DisplayTitle, profile.GetScaleMode(), WindowState == FormWindowState.Maximized);
            _pill.UpdateState(RdpConnectionState.Connecting, profile.DisplayTitle, profile.GetScaleMode(), _isFullscreen);
            targetSession.ConnectProfile(profile);
        }

        private void ForgetConnection(string id)
        {
            bool active = _currentProfile?.Id == id;
            if (active) _currentProfile = null;
            RemoveSessionForProfile(id);
            if (!active) return;
            Text = "SilentRDP";
            var next = _tabOrder.AsEnumerable().Reverse().Select(key => _config.Profiles.Find(p => p.Id == key))
                .FirstOrDefault(p => p != null && _sessions[p.Id].ConnectionState != RdpConnectionState.Disconnected);
            if (next != null) { SwitchToProfile(next, false); return; }
            _statusBackdrop.Visible = true;
            _statusBackdrop.BringToFront();
            _lblStatusTitle.Text = "SilentRDP";
            _lblStatusDetail.Text = "Выберите компьютер для подключения.";
            _btnQuickConnect.Enabled = true;
        }

        private void DisconnectActiveSession()
        {
            if (_currentProfile == null) return;
            CloseTabByProfileId(_currentProfile.Id);
        }

        private void CloseTabByProfileId(string profileId)
        {
            if (string.IsNullOrEmpty(profileId)) return;
            bool wasActive = _currentProfile != null && _currentProfile.Id == profileId;
            RemoveSessionForProfile(profileId);

            if (!wasActive) return;

            // If another open tab exists, switch to it cleanly
            for (int i = _tabOrder.Count - 1; i >= 0; i--)
            {
                string nextId = _tabOrder[i];
                RdpHostControl nextSess;
                if (_sessions.TryGetValue(nextId, out nextSess) && nextSess != null && !nextSess.IsDisposed)
                {
                    var nextProfile = _config.Profiles.FirstOrDefault(p => p.Id == nextId);
                    if (nextProfile != null)
                    {
                        SwitchToProfile(nextProfile, forceReconnect: false);
                        return;
                    }
                }
            }

            _activeRdp = null;
            _statusBackdrop.Visible = true;
            _statusBackdrop.BringToFront();
            _lblStatusTitle.Text = _currentProfile != null ? _currentProfile.DisplayTitle : "SilentRDP";
            _lblStatusDetail.Text = "Сессия завершена";
            _btnQuickConnect.Enabled = true;
            SyncProfileLists();
            UpdateChromeState();
        }

        private void RemoveSessionForProfile(string profileId)
        {
            if (string.IsNullOrEmpty(profileId)) return;
            _tabOrder.Remove(profileId);
            RdpHostControl session;
            if (_sessions.TryGetValue(profileId, out session))
            {
                _waiting.Remove(session);
                _sessions.Remove(profileId);
                if (_activeRdp == session)
                {
                    _activeRdp = null;
                }
                if (session != null && !session.IsDisposed)
                {
                    session.DisconnectSafe();
                    _viewportPanel.Controls.Remove(session);
                    session.Dispose();
                }
            }
            SyncProfileLists();
            UpdateChromeState();
        }

        private void DisconnectAllSessions()
        {
            var all = _sessions.Values.ToList();
            _waiting.Clear();
            _sessions.Clear();
            _tabOrder.Clear();
            _activeRdp = null;
            foreach (var s in all)
            {
                if (s != null && !s.IsDisposed)
                {
                    try { s.DisconnectSafe(); } catch { }
                    try { _viewportPanel.Controls.Remove(s); } catch { }
                    try { s.Dispose(); } catch { }
                }
            }
        }

        private void OnScaleModeSelected(ScaleMode mode)
        {
            if (_currentProfile?.LockResolution == true && mode == ScaleMode.AutoRes)
            {
                MessageBox.Show(this, "Снимите флажок «Сохранять разрешение» в настройках компьютера.", "SilentRDP");
                return;
            }
            _activeRdp?.SetScaleMode(mode);
            if (_currentProfile != null)
            {
                _currentProfile.SetScaleMode(mode);
                ConfigStore.Save(_config);
            }
            UpdateChromeState();
        }

        private void OnSessionStateChanged(string profileId, RdpConnectionState state, string message)
        {
            SyncProfileLists();

            // Background sessions update only the dropdown badge; never interrupt the currently visible server!
            if (_currentProfile == null || !string.Equals(_currentProfile.Id, profileId, StringComparison.Ordinal))
            {
                return;
            }

            bool showRdp = state == RdpConnectionState.Connecting ||
                           state == RdpConnectionState.Connected ||
                           state == RdpConnectionState.Reconnecting;
            if (_activeRdp != null && !_activeRdp.IsDisposed)
            {
                _activeRdp.Visible = showRdp;
                if (showRdp) _activeRdp.BringToFront();
            }
            if (!showRdp)
            {
                // Hide background ActiveX controls only while the status card is visible so ActiveX can't bleed over it
                foreach (var s in _sessions.Values)
                {
                    if (s != null && !s.IsDisposed) s.Visible = false;
                }
            }
            _statusBackdrop.Visible = !showRdp;
            if (!showRdp) _statusBackdrop.BringToFront();

            _lblStatusTitle.Text = _currentProfile.DisplayTitle;
            _lblStatusDetail.Text = message ?? "";
            _btnQuickConnect.Enabled = state != RdpConnectionState.Connecting;

            UpdateChromeState();
            ApplyChromeMode();

            if (state == RdpConnectionState.Connected && _activeRdp != null && (_overlay == null || !_overlay.Visible))
            {
                _activeRdp.Focus();
            }
        }

        public bool PreFilterMessage(ref Message m)
        {
            const int WM_KEYDOWN = 0x100;
            if (m.Msg != WM_KEYDOWN || m.WParam.ToInt32() != (int)Keys.Tab ||
                (ModifierKeys & (Keys.Control | Keys.Alt)) != Keys.Control ||
                ActiveForm != this || _overlay.Visible || _tabOrder.Count < 2) return false;
            CycleTab((ModifierKeys & Keys.Shift) == 0 ? 1 : -1);
            return true;
        }

        private void CycleTab(int step)
        {
            int index = _tabOrder.IndexOf(_currentProfile?.Id);
            string id = _tabOrder[(index + step + _tabOrder.Count) % _tabOrder.Count];
            var next = _config.Profiles.Find(p => p.Id == id);
            if (next != null) SwitchToProfile(next, false);
        }

        private void UpdateDisplayInfo()
        {
            var host = _activeRdp;
            if (_overlay == null) return;
            if (host == null || host.ConnectionState != RdpConnectionState.Connected || host.CurrentRemoteWidth <= 0)
            {
                _overlay.SetDisplayInfo("Активного подключения нет");
                return;
            }
            double zoom = 100.0 * host.Width / host.CurrentRemoteWidth;
            string mode = host.ConnectionProfile?.LockResolution == true ? "Фиксированное" :
                host.ScaleMode == ScaleMode.SmartScale ? "Smart" : host.DisplayStatus;
            _overlay.SetDisplayInfo($"Активный сеанс   {host.CurrentRemoteWidth} × {host.CurrentRemoteHeight}   •   " +
                $"Масштаб по ширине {zoom:0}%   •   DPI {NativeMethods.GetWindowDpiSafe(host.Handle)}   •   {mode}");
        }

        private readonly Timer _heartbeat = new Timer { Interval = 1000 };
        private int _previousTick;

        private void UpdateDiagnostics()
        {
            _heartbeat.Stop();
            _heartbeat.Tick -= Heartbeat;
            if (!_config.Diagnostics) return;
            _previousTick = Environment.TickCount;
            _heartbeat.Tick += Heartbeat;
            _heartbeat.Start();
        }

        private void Heartbeat(object sender, EventArgs e)
        {
            int now = Environment.TickCount;
            uint delay = unchecked((uint)(now - _previousTick));
            _previousTick = now;
            if (delay > 3000) LogDiagnostic($"UI gap {delay} ms");
        }

        private void LogDiagnostic(string entry)
        {
            if (!_config.Diagnostics) return;
            try
            {
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SilentRDP");
                System.IO.Directory.CreateDirectory(dir);
                string file = System.IO.Path.Combine(dir, "diagnostics.log");
                if (System.IO.File.Exists(file) && new System.IO.FileInfo(file).Length >= 1048576)
                    System.IO.File.WriteAllText(file, "");
                System.IO.File.AppendAllText(file, $"{DateTime.UtcNow:O} {entry}{Environment.NewLine}");
            }
            catch (System.IO.IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void OpenProfilesOverlay()
        {
            UpdateDisplayInfo();
            _overlay?.OpenForHost(_currentProfile?.Id, GetLiveProfileIds());
        }

        private void MinimizeWindowNative()
        {
            WindowState = FormWindowState.Minimized;
        }

        private void ToggleMaximize()
        {
            if (_isFullscreen)
            {
                ToggleFullscreen();
                return;
            }

            bool isMax = WindowState == FormWindowState.Maximized || (IsHandleCreated && NativeMethods.IsZoomed(Handle));
            if (isMax)
            {
                Rectangle targetRestore = _trackedNormalBounds;
                WindowState = FormWindowState.Normal;
                if (IsHandleCreated && targetRestore.Width >= MinimumSize.Width && targetRestore.Height >= MinimumSize.Height)
                {
                    NativeMethods.SetWindowPos(
                        Handle,
                        IntPtr.Zero,
                        targetRestore.X,
                        targetRestore.Y,
                        targetRestore.Width,
                        targetRestore.Height,
                        NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                    _trackedNormalBounds = targetRestore;
                }
            }
            else
            {
                if (WindowState == FormWindowState.Normal && Width >= MinimumSize.Width && Height >= MinimumSize.Height)
                {
                    _trackedNormalBounds = Bounds;
                }
                WindowState = FormWindowState.Maximized;
            }

            ApplyChromeMode();
            UpdateChromeState();
            _activeRdp?.ScheduleResizeSync(userInitiated: true);
        }

        private void ToggleFullscreen()
        {
            if (!_isFullscreen)
            {
                _restoreWindowState = WindowState;
                _restoreBounds = WindowState == FormWindowState.Normal ? Bounds : _trackedNormalBounds;
                _isFullscreen = true;
                WindowState = FormWindowState.Normal;
                ApplyWindowFrameAttributes();
                ApplyChromeMode();
                Bounds = Screen.FromControl(this).Bounds;
            }
            else
            {
                _isFullscreen = false;
                ApplyWindowFrameAttributes();
                ApplyChromeMode();
                if (_restoreBounds.Width >= MinimumSize.Width && _restoreBounds.Height >= MinimumSize.Height)
                {
                    Bounds = _restoreBounds;
                }
                WindowState = _restoreWindowState;
            }

            UpdateChromeState();
            SyncOverlays();
            _activeRdp?.ScheduleResizeSync(userInitiated: true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!_isFullscreen && WindowState == FormWindowState.Normal && ClientSize.Width > 1 && ClientSize.Height > 1)
            {
                using (var pen = new Pen(Theme.Border, 1f))
                {
                    e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
                }
            }
        }

        private void SyncOverlays()
        {
            if (_overlay != null && _overlay.Visible)
            {
                _overlay.SyncBoundsToHost();
            }
            else if (_pill != null && !_pill.Suppressed)
            {
                _pill.SyncToHost();
            }
        }

        private void Backdrop_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && !_isFullscreen)
            {
                NativeMethods.ReleaseCapture();
                NativeMethods.SendMessage(Handle, NativeMethods.WM_NCLBUTTONDOWN, (IntPtr)NativeMethods.HTCAPTION, IntPtr.Zero);
            }
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (_isFullscreen)
            {
                _config.WindowX = _restoreBounds.X;
                _config.WindowY = _restoreBounds.Y;
                _config.WindowWidth = _restoreBounds.Width;
                _config.WindowHeight = _restoreBounds.Height;
                _config.WindowMaximized = _restoreWindowState == FormWindowState.Maximized;
            }
            else
            {
                var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                _config.WindowX = b.X;
                _config.WindowY = b.Y;
                _config.WindowWidth = b.Width;
                _config.WindowHeight = b.Height;
                _config.WindowMaximized = WindowState == FormWindowState.Maximized;
            }
            _config.OpenTabs = _tabOrder.Where(id => _sessions.ContainsKey(id) &&
                _sessions[id].ConnectionState != RdpConnectionState.Disconnected).ToList();
            ConfigStore.Save(_config);
            DisconnectAllSessions();
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_WINDOWPOSCHANGED = 0x0047;
            if (m.Msg == WM_WINDOWPOSCHANGED && _lastAppliedWindowState == FormWindowState.Minimized &&
                !_restoringWindow && !NativeMethods.IsIconic(Handle))
            {
                _restoringWindow = true;
                try { base.WndProc(ref m); }
                finally { _restoringWindow = false; }
                return;
            }

            if (m.Msg == NativeMethods.WM_SILENTRDP_ACTIVATE && NativeMethods.WM_SILENTRDP_ACTIVATE != 0)
            {
                if (WindowState == FormWindowState.Minimized)
                {
                    NativeMethods.ShowWindow(Handle, NativeMethods.SW_RESTORE);
                }
                Show();
                Activate();
                NativeMethods.SetForegroundWindow(Handle);
                m.Result = IntPtr.Zero;
                return;
            }

            if (m.Msg == NativeMethods.WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
            {
                // Window has no WS_CAPTION; returning 0 makes the entire window client area with zero OS titlebar.
                m.Result = IntPtr.Zero;
                return;
            }

            if (m.Msg == NativeMethods.WM_NCPAINT)
            {
                // Suppress legacy Windows 95 GDI non-client border & [_][□][X] button painting completely.
                m.Result = IntPtr.Zero;
                return;
            }

            if (m.Msg == NativeMethods.WM_NCACTIVATE)
            {
                if (NativeMethods.IsIconic(Handle))
                {
                    base.WndProc(ref m);
                    return;
                }
                // Allow activation state transition without invoking DefWindowProc's legacy caption painter.
                m.Result = new IntPtr(1);
                return;
            }

            if (m.Msg == NativeMethods.WM_SETTEXT || m.Msg == NativeMethods.WM_SETICON)
            {
                // Chromium ScopedRedrawLock pattern: DefWindowProc(WM_SETTEXT/WM_SETICON) bypasses WM_NCPAINT
                // and paints legacy Win95 caption chrome directly onto the window DC unless WS_VISIBLE is cleared briefly.
                int style = IsHandleCreated ? NativeMethods.GetWindowLong(Handle, NativeMethods.GWL_STYLE) : 0;
                bool wasVisible = (style & NativeMethods.WS_VISIBLE) != 0;
                if (wasVisible)
                {
                    NativeMethods.SetWindowLong(Handle, NativeMethods.GWL_STYLE, style & ~NativeMethods.WS_VISIBLE);
                }
                try
                {
                    base.WndProc(ref m);
                }
                finally
                {
                    if (wasVisible)
                    {
                        NativeMethods.SetWindowLong(Handle, NativeMethods.GWL_STYLE, style);
                    }
                }
                return;
            }

            if (m.Msg == NativeMethods.WM_GETMINMAXINFO && !_isFullscreen && m.LParam != IntPtr.Zero)
            {
                var mmi = (NativeMethods.MINMAXINFO)Marshal.PtrToStructure(m.LParam, typeof(NativeMethods.MINMAXINFO));
                IntPtr hMon = NativeMethods.MonitorFromWindow(Handle, NativeMethods.MONITOR_DEFAULTTONEAREST);
                if (hMon != IntPtr.Zero)
                {
                    var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFO)) };
                    if (NativeMethods.GetMonitorInfo(hMon, ref mi))
                    {
                        bool autoHide = mi.rcWork.Left == mi.rcMonitor.Left &&
                                        mi.rcWork.Top == mi.rcMonitor.Top &&
                                        mi.rcWork.Right == mi.rcMonitor.Right &&
                                        mi.rcWork.Bottom == mi.rcMonitor.Bottom;
                        mmi.ptMaxPosition.X = mi.rcWork.Left - mi.rcMonitor.Left;
                        mmi.ptMaxPosition.Y = mi.rcWork.Top - mi.rcMonitor.Top;
                        mmi.ptMaxSize.X = mi.rcWork.Right - mi.rcWork.Left;
                        mmi.ptMaxSize.Y = (mi.rcWork.Bottom - mi.rcWork.Top) - (autoHide ? 1 : 0);
                        mmi.ptMinTrackSize.X = MinimumSize.Width;
                        mmi.ptMinTrackSize.Y = MinimumSize.Height;
                        Marshal.StructureToPtr(mmi, m.LParam, true);
                        m.Result = IntPtr.Zero;
                        return;
                    }
                }
            }

            if (m.Msg == NativeMethods.WM_DWMCOMPOSITIONCHANGED)
            {
                base.WndProc(ref m);
                ApplyWindowFrameAttributes();
                ApplyChromeMode();
                return;
            }

            if (m.Msg == NativeMethods.WM_DPICHANGED)
            {
                uint newDpi = (uint)((long)m.WParam & 0xFFFF);
                if (m.LParam != IntPtr.Zero && !_isFullscreen)
                {
                    var suggested = (NativeMethods.RECT)Marshal.PtrToStructure(m.LParam, typeof(NativeMethods.RECT));
                    Bounds = Rectangle.FromLTRB(suggested.Left, suggested.Top, suggested.Right, suggested.Bottom);
                }
                _titleBar?.ApplyDpi(newDpi >= 96 ? newDpi : NativeMethods.GetWindowDpiSafe(Handle));
                ApplyChromeMode();
                SyncOverlays();
                _activeRdp?.ScheduleResizeSync(userInitiated: false);
                m.Result = IntPtr.Zero;
                return;
            }

            if (m.Msg == NativeMethods.WM_NCHITTEST && !_isFullscreen)
            {
                int screenX = unchecked((short)((long)m.LParam & 0xFFFF));
                int screenY = unchecked((short)(((long)m.LParam >> 16) & 0xFFFF));
                Point pt = PointToClient(new Point(screenX, screenY));
                bool zoomed = NativeMethods.IsZoomed(Handle);

                if (!zoomed)
                {
                    bool top = pt.Y <= ResizeEdgeGrip;
                    bool bottom = pt.Y >= ClientSize.Height - ResizeEdgeGrip;
                    bool left = pt.X <= ResizeEdgeGrip;
                    bool right = pt.X >= ClientSize.Width - ResizeEdgeGrip;

                    if (top && pt.X <= CornerResizeGrip) { m.Result = (IntPtr)NativeMethods.HTTOPLEFT; return; }
                    if (top && pt.X >= ClientSize.Width - CornerResizeGrip) { m.Result = (IntPtr)NativeMethods.HTTOPRIGHT; return; }
                    if (bottom && pt.X <= CornerResizeGrip) { m.Result = (IntPtr)NativeMethods.HTBOTTOMLEFT; return; }
                    if (bottom && pt.X >= ClientSize.Width - CornerResizeGrip) { m.Result = (IntPtr)NativeMethods.HTBOTTOMRIGHT; return; }
                    if (top) { m.Result = (IntPtr)NativeMethods.HTTOP; return; }
                    if (left) { m.Result = (IntPtr)NativeMethods.HTLEFT; return; }
                    if (right) { m.Result = (IntPtr)NativeMethods.HTRIGHT; return; }
                    if (bottom) { m.Result = (IntPtr)NativeMethods.HTBOTTOM; return; }
                }

                // Entire empty middle of the integrated titlebar acts as native HTCAPTION (drag, double-click, Aero Snap)
                int barHeight = _titleBar != null ? _titleBar.CurrentBarHeight : TitleBarPanel.BarHeight;
                if (_titleBar != null && _titleBar.Visible && pt.Y < barHeight)
                {
                    m.Result = (IntPtr)NativeMethods.HTCAPTION;
                    return;
                }

                m.Result = (IntPtr)NativeMethods.HTCLIENT;
                return;
            }

            base.WndProc(ref m);
        }
    }
}
