using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using SilentRDP.Models;
using SilentRDP.Rdp;

namespace SilentRDP.UI
{
    public sealed class FloatingPillForm : Form
    {
        private readonly Form _hostForm;
        private readonly Timer _hoverTimer;
        private readonly ToolTip _toolTip;
        private readonly ContextMenuStrip _profileMenu;

        private bool _expanded = true;
        private bool _pinned;
        private bool _menuOpen;
        private DateTime _lastHoverUtc = DateTime.UtcNow;

        private RdpConnectionState _state = RdpConnectionState.Disconnected;
        private ScaleMode _scaleMode = ScaleMode.AutoRes;
        private string _profileTitle = "Нет подключения";
        private bool _isFullscreen;

        private readonly ModernButton _btnProfile;
        private readonly ModernButton _btnSmart;
        private readonly ModernButton _btnAutoRes;
        private readonly Label _lblClipboard;
        private readonly ModernButton _btnReconnect, _btnPower;
        private readonly ModernButton _btnUpdate;
        private readonly ModernButton _btnSettings;
        private readonly ModernButton _btnPin;
        private readonly ModernButton _btnFullscreen;
        private readonly ModernButton _btnMinimize;
        private readonly ModernButton _btnClose;

        private bool _hasUpdate;

        private const int ExpandedHeight = 36;
        private const int CollapsedWidth = 94;
        private const int CollapsedHeight = 7;

        public event Action<ScaleMode> ScaleModeSelected;
        public event Action<RdpProfile> ProfileQuickSelected;
        public event Action DisconnectActiveClicked;
        public event Action<Control> PowerClicked;
        public event Action ReconnectClicked;
        public event Action UpdateClicked;
        public event Action SettingsClicked;
        public event Action<bool> PinToggled;
        public event Action FullscreenToggled;
        public event Action MinimizeClicked;
        public event Action CloseClicked;

        private List<RdpProfile> _profiles = new List<RdpProfile>();
        private HashSet<string> _liveProfileIds = new HashSet<string>();
        private string _activeProfileId = "";
        public bool Suppressed { get; set; }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation => true;

        public FloatingPillForm(Form hostForm, bool initialPinned)
        {
            _hostForm = hostForm;
            _pinned = initialPinned;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.BgSurface;
            DoubleBuffered = true;
            Opacity = 0.96;

            _toolTip = new ToolTip { InitialDelay = 250, AutoPopDelay = 4000 };

            _profileMenu = new ContextMenuStrip
            {
                Renderer = new DarkContextMenuRenderer(),
                ShowImageMargin = false,
                Font = Theme.FontRegular(9f)
            };
            _profileMenu.Opening += (s, e) => { _menuOpen = true; };
            _profileMenu.Closed += (s, e) => { _menuOpen = false; _lastHoverUtc = DateTime.UtcNow; };

            _btnProfile = CreatePillBtn("Выбрать ПК ▾", 142, Theme.BgSurface, Theme.BgHover, false);
            _btnProfile.Font = Theme.FontMedium(8.8f);
            _btnProfile.Click += (s, e) => ShowProfileMenu();

            _btnSmart = CreatePillBtn("Smart", 52, Theme.BgInput, Theme.BgHover, false);
            _btnSmart.Font = Theme.FontMedium(8.2f);
            _btnSmart.Click += (s, e) => ScaleModeSelected?.Invoke(ScaleMode.SmartScale);

            _btnAutoRes = CreatePillBtn("Auto-Res", 64, Theme.Primary, Theme.PrimaryHover, false);
            _btnAutoRes.Font = Theme.FontMedium(8.2f);
            _btnAutoRes.Click += (s, e) => ScaleModeSelected?.Invoke(ScaleMode.AutoRes);

            _lblClipboard = new Label
            {
                Text = "📋",
                AutoSize = false,
                Size = new Size(24, 24),
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Theme.Success,
                BackColor = Color.Transparent,
                Font = Theme.FontRegular(9.5f),
                Cursor = Cursors.Default
            };
            _toolTip.SetToolTip(_lblClipboard, "Проброс: только буфер обмена (звук и диски отключены)");

            _btnPower = CreateIconBtn("⏻", "Питание удалённого компьютера");
            _btnPower.Click += (s, e) => PowerClicked?.Invoke(_btnPower);
            _btnReconnect = CreateIconBtn("↻", "Переподключить");
            _btnReconnect.Click += (s, e) => ReconnectClicked?.Invoke();

            _btnUpdate = CreatePillBtn("⬆", 66, Theme.Success, Color.FromArgb(22, 163, 74), false);
            _btnUpdate.ForeColor = Color.FromArgb(10, 15, 23);
            _btnUpdate.Font = Theme.FontBold(8.2f);
            _btnUpdate.Visible = false;
            _btnUpdate.Click += (s, e) => UpdateClicked?.Invoke();

            _btnSettings = CreateIconBtn("⚙", "Компьютеры и настройки");
            _btnSettings.Click += (s, e) => SettingsClicked?.Invoke();

            _btnPin = CreateIconBtn("📌", "Вернуть верхнюю шапку / закрепить панель");
            _btnPin.Click += (s, e) =>
            {
                if (_isFullscreen)
                {
                    _pinned = !_pinned;
                    UpdatePinVisual();
                    PinToggled?.Invoke(_pinned);
                }
                else
                {
                    PinToggled?.Invoke(true);
                }
            };

            _btnFullscreen = CreateIconBtn("⛶", "Во весь экран / обычное окно");
            _btnFullscreen.Click += (s, e) => FullscreenToggled?.Invoke();

            _btnMinimize = CreateIconBtn("—", "Свернуть");
            _btnMinimize.Click += (s, e) => MinimizeClicked?.Invoke();

            _btnClose = CreateIconBtn("✕", "Закрыть");
            _btnClose.HoverColor = Theme.Danger;
            _btnClose.Click += (s, e) => CloseClicked?.Invoke();

            Controls.AddRange(new Control[]
            {
                _btnProfile, _btnSmart, _btnAutoRes, _lblClipboard,
                _btnPower, _btnReconnect, _btnUpdate, _btnSettings, _btnPin, _btnFullscreen, _btnMinimize, _btnClose
            });

            _toolTip.SetToolTip(_btnSmart, "Smart Scale — плавное растягивание картинки под окно");
            _toolTip.SetToolTip(_btnAutoRes, "Auto-Res — автосмена разрешения удалённого ПК при ресайзе");
            _toolTip.SetToolTip(_btnProfile, "Переключить компьютер или добавить новый");

            MouseDown += HandleDragMouseDown;
            DoubleClick += (s, e) => FullscreenToggled?.Invoke();

            LayoutControls();
            UpdateScaleButtons();
            UpdatePinVisual();

            _hoverTimer = new Timer { Interval = 65 };
            _hoverTimer.Tick += HoverTimer_Tick;
            _hoverTimer.Start();
        }

