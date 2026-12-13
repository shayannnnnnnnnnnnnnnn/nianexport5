using System;
using System.Threading;
using System.Windows.Forms;

namespace NianExport
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            using (var mutex = new Mutex(true, @"Local\NianExport_SingleInstance", out bool isFirst))
            {
                if (!isFirst)
                {
                    MessageBox.Show("Nian Export is already running.", "Nian Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                Logger.Initialize();
                DesktopShortcut.EnsureCreated(Logger.Write);
                ReleaseWorkingDirectory();
                PdfExporter.CleanPrintFolder();
                DwgExporter.CleanStagingFolder();
                Application.SetHighDpiMode(HighDpiMode.SystemAware);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => ReportCrash(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => ReportCrash(e.ExceptionObject as Exception);
                Application.Run(new MainForm());
            }
        }

        /// <summary>Keeps this program's current directory out of the user's folders (so they can be deleted).</summary>
        public static void ReleaseWorkingDirectory()
        {
            try { Environment.CurrentDirectory = System.IO.Path.GetTempPath(); }
            catch { /* ignore */ }
        }

        private static void ReportCrash(Exception ex)
        {
            Logger.Write("UNHANDLED: " + ex);
            MessageBox.Show("Unexpected error: " + ex?.Message + Environment.NewLine + Environment.NewLine +
                            "Log file: " + Logger.FilePath, "Nian Export", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
