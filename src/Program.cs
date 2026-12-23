using System;
using System.IO;
using SilentRDP.Models;
using System.Threading;
using System.Windows.Forms;
using SilentRDP.UI;

namespace SilentRDP
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool createdNew;
            using (var singleInstanceMutex = new Mutex(true, @"Local\SilentRDP.SingleInstance.v1", out createdNew))
            {
                if (!createdNew)
                {
                    // Strictly one window: bring the existing SilentRDP window to the foreground and exit.
                    NativeMethods.BroadcastActivateExistingInstance();
                    return;
                }

                try
                {
                    NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
                }
                catch
                {
                    // Fallback handled by app.manifest
                }

                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => LogException(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => LogException(e.ExceptionObject as Exception);

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                AppConfig config;
                try { config = ConfigStore.Load(); }
                catch (Exception ex)
                {
                    MessageBox.Show("Не удалось открыть profiles.json. Файл сохранён без изменений. " +
                        "Проверьте копию profiles.json.bak. " + ex.Message, "SilentRDP");
                    return;
                }
                Application.Run(new MainForm(config));

                GC.KeepAlive(singleInstanceMutex);
            }
        }

        private static void LogException(Exception ex)
        {
            if (ex == null) return;
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    AppInfo.AppName);
                Directory.CreateDirectory(dir);
                string logPath = Path.Combine(dir, "error.log");
                File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}{Environment.NewLine}{Environment.NewLine}");
            }
            catch { }
        }
    }
}
