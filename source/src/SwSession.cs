using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;

namespace NianExport
{
    /// <summary>Error that is shown to the user as-is and stops the run (not a per-file error).</summary>
    internal sealed class UserFacingException : Exception
    {
        public UserFacingException(string message) : base(message) { }
    }

    /// <summary>
    /// One SOLIDWORKS instance that belongs to this program for the whole run. The user's own SOLIDWORKS
    /// is never used, hidden or changed:
    ///  - SOLIDWORKS not running: a hidden instance is started (COM), and closed at the end.
    ///  - SOLIDWORKS running: a separate hidden instance is started (process + Running Object Table),
    ///    so the user can keep working; it is closed at the end.
    ///  - If the separate instance cannot be started: the user is asked to save and close SOLIDWORKS.
    /// While processing, the instance stays invisible (UserControl=False, Visible=False, KeepInvisible=True).
    /// </summary>
    internal sealed class SwSession : IDisposable
    {
        public const int DocPart = 1;
        public const int DocAssembly = 2;
        public const int DocDrawing = 3;
        public const int OpenSilentReadOnly = 3;

        private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(4);

        private readonly Action<string> log;
        private readonly HashSet<string> ownedDocuments = new HashSet<string>(Naming.PathComparer);
        private readonly HashSet<string> documentsBeforeRun = new HashSet<string>(Naming.PathComparer);
        private readonly HashSet<string> reportedForeign = new HashSet<string>(Naming.PathComparer);
        private Dictionary<string, int> constants;
        private object frame;
        private IntPtr frameHandle;
        private Process ownProcess;
        private WindowGuard guard;
        private bool ownsInstance;
        private bool hidden;
        private bool originalVisible;
        private bool originalUserControl;
        private bool originalKeepInvisible;
        private bool disposed;

        public object App { get; private set; }

        /// <summary>Message for the user after the run (empty when there is nothing to say).</summary>
        public string Notice { get; private set; } = "";

        private SwSession(Action<string> log)
        {
            this.log = log;
        }

