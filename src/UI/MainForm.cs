using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using SilentRDP.Models;
using SilentRDP.Rdp;
using SilentRDP.Updater;

namespace SilentRDP.UI
{
    public sealed class MainForm : Form
    {
        private const int ResizeEdgeGrip = 6;
        private const int CornerResizeGrip = 14;

        private readonly AppConfig _config;
        private readonly TitleBarPanel _titleBar;
        private readonly Panel _viewportPanel;
        private readonly RdpHostControl _rdp;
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

        public MainForm()
        {
            _config = ConfigStore.Load();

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

            // Compact 30px integrated top titlebar (used in windowed mode; entire middle drags natively!)
            _titleBar = new TitleBarPanel();
            _titleBar.ScaleModeSelected += OnScaleModeSelected;
            _titleBar.ProfileQuickSelected += ConnectToProfile;
            _titleBar.ReconnectClicked += () =>
            {
                if (_currentProfile != null) ConnectToProfile(_currentProfile);
                else OpenProfilesOverlay();
            };
            _titleBar.UpdateClicked += TriggerAvailableUpdate;
            _titleBar.SettingsClicked += OpenProfilesOverlay;
            _titleBar.HideBarClicked += () =>
            {
                _config.AutoHideTitleBar = true;
                ConfigStore.Save(_config);
                ApplyChromeMode();
                _rdp.ScheduleResizeSync();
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
                if (target != null) ConnectToProfile(target);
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

            // Native Windows RDP ActiveX control isolated inside _viewportPanel so mstscax.dll's
            // IOleInPlaceSite::OnPosRectChange can NEVER shift its HWND over _titleBar (Y = 0..30)!
            _viewportPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.BgWindow,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };

            _rdp = new RdpHostControl();
            ((System.ComponentModel.ISupportInitialize)_rdp).BeginInit();
            _rdp.Dock = DockStyle.Fill;
            _rdp.Visible = true;
            _rdp.StateChanged += Rdp_StateChanged;

            _viewportPanel.Controls.Add(_rdp);
            _viewportPanel.Controls.Add(_statusBackdrop);

            // WinForms lays out docked controls from highest Controls index down to 0:
            // _titleBar (index 1, DockStyle.Top) claims top 30px first; _viewportPanel (index 0, DockStyle.Fill) gets the rest.
            Controls.Add(_viewportPanel);
            Controls.Add(_titleBar);
            ((System.ComponentModel.ISupportInitialize)_rdp).EndInit();
            _statusBackdrop.BringToFront();

            Load += MainForm_Load;
            Shown += MainForm_Shown;
            Activated += (s, e) =>
            {
                if (_titleBar.Visible) _titleBar.Invalidate(true);
                if (WindowState != FormWindowState.Minimized && _rdp.Visible && _rdp.IsHandleCreated)
                {
                    NativeMethods.ForceRedrawTree(_rdp.Handle);
                }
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
                        return;
                    }

                    bool restoredFromMinimized = prevState == FormWindowState.Minimized;

                    if (restoredFromMinimized && WindowState == FormWindowState.Normal && !_isFullscreen &&
                        IsHandleCreated && _trackedNormalBounds.Width >= MinimumSize.Width && _trackedNormalBounds.Height >= MinimumSize.Height)
                    {
                        Rectangle targetRestore = _trackedNormalBounds;
                        BeginInvoke(new Action(() =>
                        {
                            if (!IsDisposed && IsHandleCreated && !_isFullscreen && WindowState == FormWindowState.Normal)
                            {
                                NativeMethods.SetWindowPos(
                                    Handle,
                                    IntPtr.Zero,
                                    targetRestore.X,
                                    targetRestore.Y,
                                    targetRestore.Width,
                                    targetRestore.Height,
                                    NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_FRAMECHANGED);
                                _trackedNormalBounds = targetRestore;
                            }
                        }));
                    }

                    ApplyChromeMode();

                    if (restoredFromMinimized)
                    {
                        ApplyWindowFrameAttributes();
                        _rdp.WakeAndRefreshDisplay();
                        if (_rdp.ConnectionState == RdpConnectionState.Connected && (_overlay == null || !_overlay.Visible))
                        {
                            _rdp.Focus();
                        }
                    }
                    else if (WindowState == FormWindowState.Maximized || prevState == FormWindowState.Maximized)
                    {
                        ApplyWindowFrameAttributes();
                        _rdp.WakeAndRefreshDisplay();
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
            ResizeEnd += (s, e) => _rdp.ScheduleResizeSync(userInitiated: true);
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
            _pill.ProfileQuickSelected += ConnectToProfile;
            _pill.ReconnectClicked += () =>
            {
                if (_currentProfile != null) ConnectToProfile(_currentProfile);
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
                    _rdp.ScheduleResizeSync();
                }
            };
            _pill.FullscreenToggled += ToggleFullscreen;
            _pill.MinimizeClicked += MinimizeWindowNative;
            _pill.CloseClicked += () => Close();

            _overlay = new ProfilesOverlayForm(this, _config);
            _overlay.ConnectRequested += ConnectToProfile;
            _overlay.ConfigChanged += SyncProfileLists;
            _overlay.InstallUpdateRequested += BeginSelfUpdate;
            _overlay.VisibleChanged += (s, ev) => ApplyChromeMode();

            ApplyChromeMode();
        }

