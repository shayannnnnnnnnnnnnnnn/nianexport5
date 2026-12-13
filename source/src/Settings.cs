using System;
using Microsoft.Win32;

namespace NianExport
{
    /// <summary>
    /// Remembered options. Last folders use the same registry location as the VBA macros
    /// (SaveSetting "NianSolidWorksExport", "Paths", ...), so both remember the same folders.
    /// </summary>
    internal static class Settings
    {
        private const string OptionsKey = @"Software\Nian\NianExport";
        private const string PathsKey = @"Software\VB and VBA Program Settings\NianSolidWorksExport\Paths";

        public static string Get(string name, string fallback) => Read(OptionsKey, name, fallback);
        public static void Set(string name, string value) => Write(OptionsKey, name, value);

        public static string GetFolder(string key)
        {
            string folder = Read(PathsKey, key, "");
            return System.IO.Directory.Exists(folder) ? folder : "";
        }

        public static void SetFolder(string key, string folder)
        {
            if (!string.IsNullOrWhiteSpace(folder)) Write(PathsKey, key, folder);
        }

        private static string Read(string keyPath, string name, string fallback)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
                {
                    return key?.GetValue(name) as string ?? fallback;
                }
            }
            catch
            {
                return fallback;
            }
        }

        private static void Write(string keyPath, string name, string value)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(keyPath))
                {
                    key?.SetValue(name, value ?? "");
                }
            }
            catch
            {
                // Remembering options is optional.
            }
        }
    }
}
