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

        private readonly CheckBox _locked = new CheckBox();
        private readonly CheckBox _rememberDevices = new CheckBox();
        private readonly CheckBox _microphone = new CheckBox();
        private readonly CheckBox _playback = new CheckBox();
        private readonly CheckBox _cards = new CheckBox();
        private readonly CheckBox _trusted = new CheckBox();
        private readonly CheckBox _restore = new CheckBox();
        private readonly CheckBox _diagnostics = new CheckBox();
        private readonly Label _display = new Label();
        private bool _passwordUnreadable;
        private RdpProfile _selected;
        public event Action<string> ConnectionEdited;
        public void SetDisplayInfo(string info) { _display.Text = info; }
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
            AutoScroll = true;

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
                Size = new Size(760, 566),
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
                Size = new Size(212, 300),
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
                Location = new Point(20, 413),
                Size = new Size(212, 18),
                ForeColor = Theme.TextMuted,
                Font = Theme.FontMono(8.2f)
            };
            _card.Controls.Add(_lblVersion);

            _btnUpdateAction = new ModernButton
            {
                Text = "Проверить обновления",
                Size = new Size(212, 34),
                Location = new Point(20, 504),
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

            AddOption(_locked, "Сохранять разрешение", rx, 342);
            AddOption(_trusted, "Только доверенный сервер", rx + 244, 342);
            AddOption(_restore, "Восстанавливать вкладки", rx, 370);
            AddOption(_diagnostics, "Журнал диагностики", rx + 244, 370);
            AddOption(_microphone, "Микрофон → ПК", rx, 398);
            AddOption(_playback, "Звук с ПК", rx + 166, 398);
            AddOption(_cards, "Смарт-карты / токены", rx + 291, 398);
            AddOption(_rememberDevices, "Запомнить разрешение на устройства", rx, 426);
            _rememberDevices.Enabled = false;
            EventHandler resetConsent = (s, e) =>
            {
                _rememberDevices.Checked = false;
                _rememberDevices.Enabled = _microphone.Checked || _cards.Checked;
            };
            _txtHost.TextChanged += resetConsent;
            _txtPort.TextChanged += resetConsent;
            _txtUser.TextChanged += resetConsent;
            _microphone.CheckedChanged += resetConsent;
            _cards.CheckedChanged += resetConsent;
            _playback.CheckedChanged += resetConsent;
            _trusted.CheckedChanged += resetConsent;
            var devices = new ToolTip();
            devices.SetToolTip(_rememberDevices, "Только для этого профиля и выбранных ресурсов. Снимите флажок, чтобы вернуть запрос.");
            devices.SetToolTip(_microphone, "Передавать этот микрофон в удалённый сеанс, в том числе в фоновой вкладке.");
            devices.SetToolTip(_playback, "Воспроизводить звук удалённого компьютера здесь.");
            devices.SetToolTip(_cards, "Предоставить удалённому ПК доступ ко всем совместимым смарт-картам и токенам через PC/SC.");
            Disposed += (s, e) => devices.Dispose();
            _chkAutoConnect.CheckedChanged += (s, e) => _restore.Enabled = _chkAutoConnect.Checked;
            _locked.CheckedChanged += (s, e) =>
            {
                _rbAutoRes.Enabled = !_locked.Checked;
                if (_locked.Checked) _rbSmartScale.Checked = true;
            };
            _display.SetBounds(20, 451, 718, 22);
            _display.ForeColor = Theme.TextSecondary;
            _display.Font = Theme.FontRegular(9f);
            _display.AutoEllipsis = true;
            _card.Controls.Add(_display);

            _lblHint = new Label
            {
                Text = "",
                Location = new Point(rx, 476),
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
                Location = new Point(rx, 504),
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
                Location = new Point(rx + 236, 504),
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
                Location = new Point(rx + 356, 504),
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

        private void AddOption(CheckBox box, string label, int x, int y)
        {
            box.Text = label;
            box.Location = new Point(x, y);
            box.AutoSize = true;
            box.Font = Theme.FontRegular(9f);
            box.ForeColor = Theme.TextPrimary;
            _card.Controls.Add(box);
        }

        public void OpenForHost(string activeProfileId, HashSet<string> liveProfileIds = null)
        {
            _activeProfileId = activeProfileId ?? "";
            _liveProfileIds = liveProfileIds ?? new HashSet<string>();
            SyncBoundsToHost();

            _chkAutoConnect.Checked = _config.AutoConnectOnStartup;
            _restore.Enabled = _chkAutoConnect.Checked;
            _restore.Checked = _config.RestoreTabs;
            _diagnostics.Checked = _config.Diagnostics;
            _lblHint.Text = "";
            RefreshProfileList(selectId: !string.IsNullOrEmpty(_activeProfileId) ? _activeProfileId : _config.LastProfileId);

            if (_config.Profiles.Count == 0)
            {
                AddNewProfile();
            }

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

            _card.Location = new Point(Math.Max(12, (Width - _card.Width) / 2) + AutoScrollPosition.X,
                Math.Max(12, (Height - _card.Height) / 2) + AutoScrollPosition.Y);
        }

        private void ApplyPreferences()
        {
            _config.AutoConnectOnStartup = _chkAutoConnect.Checked;
            _config.RestoreTabs = _restore.Checked;
            _config.Diagnostics = _diagnostics.Checked;
        }

        public void CloseOverlay()
        {
            ApplyPreferences();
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
            RefreshProfileList();
            _listProfiles.Items.Add(p);
            _listProfiles.SelectedItem = p;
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
            _passwordUnreadable = false;
            _txtPass.Text = "";
            try { _txtPass.Text = _selected.GetPassword(); }
            catch (System.Security.Cryptography.CryptographicException) { _passwordUnreadable = true; }
            _trusted.Checked = _selected.RequireTrustedServer;
            _microphone.Checked = _selected.RedirectMicrophone;
            _playback.Checked = _selected.PlayRemoteAudio;
            _cards.Checked = _selected.RedirectSmartCards;
            _rememberDevices.Checked = _selected.HasDeviceConsent();
            _locked.Checked = _selected.LockResolution;
            _txtPass.UseSystemPasswordChar = true;

            bool isSmart = _selected.GetScaleMode() == ScaleMode.SmartScale;
            _rbSmartScale.Checked = isSmart;
            _rbAutoRes.Checked = !isSmart;

            string res = string.IsNullOrWhiteSpace(_selected.FixedResolution) ? "По размеру окна" : _selected.FixedResolution;
            int idx = _cmbResolution.Items.IndexOf(res);
            _cmbResolution.SelectedIndex = idx >= 0 ? idx : 0;

            _btnDelete.Enabled = _config.Profiles.Contains(_selected);
            _lblHint.ForeColor = Theme.Warning;
            _lblHint.Text = _passwordUnreadable ? "Пароль недоступен. Введите новый или оставьте поле пустым." : "";
        }

        private bool ApplyEditorToSelected(out bool connectionParamsChanged)
        {
            connectionParamsChanged = false;
            if (_selected == null)
            {
                AddNewProfile();
                connectionParamsChanged = true;
            }

            int parsedPort, finalPort;
            string cleanHost;
            _lblHint.ForeColor = Theme.Warning;
            if (!RdpProfile.ValidPort(_txtPort.Text.Trim(), out parsedPort) ||
                !RdpProfile.ParseHostAndPort(_txtHost.Text, parsedPort, out cleanHost, out finalPort))
            {
                _lblHint.Text = "Проверьте адрес и порт (1–65535). Для IPv6 используйте [адрес]:порт.";
                return false;
            }
            var next = _selected.Snapshot();
            next.Name = string.IsNullOrWhiteSpace(_txtName.Text) ? cleanHost : _txtName.Text.Trim();
            next.Host = cleanHost;
            next.Port = finalPort;
            next.Username = _txtUser.Text.Trim();
            next.LockResolution = _locked.Checked;
            next.RequireTrustedServer = _trusted.Checked;
            next.RedirectMicrophone = _microphone.Checked;
            next.PlayRemoteAudio = _playback.Checked;
            next.RedirectSmartCards = _cards.Checked;
            next.FixedResolution = _cmbResolution.SelectedIndex <= 0 ? "" : _cmbResolution.SelectedItem.ToString();
            if (next.LockResolution && next.FixedResolution.Length == 0)
            {
                _lblHint.Text = "Выберите разрешение, которое нужно сохранить.";
                return false;
            }
            next.SetScaleMode(_rbSmartScale.Checked ? ScaleMode.SmartScale : ScaleMode.AutoRes);
            try
            {
                if (_passwordUnreadable ? _txtPass.Text.Length > 0 : _selected.GetPassword() != _txtPass.Text)
                    next.SetPassword(_txtPass.Text);
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                _lblHint.Text = "Windows не смогла сохранить пароль. Профиль не изменён.";
                return false;
            }
            if (!_rememberDevices.Checked) next.RememberDevices(false);
            else if (!next.HasDeviceConsent())
            {
                string resources = "Буфер обмена" + (next.RedirectMicrophone ? "\nМикрофон и устройства записи" : "")
                    + (next.RedirectSmartCards ? "\nСмарт-карты и токены" : "");
                if (MessageBox.Show(this, "Разрешить доступ при каждом подключении к " + next.EndpointText +
                    " (" + next.Username + ")?\n\n" + resources +
                    "\n\nРазрешение действует и при автоматическом подключении. Выбирайте только доверенный компьютер.",
                    "Запомнить разрешение", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
                try { next.RememberDevices(true); }
                catch (System.Security.Cryptography.CryptographicException)
                {
                    _lblHint.Text = "Не удалось сохранить разрешение. Снимите флажок и повторите.";
                    return false;
                }
            }
            int index = _config.Profiles.IndexOf(_selected);
            connectionParamsChanged = !_selected.SameConnection(next);
            if (connectionParamsChanged && _liveProfileIds.Contains(next.Id) &&
                MessageBox.Show(this, "Изменение подключения закроет текущий сеанс этого компьютера. Продолжить?",
                    "SilentRDP", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
            ApplyPreferences();
            if (index < 0) _config.Profiles.Add(next);
            else _config.Profiles[index] = next;
            if (!ConfigStore.Save(_config))
            {
                if (index < 0) _config.Profiles.Remove(next);
                else _config.Profiles[index] = _selected;
                return false;
            }
            if (connectionParamsChanged && index >= 0)
            {
                _liveProfileIds.Remove(next.Id);
                ConnectionEdited?.Invoke(next.Id);
            }
            RefreshProfileList(next.Id);
            ConfigChanged?.Invoke();
            return true;
        }

        private void DeleteSelectedProfile()
        {
            if (_selected == null) return;
            string deletedId = _selected.Id;
            int index = _config.Profiles.IndexOf(_selected);
            if (index < 0) return;
            string previous = _config.LastProfileId;
            _config.Profiles.RemoveAt(index);
            if (_config.LastProfileId == deletedId)
            {
                _config.LastProfileId = _config.Profiles.FirstOrDefault()?.Id ?? "";
            }
            if (!ConfigStore.Save(_config))
            {
                _config.Profiles.Insert(index, _selected);
                _config.LastProfileId = previous;
                return;
            }
            _liveProfileIds.Remove(deletedId);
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
                g.DrawLine(pen, 244, 46, 244, 440);
            }
        }
    }
}