        public static SwSession Start(Action<string> status, Action<string> log, Func<string, bool> askRetry)
        {
            var session = new SwSession(log);
            try
            {
                session.Launch(status, askRetry);
                session.HideForExport();
                return session;
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }

        /// <summary>Attaches to an existing application object (used by the automated tests).</summary>
        internal static SwSession Attach(object app, Action<string> log)
        {
            var session = new SwSession(log) { App = app };
            session.HideForExport();
            return session;
        }

        // ------------------------------------------------------------------ start

        private void Launch(Action<string> status, Func<string, bool> askRetry)
        {
            Type type = Type.GetTypeFromProgID("SldWorks.Application");
            if (type == null) throw new UserFacingException("SOLIDWORKS is not installed or not registered on this computer.");
            OwnedInstanceFile.KillLeftover(log);

            if (!UserSolidWorksRunning())
            {
                status("Starting SOLIDWORKS in the background (this can take a minute)...");
                StartWithCom(type);
                return;
            }

            status("Your SOLIDWORKS is open and will not be touched. Starting a separate hidden SOLIDWORKS for the export (this can take a minute)...");
            try
            {
                StartSeparateInstance();
                return;
            }
            catch (Exception ex)
            {
                log("A separate SOLIDWORKS instance could not be started: " + ex.Message);
                KillOwnProcess();
            }

            // Fallback: the export needs its own SOLIDWORKS; the user's one must be closed first.
            while (UserSolidWorksRunning())
            {
                bool retry = askRetry(
                    "SOLIDWORKS is open, and a separate background SOLIDWORKS could not be started next to it." +
                    Environment.NewLine + Environment.NewLine +
                    "Please save your work and close SOLIDWORKS, then press Retry." + Environment.NewLine +
                    "The export then starts its own hidden SOLIDWORKS and closes it when finished." +
                    Environment.NewLine + Environment.NewLine + "Press Cancel to stop the export.");
                if (!retry) throw new UserFacingException("Export cancelled: SOLIDWORKS was not closed.");
                status("Waiting for SOLIDWORKS to close...");
                for (int i = 0; i < 30 && UserSolidWorksRunning(); i++) Thread.Sleep(1000);
            }
            status("Starting SOLIDWORKS in the background (this can take a minute)...");
            StartWithCom(type);
        }

        private bool UserSolidWorksRunning()
        {
            foreach (Process process in Process.GetProcessesByName("SLDWORKS"))
            {
                if (ownProcess == null || process.Id != ownProcess.Id)
                {
                    try { if (!process.HasExited) return true; } catch { return true; }
                }
            }
            return false;
        }

        private void StartWithCom(Type type)
        {
            var before = new HashSet<int>();
            foreach (Process process in Process.GetProcessesByName("SLDWORKS")) before.Add(process.Id);
            ReplaceGuard(new WindowGuard(WindowGuard.NewSolidWorksProcess(before), log));
            App = Activator.CreateInstance(type);
            ownsInstance = true;
            foreach (Process process in Process.GetProcessesByName("SLDWORKS"))
            {
                if (!before.Contains(process.Id)) ownProcess = process;
            }
            OwnedInstanceFile.Save(ownProcess);
            TrySet(App, "UserControl", false);
            TrySet(App, "Visible", false);
            log("SOLIDWORKS started by this program (COM, PID " + (ownProcess?.Id.ToString() ?? "?") + "). Revision: " + Revision());
            WaitForStartup();
        }

        private void StartSeparateInstance()
        {
            string exe = SolidWorksExecutable();
            // /r = no splash screen, /b = background mode (ignored by versions that do not support it).
            var info = new ProcessStartInfo(exe, "/r /b")
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(exe),
                WindowStyle = ProcessWindowStyle.Hidden
            };
            ownProcess = Process.Start(info);
            if (ownProcess == null) throw new InvalidOperationException("Process.Start returned nothing for " + exe);
            int pid = ownProcess.Id;
            ReplaceGuard(new WindowGuard(id => id == pid, log));
            OwnedInstanceFile.Save(ownProcess);
            ownsInstance = true;
            string monikerName = "SolidWorks_PID_" + ownProcess.Id;
            var deadline = DateTime.Now + StartupTimeout;
            while (App == null)
            {
                if (ownProcess.HasExited) throw new InvalidOperationException("The separate SOLIDWORKS process exited during startup.");
                if (DateTime.Now > deadline) throw new TimeoutException("The separate SOLIDWORKS did not register '" + monikerName + "' in time.");
                App = RunningObjectTable.Find(monikerName);
                if (App == null) Thread.Sleep(1000);
            }
            TrySet(App, "UserControl", false);
            TrySet(App, "Visible", false);
            log("Separate SOLIDWORKS started (PID " + ownProcess.Id + ", " + exe + "). Revision: " + Revision());
            WaitForStartup();
        }

        private string SolidWorksExecutable()
        {
            foreach (Process process in Process.GetProcessesByName("SLDWORKS"))
            {
                try
                {
                    string path = process.MainModule.FileName;
                    if (File.Exists(path)) return path;
                }
                catch
                {
                    // Try the next source.
                }
            }
            Type type = Type.GetTypeFromProgID("SldWorks.Application");
            using (var key = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"CLSID\" + type.GUID.ToString("B") + @"\LocalServer32"))
            {
                string command = (key?.GetValue("") as string ?? "").Trim();
                if (command.StartsWith("\"")) command = command.Substring(1, command.IndexOf('"', 1) - 1);
                else if (command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) > 0)
                    command = command.Substring(0, command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) + 4);
                if (File.Exists(command)) return command;
            }
            throw new FileNotFoundException("SLDWORKS.exe could not be located.");
        }

        private void WaitForStartup()
        {
            var deadline = DateTime.Now.AddMinutes(10);
            while (DateTime.Now < deadline)
            {
                if (ownProcess != null && ownProcess.HasExited) throw new UserFacingException("SOLIDWORKS closed during startup.");
                bool completed;
                try { completed = Com.Bool(Com.Get(App, "StartupProcessCompleted")); }
                catch { break; } // Property not available: continue without waiting.
                if (completed) break;
                Thread.Sleep(1000);
            }
        }

        private string Revision() => SafeString(() => Com.Str(Com.Get(App, "RevisionNumber")));

