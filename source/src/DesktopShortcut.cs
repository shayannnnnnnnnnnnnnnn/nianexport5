using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace NianExport
{
    /// <summary>
    /// Creates (or updates) the "Nian Export" shortcut on the user's Desktop with the Windows Shell Link API
    /// (IShellLink / IPersistFile). The same .lnk file is updated on every start, so no duplicate is created.
    /// </summary>
    internal static class DesktopShortcut
    {
        private const string ShortcutName = "Nian Export";

        public static void EnsureCreated(Action<string> log)
        {
            try
            {
                string exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe) ||
                    string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
                    return; // not started from the published EXE (for example a test host)

                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (string.IsNullOrEmpty(desktop) || !Directory.Exists(desktop)) return;
                string linkPath = Path.Combine(desktop, ShortcutName + ".lnk");
                string workDir = Path.GetDirectoryName(exe) ?? "";

                var link = (IShellLinkW)new ShellLink();
                var file = (IPersistFile)link;
                bool exists = File.Exists(linkPath);
                if (exists)
                {
                    try { file.Load(linkPath, 0); }
                    catch { exists = false; link = (IShellLinkW)new ShellLink(); file = (IPersistFile)link; }
                }
                if (exists && IsUpToDate(link, exe, workDir)) return;

                link.SetPath(exe);
                link.SetArguments("");
                link.SetWorkingDirectory(workDir);
                link.SetIconLocation(exe, 0);
                link.SetDescription("Nian Export");
                link.SetShowCmd(1); // normal window
                file.Save(linkPath, true);
                log("Desktop shortcut " + (exists ? "updated" : "created") + ": " + linkPath);
            }
            catch (Exception ex)
            {
                log("Desktop shortcut could not be created: " + ex.Message); // never blocks the program
            }
        }

        private static bool IsUpToDate(IShellLinkW link, string exe, string workDir)
        {
            var path = new StringBuilder(1024);
            link.GetPath(path, path.Capacity, IntPtr.Zero, 0);
            var dir = new StringBuilder(1024);
            link.GetWorkingDirectory(dir, dir.Capacity);
            var icon = new StringBuilder(1024);
            link.GetIconLocation(icon, icon.Capacity, out int index);
            return string.Equals(path.ToString(), exe, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(dir.ToString().TrimEnd('\\'), workDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(icon.ToString(), exe, StringComparison.OrdinalIgnoreCase) && index == 0;
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int maxPath, IntPtr findData, uint flags);
            void GetIDList(out IntPtr pidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int maxName);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int maxPath);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int maxPath);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short hotkey);
            void SetHotkey(short hotkey);
            void GetShowCmd(out int showCmd);
            void SetShowCmd(int showCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder iconPath, int maxPath, out int iconIndex);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int iconIndex);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string relativePath, uint reserved);
            void Resolve(IntPtr hwnd, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
    }
}
