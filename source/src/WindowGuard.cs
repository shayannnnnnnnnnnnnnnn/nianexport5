using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace NianExport
{
    /// <summary>
    /// Watches only the SOLIDWORKS process started by this program (never the user's SOLIDWORKS):
    ///  - during startup, its windows (splash/frame) are hidden as soon as they appear, so nothing flashes;
    ///  - the harmless startup message "log/journal file could not be deleted" (shown when a second
    ///    SOLIDWORKS starts next to an open one) is confirmed with OK automatically.
    /// Any other dialog is left visible, so a real question can still be answered.
    /// </summary>
    internal sealed class WindowGuard : IDisposable
    {
        private const int SW_HIDE = 0;
        private const uint WM_COMMAND = 0x0111;
        private const int IDOK = 1;

        private readonly Func<int, bool> isTarget;
        private readonly Action<string> log;
        private readonly Thread thread;
        private readonly HashSet<IntPtr> reported = new HashSet<IntPtr>();
        private readonly HashSet<IntPtr> confirmed = new HashSet<IntPtr>();
        private volatile bool hideWindows = true;
        private volatile bool stop;

        public WindowGuard(Func<int, bool> isTarget, Action<string> log)
        {
            this.isTarget = isTarget;
            this.log = log;
            thread = new Thread(Run) { IsBackground = true, Name = "SOLIDWORKS window guard" };
            thread.Start();
        }

        /// <summary>Startup finished and SOLIDWORKS keeps itself invisible: stop hiding windows.</summary>
        public void StopHiding() => hideWindows = false;

        public void Dispose()
        {
            stop = true;
            try { thread.Join(2000); } catch { /* ignore */ }
        }

        private void Run()
        {
            // Event hook: called as soon as any window is shown (dispatched by the message loop below),
            // so a SOLIDWORKS window is hidden before it is painted. The 10 ms scan is a fallback.
            WinEventProc onShow = (hook, eventType, hwnd, idObject, idChild, eventThread, time) =>
            {
                try
                {
                    if (idObject != 0 || hwnd == IntPtr.Zero || GetAncestor(hwnd, GA_ROOT) != hwnd) return;
                    GetWindowThreadProcessId(hwnd, out uint pid);
                    if (pid != 0 && isTarget((int)pid) && IsWindowVisible(hwnd)) Handle(hwnd);
                }
                catch
                {
                    // The scan below handles the window instead.
                }
            };
            IntPtr eventHook = IntPtr.Zero;
            try { eventHook = SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, IntPtr.Zero, onShow, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS); }
            catch { /* scan only */ }
            try
            {
                RunLoop();
            }
            finally
            {
                if (eventHook != IntPtr.Zero) UnhookWinEvent(eventHook);
                GC.KeepAlive(onShow);
            }
        }

        private void RunLoop()
        {
            while (!stop)
            {
                while (PeekMessageW(out MSG message, IntPtr.Zero, 0, 0, PM_REMOVE)) DispatchMessageW(ref message);
                try
                {
                    var windows = new List<IntPtr>();
                    EnumWindows((hwnd, _) =>
                    {
                        if (IsWindowVisible(hwnd))
                        {
                            GetWindowThreadProcessId(hwnd, out uint pid);
                            if (pid != 0 && isTarget((int)pid)) windows.Add(hwnd);
                        }
                        return true;
                    }, IntPtr.Zero);
                    foreach (IntPtr hwnd in windows) Handle(hwnd);
                }
                catch (Exception ex)
                {
                    log("Window guard: " + ex.Message);
                    Thread.Sleep(500);
                }
                MsgWaitForMultipleObjects(0, null, false, 10, QS_ALLINPUT);
            }
        }

        private void Handle(IntPtr hwnd)
        {
            if (ClassName(hwnd) == "#32770") // dialog / message box
            {
                string text = DialogText(hwnd);
                if (IsLogFileMessage(text))
                {
                    if (confirmed.Add(hwnd))
                    {
                        PressOk(hwnd);
                        log("SOLIDWORKS startup message confirmed automatically: " + OneLine(text));
                    }
                    return;
                }
                if (reported.Add(hwnd)) log("SOLIDWORKS dialog left visible for the user: " + OneLine(text));
                return;
            }
            if (!hideWindows) return;
            ShowWindowAsync(hwnd, SW_HIDE); // asynchronous: a busy SOLIDWORKS can never block the guard
            if (reported.Add(hwnd)) log("Hidden SOLIDWORKS startup window: '" + WindowText(hwnd) + "' (" + ClassName(hwnd) + ")");
        }

        /// <summary>"Log file could not be deleted" / journal file messages of a second SOLIDWORKS.</summary>
        public static bool IsLogFileMessage(string text)
        {
            string lower = (text ?? "").ToLowerInvariant();
            bool cannotDelete = lower.Contains("could not be deleted") || lower.Contains("cannot be deleted") ||
                                lower.Contains("can not be deleted") || lower.Contains("unable to delete") ||
                                lower.Contains("could not delete") || lower.Contains("failed to delete");
            return cannotDelete && (lower.Contains("log") || lower.Contains("journal") || lower.Contains(".swj"));
        }

        private static void PressOk(IntPtr dialog)
        {
            IntPtr ok = IntPtr.Zero;
            EnumChildWindows(dialog, (child, _) =>
            {
                if (ClassName(child) == "Button" && WindowText(child).Replace("&", "").Trim().Equals("OK", StringComparison.OrdinalIgnoreCase))
                {
                    ok = child;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            int id = ok != IntPtr.Zero ? GetDlgCtrlID(ok) : IDOK;
            // Posted (not sent), so a busy SOLIDWORKS can never block this program.
            PostMessage(dialog, WM_COMMAND, new IntPtr(id & 0xFFFF), ok);
        }

        private static string DialogText(IntPtr dialog)
        {
            var text = new StringBuilder(WindowText(dialog));
            EnumChildWindows(dialog, (child, _) =>
            {
                string part = WindowText(child);
                if (part.Length > 0) text.Append(" | ").Append(part);
                return true;
            }, IntPtr.Zero);
            return text.ToString();
        }

        private static string OneLine(string text) => (text ?? "").Replace("\r", " ").Replace("\n", " ");

        private static string WindowText(IntPtr hwnd)
        {
            var buffer = new StringBuilder(1024);
            InternalGetWindowText(hwnd, buffer, buffer.Capacity);
            return buffer.ToString();
        }

        private static string ClassName(IntPtr hwnd)
        {
            var buffer = new StringBuilder(256);
            GetClassName(hwnd, buffer, buffer.Capacity);
            return buffer.ToString();
        }

        /// <summary>Process-id filter for a SOLIDWORKS started by COM (new SLDWORKS process, first one only).</summary>
        public static Func<int, bool> NewSolidWorksProcess(HashSet<int> existing)
        {
            var names = new Dictionary<int, bool>();
            int locked = 0;
            return pid =>
            {
                if (locked != 0) return pid == locked;
                if (existing.Contains(pid)) return false;
                if (!names.TryGetValue(pid, out bool isSolidWorks))
                {
                    try { isSolidWorks = string.Equals(Process.GetProcessById(pid).ProcessName, "SLDWORKS", StringComparison.OrdinalIgnoreCase); }
                    catch { isSolidWorks = false; }
                    names[pid] = isSolidWorks;
                }
                if (isSolidWorks) locked = pid;
                return isSolidWorks;
            };
        }

        private const uint EVENT_OBJECT_SHOW = 0x8002;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
        private const uint GA_ROOT = 2;
        private const uint PM_REMOVE = 1;
        private const uint QS_ALLINPUT = 0x04FF;

        private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint eventThread, uint time);

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public int x; public int y; }

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc callback,
            uint processId, uint threadId, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWinEvent(IntPtr hook);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PeekMessageW(out MSG message, IntPtr hwnd, uint min, uint max, uint remove);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessageW(ref MSG message);

        [DllImport("user32.dll")]
        private static extern uint MsgWaitForMultipleObjects(uint count, IntPtr[] handles, bool waitAll, uint milliseconds, uint wakeMask);

        private delegate bool EnumProc(IntPtr hwnd, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumChildWindows(IntPtr parent, EnumProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindowAsync(IntPtr hwnd, int command);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int InternalGetWindowText(IntPtr hwnd, StringBuilder text, int maxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int maxCount);

        [DllImport("user32.dll")]
        private static extern int GetDlgCtrlID(IntPtr hwnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    }
}