        private void MainForm_Shown(object sender, EventArgs e)
        {
            SyncProfileLists();
            ApplyChromeMode();

            var initial = _config.GetLastOrFirstProfile();
            if (initial != null && _config.AutoConnectOnStartup)
            {
                ConnectToProfile(initial);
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

        private void SyncProfileLists()
        {
            string activeId = _currentProfile?.Id ?? _config.LastProfileId;
            _titleBar?.SetProfiles(_config.Profiles, activeId);
            _pill?.SetProfiles(_config.Profiles, activeId);
        }

        private void UpdateChromeState()
        {
            string title = _currentProfile?.DisplayTitle ?? "Нет подключения";
            ScaleMode mode = _currentProfile != null ? _currentProfile.GetScaleMode() : _rdp.ScaleMode;
            _titleBar?.UpdateState(_rdp.ConnectionState, title, mode, WindowState == FormWindowState.Maximized);
            _pill?.UpdateState(_rdp.ConnectionState, title, mode, _isFullscreen);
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
                _rdp.DisconnectSafe();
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

        private void ConnectToProfile(RdpProfile profile)
        {
            if (profile == null) return;

            _currentProfile = profile;
            _config.LastProfileId = profile.Id;
            ConfigStore.Save(_config);

            SyncProfileLists();
            Text = $"SilentRDP — {profile.DisplayTitle}";
            _titleBar.UpdateState(RdpConnectionState.Connecting, profile.DisplayTitle, profile.GetScaleMode(), WindowState == FormWindowState.Maximized);
            _pill.UpdateState(RdpConnectionState.Connecting, profile.DisplayTitle, profile.GetScaleMode(), _isFullscreen);

            _rdp.Visible = true;
            if (!_rdp.IsHandleCreated)
            {
                _rdp.CreateControl();
            }
            _rdp.ConnectProfile(profile);
        }

        private void OnScaleModeSelected(ScaleMode mode)
        {
            _rdp.SetScaleMode(mode);
            if (_currentProfile != null)
            {
                _currentProfile.SetScaleMode(mode);
                ConfigStore.Save(_config);
            }
            UpdateChromeState();
        }

        private void Rdp_StateChanged(RdpConnectionState state, string message)
        {
            bool showRdp = state == RdpConnectionState.Connecting ||
                           state == RdpConnectionState.Connected ||
                           state == RdpConnectionState.Reconnecting;
            _rdp.Visible = showRdp;
            _statusBackdrop.Visible = !showRdp;
            if (!showRdp) _statusBackdrop.BringToFront();

            _lblStatusTitle.Text = _currentProfile != null ? _currentProfile.DisplayTitle : "SilentRDP";
            _lblStatusDetail.Text = message ?? "";
            _btnQuickConnect.Enabled = state != RdpConnectionState.Connecting;

            UpdateChromeState();
            ApplyChromeMode();

            if (state == RdpConnectionState.Connected)
            {
                _rdp.Focus();
            }
        }

        private void OpenProfilesOverlay()
        {
            _overlay?.OpenForHost(_currentProfile?.Id);
        }

        private void MinimizeWindowNative()
        {
            if (_isFullscreen)
            {
                ToggleFullscreen();
            }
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
            _rdp.ScheduleResizeSync(userInitiated: true);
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
            _rdp.ScheduleResizeSync(userInitiated: true);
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
            ConfigStore.Save(_config);
            _rdp.DisconnectSafe();
        }

        protected override void WndProc(ref Message m)
        {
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
                _rdp?.ScheduleResizeSync(userInitiated: false);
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
