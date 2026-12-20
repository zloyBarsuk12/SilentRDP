using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using SilentRDP.Models;
using SilentRDP.Updater;

namespace SilentRDP.UI
{
    public sealed class ProfilesOverlayForm : Form
    {
        private readonly Form _hostForm;
        private readonly AppConfig _config;

        private readonly Panel _card;
        private readonly ListBox _listProfiles;
        private readonly TextBox _txtName;
        private readonly TextBox _txtHost;
        private readonly TextBox _txtPort;
        private readonly TextBox _txtUser;
        private readonly TextBox _txtPass;
        private readonly ModernButton _btnTogglePass;
        private readonly RadioButton _rbAutoRes;
        private readonly RadioButton _rbSmartScale;
        private readonly ComboBox _cmbResolution;
        private readonly CheckBox _chkAutoConnect;
        private readonly Label _lblHint;
        private readonly ModernButton _btnDelete;
        private readonly ModernButton _btnSave;
        private readonly ModernButton _btnConnect;
        private readonly Label _lblVersion;
        private readonly ModernButton _btnUpdateAction;

        private RdpProfile _selected;
        private string _activeProfileId = "";
        private HashSet<string> _liveProfileIds = new HashSet<string>();
        private UpdateInfo _pendingUpdate;
        private bool _updateBusy;

        public event Action<RdpProfile, bool> ConnectRequested;
        public event Action<string> ProfileDeleted;
        public event Action ConfigChanged;
        public event Action<UpdateInfo> InstallUpdateRequested;

        public ProfilesOverlayForm(Form hostForm, AppConfig config)
        {
            _hostForm = hostForm;
            _config = config;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(8, 11, 18);
            Opacity = 0.96;
            DoubleBuffered = true;
            KeyPreview = true;

            // Clicking dimmed backdrop closes overlay
            Click += (s, e) => CloseOverlay();
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    CloseOverlay();
                    e.Handled = true;
                }
                else if (e.KeyCode == Keys.Enter && ActiveControl is TextBox)
                {
                    SaveAndConnect();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };

            _card = new Panel
            {
                Size = new Size(760, 468),
                BackColor = Theme.BgSurface
            };
            _card.Paint += Card_Paint;
            Controls.Add(_card);

            // Header
            var lblTitle = new Label
            {
                Text = "Компьютеры и настройки",
                Font = Theme.FontBold(11.5f),
                ForeColor = Theme.TextPrimary,
                Location = new Point(20, 15),
                AutoSize = true
            };
            var btnClose = new ModernButton
            {
                Text = "✕",
                Size = new Size(30, 28),
                Location = new Point(_card.Width - 44, 11),
                NormalColor = Theme.BgSurface,
                HoverColor = Theme.BgHover,
                DrawBorder = false,
                CornerRadius = 6
            };
            btnClose.Click += (s, e) => CloseOverlay();
            _card.Controls.Add(lblTitle);
            _card.Controls.Add(btnClose);

            // Left column: PC list
            var btnAdd = new ModernButton
            {
                Text = "+ Добавить ПК",
                Size = new Size(212, 32),
                Location = new Point(20, 56),
                NormalColor = Theme.BgCard,
                HoverColor = Theme.BgHover,
                BorderColor = Theme.Border,
                ForeColor = Theme.Primary
            };
            btnAdd.Click += (s, e) => AddNewProfile();
            _card.Controls.Add(btnAdd);

            _listProfiles = new ListBox
            {
                Location = new Point(20, 96),
                Size = new Size(212, 276),
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.None,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 46,
                IntegralHeight = false
            };
            _listProfiles.DrawItem += ListProfiles_DrawItem;
            _listProfiles.SelectedIndexChanged += (s, e) => LoadSelectedToEditor();
            _listProfiles.DoubleClick += (s, e) => SaveAndConnect();
            _card.Controls.Add(_listProfiles);

            _lblVersion = new Label
            {
                Text = $"SilentRDP v{AppInfo.CurrentVersion}",
                Location = new Point(20, 384),
                Size = new Size(212, 18),
                ForeColor = Theme.TextMuted,
                Font = Theme.FontMono(8.2f)
            };
            _card.Controls.Add(_lblVersion);

            _btnUpdateAction = new ModernButton
            {
                Text = "Проверить обновления",
                Size = new Size(212, 34),
                Location = new Point(20, 412),
                NormalColor = Theme.BgCard,
                HoverColor = Theme.BgHover,
                BorderColor = Theme.Border,
                ForeColor = Theme.TextSecondary,
                Font = Theme.FontMedium(8.6f)
            };
            _btnUpdateAction.Click += BtnUpdateAction_Click;
            _card.Controls.Add(_btnUpdateAction);