        private ModernButton CreatePillBtn(string text, int width, Color normal, Color hover, bool border)
        {
            return new ModernButton
            {
                Text = text,
                Size = new Size(width, 24),
                NormalColor = normal,
                HoverColor = hover,
                DrawBorder = border,
                CornerRadius = 11
            };
        }

        private ModernButton CreateIconBtn(string text, string tooltip)
        {
            var btn = new ModernButton
            {
                Text = text,
                Size = new Size(26, 24),
                NormalColor = Theme.BgSurface,
                HoverColor = Theme.BgHover,
                DrawBorder = false,
                CornerRadius = 11,
                Font = Theme.FontRegular(9.2f)
            };
            _toolTip.SetToolTip(btn, tooltip);
            return btn;
        }

        internal void PowerMenuOpen(bool open)
        {
            _menuOpen = open;
            _lastHoverUtc = DateTime.UtcNow;
        }

        private void LayoutControls()
        {
            int x = 44; // Room for status dot + explicit drag grip (⋮⋮)
            const int y = 6;

            _btnProfile.Location = new Point(x, y);
            x += _btnProfile.Width + 6;

            _btnSmart.Location = new Point(x, y);
            x += _btnSmart.Width + 2;

            _btnAutoRes.Location = new Point(x, y);
            x += _btnAutoRes.Width + 6;

            _lblClipboard.Location = new Point(x, y);
            x += _lblClipboard.Width + 4;

            _btnPower.Location = new Point(x, y); x += 27;
            _btnReconnect.Location = new Point(x, y); x += 27;
            if (_hasUpdate)
            {
                _btnUpdate.Location = new Point(x, y);
                x += _btnUpdate.Width + 4;
            }
            _btnSettings.Location = new Point(x, y); x += 27;
            _btnPin.Location = new Point(x, y); x += 27;
            _btnFullscreen.Location = new Point(x, y); x += 29;
            _btnMinimize.Location = new Point(x, y); x += 27;
            _btnClose.Location = new Point(x, y); x += 34;

            Tag = x; // Expanded width
        }

        public void SetUpdateAvailable(string version)
        {
            _hasUpdate = !string.IsNullOrWhiteSpace(version);
            if (_hasUpdate)
            {
                _btnUpdate.Text = "⬆ " + version;
                _toolTip.SetToolTip(_btnUpdate, $"Доступно обновление SilentRDP v{version} — нажмите для установки");
            }
            LayoutControls();
            SyncToHost();
        }