        private void HideForExport()
        {
            // Documents already open (only possible with Attach) are never closed by this program.
            foreach (object doc in Documents()) documentsBeforeRun.Add(PathName(doc));

            frame = Com.Call(App, "Frame");
            frameHandle = FrameHandle();
            originalVisible = Com.Bool(Com.Get(App, "Visible"));
            originalUserControl = Com.Bool(Com.Get(App, "UserControl"));
            originalKeepInvisible = Com.Bool(Com.Get(frame, "KeepInvisible"));

            Com.Set(App, "UserControl", false);
            Com.Set(App, "Visible", false);
            Com.Set(frame, "KeepInvisible", true);
            hidden = true;
            guard?.StopHiding(); // the instance now keeps itself invisible
        }

        private void ReplaceGuard(WindowGuard next)
        {
            guard?.Dispose();
            guard = next;
        }

        private IntPtr FrameHandle()
        {
            try { return new IntPtr(Convert.ToInt64(Com.Call(frame, "GetHWndx64"))); }
            catch
            {
                try { return new IntPtr(Com.Int(Com.Call(frame, "GetHWnd"))); }
                catch { return IntPtr.Zero; }
            }
        }

        // ------------------------------------------------------------------ end

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (App != null)
            {
                bool foreignDocuments = false;
                try
                {
                    CloseProcessingDocuments();
                    foreignDocuments = ForeignDocuments().Count > 0;
                }
                catch (Exception ex)
                {
                    log("Cleanup: " + ex.Message);
                }

                if (ownsInstance && !foreignDocuments)
                {
                    log("Closing the SOLIDWORKS instance of this program.");
                    try { Com.Call(App, "ExitApp"); } catch (Exception ex) { log("ExitApp: " + ex.Message); }
                }
                else if (ownsInstance)
                {
                    // Someone opened their own document in the background instance (for example by
                    // double-clicking a file): never close it - hand the instance over to the user.
                    TrySet(frame, "KeepInvisible", false);
                    TrySet(App, "Visible", true);
                    TrySet(App, "UserControl", true);
                    Notice = "Some documents were opened in the export's background SOLIDWORKS during the run " +
                             "(for example by double-clicking a file). That SOLIDWORKS window was made visible and left open " +
                             "so you can save your work.";
                    log(Notice);
                    ownProcess = null; // now belongs to the user
                }
                else if (hidden)
                {
                    TrySet(frame, "KeepInvisible", originalKeepInvisible);
                    TrySet(App, "Visible", originalVisible);
                    TrySet(App, "UserControl", originalUserControl);
                }
                hidden = false;
                Com.Release(frame);
                Com.Release(App);
                frame = null;
                App = null;
            }