            // Right column: editor fields
            int rx = 256;
            int colW = 482;

            AddFieldLabel("Название ПК", rx, 56, colW);
            _txtName = CreateInput(rx, 76, colW);

            AddFieldLabel("IP-адрес или имя хоста", rx, 114, 372);
            _txtHost = CreateInput(rx, 134, 372);
            _txtHost.Font = Theme.FontMono(9.8f);

            AddFieldLabel("Порт", rx + 384, 114, 98);
            _txtPort = CreateInput(rx + 384, 134, 98);
            _txtPort.Font = Theme.FontMono(9.8f);

            AddFieldLabel("Логин (user или DOMAIN\\user)", rx, 172, 232);
            _txtUser = CreateInput(rx, 192, 232);

            AddFieldLabel("Пароль (Windows DPAPI)", rx + 244, 172, 238);
            _txtPass = CreateInput(rx + 244, 192, 200);
            _txtPass.UseSystemPasswordChar = true;

            _btnTogglePass = new ModernButton
            {
                Text = "👁",
                Size = new Size(34, 27),
                Location = new Point(rx + 448, 192),
                NormalColor = Theme.BgInput,
                HoverColor = Theme.BgHover,
                BorderColor = Theme.Border,
                CornerRadius = 5
            };
            _btnTogglePass.Click += (s, e) => _txtPass.UseSystemPasswordChar = !_txtPass.UseSystemPasswordChar;
            _card.Controls.Add(_btnTogglePass);

            // Scaling defaults
            AddFieldLabel("Масштабирование по умолчанию (можно менять на лету)", rx, 232, colW);
            _rbAutoRes = new RadioButton
            {
                Text = "Auto-Res (авто-разрешение)",
                Location = new Point(rx, 254),
                AutoSize = true,
                ForeColor = Theme.TextPrimary,
                Font = Theme.FontRegular(9f)
            };
            _rbSmartScale = new RadioButton
            {
                Text = "Smart Scale (плавный масштаб)",
                Location = new Point(rx + 244, 254),
                AutoSize = true,
                ForeColor = Theme.TextPrimary,
                Font = Theme.FontRegular(9f)
            };
            _card.Controls.Add(_rbAutoRes);
            _card.Controls.Add(_rbSmartScale);

            AddFieldLabel("Начальное разрешение", rx, 286, 232);
            _cmbResolution = new ComboBox
            {
                Location = new Point(rx, 306),
                Size = new Size(232, 28),
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                FlatStyle = FlatStyle.Flat,
                Font = Theme.FontRegular(9f)
            };
            _cmbResolution.Items.AddRange(new object[]
            {
                "По размеру окна",
                "1920x1080",
                "2560x1440",
                "1600x900",
                "1366x768"
            });
            _card.Controls.Add(_cmbResolution);

            _chkAutoConnect = new CheckBox
            {
                Text = "Автоподключение при запуске",
                Location = new Point(rx + 244, 309),
                AutoSize = true,
                ForeColor = Theme.TextPrimary,
                Font = Theme.FontRegular(9f)
            };
            _card.Controls.Add(_chkAutoConnect);

            // Policy banner (fixed per user requirements)
            var lblPolicy = new Label
            {
                Text = "✓ Только буфер обмена  •  Звук и диски отключены  •  Без запросов",
                Location = new Point(rx, 346),
                Size = new Size(colW, 24),
                AutoEllipsis = true,
                ForeColor = Theme.Success,
                Font = Theme.FontRegular(8.5f)
            };
            _card.Controls.Add(lblPolicy);

            _lblHint = new Label
            {
                Text = "",
                Location = new Point(rx, 374),
                Size = new Size(colW, 22),
                AutoEllipsis = true,
                ForeColor = Theme.Warning,
                Font = Theme.FontRegular(8.6f)
            };
            _card.Controls.Add(_lblHint);

            // Bottom action buttons
            _btnDelete = new ModernButton
            {
                Text = "Удалить",
                Size = new Size(92, 34),
                Location = new Point(rx, 412),
                NormalColor = Theme.BgCard,
                HoverColor = Theme.DangerHover,
                BorderColor = Theme.Border,
                ForeColor = Theme.TextSecondary
            };
            _btnDelete.Click += (s, e) => DeleteSelectedProfile();

