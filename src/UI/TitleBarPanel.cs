using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using SilentRDP.Models;
using SilentRDP.Rdp;

namespace SilentRDP.UI
{
    public sealed class SessionTabInfo
    {
        public string ProfileId { get; set; }
        public string Title { get; set; }
        public string Endpoint { get; set; }
        public RdpConnectionState State { get; set; }
        public bool IsActive { get; set; }
    }

    internal sealed class SessionTabControl : Control
    {
        private bool _hovered;
        private bool _closeHovered;

        public string ProfileId { get; set; }
        public RdpConnectionState SessionState { get; set; }
        public bool IsActive { get; set; }
        public bool ShowCloseButton { get; set; } = true;

        public event Action<string> TabActivated;
        public event Action<string> TabCloseRequested;

        public SessionTabControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.StandardDoubleClick, false);
            Font = Theme.FontMedium(8.7f);
            ForeColor = Theme.TextPrimary;
            Cursor = Cursors.Hand;
        }

        private Rectangle GetCloseRect()
        {
            int sz = Math.Max(14, Height - 8);
            return new Rectangle(Width - sz - 5, (Height - sz) / 2, sz, sz);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hovered = false;
            _closeHovered = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool ch = ShowCloseButton && GetCloseRect().Contains(e.Location);
            if (ch != _closeHovered)
            {
                _closeHovered = ch;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!ClientRectangle.Contains(e.Location)) return;

            if (e.Button == MouseButtons.Middle && ShowCloseButton)
            {
                TabCloseRequested?.Invoke(ProfileId);
                return;
            }

            if (e.Button == MouseButtons.Left)
            {
                if (ShowCloseButton && GetCloseRect().Contains(e.Location))
                {
                    TabCloseRequested?.Invoke(ProfileId);
                }
                else
                {
                    TabActivated?.Invoke(ProfileId);
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 4 || Height <= 4) return;

            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Color bg = IsActive
                ? Theme.BgHover
                : (_hovered ? Theme.BgCard : Theme.BgInput);

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.CreateRoundedRect(rect, 5))
            using (var brush = new SolidBrush(bg))
            {
                g.FillPath(brush, path);
                if (IsActive)
                {
                    using (var pen = new Pen(Theme.Border, 1f))
                        g.DrawPath(pen, path);
                }
            }

            if (IsActive)
            {
                using (var accent = new SolidBrush(Theme.Primary))
                {
                    g.FillRectangle(accent, 4, Height - 2, Math.Max(2, Width - 8), 2);
                }
            }

            Color dotColor = SessionState == RdpConnectionState.Connected
                ? Theme.Success
                : (SessionState == RdpConnectionState.Connecting || SessionState == RdpConnectionState.Reconnecting
                    ? Theme.Warning
                    : Theme.TextMuted);

            int dotSize = Math.Max(6, Height / 3);
            using (var dot = new SolidBrush(dotColor))
            {
                g.FillEllipse(dot, 8, (Height - dotSize) / 2, dotSize, dotSize);
            }

            int rightPad = ShowCloseButton ? (GetCloseRect().Width + 8) : 6;
            int textLeft = 10 + dotSize + 4;
            var textRect = new Rectangle(textLeft, 0, Math.Max(10, Width - textLeft - rightPad), Height);
            TextRenderer.DrawText(g, Text, Font, textRect, IsActive ? Theme.TextPrimary : Theme.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            if (ShowCloseButton && (IsActive || _hovered))
            {
                var cr = GetCloseRect();
                if (_closeHovered)
                {
                    using (var path = Theme.CreateRoundedRect(cr, 3))
                    using (var cb = new SolidBrush(Theme.Danger))
                        g.FillPath(cb, path);
                }
                TextRenderer.DrawText(g, "✕", Theme.FontRegular(7.2f), cr,
                    _closeHovered ? Color.White : Theme.TextSecondary,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
    }

    public sealed class TitleBarPanel : Panel
    {
        public const int BarHeight = 30;
        private const int HTTRANSPARENT = -1;

        private float _dpiScale = 1f;
        public int CurrentBarHeight => ScalePx(BarHeight);

        private readonly ToolTip _toolTip;
        private readonly ContextMenuStrip _profileMenu;
        private readonly List<SessionTabControl> _tabControls = new List<SessionTabControl>();

        private readonly ModernButton _btnNewTab;
        private readonly ModernButton _btnSmart;
        private readonly ModernButton _btnAutoRes;
        private readonly Label _lblClipboard;
        private readonly ModernButton _btnUpdate;
        private readonly ModernButton _btnReconnect, _btnPower;
        private readonly ModernButton _btnSettings;
        private readonly ModernButton _btnHideBar;
        private readonly ModernButton _btnFullscreen;
        private readonly ModernButton _btnMinimize;
        private readonly ModernButton _btnMaximize;
        private readonly ModernButton _btnClose;

        private ScaleMode _scaleMode = ScaleMode.AutoRes;
        private bool _hasUpdate;
        private bool _isMaximized;
        private List<RdpProfile> _profiles = new List<RdpProfile>();
        private HashSet<string> _liveProfileIds = new HashSet<string>();
        private string _activeProfileId = "";

        public event Action<ScaleMode> ScaleModeSelected;
        public event Action<RdpProfile> ProfileQuickSelected;
        public event Action<string> TabSelected;
        public event Action<string> TabCloseClicked;
        public event Action DisconnectActiveClicked;
        public event Action<Control> PowerClicked;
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

            _btnNewTab = new ModernButton
            {
                Text = "+",
                Size = new Size(26, 22),
                NormalColor = Theme.BgSurface,
                HoverColor = Theme.BgHover,
                DrawBorder = false,
                CornerRadius = 5,
                Font = Theme.FontBold(10f),
                ForeColor = Theme.TextSecondary
            };
            _btnNewTab.Click += (s, e) => ShowProfileMenu();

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

            _btnPower = CreateIconBtn("⏻", "Питание удалённого компьютера");
            _btnPower.Click += (s, e) => PowerClicked?.Invoke(_btnPower);
            _btnReconnect = CreateIconBtn("↻", "Переподключить активную вкладку");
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

            _toolTip.SetToolTip(_btnNewTab, "Открыть подключение в новой вкладке / список ПК");
            _toolTip.SetToolTip(_btnSmart, "Smart Scale — плавное масштабирование картинки");
            _toolTip.SetToolTip(_btnAutoRes, "Auto-Res — автосмена разрешения удалённого ПК при ресайзе");

            Controls.AddRange(new Control[]
            {
                _btnNewTab,
                _btnSmart, _btnAutoRes, _lblClipboard, _btnUpdate,
                _btnPower, _btnReconnect, _btnSettings, _btnHideBar, _btnFullscreen,
                _btnMinimize, _btnMaximize, _btnClose
            });

            Resize += (s, e) => LayoutAllControls();
            UpdateScaleButtons();
            LayoutAllControls();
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
                LayoutAllControls();
                return;
            }

            _dpiScale = scale;
            int barH = CurrentBarHeight;
            MinimumSize = new Size(0, barH);
            Height = barH;

            int btnH = ScalePx(22);
            _btnNewTab.Size = new Size(ScalePx(26), btnH);
            _btnSmart.Size = new Size(ScalePx(50), btnH);
            _btnAutoRes.Size = new Size(ScalePx(64), btnH);
            _lblClipboard.Size = new Size(btnH, btnH);
            _btnUpdate.Size = new Size(ScalePx(68), btnH);

            Size iconSize = new Size(ScalePx(26), btnH);
            _btnPower.Size = iconSize;
            _btnReconnect.Size = iconSize;
            _btnSettings.Size = iconSize;
            _btnHideBar.Size = iconSize;
            _btnFullscreen.Size = iconSize;

            LayoutAllControls();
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

        public void SetTabs(List<SessionTabInfo> tabs)
        {
            var list = tabs ?? new List<SessionTabInfo>();

            // Reuse existing controls cleanly to avoid flicker
            while (_tabControls.Count > list.Count)
            {
                var last = _tabControls[_tabControls.Count - 1];
                _tabControls.RemoveAt(_tabControls.Count - 1);
                Controls.Remove(last);
                last.Dispose();
            }

            while (_tabControls.Count < list.Count)
            {
                var tab = new SessionTabControl();
                tab.TabActivated += id => TabSelected?.Invoke(id);
                tab.TabCloseRequested += id => TabCloseClicked?.Invoke(id);
                _tabControls.Add(tab);
                Controls.Add(tab);
            }

            for (int i = 0; i < list.Count; i++)
            {
                var info = list[i];
                var ctrl = _tabControls[i];
                ctrl.ProfileId = info.ProfileId;
                ctrl.Text = string.IsNullOrWhiteSpace(info.Title) ? "Без имени" : info.Title;
                ctrl.SessionState = info.State;
                ctrl.IsActive = info.IsActive;
                ctrl.ShowCloseButton = info.State != RdpConnectionState.Disconnected || list.Count > 1;
                _toolTip.SetToolTip(ctrl, string.IsNullOrWhiteSpace(info.Endpoint) ? ctrl.Text : $"{ctrl.Text} ({info.Endpoint})");
                ctrl.Invalidate();
            }

            LayoutAllControls();
        }

        private void LayoutAllControls()
        {
            if (Width < 20 || Height < 10) return;

            int barH = Height > 0 ? Height : CurrentBarHeight;
            int btnH = ScalePx(22);
            int y = Math.Max(1, (barH - btnH) / 2);

            int right = _isMaximized ? Width : Width - 1;
            int winY = _isMaximized ? 0 : 1;
            int winH = Math.Max(btnH, _isMaximized ? barH - 1 : barH - 2);
            int winW = ScalePx(34);

            _btnClose.Size = new Size(winW, winH);
            _btnMaximize.Size = new Size(winW, winH);
            _btnMinimize.Size = new Size(winW, winH);

            _btnClose.Location = new Point(right - _btnClose.Width, winY);
            right -= _btnClose.Width;
            _btnMaximize.Location = new Point(right - _btnMaximize.Width, winY);
            right -= _btnMaximize.Width;
            _btnMinimize.Location = new Point(right - _btnMinimize.Width, winY);
            right -= _btnMinimize.Width + ScalePx(6);

            int gapSmall = ScalePx(2);
            int gapMed = ScalePx(6);

            _btnFullscreen.Location = new Point(right - _btnFullscreen.Width, y);
            right -= _btnFullscreen.Width + gapSmall;
            _btnHideBar.Location = new Point(right - _btnHideBar.Width, y);
            right -= _btnHideBar.Width + gapSmall;
            _btnSettings.Location = new Point(right - _btnSettings.Width, y);
            right -= _btnSettings.Width + gapSmall;
            _btnPower.Location = new Point(right - _btnPower.Width, y);
            right -= _btnPower.Width + gapMed;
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
            int rightEdgeForTabs = _btnSmart.Left - ScalePx(36); // Reserve clean drag gap before right controls

            // Lay out inline session tabs on the left
            int x = ScalePx(6);
            int tabGap = ScalePx(4);
            int plusW = _btnNewTab.Width;

            if (_tabControls.Count > 0)
            {
                int availW = Math.Max(ScalePx(80), rightEdgeForTabs - x - plusW - tabGap);
                int maxTabW = ScalePx(154);
                int minTabW = ScalePx(76);
                int perTabW = Math.Min(maxTabW, Math.Max(minTabW, (availW - tabGap * (_tabControls.Count - 1)) / _tabControls.Count));

                foreach (var tab in _tabControls)
                {
                    bool fits = x + perTabW <= rightEdgeForTabs - plusW - tabGap || x == ScalePx(6);
                    tab.Visible = fits;
                    if (fits)
                    {
                        tab.Size = new Size(perTabW, btnH);
                        tab.Location = new Point(x, y);
                        x += perTabW + tabGap;
                    }
                }
            }

            _btnNewTab.Size = new Size(plusW, btnH);
            _btnNewTab.Location = new Point(Math.Min(x, Math.Max(ScalePx(6), rightEdgeForTabs - plusW)), y);
        }

        public void UpdateState(RdpConnectionState state, string profileTitle, ScaleMode scaleMode, bool isMaximized)
        {
            bool maxChanged = _isMaximized != isMaximized;
            _scaleMode = scaleMode;
            _isMaximized = isMaximized;

            _btnMaximize.Text = _isMaximized ? "❐" : "□";
            UpdateScaleButtons();
            if (maxChanged)
            {
                LayoutAllControls();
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
            LayoutAllControls();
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
                    string suffix = (!isActive && isLive) ? "  • открыт во вкладке" : "";
                    var item = new ToolStripMenuItem($"{prefix}{profile.DisplayTitle}  ({profile.EndpointText}){suffix}");
                    item.Click += (s, e) => ProfileQuickSelected?.Invoke(profile);
                    _profileMenu.Items.Add(item);
                }
                _profileMenu.Items.Add(new ToolStripSeparator());
            }

            if (!string.IsNullOrEmpty(_activeProfileId) && _liveProfileIds.Contains(_activeProfileId))
            {
                var disc = new ToolStripMenuItem("✕  Отключить текущую вкладку");
                disc.Click += (s, e) => DisconnectActiveClicked?.Invoke();
                _profileMenu.Items.Add(disc);
            }

            var manage = new ToolStripMenuItem("⚙  Добавить / настроить компьютеры...");
            manage.Click += (s, e) => SettingsClicked?.Invoke();
            _profileMenu.Items.Add(manage);

            _profileMenu.Show(_btnNewTab, new Point(0, _btnNewTab.Height + 4));
        }

        protected override void WndProc(ref Message m)
        {
            // Empty titlebar space passes WM_NCHITTEST through to MainForm for native HTCAPTION drag & Aero Snap!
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
            using (var pen = new Pen(Theme.Border, 1f))
            {
                e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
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
