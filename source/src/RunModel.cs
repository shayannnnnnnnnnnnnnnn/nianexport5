using System;
using System.Collections.Generic;

namespace NianExport
{
    internal sealed class RunRequest
    {
        public bool Dwg;
        public bool Pdf;
        public NamingMethod Method;
        public SourceMode Source;
        public string Folder = "";
        public List<string> Files = new List<string>();
    }

    internal sealed class StageResult
    {
        /// <summary>Full message (written to the log).</summary>
        public string Message = "";
        public bool Cancelled;
        public string ReportPath = "";
        public string OutputFolder = "";

        // Data for the short summary shown to the user.
        public string Title = "";
        public string OutputKind = "files";
        public int Created;
        public int Failed;
        public int ToLayout;
        public int FromDrawing;
        public string Info = "";
        public readonly List<string> Failures = new List<string>();
        public readonly SortedDictionary<string, int> Skipped = new SortedDictionary<string, int>();
        public readonly List<string> Warnings = new List<string>();

        private const int MaxListedFailures = 5;

        /// <summary>Collects created/failed/skipped information from the report rows.</summary>
        public void Summarize(string title, string outputKind, IEnumerable<string[]> rows, int created, int failed, int toLayout)
        {
            Title = title;
            OutputKind = outputKind;
            Created = created;
            Failed = failed;
            ToLayout = toLayout;
            foreach (string[] row in rows)
            {
                string status = row[1] ?? "";
                if (status.StartsWith("Failed", StringComparison.Ordinal)) Failures.Add(ShortFailure(row));
                else if (status.StartsWith("Skipped - ", StringComparison.Ordinal))
                {
                    string reason = status.Substring("Skipped - ".Length);
                    if (reason == "matching Drawing missing") reason = "no same-name Drawing";
                    Skipped[reason] = Skipped.TryGetValue(reason, out int n) ? n + 1 : 1;
                }
            }
        }

        private static string ShortFailure(string[] row)
        {
            string file = Naming.LeafName(row[2]);
            if (file.Length == 0) file = Naming.LeafName(row[3]); // Part not known yet: name the Drawing
            string status = row[1];
            string reason = status.StartsWith("Failed - ", StringComparison.Ordinal) ? status.Substring(9) : status;
            string note = row[row.Length - 1] ?? "";
            int runtime = note.IndexOf("Runtime error: ", StringComparison.Ordinal);
            if (runtime >= 0) reason = note.Substring(runtime + "Runtime error: ".Length);
            else if (reason == "PDF print" && note.Length > 0) reason = note;
            // Short form: no internal API name prefix ("OpenDoc6: ...") and file names instead of full paths.
            var prefix = System.Text.RegularExpressions.Regex.Match(reason, @"^[A-Za-z0-9_]+: ");
            if (prefix.Success) reason = reason.Substring(prefix.Length);
            for (int i = 2; i <= 3 && i < row.Length; i++)
            {
                if (!string.IsNullOrEmpty(row[i])) reason = reason.Replace(row[i], Naming.LeafName(row[i]));
            }
            reason = reason.TrimEnd(':', ' ');
            reason = reason.Replace("\r", " ").Replace("\n", " ").Trim();
            if (reason.Length > 110) reason = reason.Substring(0, 107) + "...";
            return file + ": " + reason;
        }

        public string Summary()
        {
            string nl = Environment.NewLine;
            if (Info.Length > 0) return Title + ": " + Info;
            var text = new System.Text.StringBuilder();
            text.Append(Title).Append(": ").Append(Created).Append(' ').Append(OutputKind).Append(" created");
            if (Failed > 0) text.Append(", ").Append(Failed).Append(" failed");
            int skipped = 0;
            foreach (int n in Skipped.Values) skipped += n;
            if (skipped > 0) text.Append(", ").Append(skipped).Append(" skipped");
            if (Cancelled) text.Append(nl).Append("   CANCELLED - only completed files are in the report.");
            if (ToLayout > 0) text.Append(nl).Append("   Sent to Layout (no valid thickness): ").Append(ToLayout);
            if (FromDrawing > 0)
                text.Append(nl).Append(OutputKind == "DWG" ? "   Others folder (Part without Sheet-Metal, DWG of the Drawing): "
                                                           : "   Others folder (Part without Sheet-Metal): ").Append(FromDrawing);
            foreach (var pair in Skipped) text.Append(nl).Append("   Skipped - ").Append(pair.Key).Append(": ").Append(pair.Value);
            if (Failures.Count > 0)
            {
                text.Append(nl).Append("   Failed:");
                for (int i = 0; i < Failures.Count && i < MaxListedFailures; i++) text.Append(nl).Append("     - ").Append(Failures[i]);
                if (Failures.Count > MaxListedFailures)
                    text.Append(nl).Append("     ... and ").Append(Failures.Count - MaxListedFailures).Append(" more (see the Excel report)");
            }
            foreach (string warning in Warnings) text.Append(nl).Append("   ").Append(warning);
            if (ReportPath.Length > 0) text.Append(nl).Append("   Report: ").Append(Naming.LeafName(ReportPath));
            return text.ToString();
        }
    }

    internal interface IRunMonitor
    {
        bool CancelRequested { get; }
        void Stage(string title, int total);
        void BeginItem(string path, int ok, int failed);
        void EndItem(int completed, int ok, int failed);
        void Status(string text);
        void Log(string text);

        /// <summary>Shows a Retry/Cancel question to the user; true = Retry.</summary>
        bool AskRetry(string message);
    }

    /// <summary>Lazily starts one SOLIDWORKS session that is shared by the DWG and PDF stages.</summary>
    internal sealed class SessionProvider : IDisposable
    {
        private readonly IRunMonitor monitor;
        private readonly Func<SwSession> factory;
        private SwSession session;

        public SessionProvider(IRunMonitor monitor)
            : this(monitor, () => SwSession.Start(monitor.Status, monitor.Log, monitor.AskRetry))
        {
        }

        /// <summary>Notices collected from the SOLIDWORKS sessions of this run.</summary>
        public string Notice { get; private set; } = "";

        public SessionProvider(IRunMonitor monitor, Func<SwSession> factory)
        {
            this.monitor = monitor;
            this.factory = factory;
        }

        public SwSession Get()
        {
            if (session == null) session = factory();
            return session;
        }

        /// <summary>Replaces an instance that crashed or stopped answering with a new one.</summary>
        public SwSession Restart()
        {
            monitor.Log("SOLIDWORKS connection lost; starting a new instance.");
            if (session != null) session.Abandon();
            session = null;
            return Get();
        }

        public void Dispose()
        {
            if (session == null) return;
            monitor.Status("Closing processing documents and SOLIDWORKS...");
            session.Dispose();
            if (session.Notice.Length > 0) Notice = session.Notice;
            session = null;
        }
    }
}