            _btnSave = new ModernButton
            {
                Text = "Сохранить",
                Size = new Size(110, 34),
                Location = new Point(rx + 236, 412),
                NormalColor = Theme.BgCard,
                HoverColor = Theme.BgHover,
                BorderColor = Theme.Border
            };
            _btnSave.Click += (s, e) =>
            {
                bool connChanged;
                if (ApplyEditorToSelected(out connChanged))
                {
                    _lblHint.ForeColor = Theme.Success;
                    _lblHint.Text = "Профиль сохранён.";
                }
            };

            _btnConnect = new ModernButton
            {
                Text = "Подключиться",
                Size = new Size(126, 34),
                Location = new Point(rx + 356, 412),
                NormalColor = Theme.Primary,
                HoverColor = Theme.PrimaryHover,
                DrawBorder = false,
                ForeColor = Color.White,
                Font = Theme.FontMedium(9.5f)
            };
            _btnConnect.Click += (s, e) => SaveAndConnect();

            _card.Controls.Add(_btnDelete);
            _card.Controls.Add(_btnSave);
            _card.Controls.Add(_btnConnect);
        }

        private void AddFieldLabel(string text, int x, int y, int width)
        {
            _card.Controls.Add(new Label
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(width, 18),
                AutoEllipsis = true,
                ForeColor = Theme.TextSecondary,
                Font = Theme.FontRegular(8.5f)
            });
        }

        private TextBox CreateInput(int x, int y, int width)
        {
            var tb = new TextBox
            {
                Location = new Point(x, y),
                Size = new Size(width, 27),
                BackColor = Theme.BgInput,
                ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Font = Theme.FontRegular(9.5f)
            };
            _card.Controls.Add(tb);
            return tb;
        }

        public void SetUpdateAvailable(UpdateInfo update)
        {
            _pendingUpdate = update;
            if (_pendingUpdate != null)
            {
                _btnUpdateAction.Text = $"⬇ Обновить до v{_pendingUpdate.Version}";
                _btnUpdateAction.NormalColor = Theme.Success;
                _btnUpdateAction.HoverColor = Color.FromArgb(22, 163, 74);
                _btnUpdateAction.ForeColor = Color.FromArgb(10, 15, 23);
                _btnUpdateAction.DrawBorder = false;
                _lblVersion.Text = $"v{AppInfo.CurrentVersion} → v{_pendingUpdate.Version}";
                _lblVersion.ForeColor = Theme.Success;
            }
            else
            {
                _btnUpdateAction.Text = "Проверить обновления";
                _btnUpdateAction.NormalColor = Theme.BgCard;
                _btnUpdateAction.HoverColor = Theme.BgHover;
                _btnUpdateAction.ForeColor = Theme.TextSecondary;
                _btnUpdateAction.DrawBorder = true;
                _lblVersion.Text = $"SilentRDP v{AppInfo.CurrentVersion}";
                _lblVersion.ForeColor = Theme.TextMuted;
            }
            _btnUpdateAction.Invalidate();
        }

        public void SetUpdateProgress(string statusText, bool busy)
        {
            _updateBusy = busy;
            _btnUpdateAction.Enabled = !busy;
            if (!string.IsNullOrEmpty(statusText))
            {
                _btnUpdateAction.Text = statusText;
                _btnUpdateAction.Invalidate();
            }
        }

        private async void BtnUpdateAction_Click(object sender, EventArgs e)
        {
            if (_updateBusy) return;

            if (_pendingUpdate != null)
            {
                InstallUpdateRequested?.Invoke(_pendingUpdate);
                return;
            }

            _updateBusy = true;
            _btnUpdateAction.Enabled = false;
            _btnUpdateAction.Text = "Проверка GitHub...";
            _btnUpdateAction.Invalidate();
            try
            {
                var found = await GitHubUpdater.CheckForUpdateAsync();
                if (IsDisposed) return;

                if (found != null)
                {
                    SetUpdateAvailable(found);
                    _lblHint.ForeColor = Theme.Success;
                    _lblHint.Text = $"Найдена новая версия v{found.Version}. Нажмите кнопку слева для обновления.";
                }
                else
                {
                    _btnUpdateAction.Text = "✓ Актуальная версия";
                    _lblHint.ForeColor = Theme.TextSecondary;
                    _lblHint.Text = $"Установлена последняя версия SilentRDP v{AppInfo.CurrentVersion}.";
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    _btnUpdateAction.Text = "Проверить обновления";
                    _lblHint.ForeColor = Theme.Warning;
                    _lblHint.Text = "Не удалось проверить обновления: " + ex.Message;
                }
            }
            finally
            {
                if (!IsDisposed)
                {
                    _updateBusy = false;
                    _btnUpdateAction.Enabled = true;
                    _btnUpdateAction.Invalidate();
                }
            }
        }

        public void OpenForHost(string activeProfileId, HashSet<string> liveProfileIds = null)
        {
            _activeProfileId = activeProfileId ?? "";
            _liveProfileIds = liveProfileIds ?? new HashSet<string>();
            SyncBoundsToHost();

            _chkAutoConnect.Checked = _config.AutoConnectOnStartup;
            RefreshProfileList(selectId: !string.IsNullOrEmpty(_activeProfileId) ? _activeProfileId : _config.LastProfileId);

            if (_config.Profiles.Count == 0)
            {
                AddNewProfile();
            }

            _lblHint.Text = "";
            if (!Visible)
            {
                Show(_hostForm);
            }
            BringToFront();
            Activate();
            _txtHost.Focus();
        }

        public void SyncBoundsToHost()
        {
            if (_hostForm == null || _hostForm.IsDisposed) return;
            Point origin = _hostForm.PointToScreen(Point.Empty);
            Size cs = _hostForm.ClientSize;
            Bounds = new Rectangle(origin.X, origin.Y, Math.Max(320, cs.Width), Math.Max(260, cs.Height));

            int cardW = Math.Min(760, Width - 24);
            int cardH = Math.Min(468, Height - 24);
            _card.Location = new Point(Math.Max(12, (Width - cardW) / 2), Math.Max(12, (Height - cardH) / 2));
        }

        public void CloseOverlay()
        {
            _config.AutoConnectOnStartup = _chkAutoConnect.Checked;
            ConfigStore.Save(_config);
            ConfigChanged?.Invoke();
            Hide();
            _hostForm.Activate();
        }

        private void RefreshProfileList(string selectId = null)
        {
            _listProfiles.BeginUpdate();
            _listProfiles.Items.Clear();
            foreach (var p in _config.Profiles)
            {
                _listProfiles.Items.Add(p);
            }
            _listProfiles.EndUpdate();

            if (_listProfiles.Items.Count > 0)
            {
                int idx = 0;
                if (!string.IsNullOrEmpty(selectId))
                {
                    for (int i = 0; i < _listProfiles.Items.Count; i++)
                    {
                        if (((RdpProfile)_listProfiles.Items[i]).Id == selectId)
                        {
                            idx = i;
                            break;
                        }
                    }
                }
                _listProfiles.SelectedIndex = idx;
            }
            else
            {
                _selected = null;
            }
        }

        private void AddNewProfile()
        {
            var p = new RdpProfile
            {
                Name = _config.Profiles.Count == 0 ? "Рабочий ПК" : $"Компьютер {_config.Profiles.Count + 1}",
                Host = "",
                Port = 3389,
                Username = "",
                PreferredScaleMode = "AutoRes",
                FixedResolution = ""
            };
            _config.Profiles.Add(p);
            RefreshProfileList(p.Id);
            _txtHost.Focus();
        }

        private void LoadSelectedToEditor()
        {
            _selected = _listProfiles.SelectedItem as RdpProfile;
            if (_selected == null) return;

            _txtName.Text = _selected.Name ?? "";
            _txtHost.Text = _selected.Host ?? "";
            _txtPort.Text = (_selected.Port > 0 ? _selected.Port : 3389).ToString();
            _txtUser.Text = _selected.Username ?? "";
            _txtPass.Text = _selected.GetPassword();
            _txtPass.UseSystemPasswordChar = true;

            bool isSmart = _selected.GetScaleMode() == ScaleMode.SmartScale;
            _rbSmartScale.Checked = isSmart;
            _rbAutoRes.Checked = !isSmart;

            string res = string.IsNullOrWhiteSpace(_selected.FixedResolution) ? "По размеру окна" : _selected.FixedResolution;
            int idx = _cmbResolution.Items.IndexOf(res);
            _cmbResolution.SelectedIndex = idx >= 0 ? idx : 0;

            _btnDelete.Enabled = _config.Profiles.Count > 0;
            _lblHint.Text = "";
        }

        private bool ApplyEditorToSelected(out bool connectionParamsChanged)
        {
            connectionParamsChanged = false;
            if (_selected == null)
            {
                AddNewProfile();
                connectionParamsChanged = true;
            }

            int parsedPort = 3389;
            int.TryParse(_txtPort.Text.Trim(), out parsedPort);
            string cleanHost;
            int finalPort;
            RdpProfile.ParseHostAndPort(_txtHost.Text, parsedPort, out cleanHost, out finalPort);

            if (string.IsNullOrWhiteSpace(cleanHost))
            {
                _lblHint.ForeColor = Theme.Warning;
                _lblHint.Text = "Введите IP-адрес или имя компьютера.";
                _txtHost.Focus();
                return false;
            }

            string newUser = _txtUser.Text.Trim();
            string newPass = _txtPass.Text;
            string newRes = _cmbResolution.SelectedIndex <= 0 ? "" : _cmbResolution.SelectedItem.ToString();

            if (!string.Equals(_selected.Host ?? "", cleanHost, StringComparison.OrdinalIgnoreCase) ||
                _selected.Port != finalPort ||
                !string.Equals(_selected.Username ?? "", newUser, StringComparison.Ordinal) ||
                !string.Equals(_selected.GetPassword() ?? "", newPass ?? "", StringComparison.Ordinal) ||
                !string.Equals(_selected.FixedResolution ?? "", newRes, StringComparison.OrdinalIgnoreCase))
            {
                connectionParamsChanged = true;
            }

            _selected.Name = string.IsNullOrWhiteSpace(_txtName.Text) ? cleanHost : _txtName.Text.Trim();
            _selected.Host = cleanHost;
            _selected.Port = finalPort;
            _selected.Username = newUser;
            _selected.SetPassword(newPass);
            _selected.SetScaleMode(_rbSmartScale.Checked ? ScaleMode.SmartScale : ScaleMode.AutoRes);
            _selected.FixedResolution = newRes;

            _config.AutoConnectOnStartup = _chkAutoConnect.Checked;
            ConfigStore.Save(_config);
            RefreshProfileList(_selected.Id);
            ConfigChanged?.Invoke();
            return true;
        }

        private void DeleteSelectedProfile()
        {
            if (_selected == null) return;
            string deletedId = _selected.Id;
            _config.Profiles.Remove(_selected);
            if (_config.LastProfileId == deletedId)
            {
                _config.LastProfileId = _config.Profiles.FirstOrDefault()?.Id ?? "";
            }
            ConfigStore.Save(_config);
            ProfileDeleted?.Invoke(deletedId);
            ConfigChanged?.Invoke();
            RefreshProfileList();
            if (_config.Profiles.Count == 0)
            {
                AddNewProfile();
            }
        }

        private void SaveAndConnect()
        {
            bool connChanged;
            if (!ApplyEditorToSelected(out connChanged)) return;
            var target = _selected;
            Hide();
            ConnectRequested?.Invoke(target, connChanged);
        }

        private void ListProfiles_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _listProfiles.Items.Count) return;
            var profile = (RdpProfile)_listProfiles.Items[e.Index];
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            bool isActive = profile.Id == _activeProfileId;
            bool isLive = _liveProfileIds.Contains(profile.Id);
            bool showDot = isActive || isLive;

            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var clearBrush = new SolidBrush(Theme.BgInput))
            {
                g.FillRectangle(clearBrush, e.Bounds);
            }

            var itemRect = new Rectangle(e.Bounds.X + 4, e.Bounds.Y + 3, e.Bounds.Width - 8, e.Bounds.Height - 6);
            using (var path = Theme.CreateRoundedRect(itemRect, 6))
            using (var bg = new SolidBrush(selected ? Theme.BgHover : Theme.BgCard))
            {
                g.FillPath(bg, path);
                if (selected)
                {
                    using (var pen = new Pen(Theme.Primary, 1f))
                        g.DrawPath(pen, path);
                }
            }

            if (isLive)
            {
                using (var dot = new SolidBrush(Theme.Success))
                    g.FillEllipse(dot, itemRect.X + 10, itemRect.Y + 16, 7, 7);
            }
            else if (isActive)
            {
                using (var pen = new Pen(Theme.TextSecondary, 1.4f))
                    g.DrawEllipse(pen, itemRect.X + 10, itemRect.Y + 16, 7, 7);
            }

            int textX = itemRect.X + (showDot ? 24 : 10);
            TextRenderer.DrawText(g, profile.DisplayTitle, Theme.FontMedium(9f),
                new Rectangle(textX, itemRect.Y + 4, itemRect.Width - (textX - itemRect.X) - 6, 18),
                Theme.TextPrimary, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            string sub = string.IsNullOrWhiteSpace(profile.EndpointText) ? "IP не указан" : profile.EndpointText;
            TextRenderer.DrawText(g, sub, Theme.FontMono(8.2f),
                new Rectangle(textX, itemRect.Y + 22, itemRect.Width - (textX - itemRect.X) - 6, 15),
                Theme.TextSecondary, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        private void Card_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Theme.Border, 1f))
            {
                g.DrawRectangle(pen, 0, 0, _card.Width - 1, _card.Height - 1);
                g.DrawLine(pen, 0, 46, _card.Width, 46);
                g.DrawLine(pen, 244, 46, 244, _card.Height);
            }
        }
    }
}
