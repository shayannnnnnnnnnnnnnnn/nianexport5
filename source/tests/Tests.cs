using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ClosedXML.Excel;
using NianExport;

static class T
{
    static int failures;
    static void Eq(string expected, string actual, string what)
    {
        if (expected != actual) { failures++; Console.WriteLine("FAIL " + what + ": expected [" + expected + "] got [" + actual + "]"); }
    }
    static void True(bool v, string what) { if (!v) { failures++; Console.WriteLine("FAIL " + what); } }

    static int Main()
    {
        // Thickness - DWG (lenient) and PDF (strict)
        Eq("1", Naming.NormalizeThicknessDwg("1_"), "dwg 1_");
        Eq("1.5", Naming.NormalizeThicknessDwg("1_5"), "dwg 1_5");
        Eq("2", Naming.NormalizeThicknessDwg("2_00"), "dwg 2_00");
        Eq("1.5", Naming.NormalizeThicknessDwg("1,50 mm"), "dwg 1,50 mm");
        Eq("10", Naming.NormalizeThicknessDwg("10u"), "dwg 10u");
        Eq("", Naming.NormalizeThicknessDwg("abc"), "dwg abc");
        Eq("", Naming.NormalizeThicknessPdf("10u"), "pdf 10u");
        Eq("0.7", Naming.NormalizeThicknessPdf("0_70"), "pdf 0_70");
        Eq("", Naming.NormalizeThicknessPdf(".5"), "pdf .5");
        Eq("0.7", Naming.MillimetersText(0.0007), "mm 0.0007");
        Eq("1.5", Naming.MillimetersText(0.0015 + 1e-17), "mm float noise"); Eq("0.8", Naming.MillimetersText(0.1 * 0.008), "mm 0.1*0.008");
        Eq("12", Naming.MillimetersText(0.012), "mm 0.012");

        // Naming
        // Sample folder rule: Th= only when Thickness, Material and Weight are all valid.
        var t1 = Naming.SampleTarget("1.5", "St-37", "Part:A", "2.1 kg");
        True(t1.UseThicknessFolder && t1.LayoutReason == "", "all valid -> Th folder");
        Eq("[1.5]   [St-37]   Part_A   [2.1 kg]", t1.Stem, "sample stem");
        var t2 = Naming.SampleTarget("1", "Material <not specified>", "P7", "3");
        True(t2.UseThicknessFolder, "Material <not specified> does not change the folder (thickness only)");
        Eq("[1]   P7   [3]", t2.Stem, "placeholder left out of name");
        True(t2.NameNote.Contains("Material") && t2.LayoutReason == "", "name note: " + t2.NameNote);
        True(Naming.SampleTarget("2", "", "P3", "1").UseThicknessFolder, "blank material -> still Th folder");
        True(Naming.SampleTarget("2", "St", "P", "0.00 kg").UseThicknessFolder, "zero weight -> still Th folder");
        True(Naming.SampleTarget("2", "St", "P", "0.00 kg").Stem == "[2]   [St]   P", "zero weight left out of the name");
        True(!Naming.SampleTarget("0", "St", "P", "1").UseThicknessFolder, "zero thickness -> Layout");
        Eq("[St]   P1", Naming.SampleTarget("", "St", "P1", "").Stem, "layout stem");
        foreach (string p in new[] { "Material <not specified>", "Material _not specified_", "<not specified>", "Not Specified",
                                     "\"SW-Material@Part1.SLDPRT\"", "N/A", "-", "none", "  ", "0" })
            True(Naming.IsPlaceholder(p), "placeholder: " + p);
        foreach (string p in new[] { "St-37", "AISI 304", "آهن گالوانیزه", "Galvanized", "Aluminium 5052-H32" })
            True(!Naming.IsPlaceholder(p), "real value: " + p);
        Eq("[1.5]   [آهن گالوانیزه]   P1   [2]", Naming.PdfSampleStem("1.5", "آهن گالوانیزه", "P1", "2"), "pdf sample persian");
        Eq("P1", Naming.PdfSampleStem("", "", "P1", ""), "pdf sample only name");
        Eq("a-", Naming.PdfSampleStem("", "", "a-", ""), "sample keeps trailing hyphen");
        Eq("-a", Naming.PdfSampleStem("", "", "-a", ""), "sample keeps leading hyphen");
        Eq("a--b", Naming.PdfSampleStem("", "", "a--b", ""), "sample keeps double hyphen");
        Eq("Unnamed", Naming.PdfSampleStem("", "", "", ""), "sample empty name");
        Eq("Unnamed", Naming.CleanFileStem("---"), "clean");
        Eq("a-b", Naming.CleanFileStem("-a--b-"), "clean2");
        True(Naming.IsProductionIdentifier(" NR1234567 ", "NR"), "NR ok");
        True(Naming.IsProductionIdentifier("r01", "R"), "R ok (case)");
        True(!Naming.IsProductionIdentifier("NR", "NR"), "NR only");
        True(!Naming.IsProductionIdentifier("NR12A", "NR"), "NR12A");
        Eq("Part.v2", Naming.FileNameWithoutExtension(@"C:\x\Part.v2.SLDPRT"), "fnwe");
        Eq("Part", Naming.FileNameWithoutExtension(@"C:\x.y\Part"), "fnwe no ext");
        Eq(@"C:\x", Naming.ParentFolder(@"C:\x\a.slddrw"), "parent");

        string dir = Path.Combine(Path.GetTempPath(), "nian_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // History: UTF-16 LE with a single BOM, appended, reloaded, owners
            string src = Path.Combine(dir, "پارت.sldprt"); File.WriteAllText(src, "x");
            string dwg = Path.Combine(dir, "out.dwg"); File.WriteAllText(dwg, "y");
            string hist = Path.Combine(dir, "_Nian_DWG_ExportHistory.tsv");
            var h = new ExportHistory(hist);
            True(h.Save(src, "", dwg, "1.5", "St", "2", "NR1", "R01"), "history save 1");
            True(h.Save(src, "", dwg, "1.5", "St", "2", "NR1", "R02"), "history save 2");
            byte[] bytes = File.ReadAllBytes(hist);
            True(bytes[0] == 0xFF && bytes[1] == 0xFE, "history BOM");
            string text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            True(!text.Contains("\uFEFF"), "single BOM only");
            True(text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length == 2, "2 lines");
            var owners = new ExportHistory(hist).OutputOwners();
            True(owners.ContainsKey(dwg.ToUpperInvariant()) && owners[dwg] == src, "owners case-insensitive");
            True(ExportHistory.Fingerprint(src).StartsWith("1|"), "fingerprint");

            // SafeReplace
            string target = Path.Combine(dir, "a.pdf"); File.WriteAllText(target, "old");
            string bak = SafeReplace.MoveAside(target);
            True(!File.Exists(target) && File.Exists(bak), "moved aside");
            True(SafeReplace.Restore(target, bak) && File.ReadAllText(target) == "old" && !File.Exists(bak), "restored");
            bak = SafeReplace.MoveAside(target); File.WriteAllText(target, "new"); SafeReplace.Discard(bak);
            True(File.ReadAllText(target) == "new" && !File.Exists(bak), "discard");

            // Reports: detailed + parts list (one snapshot, one fallback)
            string detailFolder = Path.Combine(dir, "Excel Reports", "Detailed Reports"); Directory.CreateDirectory(detailFolder);
            string reportPath = Path.Combine(detailFolder, "DWG_Sample_Report_20260101_000000.xlsx");
            string[] headers = { "Timestamp","Result","Part File","Related Drawing","Part Name","Thickness","Material","Weight","Document Number","Revision","Output File","Output Folder","Output Full Path","DWG Export Options","Source Size (bytes)","Source Last Modified","Notes" };
            var rows = new List<string[]>
            {
                new[]{"t","Success",@"C:\a\P1.sldprt",@"C:\a\P1.slddrw","P1","1.5","آهن","2","NR1","R01","o.dwg",@"C:\o",@"C:\o\o.dwg","Geometry","10","d","ok"},
                new[]{"t","Success",@"C:\a\P2.sldprt",@"C:\a\P2.slddrw","P2","2","St","3","NR2","R02","o2.dwg",@"C:\o",@"C:\o\o2.dwg","Geometry","0012","d","ok"},
                new[]{"t","Failed - DWG export",@"C:\a\P3.sldprt","","P3","","","","","","","","","Geometry","","","bad"},
            };
            var snaps = new PartsSnapshots(Path.Combine(dir, "cache.tsv"));
            snaps.Store(rows[0], new[] { "NR1", "آهن", "1.5", "2", "5", "PN-1" }, true);
            var summary = new List<KeyValuePair<string, object>> { new("Run status", "Completed"), new("Failed", 1) };
            bool ok = Reports.CreateDetailedReport(rows, reportPath, "DWG Export Report", "Sample", headers, summary, snaps, out string err, out string warn);
            True(ok, "report saved: " + err); Eq("", warn, "parts warning");
            using (var wb = new XLWorkbook(reportPath))
            {
                var s = wb.Worksheet("Summary"); var d = wb.Worksheet("Details");
                Eq("DWG Export Report - Sample", s.Cell(1, 1).GetString(), "title");
                True(s.Cell(5, 2).Value.IsNumber && s.Cell(5, 2).GetDouble() == 1, "summary number");
                Eq("Notes", d.Cell(1, 17).GetString(), "last header");
                Eq("0012", d.Cell(3, 15).GetString(), "text kept (leading zeros)");
                True(d.Cell(3, 15).Value.IsText, "size stored as text");
                Eq("آهن", d.Cell(2, 7).GetString(), "persian cell");
                True(d.SheetView.SplitRow == 1, "freeze row 1");
                True(d.AutoFilter.IsEnabled, "autofilter");
                True(d.Column(13).Width == 48 && d.Column(17).Width == 55, "column widths");
            }
            string parts = Path.Combine(dir, "Excel Reports", "Parts Lists", "DWG_Sample_Report_20260101_000000_PartsList.xlsx");
            True(File.Exists(parts), "parts list exists");
            using (var wb = new XLWorkbook(parts))
            {
                var p = wb.Worksheet("Parts List");
                Eq("THICHNESS", p.Cell(1, 4).GetString(), "parts header kept");
                Eq("1|NR1|آهن|1.5|2|5|PN-1", string.Join("|", Row(p, 2)), "parts row snapshot");
                Eq("2|NR2|St|2|3||", string.Join("|", Row(p, 3)), "parts row fallback");
                True(p.Cell(4, 1).IsEmpty(), "failed row not listed");
            }
            string cache = File.ReadAllText(Path.Combine(dir, "cache.tsv"), Encoding.Unicode);
            True(cache.StartsWith(@"c:\a\p1.sldprt|c:\a\p1.slddrw|"), "snapshot cache key: " + cache);
        }
        finally { Directory.Delete(dir, true); }

        Console.WriteLine(failures == 0 ? "ALL TESTS PASSED" : failures + " FAILURE(S)");
        return failures == 0 ? 0 : 1;
    }

    static string[] Row(IXLWorksheet s, int r)
    {
        var v = new string[7];
        for (int c = 1; c <= 7; c++) v[c - 1] = s.Cell(r, c).GetString();
        return v;
    }
}
