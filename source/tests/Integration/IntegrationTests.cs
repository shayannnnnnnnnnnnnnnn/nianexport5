using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using ClosedXML.Excel;
using FakeSw;
using NianExport;

internal sealed class TestMonitor : IRunMonitor
{
    public int CancelAfter = int.MaxValue;
    public int Ended;
    public readonly List<string> Lines = new List<string>();
    public bool CancelRequested => Ended >= CancelAfter;
    public void Stage(string title, int total) => Lines.Add("STAGE " + title + " " + total);
    public void BeginItem(string path, int ok, int failed) { }
    public void EndItem(int completed, int ok, int failed) { Ended = completed; }
    public void Status(string text) => Lines.Add("STATUS " + text);
    public void Log(string text) => Lines.Add(text);
    public bool AskRetry(string message) => false;
}

internal static class IntegrationTests
{
    private static int failures;
    private static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
        if (!ok) failures++;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(int exStyle, string className, string title, uint style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out MSG msg, IntPtr hwnd, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref MSG msg);

    [DllImport("user32.dll")]
    private static extern bool PeekMessageW(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam; public IntPtr lParam; public uint time; public int x; public int y; }

    private delegate bool EnumProc(IntPtr hwnd, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    private static int VisibleWindows(int pid)
    {
        int count = 0;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out uint owner);
            if (owner == pid && IsWindowVisible(h)) count++;
            return true;
        }, IntPtr.Zero);
        return count;
    }

    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--msgbox") return MessageBoxW(IntPtr.Zero, args[1], "SOLIDWORKS", 0);
        if (args.Length == 1 && args[0] == "--window")
        {
            // A plain top-level window that keeps showing itself, like a SOLIDWORKS frame during startup.
            IntPtr hwnd = CreateWindowExW(0, "Static", "Fake SOLIDWORKS frame", 0x10CF0000, 100, 100, 400, 300,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            var start = DateTime.Now;
            int shown = 0;
            while ((DateTime.Now - start).TotalSeconds < 8)
            {
                if ((DateTime.Now - start).TotalSeconds >= shown) { ShowWindow(hwnd, 5); shown++; } // re-shown every second
                while (PeekMessageW(out MSG msg, IntPtr.Zero, 0, 0, 1)) DispatchMessageW(ref msg);
                Thread.Sleep(10);
            }
            return 0;
        }

        PdfExporter.PdfReleaseTimeoutSeconds = 3;
        string root = Path.Combine(Path.GetTempPath(), "NianIntegration_" + Guid.NewGuid().ToString("N").Substring(0, 8));
        string src = Path.Combine(root, "پروژه ورق");          // Persian folder name on purpose
        Directory.CreateDirectory(src);
        try
        {
            var app = BuildFakeSolidWorks(src);
            string dwgSample = Path.Combine(src, "DWG", "Sample");
            string p1Out = Path.Combine(dwgSample, "Th=1.5", "[1.5]   [St-37]   P1   [2.5].dwg");
            string p6Out = Path.Combine(dwgSample, "Th=3", "[3]   [X]   P6   [1].dwg");
            Directory.CreateDirectory(Path.GetDirectoryName(p1Out));
            Directory.CreateDirectory(Path.GetDirectoryName(p6Out));
            File.WriteAllText(p1Out, "OLD1");
            File.WriteAllText(p6Out, "OLD6");

            Console.WriteLine("DWG / Sample / folder");
            var dwg = Run(app, new RunRequest { Dwg = true, Method = NamingMethod.Sample, Source = SourceMode.Folder, Folder = src }, true, out var mon);
            Check(dwg.Message.Contains("DWGs created: 7") && dwg.Message.Contains("Failed: 2"), "counts in final message");
            Check(dwg.Message.Contains("Drawings without a Part (no DWG): 2") && dwg.Message.Contains("Missing or invalid required properties: 0"), "skip counts");
            Check(dwg.Message.Contains("Sent to Layout (no valid thickness): 0"), "layout count (P4 has no Sheet-Metal -> Others)");
            string others = Path.Combine(dwgSample, "Others");
            Check(File.Exists(Path.Combine(others, "[1]   P7   [3].dwg")), "P7 (no Sheet-Metal) -> Others, placeholder left out of name");
            Check(File.Exists(Path.Combine(others, "[2]   P3   [1].dwg")), "P3 (no Sheet-Metal) -> Others");
            Check(File.ReadAllText(Path.Combine(others, "[2]   P3   [1].dwg")).StartsWith("DRAWING DWG"), "P3: Copy save refused -> fallback method saved the Drawing");
            Check(!DetailRows(dwg.ReportPath).Any(r => r[1].StartsWith("Failed") && new[] { "P3.", "P4.", "P7." }.Any(n => (r[2] + r[3]).Contains(n))),
                "Parts without Sheet-Metal never fail");
            Check(File.ReadAllText(p1Out).StartsWith("NEW DWG"), "P1 existing DWG replaced");
            Check(File.Exists(Path.Combine(dwgSample, "Th=2", "[2]   [S235]   P8   [1.2].dwg")),
                "P8 DWG: thickness from Sheet-Metal feature + Material from Drawing (same as PDF) -> Th=2");
            string p4Dwg = Path.Combine(dwgSample, "Others", "[آهن گالوانیزه]   P4.dwg");
            Check(File.Exists(p4Dwg) && File.ReadAllText(p4Dwg).StartsWith("DRAWING DWG"),
                "P4 (no thickness, no Sheet-Metal) -> DWG of the Drawing, in Others");
            Check(File.ReadAllText(p1Out).StartsWith("NEW DWG"), "P1 (Sheet-Metal) -> flat-pattern DWG as before");
            Check(dwg.Message.Contains("Others folder (Part without Sheet-Metal, DWG of the Drawing): 3"), "Others count (P3, P4, P7)");
            Check(File.ReadAllText(p6Out) == "OLD6", "P6 failed export keeps previous DWG");
            Check(!Directory.GetFiles(root, "*.bak", SearchOption.AllDirectories).Any(), "no .bak files left");
            Check(app.OpenDocs.Count == 0 && app.MaxOpenDocs > 0, "all processing documents closed");
            Check(app.Visible && app.UserControl && !app.FrameObject.KeepInvisible, "SOLIDWORKS visibility restored");
            var rows = DetailRows(dwg.ReportPath);
            Check(!rows.Any(r => (r[2] + r[3]).Contains("~$") || (r[2] + r[3]).Contains("HiddenDrawing")), "lock files (~$) and hidden files are not processed");
            Check(rows.Count == 11, "11 detail rows: one per Drawing in the selected folder (got " + rows.Count + ")");
            Check(Note(rows, "P7.sldprt").Contains("Left out of the file name: Material"), "P7 note explains the name");
            Check(!rows.Any(r => (r[2] + r[3]).IndexOf(Path.DirectorySeparatorChar + "Sub" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0), "DWG: files in the subfolder were not exported");
            Check(!rows.Any(r => r[2].EndsWith("P2.sldprt")), "DWG: Part without Drawing is not an input");
            Check(Status(rows, "P1z.slddrw") == "Success" && File.Exists(Path.Combine(dwgSample, "Th=1.5", "[1.5]   [St-37]   P1z   [2.5].dwg")),
                "two Drawings of one Part -> each Drawing gets its own DWG");
            Check(Status(rows, "P10.slddrw") == "Success" && File.Exists(Path.Combine(dwgSample, "Th=1", "[1]   [X]   P10   [1].dwg"))
                && Note(rows, "P10.slddrw").Contains("also shows other models"), "Drawing with a Part + an Assembly -> DWG of the Part");
            Check(Status(rows, "A1.slddrw") == "Skipped - Drawing has no Part", "Assembly-only Drawing -> skipped");
            Check(Status(rows, "P9.slddrw") == "Skipped - Drawing has no Part", "Drawing without a Part is skipped (not failed)");
            string summary = dwg.Summary();
            Console.WriteLine("      --- DWG summary ---" + Environment.NewLine + summary);
            Check(summary.StartsWith("DWG (Sample): 7 DWG created, 2 failed, 2 skipped"), "short DWG summary header");
            Check(summary.Contains("Others folder (Part without Sheet-Metal, DWG of the Drawing): 3") && !summary.Contains("Sent to Layout"), "summary: Others count");
            Check(summary.Contains("Skipped - Drawing has no Part: 2"), "summary: skip reasons");
            Check(summary.Contains("P5.slddrw: Could not confirm Annotation Update") && summary.Contains("P6.sldprt: DWG export"), "summary: failed files with reasons");
            Check(summary.Split('\n').Length <= 12, "summary is short (" + summary.Split('\n').Length + " lines)");
            Check(Status(rows, "P5.slddrw") == "Failed - runtime error" && Note(rows, "P5.slddrw").Contains("Annotation Update"), "P5 open error isolated (batch continued)");
            Check(Status(rows, "P6.sldprt") == "Failed - DWG export" && Note(rows, "P6.sldprt").Contains("previous DWG was kept"), "P6 note");
            Check(Status(rows, "P3.sldprt") == "Success", "P3 exported");
            var parts = PartsList(dwg.ReportPath);
            Check(parts.Count == 7 && parts[0] == "1|NR100|St-37|1.5|2.5|4|PN-1", "Parts List row P1 (QTY from Part, PartNo from Drawing): " + string.Join(" / ", parts));
            Check(File.Exists(Path.Combine(dwgSample, "_Nian_DWG_ExportHistory.tsv")), "DWG history written");
            string dwgStaging = DwgExporter.StagingFolder;
            Check(app.ExportedPaths.Count > 0 && app.ExportedPaths.All(p => p.StartsWith(dwgStaging, StringComparison.OrdinalIgnoreCase)),
                "SOLIDWORKS never writes into the DWG/Layout folders (temporary folder only)");
            Check(Directory.GetFiles(dwgStaging, "*.dwg").Length == 0, "no temporary DWGs left behind");

            Console.WriteLine("DWG / Production / files (drawings)");
            var prod = Run(app, new RunRequest
            {
                Dwg = true, Method = NamingMethod.Production, Source = SourceMode.Files,
                Files = new List<string> { Path.Combine(src, "P1.slddrw"), Path.Combine(src, "P3.slddrw"), Path.Combine(src, "P9.slddrw") }
            }, true, out _);
            Check(File.Exists(Path.Combine(src, "DWG", "Production", "NR100 - R01.dwg")), "P1 -> NR100 - R01.dwg via referenced Part");
            var prodRows = DetailRows(prod.ReportPath);
            Check(Status(prodRows, "P3.sldprt") == "Skipped - invalid Production identifiers", "P3 invalid identifiers");
            Check(Status(prodRows, "P9.slddrw") == "Skipped - Drawing has no Part", "drawing without views handled");
            Check(prodRows.Count(r => r[1] == "Success") == 1 && Directory.GetFiles(Path.Combine(src, "DWG", "Production")).Count(f => f.EndsWith(".dwg")) == 1,
                "Production: only Drawings with valid identifiers, directly in the Production folder");

            Console.WriteLine("PDF / Sample / folder");
            var pdf = Run(app, new RunRequest { Pdf = true, Method = NamingMethod.Sample, Source = SourceMode.Folder, Folder = src }, true, out _);
            string pdfSample = Path.Combine(src, "PDFs", "Sample");
            Check(File.Exists(Path.Combine(pdfSample, "Th=1.5", "[1.5]   [St-37]   P1   [2.5].pdf")), "P1 PDF uses Sheet-Metal feature thickness (mm)");
            Check(File.Exists(Path.Combine(pdfSample, "Th=2", "[2]   [S235]   P8   [1.2].pdf")), "P8 PDF -> same name and folder as the DWG");
            string pdfOthers = Path.Combine(pdfSample, "Others");
            Check(File.Exists(Path.Combine(pdfOthers, "[2]   P3   [1].pdf")), "P3 PDF (no Sheet-Metal) -> Others, same as DWG");
            Check(File.Exists(Path.Combine(pdfOthers, "[1]   P7   [3].pdf")), "P7 PDF (no Sheet-Metal) -> Others, placeholder left out of the name");
            Check(File.Exists(Path.Combine(pdfOthers, "[آهن گالوانیزه]   P4.pdf")), "P4 PDF (no Sheet-Metal) -> Others, Persian name");
            Check(File.Exists(Path.Combine(pdfSample, "Layout", "A1.pdf")) && File.Exists(Path.Combine(pdfSample, "Layout", "P9.pdf"))
                && !File.Exists(Path.Combine(pdfOthers, "A1.pdf")) && !File.Exists(Path.Combine(pdfOthers, "P9.pdf")),
                "Drawings without a Part (assembly / no views) -> Layout, not Others");
            Check(File.Exists(Path.Combine(pdfSample, "Th=1", "[1]   [X]   P10   [1].pdf")), "P10 (Part + Assembly) PDF -> Th=1, same Part as the DWG");
            Check(Directory.GetFiles(Path.Combine(pdfSample, "Layout")).Length == 2, "PDF Layout holds only the 2 Drawings without a Part");
            foreach (string dwgFile in Directory.GetFiles(Path.Combine(src, "DWG", "Sample"), "*.dwg", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(Path.Combine(src, "DWG", "Sample"), dwgFile);
                if (relative.Contains("P6")) continue; // P6: old DWG kept on purpose, PDF print fails on purpose
                Check(File.Exists(Path.Combine(pdfSample, Path.ChangeExtension(relative, ".pdf"))), "same folder + name in PDF as in DWG: " + relative);
            }
            var pdfRows = DetailRows(pdf.ReportPath);
            Check(!pdfRows.Any(r => r[2].Contains("~$") || r[2].Contains("HiddenDrawing")), "PDF: lock files and hidden files are not processed");
            Check(!pdfRows.Any(r => (r[2] + r[3]).IndexOf(Path.DirectorySeparatorChar + "Sub" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0), "PDF: files in the subfolder were not exported");
            Check(!Directory.GetFiles(pdfSample, "*Q1*", SearchOption.AllDirectories).Any(), "PDF: no output for the subfolder Drawing");
            Check(Status(pdfRows, "P6.slddrw") == "Failed - PDF print" && Note(pdfRows, "P6.slddrw").Contains("did not finish"), "P6 print timeout reported");
            Check(Status(pdfRows, "P5.slddrw") == "Failed - runtime error", "P5 open error isolated");
            Check(pdf.Message.Contains("First failure:"), "first failure in message");
            Check(app.OpenDocs.Count == 0, "PDF: all documents closed");
            string printFolder = PdfExporter.PrintFolder;
            Check(app.PrintedPaths.Count > 0 && app.PrintedPaths.All(p => p.StartsWith(printFolder, StringComparison.OrdinalIgnoreCase)),
                "printer never writes into the PDFs folder (temporary print folder only)");
            Check(Directory.GetFiles(printFolder, "*.pdf").Length == 0, "no temporary PDFs left behind");
            string pdfSummary = pdf.Summary();
            Console.WriteLine("      --- PDF summary ---" + Environment.NewLine + pdfSummary);
            Check(pdfSummary.StartsWith("PDF (Sample): 9 PDF created, 2 failed"), "short PDF summary header");
            Check(pdfSummary.Contains("Others folder (Part without Sheet-Metal): 3") && pdfSummary.Contains("Sent to Layout (no valid thickness): 2"),
                "PDF summary: Others = P3, P4, P7; Layout = P9, A1");

            Console.WriteLine("Cancel after first file");
            var cancelled = Run(app, new RunRequest { Pdf = true, Method = NamingMethod.Sample, Source = SourceMode.Folder, Folder = src }, true, out var cm, cancelAfter: 1);
            Check(cancelled.Cancelled && cancelled.Message.StartsWith("CANCELLED"), "cancel flag and message");
            Check(DetailRows(cancelled.ReportPath).Count == 1, "only the completed file is reported");

            Console.WriteLine("PDF / Production / folder (no Sheet-Metal condition)");
            string prodSrc = Path.Combine(root, "prodpdf");
            Directory.CreateDirectory(prodSrc);
            string pxPart = Path.Combine(prodSrc, "PX.sldprt");
            string pxDrawing = Path.Combine(prodSrc, "PX.slddrw");
            File.WriteAllText(pxPart, "part PX");
            File.WriteAllText(pxDrawing, "drawing PX");
            app.Db[pxPart] = new DocDef(); // no Sheet-Metal feature
            app.Db[pxDrawing] = new DocDef { ReferencedModel = pxPart, Props = { ["Doc Number"] = "NR200", ["Revision"] = "R02" } };
            Run(app, new RunRequest { Pdf = true, Method = NamingMethod.Production, Source = SourceMode.Folder, Folder = prodSrc }, true, out _);
            string pdfProduction = Path.Combine(prodSrc, "PDFs", "Production");
            Check(File.Exists(Path.Combine(pdfProduction, "NR200 - R02.pdf")), "Production PDF of a Part without Sheet-Metal -> directly in the Production folder");
            Check(!Directory.Exists(Path.Combine(pdfProduction, "Others")), "Production PDF: no Others folder");

            Console.WriteLine("PDF / Sample / names that differ only by a hyphen (a, a-, a--, -a)");
            string hyphenSrc = Path.Combine(root, "hyphen");
            Directory.CreateDirectory(hyphenSrc);
            string[] hyphenNames = { "H1", "H1-", "H1--", "-H1" };
            foreach (string hyphenName in hyphenNames)
            {
                string hPart = Path.Combine(hyphenSrc, hyphenName + ".sldprt");
                string hDrawing = Path.Combine(hyphenSrc, hyphenName + ".slddrw");
                File.WriteAllText(hPart, "part " + hyphenName);
                File.WriteAllText(hDrawing, "drawing " + hyphenName);
                app.Db[hPart] = new DocDef();
                app.Db[hDrawing] = new DocDef { ReferencedModel = hPart };
            }
            Run(app, new RunRequest { Pdf = true, Method = NamingMethod.Sample, Source = SourceMode.Folder, Folder = hyphenSrc }, true, out _);
            string hyphenOut = Path.Combine(hyphenSrc, "PDFs", "Sample", "Layout");
            foreach (string hyphenName in hyphenNames)
                Check(File.Exists(Path.Combine(hyphenOut, hyphenName + ".pdf")), "Sample PDF keeps the hyphen of the name: " + hyphenName);

            Console.WriteLine("A document opened by someone else is never closed");
            string userDoc = Path.Combine(root, "UserWork.sldprt");
            File.WriteAllText(userDoc, "user");
            app.OpenDocs.Add(new FakeDoc(app, userDoc, new DocDef()));
            var withUserDoc = Run(app, new RunRequest { Dwg = true, Method = NamingMethod.Sample, Source = SourceMode.Folder, Folder = src }, true, out _);
            Check(withUserDoc.Message.Contains("DWGs created: 7"), "export ran normally (no refusal error)");
            Check(app.OpenDocs.Count == 1 && app.OpenDocs[0].Path == userDoc, "user's document still open; processing documents closed");
            app.OpenDocs.Clear();
            Check(app.HiddenReferenceLoaded, "hidden reference was loaded and then closed");

            Console.WriteLine("Output folders can be deleted after the runs");
            foreach (string outputRoot in new[] { Path.Combine(src, "DWG"), Path.Combine(src, "PDFs") })
            {
                string copy = outputRoot + "_deletetest";
                try
                {
                    Directory.Move(outputRoot, copy); // rename + delete the whole tree, including Layout
                    Directory.Delete(copy, true);
                    Check(!Directory.Exists(copy) && !Directory.Exists(outputRoot), Path.GetFileName(outputRoot) + " folder (with Layout) deleted");
                }
                catch (Exception ex)
                {
                    Check(false, Path.GetFileName(outputRoot) + " folder could not be deleted: " + ex.Message);
                }
            }

            if (!OperatingSystem.IsWindows())
            {
                Console.WriteLine("(Window guard and COM table tests need Windows/Wine - skipped on this OS)");
                goto AfterWindowsTests;
            }
            Console.WriteLine("Window guard (real windows under Wine)");
            Check(WindowGuard.IsLogFileMessage("SOLIDWORKS | Log file could not be deleted. | OK"), "log-file message recognised");
            Check(WindowGuard.IsLogFileMessage("The journal file swxJRNL.swj cannot be deleted"), "journal message recognised");
            Check(!WindowGuard.IsLogFileMessage("Do you want to save changes to Part1?"), "other questions are not answered");
            string self = Environment.ProcessPath;
            using (var box = Process.Start(self, "--msgbox \"The log file could not be deleted.\""))
            using (var guard = new WindowGuard(id => id == box.Id, _ => { }))
            {
                bool closed = box.WaitForExit(15000);
                Check(closed && box.ExitCode == 1, "log-file message closed with OK automatically" + (closed ? " (exit " + box.ExitCode + ")" : ""));
                if (!closed) box.Kill();
            }
            using (var other = Process.Start(self, "--msgbox \"Do you want to save changes?\""))
            using (var guard = new WindowGuard(id => id == other.Id, _ => { }))
            {
                guard.StopHiding();
                Check(!other.WaitForExit(4000), "other SOLIDWORKS question stays open for the user");
                other.Kill();
            }
            using (var window = Process.Start(self, "--msgbox \"Startup window\""))
            using (var guard = new WindowGuard(id => id == window.Id, _ => { }))
            {
                // While hiding is on, every non-dialog window is hidden; message boxes (#32770) are left alone,
                // so verify hiding with a normal top-level window: the console-less helper creates one.
                Thread.Sleep(3000);
                window.Kill();
            }
            using (var plain = Process.Start(self, "--window"))
            using (var guard = new WindowGuard(id => id == plain.Id, _ => { }))
            {
                Thread.Sleep(1500);
                int visibleCount = 0;
                for (int i = 0; i < 20; i++) { visibleCount += VisibleWindows(plain.Id); Thread.Sleep(150); }
                Check(visibleCount == 0, "startup windows of the watched process are hidden, also when shown again (" + visibleCount + " visible samples)");
                plain.Kill();
            }

            Console.WriteLine("Windows plumbing");
            Check(RunningObjectTable.Find("SolidWorks_PID_0") == null, "Running Object Table lookup works (no SOLIDWORKS -> null)");
            OwnedInstanceFile.KillLeftover(_ => { });
            Check(true, "leftover-instance check runs without a previous run file");
        AfterWindowsTests:
            Check(app.Violations.Count == 0, "no API usage violations" + (app.Violations.Count > 0 ? ": " + string.Join(" | ", app.Violations.Distinct()) : ""));
        }
        catch (Exception ex)
        {
            Console.WriteLine("UNEXPECTED: " + ex);
            failures++;
        }
        finally
        {
            try { Directory.Delete(root, true); } catch { }
        }
        Console.WriteLine(failures == 0 ? "ALL INTEGRATION TESTS PASSED" : failures + " FAILURE(S)");
        return failures == 0 ? 0 : 1;
    }

    private static SwSession TestSession(FakeApp app, Action<string> log)
    {
        var session = SwSession.Attach(app, log);
        // No SOLIDWORKS install in the tests: supply the constants that DwgVersionGuard reads from swconst.tlb.
        session.SetConstantsForTesting(new System.Collections.Generic.Dictionary<string, int>
        {
            { "swDxfVersion", 9001 }, { "swDxfFormat_R2007", 2007 }
        });
        return session;
    }

    private static StageResult Run(FakeApp app, RunRequest request, bool expectOk, out TestMonitor monitor, int cancelAfter = int.MaxValue)
    {
        monitor = new TestMonitor { CancelAfter = cancelAfter };
        var m = monitor;
        using (var sessions = new SessionProvider(monitor, () => TestSession(app, m.Log)))
        {
            StageResult result = request.Dwg ? new DwgExporter(request, monitor, sessions).Run() : new PdfExporter(request, monitor, sessions).Run();
            if (expectOk && string.IsNullOrEmpty(result.ReportPath)) Console.WriteLine("  (no report) " + result.Message);
            return result;
        }
    }

    private static FakeApp BuildFakeSolidWorks(string src)
    {
        var app = new FakeApp();
        void Part(string name, Action<DocDef> part, Action<DocDef> drawing)
        {
            string partPath = Path.Combine(src, name + ".sldprt");
            File.WriteAllText(partPath, "part " + name);
            var pd = new DocDef();
            part(pd);
            app.Db[partPath] = pd;
            if (drawing == null) return;
            string drawingPath = Path.Combine(src, name + ".slddrw");
            File.WriteAllText(drawingPath, "drawing " + name);
            var dd = new DocDef { ReferencedModel = partPath };
            drawing(dd);
            app.Db[drawingPath] = dd;
        }
        Part("P1", p => { p.Props["Thickness"] = "1_5"; p.Props["Material"] = "St-37"; p.Props["Weight"] = "2.5"; p.Props["QTY"] = "4"; p.SheetMetalThickness = 0.0015; },
                   d => { d.Props["Doc Number"] = "NR100"; d.Props["Revision"] = "R01"; d.Props["PartNo"] = "PN-1"; });
        Part("P2", p => { p.Props["Thickness"] = "1"; }, null);
        Part("P3", p => { p.Props["Thickness"] = "2"; p.Props["Weight"] = "1"; }, d => { d.SaveAsCopyFails = true; });
        Part("P4", p => { p.ConfigProps["Material"] = "آهن گالوانیزه"; }, d => { });
        Part("P5", p => { p.Props["Thickness"] = "1"; p.Props["Material"] = "A"; p.Props["Weight"] = "1"; }, d => { d.OpenThrows = true; });
        Part("P7", p => { p.Props["Thickness"] = "1"; p.Props["Material"] = "Material <not specified>"; p.Props["Weight"] = "3"; }, d => { d.HiddenReference = Path.Combine(src, "Hidden-Ref.sldprt"); });
        // User's case: no Thickness property, real thickness only in the Sheet-Metal feature; Material on the Drawing.
        Part("P8", p => { p.SheetMetalThickness = 0.002; p.Props["Weight"] = "1.2"; }, d => { d.Props["Material"] = "S235"; });
        Part("P6", p => { p.Props["Thickness"] = "3"; p.Props["Material"] = "X"; p.Props["Weight"] = "1"; p.SheetMetalThickness = 0.003; p.ExportFails = true; }, d => { d.PrintFails = true; });
        // Second Drawing of Part P1 (must be exported only once in DWG).
        string p1z = Path.Combine(src, "P1z.slddrw");
        File.WriteAllText(p1z, "second drawing of P1");
        app.Db[p1z] = new DocDef { ReferencedModel = Path.Combine(src, "P1.sldprt") };
        // A subfolder with its own Part/Drawing: must never be exported (only the selected folder).
        string sub = Path.Combine(src, "Sub");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, "Q1.sldprt"), "sub part");
        File.WriteAllText(Path.Combine(sub, "Q1.slddrw"), "sub drawing");
        app.Db[Path.Combine(sub, "Q1.sldprt")] = new DocDef { SheetMetalThickness = 0.001 };
        app.Db[Path.Combine(sub, "Q1.slddrw")] = new DocDef { ReferencedModel = Path.Combine(sub, "Q1.sldprt") };
        // Drawing showing a Part and also an Assembly: the DWG of the Part must still be made.
        Part("P10", p => { p.SheetMetalThickness = 0.001; p.Props["Material"] = "X"; p.Props["Weight"] = "1"; },
                    d => { d.ExtraViewModels.Add(Path.Combine(src, "Asm.sldasm")); });
        // Assembly-only Drawing: no Part -> no DWG (PDF is still printed).
        string a1 = Path.Combine(src, "A1.slddrw");
        File.WriteAllText(a1, "assembly drawing");
        app.Db[a1] = new DocDef { ReferencedModel = Path.Combine(src, "A1.sldasm") };
        // SOLIDWORKS lock file of an open Drawing and a hidden file: not real Drawings, never processed.
        File.WriteAllText(Path.Combine(src, "~$P1.SLDDRW"), "lock");
        string hidden = Path.Combine(src, OperatingSystem.IsWindows() ? "HiddenDrawing.slddrw" : ".HiddenDrawing.slddrw");
        File.WriteAllText(hidden, "hidden");
        if (OperatingSystem.IsWindows()) File.SetAttributes(hidden, FileAttributes.Hidden);
        // Drawing without views.
        string p9 = Path.Combine(src, "P9.slddrw");
        File.WriteAllText(p9, "drawing without views");
        app.Db[p9] = new DocDef();
        return app;
    }

    private static List<string[]> DetailRows(string reportPath)
    {
        var rows = new List<string[]>();
        if (string.IsNullOrEmpty(reportPath)) return rows;
        using (var book = new XLWorkbook(reportPath))
        {
            var sheet = book.Worksheet("Details");
            int columns = sheet.LastColumnUsed().ColumnNumber();
            for (int r = 2; r <= sheet.LastRowUsed().RowNumber(); r++)
                rows.Add(Enumerable.Range(1, columns).Select(c => sheet.Cell(r, c).GetString()).ToArray());
        }
        return rows;
    }

    private static List<string> PartsList(string reportPath)
    {
        string path = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(reportPath)), "Parts Lists",
            Path.GetFileNameWithoutExtension(reportPath) + "_PartsList.xlsx");
        var list = new List<string>();
        using (var book = new XLWorkbook(path))
        {
            var sheet = book.Worksheet(1);
            for (int r = 2; r <= sheet.LastRowUsed().RowNumber(); r++)
                list.Add(string.Join("|", Enumerable.Range(1, 7).Select(c => sheet.Cell(r, c).GetString())));
        }
        return list;
    }

    private static string[] Row(List<string[]> rows, string leaf) =>
        rows.FirstOrDefault(r => r[2].EndsWith(Path.DirectorySeparatorChar + leaf, StringComparison.OrdinalIgnoreCase)) ??
        rows.FirstOrDefault(r => r[3].EndsWith(Path.DirectorySeparatorChar + leaf, StringComparison.OrdinalIgnoreCase)) ?? new string[18];

    private static string Status(List<string[]> rows, string leaf) => Row(rows, leaf)[1] ?? "(missing)";
    private static string Note(List<string[]> rows, string leaf) => Row(rows, leaf).Last() ?? "";
}