        public void UpdateState(RdpConnectionState state, string profileTitle, ScaleMode scaleMode, bool isFullscreen)
        {
            _state = state;
            _profileTitle = string.IsNullOrWhiteSpace(profileTitle) ? "Нет подключения" : profileTitle;
            _scaleMode = scaleMode;
            _isFullscreen = isFullscreen;

            _btnProfile.Text = _profileTitle + " ▾";
            _btnFullscreen.Text = _isFullscreen ? "❐" : "⛶";
            UpdateScaleButtons();

            if (_state != RdpConnectionState.Connected)
            {
                SetExpanded(true);
            }

            Invalidate();
        }

        public void SetProfiles(List<RdpProfile> profiles, string activeProfileId, HashSet<string> liveProfileIds = null)
        {
            _profiles = profiles ?? new List<RdpProfile>();
            _activeProfileId = activeProfileId ?? "";
            _liveProfileIds = liveProfileIds ?? new HashSet<string>();
        }

        private void UpdateScaleButtons()
        {
            bool isSmart = _scaleMode == ScaleMode.SmartScale;
            _btnSmart.NormalColor = isSmart ? Theme.Primary : Theme.BgInput;
            _btnSmart.HoverColor = isSmart ? Theme.PrimaryHover : Theme.BgHover;
            _btnSmart.ForeColor = isSmart ? Color.White : Theme.TextSecondary;

            _btnAutoRes.NormalColor = !isSmart ? Theme.Primary : Theme.BgInput;
            _btnAutoRes.HoverColor = !isSmart ? Theme.PrimaryHover : Theme.BgHover;
            _btnAutoRes.ForeColor = !isSmart ? Color.White : Theme.TextSecondary;

            _btnSmart.Invalidate();
            _btnAutoRes.Invalidate();
        }

        private void UpdatePinVisual()
        {
            _btnPin.NormalColor = _pinned ? Theme.BgHover : Theme.BgSurface;
            _btnPin.ForeColor = _pinned ? Theme.Primary : Theme.TextSecondary;
            _btnPin.Invalidate();
        }

        private void ShowProfileMenu()
        {
            _profileMenu.Items.Clear();

            if (_profiles.Count > 0)
            {
                foreach (var p in _profiles)
                {
                    var profile = p;
                    bool isActive = profile.Id == _activeProfileId;
                    bool isLive = _liveProfileIds.Contains(profile.Id);
                    string prefix = isActive ? "● " : (isLive ? "◉ " : "   ");
                    string suffix = (!isActive && isLive) ? "  • в фоне" : "";
                    var item = new ToolStripMenuItem($"{prefix}{profile.DisplayTitle}  ({profile.EndpointText}){suffix}");
                    item.Click += (s, e) => ProfileQuickSelected?.Invoke(profile);
                    _profileMenu.Items.Add(item);
                }
                _profileMenu.Items.Add(new ToolStripSeparator());
            }

            if (!string.IsNullOrEmpty(_activeProfileId) && _liveProfileIds.Contains(_activeProfileId))
            {
                var disc = new ToolStripMenuItem("✕  Отключить текущую сессию");
                disc.Click += (s, e) => DisconnectActiveClicked?.Invoke();
                _profileMenu.Items.Add(disc);
            }

            var manage = new ToolStripMenuItem("⚙  Добавить / настроить компьютеры...");
            manage.Click += (s, e) => SettingsClicked?.Invoke();
            _profileMenu.Items.Add(manage);

            _profileMenu.Show(_btnProfile, new Point(0, _btnProfile.Height + 4));
        }

        public void SyncToHost()
        {
            if (_hostForm == null || _hostForm.IsDisposed) return;

            if (Suppressed || !_hostForm.Visible || _hostForm.WindowState == FormWindowState.Minimized)
            {
                if (Visible) Hide();
                return;
            }

            Point clientOrigin = _hostForm.PointToScreen(Point.Empty);
            Size clientSize = _hostForm.ClientSize;

            int expandedW = (int)Tag;
            int w = _expanded ? Math.Min(expandedW, Math.Max(260, clientSize.Width - 24)) : CollapsedWidth;
            int h = _expanded ? ExpandedHeight : CollapsedHeight;
            int left = clientOrigin.X + (clientSize.Width - w) / 2;
            int top = clientOrigin.Y + (_expanded ? 6 : 2);

            if (Bounds.X != left || Bounds.Y != top || Bounds.Width != w || Bounds.Height != h)
            {
                Bounds = new Rectangle(left, top, w, h);
                UpdateRoundedRegion();
            }

            foreach (Control c in Controls)
            {
                if (c == _btnUpdate)
                    c.Visible = _expanded && _hasUpdate;
                else
                    c.Visible = _expanded;
            }

            if (!Visible)
            {
                Show(_hostForm);
            }
            Invalidate();
        }