            if (ownProcess != null)
            {
                try
                {
                    if (!ownProcess.WaitForExit(60000))
                    {
                        log("SOLIDWORKS did not exit within 60 seconds; ending the process of this program's instance.");
                        KillOwnProcess();
                    }
                }
                catch (Exception ex)
                {
                    log("Waiting for SOLIDWORKS to exit: " + ex.Message);
                }
            }
            ReplaceGuard(null);
            OwnedInstanceFile.Clear();
        }

        private void KillOwnProcess()
        {
            try
            {
                if (ownProcess != null && !ownProcess.HasExited)
                {
                    ownProcess.Kill();
                    ownProcess.WaitForExit(20000);
                }
            }
            catch (Exception ex)
            {
                log("Ending SOLIDWORKS process: " + ex.Message);
            }
            ownProcess = null;
            App = null;
            OwnedInstanceFile.Clear();
        }

        /// <summary>True when an exception means the SOLIDWORKS process crashed or is no longer reachable.</summary>
        public static bool IsConnectionLost(Exception ex)
        {
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                if (e is InvalidComObjectException) return true;
                switch ((uint)e.HResult)
                {
                    case 0x800706BA: // RPC server unavailable
                    case 0x800706BE: // remote procedure call failed
                    case 0x80010108: // object disconnected from its clients
                    case 0x800401FD: // object not connected to server
                        return true;
                }
            }
            return false;
        }

        /// <summary>Ends a crashed/unresponsive instance without trying to talk to it.</summary>
        public void Abandon()
        {
            if (disposed) return;
            disposed = true;
            log("Abandoning the SOLIDWORKS instance (connection lost).");
            frame = null;
            KillOwnProcess();
            ReplaceGuard(null);
        }

        // ------------------------------------------------------------------ documents

        public int DocumentCount()
        {
            try { return Com.Int(Com.Call(App, "GetDocumentCount")); }
            catch { return 0; }
        }

        public object[] Documents()
        {
            if (DocumentCount() == 0) return System.Array.Empty<object>();
            return Com.Array(Com.Call(App, "GetDocuments"));
        }

        public object GetOpenDocument(string path)
        {
            try { return Com.Call(App, "GetOpenDocumentByName", path); }
            catch { return null; }
        }

        public static string Title(object doc) => Com.Str(Com.Call(doc, "GetTitle"));

        public static string PathName(object doc)
        {
            try { return Com.Str(Com.Call(doc, "GetPathName")); }
            catch { return ""; }
        }

        /// <summary>OpenDoc6 (silent + read-only) followed by the Annotation Update check for drawings.</summary>
        public object OpenDocument(string path, int kind, out int errors, out int warnings)
        {
            var args = new object[] { path, kind, OpenSilentReadOnly, "", 0, 0 };
            object doc;
            try
            {
                doc = Com.CallRef(App, "OpenDoc6", args, 4, 5);
            }
            finally
            {
                errors = Com.Int(args[4]);
                warnings = Com.Int(args[5]);
            }
            if (doc != null)
            {
                RememberOwned(doc, path);
                if (kind == DocDrawing) ConfirmAnnotationUpdate(path);
            }
            return doc;
        }

        /// <summary>Opens a document unless it is already open (PartsListOpen in the macros).</summary>
        public object GetOrOpen(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            object doc = GetOpenDocument(path);
            if (doc != null) return doc;
            int kind;
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".sldprt": kind = DocPart; break;
                case ".sldasm": kind = DocAssembly; break;
                case ".slddrw": kind = DocDrawing; break;
                default: return null;
            }
            return OpenDocument(path, kind, out _, out _);
        }

        public object ActivateDocument(object doc, out int activationError)
        {
            var args = new object[] { Title(doc), false, 2, 0 }; // 2 = do not rebuild
            object active = null;
            try
            {
                active = Com.CallRef(App, "ActivateDoc3", args, 3);
            }
            catch (Exception ex)
            {
                log("ActivateDoc3: " + ex.Message);
            }
            activationError = Com.Int(args[3]);
            return active;
        }

        /// <summary>Documents opened by this program, plus everything they reference.</summary>
        private void RememberOwned(object doc, string path)
        {
            ownedDocuments.Add(path);
            try
            {
                foreach (object item in Com.Array(Com.Call(doc, "GetDependencies2", true, true, false)))
                {
                    string dependency = Com.Str(item);
                    if (dependency.IndexOf('\\') >= 0 && dependency.IndexOf(".sld", StringComparison.OrdinalIgnoreCase) >= 0)
                        ownedDocuments.Add(dependency);
                }
            }
            catch (Exception ex)
            {
                log("GetDependencies2 '" + path + "': " + ex.Message);
            }
        }

        private static bool IsVisibleDocument(object doc)
        {
            try { return Com.Bool(Com.Get(doc, "Visible")); }
            catch { return true; } // unknown: treat as a user document (never closed)
        }

        /// <summary>
        /// Closes the documents of this export: those it opened (and their references) and hidden
        /// documents loaded as references. A visible document this program did not open, and every
        /// document that was open before the run, is never closed.
        /// </summary>
        public void CloseProcessingDocuments()
        {
            var titles = new List<string>();
            foreach (object doc in Documents())
            {
                string path = PathName(doc);
                if (documentsBeforeRun.Contains(path)) continue;
                if (ownedDocuments.Contains(path) || !IsVisibleDocument(doc))
                {
                    titles.Add(Title(doc));
                }
                else if (reportedForeign.Add(path))
                {
                    log("Document not opened by this export is left open: " + path);
                }
            }
            foreach (string title in titles)
            {
                try { Com.Call(App, "CloseDoc", title); }
                catch (Exception ex) { log("CloseDoc '" + title + "': " + ex.Message); }
            }
        }

        /// <summary>Visible documents in this instance that were not opened by the export.</summary>
        private List<string> ForeignDocuments()
        {
            var foreign = new List<string>();
            foreach (object doc in Documents())
            {
                string path = PathName(doc);
                if (!ownedDocuments.Contains(path) && IsVisibleDocument(doc)) foreign.Add(path);
            }
            return foreign;
        }

        // ------------------------------------------------------------------ custom properties

        public string GetProperty(object model, string name)
        {
            if (model == null) return "";
            try
            {
                object extension = Com.Get(model, "Extension");
                string value = ReadProperty(Com.Get(extension, "CustomPropertyManager", ""), name);
                if (value.Length > 0) return value;
                foreach (object config in Com.Array(Com.Call(model, "GetConfigurationNames")))
                {
                    value = ReadProperty(Com.Get(extension, "CustomPropertyManager", Com.Str(config)), name);
                    if (value.Length > 0) return value;
                }
            }
            catch (Exception ex)
            {
                log("Property '" + name + "': " + ex.Message);
            }
            return "";
        }

        private static string ReadProperty(object manager, string name)
        {
            if (manager == null) return "";
            var args = new object[] { name, false, "", "" };
            Com.CallRef(manager, "Get4", args, 2, 3);
            string resolved = Naming.VbTrim(Com.Str(args[3]));
            if (resolved.Length > 0) return resolved;
            return Naming.VbTrim(Com.Str(args[2]));
        }

        public string GetPropertyAlias(object model, params string[] names)
        {
            string value = "";
            foreach (string name in names)
            {
                value = GetProperty(model, name);
                if (!Naming.IsBlank(value)) break;
            }
            return value;
        }

        // ------------------------------------------------------------------ constants & Annotation Update

        /// <summary>Lets automated tests supply type-library constants (no SOLIDWORKS install there).</summary>
        internal void SetConstantsForTesting(Dictionary<string, int> values) { constants = values; }

        public bool TryConstant(string name, out int value)
        {
            if (constants == null)
            {
                string folder = InstallFolder();
                constants = TypeLibConstants.Load(new[]
                {
                    Path.Combine(folder, "swconst.tlb"),
                    Path.Combine(folder, "swcommands.tlb")
                }, log);
            }
            return constants.TryGetValue(name, out value);
        }

        private string InstallFolder()
        {
            try
            {
                string path = Com.Str(Com.Call(App, "GetExecutablePath"));
                if (path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) path = Path.GetDirectoryName(path);
                if (Directory.Exists(path)) return path;
            }
            catch (Exception ex)
            {
                log("GetExecutablePath: " + ex.Message);
            }
            foreach (Process process in Process.GetProcessesByName("SLDWORKS"))
            {
                try { return Path.GetDirectoryName(process.MainModule.FileName); }
                catch { /* try next */ }
            }
            return @"C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS";
        }

        private void ConfirmAnnotationUpdate(string path)
        {
            Thread.Sleep(150);
            if (!AnnotationPanelVisible()) return;
            if (!TryConstant("swCommands_PmOK", out int pmOk))
                throw new InvalidOperationException("Annotation Update is open, but swCommands_PmOK could not be read from swcommands.tlb: " + path);
            bool accepted = false;
            try { accepted = Com.Bool(Com.Call(App, "RunCommand", pmOk, "")); }
            catch (Exception ex) { log("RunCommand(PmOK): " + ex.Message); }
            Thread.Sleep(300);
            if (!accepted || AnnotationPanelVisible())
                throw new InvalidOperationException("Could not confirm Annotation Update: " + path);
            log("Annotation Update confirmed: " + path);
        }

        private bool AnnotationPanelVisible()
        {
            if (frameHandle == IntPtr.Zero) return false;
            return FindAnnotationChild(frameHandle, 0);
        }

        // Same search as modAnnotationUpdate (v2): the window's own WS_VISIBLE style is checked,
        // because the frame itself is hidden during the export.
        private static bool FindAnnotationChild(IntPtr parent, int depth)
        {
            if (depth > 64) return false;
            IntPtr child = Win32.GetWindow(parent, Win32.GW_CHILD);
            var buffer = new StringBuilder(512);
            while (child != IntPtr.Zero)
            {
                if (Win32.HasVisibleStyle(child))
                {
                    buffer.Clear();
                    Win32.InternalGetWindowText(child, buffer, buffer.Capacity);
                    if (string.Equals(buffer.ToString().Trim(' '), "Annotation Update", StringComparison.OrdinalIgnoreCase)) return true;
                    if (FindAnnotationChild(child, depth + 1)) return true;
                }
                child = Win32.GetWindow(child, Win32.GW_HWNDNEXT);
            }
            return false;
        }

        // ------------------------------------------------------------------ helpers

        private void TrySet(object target, string name, object value)
        {
            if (target == null) return;
            try { Com.Set(target, name, value); }
            catch (Exception ex) { log("Set " + name + ": " + ex.Message); }
        }

        private static string SafeString(Func<string> read)
        {
            try { return read(); }
            catch { return "?"; }
        }
    }

    internal static class Win32
    {
        public const int SW_SHOWMINNOACTIVE = 7;
        public const int SW_RESTORE = 9;
        public const uint GW_HWNDNEXT = 2;
        public const uint GW_CHILD = 5;
        private const int GWL_STYLE = -16;
        private const long WS_VISIBLE = 0x10000000L;

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsIconic(IntPtr hwnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ShowWindow(IntPtr hwnd, int command);

        [DllImport("user32.dll")]
        public static extern IntPtr GetWindow(IntPtr hwnd, uint command);

        // Reads the stored window text without sending a message (cannot hang on a busy SOLIDWORKS).
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int InternalGetWindowText(IntPtr hwnd, StringBuilder text, int maxCount);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

        public static bool HasVisibleStyle(IntPtr hwnd) => (GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64() & WS_VISIBLE) != 0;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateFileW(string fileName, uint access, uint share, IntPtr security,
            uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr handle);

        /// <summary>True when the file can be opened for reading with no sharing (no other process has it open).</summary>
        public static bool CanOpenExclusively(string path)
        {
            IntPtr handle;
            try
            {
                handle = CreateFileW(path, 0x80000000u, 0, IntPtr.Zero, 3, 0x80, IntPtr.Zero);
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                return true; // Not Windows (automated tests): no lock check available.
            }
            if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return false;
            CloseHandle(handle);
            return true;
        }
    }

    /// <summary>Finds an object registered in the COM Running Object Table by its display name.</summary>
    internal static class RunningObjectTable
    {
        [DllImport("ole32.dll")]
        private static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable table);

        [DllImport("ole32.dll")]
        private static extern int CreateBindCtx(int reserved, out IBindCtx context);

        public static object Find(string name)
        {
            if (GetRunningObjectTable(0, out IRunningObjectTable table) != 0 || table == null) return null;
            if (CreateBindCtx(0, out IBindCtx context) != 0) return null;
            table.EnumRunning(out IEnumMoniker monikers);
            monikers.Reset();
            var buffer = new IMoniker[1];
            while (monikers.Next(1, buffer, IntPtr.Zero) == 0)
            {
                IMoniker moniker = buffer[0];
                try
                {
                    moniker.GetDisplayName(context, null, out string displayName);
                    if (string.Equals((displayName ?? "").TrimStart('!'), name, StringComparison.OrdinalIgnoreCase))
                    {
                        table.GetObject(moniker, out object found);
                        return found;
                    }
                }
                catch
                {
                    // Entries of other programs may refuse GetDisplayName; skip them.
                }
                finally
                {
                    Marshal.ReleaseComObject(moniker);
                }
            }
            return null;
        }
    }

    /// <summary>
    /// Remembers the hidden SOLIDWORKS of this program (PID + start time). If the program is closed
    /// abnormally, the next run ends that leftover hidden instance - never any other SOLIDWORKS.
    /// </summary>
    internal static class OwnedInstanceFile
    {
        private static string FilePath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NianExport", "background-solidworks.txt");

        public static void Save(Process process)
        {
            if (process == null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, process.Id + "|" + process.StartTime.ToUniversalTime().Ticks);
            }
            catch
            {
                // Optional safety feature only.
            }
        }

        public static void Clear()
        {
            try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { /* ignore */ }
        }

        public static void KillLeftover(Action<string> log)
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                string[] parts = File.ReadAllText(FilePath).Split('|');
                Clear();
                if (parts.Length != 2) return;
                Process process = Process.GetProcessById(int.Parse(parts[0]));
                if (!string.Equals(process.ProcessName, "SLDWORKS", StringComparison.OrdinalIgnoreCase)) return;
                if (process.StartTime.ToUniversalTime().Ticks != long.Parse(parts[1])) return; // PID reused by another process
                log("Ending a hidden SOLIDWORKS left over from an interrupted earlier run (PID " + process.Id + ").");
                process.Kill();
                process.WaitForExit(20000);
            }
            catch
            {
                // Process already gone or not accessible.
            }
        }
    }
}
