using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using SilentRDP.Models;
using SilentRDP.Rdp;

namespace SilentRDP.UI
{
    public sealed class TitleBarPanel : Panel
    {
        public const int BarHeight = 30;
        private const int HTTRANSPARENT = -1;

        private float _dpiScale = 1f;
        public int CurrentBarHeight => ScalePx(BarHeight);

        private readonly ToolTip _toolTip;
        private readonly ContextMenuStrip _profileMenu;

        private readonly ModernButton _btnProfile;
        private readonly ModernButton _btnSmart;
        private readonly ModernButton _btnAutoRes;
        private readonly Label _lblClipboard;
        private readonly ModernButton _btnUpdate;
        private readonly ModernButton _btnReconnect;
        private readonly ModernButton _btnSettings;
        private readonly ModernButton _btnHideBar;
        private readonly ModernButton _btnFullscreen;
        private readonly ModernButton _btnMinimize;
        private readonly ModernButton _btnMaximize;
        private readonly ModernButton _btnClose;

        private RdpConnectionState _state = RdpConnectionState.Disconnected;
        private ScaleMode _scaleMode = ScaleMode.AutoRes;
        private bool _hasUpdate;
        private bool _isMaximized;
        private List<RdpProfile> _profiles = new List<RdpProfile>();
        private HashSet<string> _liveProfileIds = new HashSet<string>();
        private string _activeProfileId = "";

        public event Action<ScaleMode> ScaleModeSelected;
        public event Action<RdpProfile> ProfileQuickSelected;
        public event Action DisconnectActiveClicked;
        public event Action ReconnectClicked;
        public event Action UpdateClicked;
        public event Action SettingsClicked;
        public event Action HideBarClicked;
        public event Action FullscreenToggled;
        public event Action MinimizeClicked;
        public event Action MaximizeToggled;
        public event Action CloseClicked;

        public TitleBarPanel()
        {
            Height = BarHeight;
            MinimumSize = new Size(0, BarHeight);
            Dock = DockStyle.Top;
            BackColor = Theme.BgSurface;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;

            _toolTip = new ToolTip { InitialDelay = 250, AutoPopDelay = 4000 };
            _profileMenu = new ContextMenuStrip
            {
                Renderer = new DarkContextMenuRenderer(),
                ShowImageMargin = false,
                Font = Theme.FontRegular(9f)
            };

            _btnProfile = new ModernButton
            {
                Text = "Выбрать ПК ▾",
                Size = new Size(156, 22),
                NormalColor = Theme.BgSurface,
                HoverColor = Theme.BgHover,
                DrawBorder = false,
                CornerRadius = 5,
                Font = Theme.FontMedium(8.8f)
            };
            _btnProfile.Click += (s, e) => ShowProfileMenu();

            _btnSmart = CreateSegBtn("Smart", 50);
            _btnSmart.Click += (s, e) => ScaleModeSelected?.Invoke(ScaleMode.SmartScale);

            _btnAutoRes = CreateSegBtn("Auto-Res", 64);
            _btnAutoRes.Click += (s, e) => ScaleModeSelected?.Invoke(ScaleMode.AutoRes);

            _lblClipboard = new Label
            {
                Text = "📋",
                AutoSize = false,
                Size = new Size(22, 22),
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Theme.Success,
                BackColor = Color.Transparent,
                Font = Theme.FontRegular(9f),
                Cursor = Cursors.Default
            };
            _toolTip.SetToolTip(_lblClipboard, "Проброс: только буфер обмена (звук и диски отключены)");

            _btnUpdate = new ModernButton
            {
                Text = "⬆",
                Size = new Size(68, 22),
                NormalColor = Theme.Success,
                HoverColor = Color.FromArgb(22, 163, 74),
                ForeColor = Color.FromArgb(10, 15, 23),
                DrawBorder = false,
                CornerRadius = 10,
                Font = Theme.FontBold(8.2f),
                Visible = false
            };
            _btnUpdate.Click += (s, e) => UpdateClicked?.Invoke();

            _btnReconnect = CreateIconBtn("↻", "Переподключить");
            _btnReconnect.Click += (s, e) => ReconnectClicked?.Invoke();

            _btnSettings = CreateIconBtn("⚙", "Компьютеры и настройки");
            _btnSettings.Click += (s, e) => SettingsClicked?.Invoke();

            _btnHideBar = CreateIconBtn("📌", "Свернуть шапку в режим «Невидимка» (автоскрытие)");
            _btnHideBar.ForeColor = Theme.Primary;
            _btnHideBar.Click += (s, e) => HideBarClicked?.Invoke();

            _btnFullscreen = CreateIconBtn("⛶", "Во весь экран");
            _btnFullscreen.Click += (s, e) => FullscreenToggled?.Invoke();

            _btnMinimize = CreateWinBtn("—", "Свернуть");
            _btnMinimize.Click += (s, e) => MinimizeClicked?.Invoke();

            _btnMaximize = CreateWinBtn("□", "Развернуть / восстановить");
            _btnMaximize.Click += (s, e) => MaximizeToggled?.Invoke();

            _btnClose = CreateWinBtn("✕", "Закрыть");
            _btnClose.HoverColor = Theme.Danger;
            _btnClose.Click += (s, e) => CloseClicked?.Invoke();

            _toolTip.SetToolTip(_btnProfile, "Переключить компьютер или добавить новый");
            _toolTip.SetToolTip(_btnSmart, "Smart Scale — плавное масштабирование картинки");
            _toolTip.SetToolTip(_btnAutoRes, "Auto-Res — автосмена разрешения удалённого ПК при ресайзе");

            Controls.AddRange(new Control[]
            {
                _btnProfile,
                _btnSmart, _btnAutoRes, _lblClipboard, _btnUpdate,
                _btnReconnect, _btnSettings, _btnHideBar, _btnFullscreen,
                _btnMinimize, _btnMaximize, _btnClose
            });

            Resize += (s, e) => LayoutRightControls();
            UpdateScaleButtons();
            LayoutRightControls();
        }