        private void SetExpanded(bool expand)
        {
            if (_expanded == expand) return;
            _expanded = expand;
            Opacity = _expanded ? 0.96 : 0.72;
            SyncToHost();
        }

        private void HoverTimer_Tick(object sender, EventArgs e)
        {
            if (Suppressed || _hostForm == null || _hostForm.IsDisposed || !_hostForm.Visible || _hostForm.WindowState == FormWindowState.Minimized)
            {
                return;
            }

            // Keep pill visible when pinned, disconnected, connecting, or menu is open
            if (_pinned || _menuOpen || _state != RdpConnectionState.Connected)
            {
                SetExpanded(true);
                return;
            }

            Point pt = Cursor.Position;
            Point clientOrigin = _hostForm.PointToScreen(Point.Empty);
            Size clientSize = _hostForm.ClientSize;
            int hostCenterX = clientOrigin.X + clientSize.Width / 2;
            int triggerHalfW = Math.Max(140, ((int)Tag) / 2);

            bool inTopTrigger = pt.X >= hostCenterX - triggerHalfW &&
                                pt.X <= hostCenterX + triggerHalfW &&
                                pt.Y >= clientOrigin.Y - 2 &&
                                pt.Y <= clientOrigin.Y + 20;

            var expandedZone = Rectangle.Inflate(Bounds, 16, 14);
            bool inExpandedZone = _expanded && expandedZone.Contains(pt);

            if (inTopTrigger || inExpandedZone)
            {
                _lastHoverUtc = DateTime.UtcNow;
                SetExpanded(true);
            }
            else if (_expanded && (DateTime.UtcNow - _lastHoverUtc).TotalMilliseconds > 360)
            {
                SetExpanded(false);
            }
        }

        private void HandleDragMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;

            if (!_expanded)
            {
                _lastHoverUtc = DateTime.UtcNow;
                SetExpanded(true);
                return;
            }

            if (!_isFullscreen && _hostForm != null && _hostForm.WindowState == FormWindowState.Normal)
            {
                NativeMethods.ReleaseCapture();
                NativeMethods.SendMessage(_hostForm.Handle, NativeMethods.WM_NCLBUTTONDOWN, (IntPtr)NativeMethods.HTCAPTION, IntPtr.Zero);
            }
        }

        private void UpdateRoundedRegion()
        {
            int radius = _expanded ? 18 : 6;
            IntPtr hrgn = NativeMethods.CreateRoundRectRgn(0, 0, Width + 1, Height + 1, radius * 2, radius * 2);
            try
            {
                Region = Region.FromHrgn(hrgn);
            }
            finally
            {
                NativeMethods.DeleteObject(hrgn);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color dotColor = _state == RdpConnectionState.Connected
                ? Theme.Success
                : (_state == RdpConnectionState.Connecting || _state == RdpConnectionState.Reconnecting
                    ? Theme.Warning
                    : Theme.TextMuted);

            if (!_expanded)
            {
                using (var bg = new SolidBrush(Color.FromArgb(40, 50, 72)))
                using (var path = Theme.CreateRoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), 3))
                {
                    g.FillPath(bg, path);
                }
                using (var dot = new SolidBrush(dotColor))
                {
                    g.FillEllipse(dot, Width / 2 - 3, 1, 5, 5);
                }
                return;
            }

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.CreateRoundedRect(rect, 17))
            using (var bg = new SolidBrush(Theme.BgSurface))
            using (var pen = new Pen(Theme.Border, 1f))
            {
                g.FillPath(bg, path);
                g.DrawPath(pen, path);
            }

            // Status dot + subtle drag grip dots on the left
            using (var dot = new SolidBrush(dotColor))
            {
                g.FillEllipse(dot, 12, Height / 2 - 4, 8, 8);
            }
            using (var grip = new SolidBrush(Theme.TextMuted))
            {
                for (int row = 0; row < 3; row++)
                {
                    int gy = 11 + row * 6;
                    g.FillEllipse(grip, 27, gy, 2, 2);
                    g.FillEllipse(grip, 33, gy, 2, 2);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _hoverTimer.Stop();
                _hoverTimer.Dispose();
                _toolTip.Dispose();
                _profileMenu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
