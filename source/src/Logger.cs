using System;
using System.IO;
using System.Linq;
using System.Text;

namespace NianExport
{
    internal enum LogLevel { INFO, WARN, ERROR }

    internal static class Logger
    {
        private static readonly object Sync = new object();
        public static string FilePath { get; private set; } = "";

        public static void Initialize()
        {
            try
            {
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NianExport", "Logs");
                Directory.CreateDirectory(folder);

                // Housekeeping: Keep only last 30 log files
                foreach (var old in new DirectoryInfo(folder).GetFiles("NianExport_*.log").OrderByDescending(f => f.Name).Skip(29))
                {
                    try { old.Delete(); } catch { }
                }

                FilePath = Path.Combine(folder, "NianExport_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".log");
                Write(LogLevel.INFO, "Nian Export Engine Started. OS: " + Environment.OSVersion);
            }
            catch { FilePath = ""; }
        }

        public static void Write(string text)
        {
            LogLevel lvl = LogLevel.INFO;
            if (text.Contains("FATAL") || text.Contains("Failed") || text.Contains("Error")) lvl = LogLevel.ERROR;
            else if (text.Contains("Skipped") || text.Contains("Warning")) lvl = LogLevel.WARN;

            Write(lvl, text);
        }

        public static void Write(LogLevel level, string text)
        {
            if (string.IsNullOrEmpty(FilePath)) return;
            try
            {
                string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level,-5}] {text}";
                lock (Sync)
                {
                    File.AppendAllText(FilePath, line + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }
    }
}