        private ModernButton CreateSegBtn(string text, int width)
        {
            return new ModernButton
            {
                Text = text,
                Size = new Size(width, 22),
                NormalColor = Theme.BgInput,
                HoverColor = Theme.BgHover,
                DrawBorder = false,
                CornerRadius = 5,
                Font = Theme.FontMedium(8.2f)
            };
        }

        private ModernButton CreateIconBtn(string text, string tip)
        {
            var btn = new ModernButton
            {
                Text = text,
                Size = new Size(26, 22),
                NormalColor = Theme.BgSurface,
                HoverColor = Theme.BgHover,
                DrawBorder = false,
                CornerRadius = 5,
                Font = Theme.FontRegular(9f)
            };
            _toolTip.SetToolTip(btn, tip);
            return btn;
        }

        private ModernButton CreateWinBtn(string text, string tip)
        {
            var btn = new ModernButton
            {
                Text = text,
                Size = new Size(34, BarHeight - 2),
                NormalColor = Theme.BgSurface,
                HoverColor = Theme.BgHover,
                DrawBorder = false,
                CornerRadius = 0,
                Font = Theme.FontRegular(9f)
            };
            _toolTip.SetToolTip(btn, tip);
            return btn;
        }

        private int ScalePx(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        public void ApplyDpi(uint dpi)
        {
            float scale = Math.Max(1f, dpi / 96f);
            if (Math.Abs(scale - _dpiScale) < 0.01f && Height == CurrentBarHeight)
            {
                LayoutRightControls();
                return;
            }

            _dpiScale = scale;
            int barH = CurrentBarHeight;
            MinimumSize = new Size(0, barH);
            Height = barH;

            int btnH = ScalePx(22);
            _btnProfile.Height = btnH;
            _btnSmart.Size = new Size(ScalePx(50), btnH);
            _btnAutoRes.Size = new Size(ScalePx(64), btnH);
            _lblClipboard.Size = new Size(btnH, btnH);
            _btnUpdate.Size = new Size(ScalePx(68), btnH);

            Size iconSize = new Size(ScalePx(26), btnH);
            _btnReconnect.Size = iconSize;
            _btnSettings.Size = iconSize;
            _btnHideBar.Size = iconSize;
            _btnFullscreen.Size = iconSize;

            int winW = ScalePx(34);
            int winH = _isMaximized ? barH - 1 : barH - 2;
            _btnMinimize.Size = new Size(winW, winH);
            _btnMaximize.Size = new Size(winW, winH);
            _btnClose.Size = new Size(winW, winH);

            LayoutRightControls();
            ForceRepaintAll();
        }

        public void ForceRepaintAll()
        {
            if (IsDisposed || Width < 20 || Height < 10) return;
            Invalidate(true);
            if (IsHandleCreated && Visible)
            {
                Update();
            }
        }

        private void LayoutRightControls()
        {
            if (Width < 20 || Height < 10) return;
            int barH = Height > 0 ? Height : CurrentBarHeight;
            int btnH = _btnProfile.Height > 0 ? _btnProfile.Height : ScalePx(22);
            int y = Math.Max(1, (barH - btnH) / 2);
            _btnProfile.Location = new Point(ScalePx(24), y);

            int right = _isMaximized ? Width : Width - 1;
            int winY = _isMaximized ? 0 : 1;
            int winH = Math.Max(btnH, _isMaximized ? barH - 1 : barH - 2);
            int winW = ScalePx(34);

            _btnClose.Size = new Size(winW, winH);
            _btnMaximize.Size = new Size(winW, winH);
            _btnMinimize.Size = new Size(winW, winH);

            // Window controls flush right (Fitts's Law corner click when maximized)
            _btnClose.Location = new Point(right - _btnClose.Width, winY);
            right -= _btnClose.Width;
            _btnMaximize.Location = new Point(right - _btnMaximize.Width, winY);
            right -= _btnMaximize.Width;
            _btnMinimize.Location = new Point(right - _btnMinimize.Width, winY);
            right -= _btnMinimize.Width + ScalePx(6);

            // Utility icons
            int gapSmall = ScalePx(2);
            int gapMed = ScalePx(6);

            _btnFullscreen.Location = new Point(right - _btnFullscreen.Width, y);
            right -= _btnFullscreen.Width + gapSmall;
            _btnHideBar.Location = new Point(right - _btnHideBar.Width, y);
            right -= _btnHideBar.Width + gapSmall;
            _btnSettings.Location = new Point(right - _btnSettings.Width, y);
            right -= _btnSettings.Width + gapSmall;
            _btnReconnect.Location = new Point(right - _btnReconnect.Width, y);
            right -= _btnReconnect.Width + gapMed;

            if (_hasUpdate)
            {
                _btnUpdate.Visible = true;
                _btnUpdate.Location = new Point(right - _btnUpdate.Width, y);
                right -= _btnUpdate.Width + gapMed;
            }
            else
            {
                _btnUpdate.Visible = false;
            }

            _lblClipboard.Location = new Point(right - _lblClipboard.Width, y);
            right -= _lblClipboard.Width + gapMed;

            _btnAutoRes.Location = new Point(right - _btnAutoRes.Width, y);
            right -= _btnAutoRes.Width + gapSmall;

            _btnSmart.Location = new Point(right - _btnSmart.Width, y);

            // Prevent overlap on very narrow windows
            int maxProfileW = Math.Max(ScalePx(90), Math.Min(ScalePx(180), _btnSmart.Left - ScalePx(36)));
            _btnProfile.Width = maxProfileW;
        }

        public void UpdateState(RdpConnectionState state, string profileTitle, ScaleMode scaleMode, bool isMaximized)
        {
            bool maxChanged = _isMaximized != isMaximized;
            _state = state;
            _scaleMode = scaleMode;
            _isMaximized = isMaximized;

            string title = string.IsNullOrWhiteSpace(profileTitle) ? "Нет подключения" : profileTitle;
            _btnProfile.Text = title + " ▾";
            _btnMaximize.Text = _isMaximized ? "❐" : "□";
            UpdateScaleButtons();
            if (maxChanged)
            {
                LayoutRightControls();
            }
            Invalidate(true);
        }

        public void SetProfiles(List<RdpProfile> profiles, string activeProfileId, HashSet<string> liveProfileIds = null)
        {
            _profiles = profiles ?? new List<RdpProfile>();
            _activeProfileId = activeProfileId ?? "";
            _liveProfileIds = liveProfileIds ?? new HashSet<string>();
        }

        public void SetUpdateAvailable(string version)
        {
            _hasUpdate = !string.IsNullOrWhiteSpace(version);
            if (_hasUpdate)
            {
                _btnUpdate.Text = "⬆ " + version;
                _toolTip.SetToolTip(_btnUpdate, $"Доступно обновление SilentRDP v{version} — нажмите для установки");
            }
            LayoutRightControls();
            Invalidate();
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

        protected override void WndProc(ref Message m)
        {
            // Let empty titlebar space pass WM_NCHITTEST through to MainForm so native HTCAPTION
            // dragging, Aero Snap, double-click maximize, and top-edge HTTOP resizing all work seamlessly!
            if (m.Msg == NativeMethods.WM_NCHITTEST)
            {
                m.Result = (IntPtr)HTTRANSPARENT;
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Color dotColor = _state == RdpConnectionState.Connected
                ? Theme.Success
                : (_state == RdpConnectionState.Connecting || _state == RdpConnectionState.Reconnecting
                    ? Theme.Warning
                    : Theme.TextMuted);

            using (var dot = new SolidBrush(dotColor))
            {
                int dotSize = ScalePx(8);
                g.FillEllipse(dot, ScalePx(10), (Height - dotSize) / 2, dotSize, dotSize);
            }

            // Crisp hairline divider separating titlebar from remote desktop
            using (var pen = new Pen(Theme.Border, 1f))
            {
                g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _toolTip.Dispose();
                _profileMenu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
