using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace NianExport
{
    /// <summary>Port of modPDFExport.main (v2). Behaviour, folders, names and reports are unchanged.</summary>
    internal sealed class PdfExporter
    {
        private const string PrinterName = "Microsoft Print To PDF";
        private const string PrintConfiguration = "All sheets; high quality; scale to fit; paper size/orientation matched to current sheet when available";
        internal static int PdfReleaseTimeoutSeconds = 120; // not const: shortened by the automated tests

        private static readonly string[] Headers =
        {
            "Timestamp", "Result", "Drawing File", "Referenced Model", "Drawing Name", "Thickness (mm)", "Material", "Weight",
            "Document Number", "Revision", "Output File", "Output Folder", "Output Full Path", "Printer", "Print Configuration",
            "Source Size (bytes)", "Source Last Modified", "Notes"
        };

        private readonly RunRequest request;
        private readonly IRunMonitor monitor;
        private readonly SessionProvider sessions;

        public PdfExporter(RunRequest request, IRunMonitor monitor, SessionProvider sessions)
        {
            this.request = request;
            this.monitor = monitor;
            this.sessions = sessions;
        }

        public StageResult Run()
        {
            var result = new StageResult();
            bool batch = request.Dwg && request.Pdf;
            string nl = Environment.NewLine;

            string folderPath;
            List<string> selected;
            if (request.Source == SourceMode.Folder)
            {
                folderPath = request.Folder;
                selected = Naming.FilesInFolder(folderPath, "slddrw");
            }
            else
            {
                selected = new List<string>(request.Files);
                folderPath = Naming.ParentFolder(selected.Count > 0 ? selected[0] : "");
            }
            if (selected.Count == 0)
            {
                result.Message = batch
                    ? "PDF: no matching input files; stage skipped."
                    : "No SOLIDWORKS Drawing files (*.slddrw) were found in:" + nl + folderPath;
                result.Title = "PDF";
                result.Info = batch ? "no SLDDRW input files; stage skipped." : "no SLDDRW files were found in " + folderPath;
                return result;
            }

            string pdfFolder = Path.Combine(folderPath, "PDFs");
            Naming.EnsureFolder(pdfFolder);
            string methodName = request.Method == NamingMethod.Sample ? "Sample" : "Production";
            string methodFolder = Path.Combine(pdfFolder, methodName);
            Naming.EnsureFolder(methodFolder);
            result.OutputFolder = methodFolder;

            string historyPath = Path.Combine(methodFolder, "_Nian_PDF_ExportHistory.tsv");
            var history = new ExportHistory(historyPath);
            var snapshots = new PartsSnapshots(historyPath + ".parts-v2.tsv");
            string reportFolder = Path.Combine(methodFolder, "Excel Reports");
            Naming.EnsureFolder(reportFolder);
            reportFolder = Path.Combine(reportFolder, "Detailed Reports");
            Naming.EnsureFolder(reportFolder);
            var rows = new List<string[]>();
            var seenOutputPaths = history.OutputOwners();
            var seenDrawings = new HashSet<string>(Naming.PathComparer);

            SwSession sw = sessions.Get();
            monitor.Stage("PDF printing (" + methodName + ")", selected.Count);

            int okPdf = 0, failed = 0, invalidProductionCount = 0, alreadyExportedCount = 0;
            int historyWriteFailures = 0, persianFixedCount = 0, sentToLayoutCount = 0, othersCount = 0;
            string firstFailure = "";

            for (int i = 0; i < selected.Count; i++)
            {
                if (monitor.CancelRequested) break;
                monitor.BeginItem(selected[i], okPdf, failed);
                if (monitor.CancelRequested) break;

                string drawingPath = selected[i];
                string baseName = Naming.FileNameWithoutExtension(drawingPath);
                string modelPath = "", thickness = "", material = "", weight = "", docNumber = "", revision = "";
                string outStem = "", pdfPath = "", outputFolder = "", status = "Failed", note = "", layoutReason = "";

                try
                {
                    if (!seenDrawings.Add(drawingPath))
                    {
                        status = "Skipped - duplicate selection";
                        note = "The same Drawing was selected more than once.";
                        goto NextDrawing;
                    }

                    object drawing = sw.GetOpenDocument(drawingPath);
                    if (drawing == null)
                    {
                        drawing = sw.OpenDocument(drawingPath, SwSession.DocDrawing, out int errs, out int warns);
                        if (drawing == null)
                        {
                            failed++;
                            status = "Failed - cannot open Drawing";
                            note = "SOLIDWORKS errors=" + errs + "; warnings=" + warns;
                            if (firstFailure.Length == 0) firstFailure = drawingPath + nl + "Could not open Drawing.";
                            goto NextDrawing;
                        }
                    }

                    // The Part of the Drawing is found exactly like in the DWG export (first Part in the views),
                    // so DWG and PDF of a Drawing always get the same name and folder.
                    string partPath = SampleData.ReferencedPart(drawing, out _);
                    modelPath = partPath.Length > 0 ? partPath : ReferencedModelPath(drawing);

                    object modelDoc = null;
                    if (partPath.Length > 0)
                    {
                        modelDoc = sw.GetOpenDocument(partPath);
                        if (modelDoc == null) modelDoc = sw.OpenDocument(partPath, SwSession.DocPart, out _, out _);
                    }
                    // Thickness / Material / Weight: shared with the DWG export (SampleData.Read).
                    SampleData.Read(sw, drawing, modelDoc, out thickness, out material, out weight);

                    // Sample: same rule as DWG: the Drawing HAS a Part and that Part has no Sheet-Metal -> "Others".
                    // Everything else (Sheet-Metal Part, or a Drawing without any Part) -> sorted by
                    // thickness as before (no valid thickness -> Layout).
                    // Production: the Sheet-Metal check is NOT used for PDF - every Drawing with valid
                    // identifiers is printed straight into the Production folder (no Others folder).
                    bool toOthers = request.Method == NamingMethod.Sample && modelDoc != null && !SampleData.HasSheetMetal(modelDoc);
                    bool sheetMetal = !toOthers;

                    if (request.Method == NamingMethod.Sample)
                    {
                        // Th= folder only when Thickness, Material and Weight are all valid; otherwise Layout.
                        SampleTarget target = Naming.SampleTarget(thickness, material, baseName, weight);
                        outStem = target.Stem;
                        outputFolder = Path.Combine(methodFolder, !sheetMetal ? "Others" : target.UseThicknessFolder ? "Th=" + thickness : "Layout");
                        layoutReason = sheetMetal ? (target.LayoutReason + " " + target.NameNote).Trim() : target.NameNote;
                    }
                    else
                    {
                        docNumber = sw.GetPropertyAlias(drawing, "Doc Number", "Document Number", "DocumentNumber");
                        revision = sw.GetPropertyAlias(drawing, "Revision", "Rev");
                        if (modelPath.Length > 0 && modelDoc != null)
                        {
                            docNumber = Naming.FirstNonBlank(docNumber, sw.GetPropertyAlias(modelDoc, "Doc Number", "Document Number", "DocumentNumber"));
                            revision = Naming.FirstNonBlank(revision, sw.GetPropertyAlias(modelDoc, "Revision", "Rev"));
                        }
                        if (!Naming.IsProductionIdentifier(docNumber, "NR") || !Naming.IsProductionIdentifier(revision, "R"))
                        {
                            invalidProductionCount++;
                            status = "Skipped - invalid Production identifiers";
                            note = "Doc Number must be NR followed by digits; Revision must be R followed by digits (example: NR1234567 / R01).";
                            goto NextDrawing;
                        }
                        docNumber = Naming.SafeName(docNumber);
                        revision = Naming.SafeName(revision);
                        outStem = Naming.CleanFileStem(Naming.VbTrim(revision).Length > 0 ? docNumber + " - " + revision : docNumber);
                        outputFolder = methodFolder;
                    }
                    Naming.EnsureFolder(outputFolder);
                    pdfPath = Path.Combine(outputFolder, outStem + ".pdf");

                    // Do not let two different Drawing files silently target the same PDF name.
                    if (seenOutputPaths.TryGetValue(pdfPath, out string owner))
                    {
                        if (!string.Equals(owner, drawingPath, StringComparison.OrdinalIgnoreCase))
                        {
                            failed++;
                            if (firstFailure.Length == 0) firstFailure = drawingPath + nl + "Output filename conflict with: " + owner;
                            status = "Failed - output name conflict";
                            note = "This PDF output path is already assigned to another Drawing: " + owner;
                            goto NextDrawing;
                        }
                    }
                    else
                    {
                        seenOutputPaths.Add(pdfPath, drawingPath);
                    }

                    // Existing PDFs are replaced automatically (Yes behaviour), without a prompt.
                    bool printOk = PrintDrawingToPdf(sw, drawing, pdfPath, out string printError);
                    if (printOk && File.Exists(pdfPath))
                    {
                        okPdf++;
                        status = "Success";
                        note = "PDF printed successfully using PrintOut4.";
                        if (toOthers)
                        {
                            othersCount++;
                            note += " Part has no Sheet-Metal: saved in the Others folder.";
                        }
                        if (layoutReason.Length > 0) note += " " + layoutReason;
                        if (request.Method == NamingMethod.Sample &&
                            string.Equals(Path.GetFileName(outputFolder.TrimEnd('\\')), "Layout", StringComparison.OrdinalIgnoreCase))
                            sentToLayoutCount++;
                        if (!history.Save(drawingPath, modelPath, pdfPath, thickness, material, weight, docNumber, revision))
                        {
                            historyWriteFailures++;
                            note += " Export-history write failed.";
                        }
                    }
                    else
                    {
                        failed++;
                        status = "Failed - PDF print";
                        note = printError.Length > 0 ? printError : "PDF file was not created.";
                        if (firstFailure.Length == 0) firstFailure = drawingPath + nl + note;
                    }
                }
                catch (Exception ex)
                {
                    if (status != "Success")
                    {
                        failed++;
                        status = "Failed - runtime error";
                        if (firstFailure.Length == 0) firstFailure = drawingPath + nl + ex.Message;
                    }
                    note = (note + " Runtime error: " + ex.Message).Trim();
                    monitor.Log("PDF error [" + drawingPath + "]: " + ex);
                    if (SwSession.IsConnectionLost(ex))
                    {
                        note += " SOLIDWORKS stopped working during this file; a new SOLIDWORKS was started for the remaining files.";
                        sw = sessions.Restart();
                    }
                }

            NextDrawing:
                var row = new[]
                {
                    Naming.Now(), status, drawingPath, modelPath, baseName, thickness, material, weight, docNumber, revision,
                    Naming.LeafName(pdfPath), outputFolder.Length > 0 ? outputFolder + "\\" : "", pdfPath, PrinterName, PrintConfiguration,
                    Naming.FileSize(drawingPath), Naming.FileModified(drawingPath), note
                };
                rows.Add(row);
                monitor.Log("PDF " + status + " | " + drawingPath + (note.Length > 0 ? " | " + note : ""));
                CaptureSnapshot(sw, row, snapshots);
                sw.CloseProcessingDocuments();
                monitor.EndItem(i + 1, okPdf, failed);
            }

            bool cancelled = monitor.CancelRequested;
            monitor.Status("Writing Excel reports...");
            var summary = new List<KeyValuePair<string, object>>
            {
                Pair("Run status", cancelled ? "CANCELLED - partial results" : "Completed"),
                Pair("Operation", "PDF Print"), Pair("Method", methodName), Pair("Source Folder", folderPath),
                Pair("Method Output Folder", methodFolder + "\\"), Pair("Selected Drawings", selected.Count),
                Pair("Successful PDF exports", okPdf), Pair("Failed", failed),
                Pair("Invalid Production identifiers skipped", invalidProductionCount),
                Pair("Already exported / existing PDFs skipped", alreadyExportedCount),
                Pair("Export-history write failures", historyWriteFailures),
                Pair("Sample: sent to Layout (no valid thickness)", sentToLayoutCount),
                Pair("Others folder (Part without Sheet-Metal)", othersCount),
                Pair("Persian properties adjusted", persianFixedCount), Pair("PDF printer", PrinterName),
                Pair("Detail rows", rows.Count)
            };
            string reportPath = Path.Combine(reportFolder, "PDF_" + methodName + "_Report_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".xlsx");
            bool reportSaved = Reports.CreateDetailedReport(rows, reportPath, "PDF Print Report", methodName, Headers,
                summary, snapshots, out string reportError, out string partsWarning);
            result.ReportPath = reportSaved ? reportPath : "";

            string message = "PDF printing finished." + nl + nl +
                "PDFs created: " + okPdf + nl +
                "Failed: " + failed + nl +
                "Invalid Production identifiers skipped: " + invalidProductionCount + nl +
                "Already exported / existing PDFs skipped: " + alreadyExportedCount + nl +
                "History write failures: " + historyWriteFailures + nl +
                (request.Method == NamingMethod.Sample ? "Sent to Layout (no valid thickness): " + sentToLayoutCount + nl : "") +
                "Others folder (Part without Sheet-Metal): " + othersCount + nl +
                "Persian properties fixed: " + persianFixedCount + nl + nl +
                "PDF root folder: " + pdfFolder + "\\" + nl +
                "Selected method folder: " + methodFolder + "\\" + nl + nl +
                (reportSaved ? "Excel report: " + reportPath : "Excel report could not be created: " + reportError);
            if (partsWarning.Length > 0) message += nl + partsWarning;
            if (failed > 0 && firstFailure.Length > 0) message += nl + nl + "First failure:" + nl + firstFailure;
            if (cancelled) message = "CANCELLED: only completed items are included in the reports." + nl + message;
            result.Message = message;
            result.Cancelled = cancelled;
            result.Summarize("PDF (" + methodName + ")", "PDF", rows, okPdf, failed, sentToLayoutCount);
            result.FromDrawing = othersCount;
            if (!reportSaved) result.Warnings.Add("Excel report could not be created: " + reportError);
            if (partsWarning.Length > 0) result.Warnings.Add(partsWarning);
            if (historyWriteFailures > 0) result.Warnings.Add("Export-history write failures: " + historyWriteFailures);
            return result;
        }

        private static KeyValuePair<string, object> Pair(string key, object value) => new KeyValuePair<string, object>(key, value);

        /// <summary>The model of the first view after the sheet view (GetReferencedModelPath).</summary>
        private static string ReferencedModelPath(object drawing)
        {
            try
            {
                object view = Com.Call(drawing, "GetFirstView");
                if (view != null) view = Com.Call(view, "GetNextView");
                return view != null ? Com.Str(Com.Call(view, "GetReferencedModelName")) : "";
            }
            catch
            {
                return "";
            }
        }


        /// <summary>
        /// Temporary print folder. The PDF printer (print spooler / driver host) writes only here; the finished
        /// file is then moved to the PDFs folder. So no print process ever holds a handle on the user's
        /// output folders, and they can always be deleted.
        /// </summary>
        public static string PrintFolder
        {
            get
            {
                string folder = Path.Combine(Path.GetTempPath(), "NianExport", "Print");
                Directory.CreateDirectory(folder);
                return folder;
            }
        }

        /// <summary>Deletes leftover temporary PDFs of earlier runs (files still in use are skipped).</summary>
        public static void CleanPrintFolder()
        {
            try
            {
                foreach (string file in Directory.GetFiles(PrintFolder, "*.pdf"))
                {
                    try { File.Delete(file); } catch { /* still in use */ }
                }
            }
            catch
            {
                // Optional housekeeping only.
            }
        }

        /// <summary>Number of sheets of the Drawing (the larger of GetSheetCount and the number of sheet names).</summary>
        private static int DrawingSheetCount(object model)
        {
            int count = 0;
            try { count = Com.Int(Com.Call(model, "GetSheetCount")); } catch { /* try the names */ }
            try
            {
                if (Com.Call(model, "GetSheetNames") is Array names) count = Math.Max(count, names.Length);
            }
            catch { /* GetSheetCount is enough */ }
            return Math.Max(count, 1);
        }

        /// <summary>Counts /Type /Page objects in a PDF; -1 when they cannot be read (for example packed object streams).</summary>
        private static int PdfPageCount(string path)
        {
            try
            {
                string text = System.Text.Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(path));
                int n = System.Text.RegularExpressions.Regex.Matches(text, @"/Type\s*/Page(?![A-Za-z])").Count;
                return n > 0 ? n : -1;
            }
            catch { return -1; }
        }

        private bool PrintDrawingToPdf(SwSession sw, object model, string outputPath, out string errorText)
        {
            errorText = "";
            bool ok = false;
            string backup = "";
            object printSpec = null;
            string tempPdf = Path.Combine(PrintFolder, Guid.NewGuid().ToString("N") + ".pdf");
            try
            {
                object extension = Com.Get(model, "Extension");
                int sheetCount = DrawingSheetCount(model);
                monitor.Log("PDF print: Drawing has " + sheetCount + " sheet(s).");

                // Attempt 1: explicit range 1..N. Attempt 2 (only if the PDF has fewer pages than the Drawing has
                // sheets): no explicit range, so SOLIDWORKS prints all sheets by its own default.
                for (int attempt = 1; attempt <= 2; attempt++)
                {
                    if (printSpec != null)
                    {
                        try { Com.Call(printSpec, "RestoreDefaults"); } catch { /* ignore */ }
                        try { Com.Call(printSpec, "ResetPrintRange"); } catch { /* ignore */ }
                    }
                    try { if (File.Exists(tempPdf)) File.Delete(tempPdf); } catch { /* overwritten below */ }

                    printSpec = Com.Call(extension, "GetPrintSpecification");
                    Com.Set(printSpec, "ConvertToHighQuality", true);
                    Com.Set(printSpec, "PrintToFile", true);
                    if (sw.TryConstant("swPrintAll", out int printAll)) Com.Set(printSpec, "ScaleMethod", printAll);
                    else monitor.Log("swPrintAll was not found in swconst.tlb; ScaleMethod left unchanged.");
                    if (attempt == 1) Com.Call(printSpec, "AddPrintRange", 1, sheetCount);

                    // Print with the Microsoft PDF printer into the temporary folder; SaveAs is not used for PDF.
                    Com.Call(extension, "PrintOut4", PrinterName, tempPdf, printSpec);

                    if (!WaitForPdfRelease(tempPdf, PdfReleaseTimeoutSeconds))
                        throw new IOException("PDF printer did not finish or release the file within " + PdfReleaseTimeoutSeconds + " seconds. Check the print queue.");
                    if (!File.Exists(tempPdf))
                        throw new IOException("PrintOut4 completed but no PDF was created. Check that the printer '" + PrinterName + "' is installed and enabled.");
                    if (new FileInfo(tempPdf).Length <= 0)
                        throw new IOException("The printer created an empty PDF file.");

                    int pages = PdfPageCount(tempPdf);
                    monitor.Log("PDF print attempt " + attempt + ": " + (pages < 0 ? "page count not readable" : pages + " page(s)") + ", Drawing sheets: " + sheetCount);
                    if (pages < 0 || pages >= sheetCount) break; // complete (or not verifiable)
                    if (attempt == 2)
                        throw new IOException("The PDF has " + pages + " page(s) but the Drawing has " + sheetCount + " sheets (a sheet is missing). The PDF was not saved.");
                }

                // Replace the existing PDF safely: moved aside, deleted only after the new PDF is in place.
                if (File.Exists(outputPath))
                {
                    try { backup = SafeReplace.MoveAside(outputPath); }
                    catch { throw new IOException("The existing PDF could not be replaced. Close it in the PDF viewer and retry."); }
                }
                SafeReplace.MoveIntoPlace(tempPdf, outputPath);
                ok = true;
            }
            catch (Exception ex)
            {
                errorText = ex.Message;
            }
            finally
            {
                if (backup.Length > 0)
                {
                    if (ok)
                    {
                        SafeReplace.Discard(backup);
                    }
                    else if (SafeReplace.Restore(outputPath, backup))
                    {
                        errorText += " The previous PDF was kept.";
                    }
                }
                try { if (File.Exists(tempPdf)) File.Delete(tempPdf); } catch { /* cleaned on the next run */ }
                if (printSpec != null)
                {
                    try { Com.Call(printSpec, "RestoreDefaults"); } catch { /* ignore */ }
                    try { Com.Call(printSpec, "ResetPrintRange"); } catch { /* ignore */ }
                }
            }
            return ok;
        }

        /// <summary>Waits until the printer has released the file and its size is stable for 2 seconds.</summary>
        private bool WaitForPdfRelease(string filePath, int seconds)
        {
            var deadline = DateTime.Now.AddSeconds(seconds);
            long previousSize = -1;
            DateTime stableSince = DateTime.MinValue;
            do
            {
                try
                {
                    if (File.Exists(filePath))
                    {
                        if (Win32.CanOpenExclusively(filePath))
                        {
                            long size = new FileInfo(filePath).Length;
                            if (size > 0 && size == previousSize)
                            {
                                if ((DateTime.Now - stableSince).TotalSeconds >= 2) return true;
                            }
                            else
                            {
                                stableSince = DateTime.Now;
                            }
                            previousSize = size;
                        }
                        else
                        {
                            previousSize = -1;
                        }
                    }
                }
                catch
                {
                    previousSize = -1;
                }
                Thread.Sleep(250);
            } while (DateTime.Now < deadline);
            return false;
        }

        /// <summary>CapturePartsSnapshot (PDF): row[2] = Drawing (primary), row[3] = referenced model (secondary).</summary>
        private void CaptureSnapshot(SwSession sw, string[] row, PartsSnapshots snapshots)
        {
            if (!PartsSnapshots.IsListedStatus(row[1])) return;
            try
            {
                object primary = sw.GetOrOpen(row[2]);
                object secondary = sw.GetOrOpen(row[3]);
                string docNumber = row[8];
                if (Naming.IsBlank(docNumber))
                    docNumber = Naming.FirstNonBlank(sw.GetPropertyAlias(primary, "Doc Number", "Document Number", "DocumentNumber"),
                        sw.GetPropertyAlias(secondary, "Doc Number", "Document Number", "DocumentNumber"));
                string material = row[6], thickness = row[5], weight = row[7];
                if (Naming.IsBlank(material)) material = sw.GetPropertyAlias(primary, "Material");
                if (Naming.IsBlank(thickness)) thickness = Naming.NormalizeThicknessPdf(sw.GetPropertyAlias(primary, "Thickness"));
                if (Naming.IsBlank(weight)) weight = sw.GetPropertyAlias(primary, "Weight");
                string qty = sw.GetPropertyAlias(primary, "QTY", "Quantity", "QYT");
                if (Naming.IsBlank(material)) material = sw.GetPropertyAlias(secondary, "Material");
                if (Naming.IsBlank(weight)) weight = sw.GetPropertyAlias(secondary, "Weight");
                if (Naming.IsBlank(qty)) qty = sw.GetPropertyAlias(secondary, "QTY", "Quantity", "QYT");
                // PartNo: Drawing first, then the referenced model.
                string partNo = sw.GetPropertyAlias(primary, "PartNo");
                if (Naming.IsBlank(partNo)) partNo = sw.GetPropertyAlias(secondary, "PartNo");
                bool persist = primary != null && (row[3].Length == 0 || secondary != null);
                snapshots.Store(row, new[] { docNumber, material, thickness, weight, qty, partNo }, persist);
            }
            catch (Exception ex)
            {
                monitor.Log("Parts List snapshot failed (report row values will be used): " + ex.Message);
            }
        }
    }
}
