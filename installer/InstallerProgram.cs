using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SilentRDP.Installer
{
    internal static class Native
    {
        public const int WM_NCLBUTTONDOWN = 0x00A1;
        public const int HTCAPTION = 2;
        public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        public const int DWMWCP_ROUND = 2;
        public static readonly IntPtr DPI_V2 = new IntPtr(-4);

        [DllImport("user32.dll")] public static extern bool ReleaseCapture();
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

        public static void ApplyDarkRound(IntPtr hwnd)
        {
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                int pref = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
            }
            catch { }
        }
    }

    internal static class InstallEngine
    {
        public const string AppName = "SilentRDP";
        public const string Publisher = "zloyBarsuk12";
        public const string RepoUrl = "https://github.com/zloyBarsuk12/SilentRDP";
        public const string UninstallRegPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SilentRDP";
        public const string ResourceName = "SilentRDP.exe";

        public static string DefaultInstallDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);

        public static string DefaultExePath => Path.Combine(DefaultInstallDir, "SilentRDP.exe");
        public static string DefaultUninstallerPath => Path.Combine(DefaultInstallDir, "Uninstall.exe");
        public static string ProfileDataDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName);

        public static string StartMenuShortcutPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "SilentRDP.lnk");

        public static string DesktopShortcutPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "SilentRDP.lnk");

        public static string InstallerVersion
        {
            get
            {
                try
                {
                    var asm = Assembly.GetExecutingAssembly();
                    var attr = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                        asm, typeof(AssemblyInformationalVersionAttribute));
                    if (attr != null && !string.IsNullOrWhiteSpace(attr.InformationalVersion))
                        return attr.InformationalVersion.Trim();
                    var v = asm.GetName().Version;
                    if (v != null) return $"{v.Major}.{v.Minor}.{v.Build}";
                }
                catch { }
                return "1.0.0";
            }
        }

        public static bool IsAlreadyInstalled() => File.Exists(DefaultExePath);

        public static void WaitForProcessExit(int pid, int timeoutMs = 10000)
        {
            if (pid <= 0) return;
            try
            {
                using (var proc = Process.GetProcessById(pid))
                {
                    if (!proc.HasExited)
                    {
                        proc.WaitForExit(timeoutMs);
                    }
                }
            }
            catch
            {
                // Already exited
            }
        }

        public static void StopRunningInstances(string exePath)
        {
            try
            {
                string fullTarget = Path.GetFullPath(exePath);
                foreach (var proc in Process.GetProcessesByName("SilentRDP"))
                {
                    try
                    {
                        string procPath = proc.MainModule?.FileName;
                        if (string.IsNullOrEmpty(procPath) ||
                            string.Equals(Path.GetFullPath(procPath), fullTarget, StringComparison.OrdinalIgnoreCase))
                        {
                            proc.CloseMainWindow();
                            if (!proc.WaitForExit(2500))
                            {
                                proc.Kill();
                                proc.WaitForExit(2500);
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        proc.Dispose();
                    }
                }
            }
            catch { }
        }

        public static void ExtractPayloadTo(string destinationExePath)
        {
            string dir = Path.GetDirectoryName(destinationExePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string tempPath = destinationExePath + ".new";
            string backupPath = destinationExePath + ".old";

            using (var src = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
            {
                if (src == null)
                {
                    throw new InvalidOperationException("В установщике отсутствует встроенный файл SilentRDP.exe.");
                }
                using (var dst = File.Create(tempPath))
                {
                    src.CopyTo(dst);
                }
            }

            Exception lastError = null;
            for (int attempt = 0; attempt < 25; attempt++)
            {
                try
                {
                    CommitPayload(tempPath, destinationExePath, backupPath);
                    if (File.Exists(backupPath))
                    {
                        try { File.Delete(backupPath); } catch { }
                    }
                    return;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    Thread.Sleep(200);
                }
            }

            // Rollback if move failed
            try
            {
                if (!File.Exists(destinationExePath) && File.Exists(backupPath))
                    File.Move(backupPath, destinationExePath);
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch { }

            throw new IOException("Не удалось заменить SilentRDP.exe (файл занят): " + lastError?.Message, lastError);
        }

        internal static void CommitPayload(string source, string destination, string backup)
        {
            if (File.Exists(destination)) File.Replace(source, destination, backup);
            else File.Move(source, destination);
        }

        public static void CopySelfAsUninstaller()
        {
            try
            {
                string selfPath = Assembly.GetExecutingAssembly().Location;
                if (!string.Equals(Path.GetFullPath(selfPath), Path.GetFullPath(DefaultUninstallerPath), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(selfPath, DefaultUninstallerPath, overwrite: true);
                }
            }
            catch { }
        }

        public static void CreateShortcut(string shortcutPath, string targetPath, string description)
        {
            try
            {
                string dir = Path.GetDirectoryName(shortcutPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                object shell = Activator.CreateInstance(shellType);
                try
                {
                    object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
                    Type scType = shortcut.GetType();
                    scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
                    scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(targetPath) });
                    scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath + ",0" });
                    scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
                    scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                }
                finally
                {
                    Marshal.FinalReleaseComObject(shell);
                }
            }
            catch { }
        }

        public static void RegisterUninstallEntry()
        {
            using (var key = Registry.CurrentUser.CreateSubKey(UninstallRegPath))
            {
                if (key == null) return;
                long sizeKb = 200;
                try
                {
                    if (File.Exists(DefaultExePath))
                        sizeKb = Math.Max(100, (new FileInfo(DefaultExePath).Length + new FileInfo(DefaultUninstallerPath).Length) / 1024);
                }
                catch { }

                key.SetValue("DisplayName", AppName);
                key.SetValue("DisplayVersion", InstallerVersion);
                key.SetValue("Publisher", Publisher);
                key.SetValue("InstallLocation", DefaultInstallDir);
                key.SetValue("DisplayIcon", DefaultExePath + ",0");
                key.SetValue("UninstallString", $"\"{DefaultUninstallerPath}\" --uninstall");
                key.SetValue("QuietUninstallString", $"\"{DefaultUninstallerPath}\" --uninstall --silent");
                key.SetValue("URLInfoAbout", RepoUrl);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                key.SetValue("EstimatedSize", (int)sizeKb, RegistryValueKind.DWord);
            }
        }

        public static void InstallFull(bool createStartMenu, bool createDesktop, Action<int, string> progress)
        {
            progress?.Invoke(15, "Закрытие запущенных копий...");
            StopRunningInstances(DefaultExePath);

            progress?.Invoke(40, "Распаковка SilentRDP.exe...");
            Directory.CreateDirectory(DefaultInstallDir);
            ExtractPayloadTo(DefaultExePath);

            progress?.Invoke(65, "Установка компонента удаления...");
            CopySelfAsUninstaller();

            progress?.Invoke(80, "Создание ярлыков...");
            if (createStartMenu) CreateShortcut(StartMenuShortcutPath, DefaultExePath, "SilentRDP — тихий масштабируемый RDP-клиент");
            if (createDesktop) CreateShortcut(DesktopShortcutPath, DefaultExePath, "SilentRDP — тихий масштабируемый RDP-клиент");

            progress?.Invoke(92, "Регистрация в Windows...");
            RegisterUninstallEntry();

            progress?.Invoke(100, $"Готово! SilentRDP v{InstallerVersion} установлен.");
        }

        public static void RunSilentSelfUpdate(int waitPid, string targetExePath)
        {
            WaitForProcessExit(waitPid, 10000);

            string destination = !string.IsNullOrWhiteSpace(targetExePath) ? targetExePath : DefaultExePath;
            StopRunningInstances(destination);
            ExtractPayloadTo(destination);

            // If updating the standard installed copy, refresh Uninstall.exe & registry version
            bool isStandardInstall = string.Equals(
                Path.GetFullPath(destination),
                Path.GetFullPath(DefaultExePath),
                StringComparison.OrdinalIgnoreCase);

            if (isStandardInstall)
            {
                CopySelfAsUninstaller();
                RegisterUninstallEntry();
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = destination,
                WorkingDirectory = Path.GetDirectoryName(destination),
                UseShellExecute = true
            });
        }

        public static void Uninstall(bool removeProfiles)
        {
            StopRunningInstances(DefaultExePath);

            try { if (File.Exists(StartMenuShortcutPath)) File.Delete(StartMenuShortcutPath); } catch { }
            try { if (File.Exists(DesktopShortcutPath)) File.Delete(DesktopShortcutPath); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallRegPath, false); } catch { }
            try { if (File.Exists(DefaultExePath)) File.Delete(DefaultExePath); } catch { }

            if (removeProfiles)
            {
                try { if (Directory.Exists(ProfileDataDir)) Directory.Delete(ProfileDataDir, true); } catch { }
            }

            // Schedule cleanup of install directory (including running Uninstall.exe)
            try
            {
                string dir = DefaultInstallDir;
                Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"{dir}\"",
                    WindowStyle = ProcessWindowStyle.Hidden,
                    CreateNoWindow = true
                });
            }
            catch { }
        }
    }

    internal sealed class DarkButton : Control
    {
        private bool _hover;
        public Color NormalBg { get; set; } = Color.FromArgb(30, 41, 59);
        public Color HoverBg { get; set; } = Color.FromArgb(51, 65, 85);
        public Color BorderCol { get; set; } = Color.FromArgb(51, 65, 85);
        public bool DrawBorder { get; set; } = true;

        public DarkButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            ForeColor = Color.FromArgb(241, 245, 249);
            Font = new Font("Segoe UI Semibold", 9.5f);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var p = new GraphicsPath())
            {
                int d = 14;
                p.AddArc(r.X, r.Y, d, d, 180, 90);
                p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                p.CloseFigure();

                Color fill = !Enabled ? Color.FromArgb(30, 36, 48) : (_hover ? HoverBg : NormalBg);
                using (var b = new SolidBrush(fill)) g.FillPath(b, p);
                if (DrawBorder) using (var pen = new Pen(BorderCol)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height),
                Enabled ? ForeColor : Color.FromArgb(100, 116, 139),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly bool _uninstallMode;
        private readonly CheckBox _chk1;
        private readonly CheckBox _chk2;
        private readonly CheckBox _chk3;
        private readonly ProgressBar _progress;
        private readonly Label _lblStatus;
        private readonly DarkButton _btnAction;
        private readonly DarkButton _btnCancel;
        private bool _done;

        public SetupForm(bool uninstallMode)
        {
            _uninstallMode = uninstallMode;

            Text = uninstallMode ? "Удаление SilentRDP" : $"Установка SilentRDP v{InstallEngine.InstallerVersion}";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(476, 316);
            BackColor = Color.FromArgb(15, 21, 33);
            DoubleBuffered = true;

            MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    Native.ReleaseCapture();
                    Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, (IntPtr)Native.HTCAPTION, IntPtr.Zero);
                }
            };

            var btnX = new DarkButton
            {
                Text = "✕",
                Size = new Size(32, 28),
                Location = new Point(ClientSize.Width - 42, 10),
                NormalBg = BackColor,
                HoverBg = Color.FromArgb(220, 38, 38),
                DrawBorder = false
            };
            btnX.Click += (s, e) => Close();
            Controls.Add(btnX);

            var lblTitle = new Label
            {
                Text = uninstallMode
                    ? "Удаление SilentRDP"
                    : (InstallEngine.IsAlreadyInstalled()
                        ? $"Обновление SilentRDP до v{InstallEngine.InstallerVersion}"
                        : $"Установка SilentRDP v{InstallEngine.InstallerVersion}"),
                Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(241, 245, 249),
                Location = new Point(26, 22),
                Size = new Size(390, 28)
            };
            Controls.Add(lblTitle);

            var lblSub = new Label
            {
                Text = uninstallMode
                    ? $"Папка: {InstallEngine.DefaultInstallDir}"
                    : $"Папка установки: {InstallEngine.DefaultInstallDir}\nПрава администратора не требуются.",
                Font = new Font("Segoe UI", 8.8f),
                ForeColor = Color.FromArgb(148, 163, 184),
                Location = new Point(26, 56),
                Size = new Size(424, 38)
            };
            Controls.Add(lblSub);

            if (uninstallMode)
            {
                _chk1 = new CheckBox
                {
                    Text = "Также удалить сохранённые профили ПК (%AppData%\\SilentRDP)",
                    Checked = false,
                    Location = new Point(28, 114),
                    Size = new Size(420, 24),
                    ForeColor = Color.FromArgb(226, 232, 240),
                    Font = new Font("Segoe UI", 9.2f)
                };
                Controls.Add(_chk1);
            }
            else
            {
                _chk1 = new CheckBox
                {
                    Text = "Создать ярлык в меню «Пуск»",
                    Checked = true,
                    Location = new Point(28, 108),
                    Size = new Size(360, 24),
                    ForeColor = Color.FromArgb(226, 232, 240),
                    Font = new Font("Segoe UI", 9.2f)
                };
                _chk2 = new CheckBox
                {
                    Text = "Создать ярлык на рабочем столе",
                    Checked = true,
                    Location = new Point(28, 136),
                    Size = new Size(360, 24),
                    ForeColor = Color.FromArgb(226, 232, 240),
                    Font = new Font("Segoe UI", 9.2f)
                };
                _chk3 = new CheckBox
                {
                    Text = "Запустить SilentRDP после установки",
                    Checked = true,
                    Location = new Point(28, 164),
                    Size = new Size(360, 24),
                    ForeColor = Color.FromArgb(226, 232, 240),
                    Font = new Font("Segoe UI", 9.2f)
                };
                Controls.AddRange(new Control[] { _chk1, _chk2, _chk3 });
            }

            _lblStatus = new Label
            {
                Text = uninstallMode ? "Нажмите «Удалить» для удаления программы." : "Готово к установке.",
                Location = new Point(26, 206),
                Size = new Size(424, 20),
                ForeColor = Color.FromArgb(148, 163, 184),
                Font = new Font("Segoe UI", 8.8f)
            };
            Controls.Add(_lblStatus);

            _progress = new ProgressBar
            {
                Location = new Point(26, 230),
                Size = new Size(424, 10),
                Style = ProgressBarStyle.Continuous,
                Minimum = 0,
                Maximum = 100
            };
            Controls.Add(_progress);

            _btnCancel = new DarkButton
            {
                Text = "Отмена",
                Size = new Size(106, 36),
                Location = new Point(220, 260)
            };
            _btnCancel.Click += (s, e) => Close();

            _btnAction = new DarkButton
            {
                Text = uninstallMode ? "Удалить" : (InstallEngine.IsAlreadyInstalled() ? "Обновить" : "Установить"),
                Size = new Size(116, 36),
                Location = new Point(334, 260),
                NormalBg = uninstallMode ? Color.FromArgb(220, 38, 38) : Color.FromArgb(59, 130, 246),
                HoverBg = uninstallMode ? Color.FromArgb(185, 28, 28) : Color.FromArgb(37, 99, 235),
                DrawBorder = false,
                ForeColor = Color.White
            };
            _btnAction.Click += BtnAction_Click;

            Controls.Add(_btnCancel);
            Controls.Add(_btnAction);

            Load += (s, e) => Native.ApplyDarkRound(Handle);
        }

        private async void BtnAction_Click(object sender, EventArgs e)
        {
            if (_done)
            {
                Close();
                return;
            }

            _btnAction.Enabled = false;
            _btnCancel.Enabled = false;
            try
            {
                if (_uninstallMode)
                {
                    bool removeProfiles = _chk1.Checked;
                    _lblStatus.Text = "Удаление SilentRDP...";
                    _progress.Value = 50;
                    await Task.Run(() => InstallEngine.Uninstall(removeProfiles));
                    _progress.Value = 100;
                    _lblStatus.ForeColor = Color.FromArgb(34, 197, 94);
                    _lblStatus.Text = "SilentRDP успешно удалён.";
                    _btnAction.Text = "Закрыть";
                    _btnAction.Enabled = true;
                    _done = true;
                }
                else
                {
                    bool startMenu = _chk1.Checked;
                    bool desktop = _chk2.Checked;
                    bool launch = _chk3.Checked;

                    await Task.Run(() => InstallEngine.InstallFull(startMenu, desktop, (pct, msg) =>
                    {
                        BeginInvoke(new Action(() =>
                        {
                            _progress.Value = Math.Min(100, Math.Max(0, pct));
                            _lblStatus.Text = msg;
                        }));
                    }));

                    _lblStatus.ForeColor = Color.FromArgb(34, 197, 94);
                    _done = true;

                    if (launch)
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = InstallEngine.DefaultExePath,
                            WorkingDirectory = InstallEngine.DefaultInstallDir,
                            UseShellExecute = true
                        });
                        Close();
                    }
                    else
                    {
                        _btnAction.Text = "Готово";
                        _btnAction.Enabled = true;
                    }
                }
            }
            catch (Exception ex)
            {
                _lblStatus.ForeColor = Color.FromArgb(248, 113, 113);
                _lblStatus.Text = "Ошибка: " + ex.Message;
                _btnAction.Enabled = true;
                _btnCancel.Enabled = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(Color.FromArgb(46, 59, 84), 1f))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            }
        }
    }

    internal static class InstallerProgram
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try { Native.SetProcessDpiAwarenessContext(Native.DPI_V2); } catch { }

            bool isUpdate = false;
            bool isUninstall = false;
            bool isSilent = false;
            int waitPid = 0;
            string targetExe = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a.Equals("--update", StringComparison.OrdinalIgnoreCase)) isUpdate = true;
                else if (a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)) isUninstall = true;
                else if (a.Equals("--silent", StringComparison.OrdinalIgnoreCase) || a.Equals("/S", StringComparison.OrdinalIgnoreCase)) isSilent = true;
                else if (a.Equals("--pid", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) int.TryParse(args[++i], out waitPid);
                else if (a.Equals("--target", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length) targetExe = args[++i];
            }

            if (isUpdate)
            {
                try
                {
                    InstallEngine.RunSilentSelfUpdate(waitPid, targetExe);
                    return 0;
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Не удалось завершить обновление SilentRDP:\n" + ex.Message,
                        "SilentRDP Updater", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
            }

            if (isSilent && !isUninstall)
            {
                InstallEngine.InstallFull(true, true, null);
                return 0;
            }

            if (isSilent && isUninstall)
            {
                InstallEngine.Uninstall(false);
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(isUninstall));
            return 0;
        }
    }
}
