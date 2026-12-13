using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NianExport
{
    /// <summary>Port of modDWGExport.main (v2). Behaviour, folders, names and reports are unchanged.</summary>
    internal sealed class DwgExporter
    {
        // ExportToDWG2 sheet-metal option bit flags
        private const int ExportGeometry = 1;
        private const int ExportHiddenEdges = 2;
        private const int ExportBendLines = 4;
        private const int ExportSketches = 8;
        private const int ExportLibraryFeatures = 32;
        private const int ExportFormingTools = 64;
        private const int ExportBoundingBox = 2048;
        private const int ExportSheetMetalAction = 1; // swExportToDWG_ExportSheetMetal

        private static readonly string[] Headers =
        {
            "Timestamp", "Result", "Part File", "Related Drawing", "Part Name", "Thickness", "Material", "Weight",
            "Document Number", "Revision", "Output File", "Output Folder", "Output Full Path", "DWG Export Options",
            "Source Size (bytes)", "Source Last Modified", "Notes"
        };

        private readonly RunRequest request;
        private readonly IRunMonitor monitor;
        private readonly SessionProvider sessions;

        /// <summary>Temporary export folder for DWG files (see the comment at ExportToDWG2).</summary>
        public static string StagingFolder
        {
            get
            {
                string folder = Path.Combine(Path.GetTempPath(), "NianExport", "Dwg");
                Directory.CreateDirectory(folder);
                return folder;
            }
        }

        public static void CleanStagingFolder()
        {
            try
            {
                foreach (string file in Directory.GetFiles(StagingFolder, "*.dwg"))
                {
                    try { File.Delete(file); } catch { /* still in use */ }
                }
            }
            catch
            {
                // Optional housekeeping only.
            }
        }

        public DwgExporter(RunRequest request, IRunMonitor monitor, SessionProvider sessions)
        {
            this.request = request;
            this.monitor = monitor;
            this.sessions = sessions;
        }

        public StageResult Run()
        {
            var result = new StageResult();
            bool batch = request.Dwg && request.Pdf;
            const bool forceExport = true; // Always re-export and replace existing DWG outputs.

            string folderPath;
            List<string> candidates;
            if (request.Source == SourceMode.Folder)
            {
                folderPath = request.Folder;
                // Input = the Drawings directly inside the selected folder (same input as the PDF export).
                candidates = Naming.FilesInFolder(folderPath, "slddrw");
            }
            else
            {
                candidates = new List<string>(request.Files);
                folderPath = Naming.ParentFolder(candidates.Count > 0 ? candidates[0] : "");
            }
            if (batch && candidates.Count == 0)
            {
                result.Message = "DWG: no matching input files; stage skipped.";
                result.Title = "DWG";
                result.Info = "no SLDDRW input files; stage skipped.";
                return result;
            }
            if (!Directory.Exists(folderPath)) throw new UserFacingException("The selected folder does not exist.");

            int exportOptions = ExportGeometry | ExportHiddenEdges | ExportLibraryFeatures | ExportFormingTools;
            string optionsText = DescribeOptions(exportOptions);

            string dwgRoot = Path.Combine(folderPath, "DWG");
            Naming.EnsureFolder(dwgRoot);
            string methodName = request.Method == NamingMethod.Sample ? "Sample" : "Production";
            string methodFolder = Path.Combine(dwgRoot, methodName);
            Naming.EnsureFolder(methodFolder);
            result.OutputFolder = methodFolder;
            string reportFolder = Path.Combine(methodFolder, "Excel Reports");
            Naming.EnsureFolder(reportFolder);
            reportFolder = Path.Combine(reportFolder, "Detailed Reports");
            Naming.EnsureFolder(reportFolder);

            var rows = new List<string[]>();
            string historyPath = Path.Combine(methodFolder, "_Nian_DWG_ExportHistory.tsv");
            var history = new ExportHistory(historyPath);
            var snapshots = new PartsSnapshots(historyPath + ".parts-v2.tsv");
            var seenOutputPaths = history.OutputOwners();

            string layoutFolder = methodFolder;
            string othersFolder = Path.Combine(methodFolder, "Others"); // Parts without Sheet-Metal
            if (request.Method == NamingMethod.Sample)
            {
                layoutFolder = Path.Combine(methodFolder, "Layout");
                Naming.EnsureFolder(layoutFolder);
            }

            // Drawings to process (duplicates removed). Each Drawing is later resolved to its Part:
            // a DWG is created for every Drawing that references exactly one Part.
            var selected = new List<string>();
            var seenFiles = new HashSet<string>(Naming.PathComparer);
            int duplicateCount = 0, noPartCount = 0;
            foreach (string candidate in candidates)
            {
                if (seenFiles.Add(candidate))
                {
                    selected.Add(candidate);
                }
                else
                {
                    duplicateCount++;
                    rows.Add(SkipRow(candidate, optionsText, "Skipped - duplicate selection", "The same Drawing was selected more than once."));
                }
            }

            string reportPath, reportError, partsWarning;
            bool reportSaved;
            if (selected.Count == 0)
            {
                var emptySummary = new List<KeyValuePair<string, object>>
                {
                    Pair("Operation", "DWG Export"), Pair("Method", methodName), Pair("Source Folder", folderPath),
                    Pair("Method Output Folder", methodFolder), Pair("Selected Drawings", 0),
                    Pair("Duplicate selections", duplicateCount),
                    Pair("Report rows", rows.Count)
                };
                reportPath = Path.Combine(reportFolder, "DWG_" + methodName + "_Report_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".xlsx");
                reportSaved = Reports.CreateDetailedReport(rows, reportPath, "DWG Export Report", methodName, Headers,
                    emptySummary, snapshots, out reportError, out partsWarning);
                result.ReportPath = reportSaved ? reportPath : "";
                result.Message = "No SOLIDWORKS Drawing files (*.slddrw) were found in:" + Environment.NewLine + folderPath +
                    Environment.NewLine + Environment.NewLine +
                    (reportSaved ? "Excel report: " + reportPath : "Excel report could not be created: " + reportError) +
                    (partsWarning.Length > 0 ? Environment.NewLine + partsWarning : "");
                result.Title = "DWG (" + methodName + ")";
                result.Info = "no SLDDRW files were found in " + folderPath;
                return result;
            }

            SwSession sw = sessions.Get();
            monitor.Stage("DWG export (" + methodName + ")", selected.Count);
            var dwgVersion = new DwgVersionGuard(monitor.Log);

            int successCount = 0, failedCount = 0, missingPropertiesCount = 0, outputConflictCount = 0;
            int historyWriteFailures = 0, alreadyExportedCount = 0, sentToLayoutCount = 0, fromDrawingCount = 0;

            try
            {
                // DWG files are always written as AutoCAD 2007 (R2007). The previous SOLIDWORKS setting
                // is restored in the finally block, also after an error or Cancel.
                dwgVersion.Apply(sw);

                for (int i = 0; i < selected.Count; i++)
                {
                    if (monitor.CancelRequested) break;
                    monitor.BeginItem(selected[i], successCount, failedCount);
                    if (monitor.CancelRequested) break;

                    string drawingPath = selected[i];
                    string drawingName = Naming.FileNameWithoutExtension(drawingPath);
                    string filePath = "";          // the Part referenced by the Drawing
                    string partName = drawingName;
                    string thickness = "", material = "", weight = "", docNumber = "", revision = "";
                    string outputFolder = "", outputPath = "", status = "Failed", note = "", backup = "", layoutReason = "", tempDwg = "";

                    try
                    {
                        object drawing = sw.GetOpenDocument(drawingPath);
                        int drawingErrs = 0, drawingWarns = 0;
                        if (drawing == null) drawing = sw.OpenDocument(drawingPath, SwSession.DocDrawing, out drawingErrs, out drawingWarns);
                        if (drawing == null)
                        {
                            failedCount++;
                            status = "Failed - cannot open Drawing";
                            note = "Drawing errors=" + drawingErrs + "; warnings=" + drawingWarns;
                            goto NextFile;
                        }

                        filePath = SampleData.ReferencedPart(drawing, out List<string> otherModels);
                        if (filePath.Length == 0)
                        {
                            noPartCount++;
                            status = "Skipped - Drawing has no Part";
                            note = "The Drawing shows no Part (for example only an Assembly); no DWG is made for it.";
                            goto NextFile;
                        }
                        string otherModelsNote = otherModels.Count == 0 ? "" :
                            " The Drawing also shows other models (not exported): " + string.Join(", ", otherModels.Select(Naming.LeafName)) + ".";
                        partName = Naming.FileNameWithoutExtension(filePath);

                        object model = sw.GetOpenDocument(filePath);
                        if (model == null)
                        {
                            model = sw.OpenDocument(filePath, SwSession.DocPart, out int errs, out int warns);
                            if (model == null)
                            {
                                failedCount++;
                                status = "Failed - cannot open Part";
                                note = "SOLIDWORKS errors=" + errs + "; warnings=" + warns;
                                goto NextFile;
                            }
                        }

                        docNumber = sw.GetPropertyAlias(drawing, "Doc Number", "Document Number", "DocumentNumber");
                        revision = sw.GetPropertyAlias(drawing, "Revision", "Rev");
                        if (Naming.IsBlank(docNumber)) docNumber = sw.GetPropertyAlias(model, "Doc Number", "Document Number", "DocumentNumber");
                        if (Naming.IsBlank(revision)) revision = sw.GetPropertyAlias(model, "Revision", "Rev");
                        // Thickness / Material / Weight: read exactly like the PDF export (SampleData.Read):
                        // real Sheet-Metal thickness first, then the Part / Drawing properties.
                        SampleData.Read(sw, drawing, model, out thickness, out material, out weight);

                        // Sheet-Metal Part -> flat-pattern DWG (ExportToDWG2), sorted as before.
                        // Part without Sheet-Metal -> no flat pattern exists: the Drawing itself is saved as DWG
                        // and put into the "Others" folder (Sample and Production). This is not an error.
                        bool sheetMetal = SampleData.HasSheetMetal(model);

                        string outStem;
                        if (request.Method == NamingMethod.Sample)
                        {
                            // Folder by thickness (no valid thickness -> Layout); invalid values are left out of the name.
                            SampleTarget target = Naming.SampleTarget(thickness, material, drawingName, weight); // name as in the PDF export
                            outStem = target.Stem;
                            outputFolder = !sheetMetal ? othersFolder
                                : target.UseThicknessFolder ? Path.Combine(methodFolder, "Th=" + thickness) : layoutFolder;
                            layoutReason = sheetMetal ? (target.LayoutReason + " " + target.NameNote).Trim() : target.NameNote;
                        }
                        else
                        {
                            if (!Naming.IsProductionIdentifier(docNumber, "NR") || !Naming.IsProductionIdentifier(revision, "R"))
                            {
                                missingPropertiesCount++;
                                status = "Skipped - invalid Production identifiers";
                                note = "Doc Number must be NR followed by digits; Revision must be R followed by digits (example: NR1234567 / R01).";
                                goto NextFile;
                            }
                            outStem = Naming.CleanFileStem(Naming.SafeName(docNumber) + " - " + Naming.SafeName(revision));
                            outputFolder = sheetMetal ? methodFolder : othersFolder;
                        }

                        Naming.EnsureFolder(outputFolder);
                        outputPath = Path.Combine(outputFolder, outStem + ".dwg");

                        // Do not let two different source files silently target the same DWG name.
                        // Owner = the Drawing (each Drawing gets its own DWG). History of earlier versions stores
                        // the Part as owner, so that is accepted too.
                        if (seenOutputPaths.TryGetValue(outputPath, out string owner))
                        {
                            if (!string.Equals(owner, drawingPath, StringComparison.OrdinalIgnoreCase) &&
                                !string.Equals(owner, filePath, StringComparison.OrdinalIgnoreCase))
                            {
                                failedCount++;
                                outputConflictCount++;
                                status = "Failed - output name conflict";
                                note = "This output path is already assigned to another source Part: " + owner;
                                goto NextFile;
                            }
                        }
                        else
                        {
                            seenOutputPaths.Add(outputPath, drawingPath);
                        }

                        // Only the flat-pattern export needs the Part to be the active document. Saving the
                        // Drawing as DWG needs no activation (activating a Drawing by its title "Name - Sheet1"
                        // can fail in SOLIDWORKS, which made these Drawings fail before).
                        if (sheetMetal)
                        {
                            object active = sw.ActivateDocument(model, out int activationError);
                            if (active == null)
                            {
                                failedCount++;
                                status = "Failed - Part activation blocked";
                                note = "Finish or cancel the active SOLIDWORKS command/dialog, then retry. Activation error=" + activationError;
                                goto NextFile;
                            }
                            if (!string.Equals(SwSession.PathName(active), filePath, StringComparison.OrdinalIgnoreCase))
                            {
                                failedCount++;
                                status = "Failed - wrong active document";
                                note = "The Part could not be activated. Finish the active command and retry.";
                                goto NextFile;
                            }
                        }

                        // SOLIDWORKS writes only into a temporary folder; this program then moves the finished
                        // DWG into the output folder. So SOLIDWORKS never works inside (and never keeps its
                        // working directory in) the DWG / Layout folders, and they can always be deleted.
                        tempDwg = Path.Combine(StagingFolder, Guid.NewGuid().ToString("N") + ".dwg");
                        bool exportOk;
                        if (sheetMetal)
                        {
                            var alignment = new double[12]; // zeroed: default SOLIDWORKS alignment
                            exportOk = Com.Bool(Com.Call(model, "ExportToDWG2", tempDwg, filePath, ExportSheetMetalAction,
                                true, alignment, false, false, exportOptions, null));
                        }
                        else
                        {
                            exportOk = SaveDrawingAsDwg(drawing, tempDwg, out string saveProblem, monitor.Log);
                            if (!exportOk) note = saveProblem;
                        }
                        exportOk = exportOk && File.Exists(tempDwg) && new FileInfo(tempDwg).Length > 0;

                        if (exportOk)
                        {
                            // Replace the old DWG safely: moved aside, deleted only after the new DWG is in place.
                            if (forceExport && File.Exists(outputPath))
                            {
                                try
                                {
                                    backup = SafeReplace.MoveAside(outputPath);
                                }
                                catch (Exception ex)
                                {
                                    failedCount++;
                                    status = "Failed - existing DWG locked";
                                    note = "The existing DWG could not be replaced (it may be open in another program): " + ex.Message;
                                    goto NextFile;
                                }
                            }
                            SafeReplace.MoveIntoPlace(tempDwg, outputPath);
                        }

                        if (exportOk && File.Exists(outputPath))
                        {
                            successCount++;
                            status = "Success";
                            note = sheetMetal ? "DWG exported successfully (flat pattern)."
                                              : "Part has no Sheet-Metal (no flat pattern): DWG of the Drawing saved in the Others folder.";
                            if (!sheetMetal) fromDrawingCount++;
                            note += otherModelsNote;
                            if (layoutReason.Length > 0) note += " " + layoutReason;
                            if (request.Method == NamingMethod.Sample &&
                                string.Equals(Path.GetFileName(outputFolder.TrimEnd('\\')), "Layout", StringComparison.OrdinalIgnoreCase))
                                sentToLayoutCount++;
                            SafeReplace.Discard(backup);
                            backup = "";
                            if (!history.Save(filePath, drawingPath, outputPath, thickness, material, weight, docNumber, revision))
                            {
                                historyWriteFailures++;
                                note += " Export-history write failed.";
                            }
                        }
                        else
                        {
                            failedCount++;
                            status = "Failed - DWG export";
                            note = sheetMetal
                                ? "ExportToDWG2 returned False or the expected DWG file was not created."
                                : ("Saving the Drawing as DWG failed. " + note).Trim();
                            if (SafeReplace.Restore(outputPath, backup) || File.Exists(outputPath)) note += " The previous DWG was kept.";
                            backup = "";
                        }
                    }
                    catch (Exception ex)
                    {
                        // Error inside one file: report it and continue with the next file.
                        if (status != "Success")
                        {
                            failedCount++;
                            status = "Failed - runtime error";
                        }
                        note = (note + " Runtime error: " + ex.Message).Trim();
                        if (SafeReplace.Restore(outputPath, backup)) note += " The previous DWG was kept.";
                        monitor.Log("DWG error [" + filePath + "]: " + ex);
                        if (SwSession.IsConnectionLost(ex))
                        {
                            note += " SOLIDWORKS stopped working during this file; a new SOLIDWORKS was started for the remaining files.";
                            sw = sessions.Restart();
                            dwgVersion.Apply(sw);
                        }
                    }

                NextFile:
                    try { if (tempDwg.Length > 0 && File.Exists(tempDwg)) File.Delete(tempDwg); } catch { /* cleaned on the next run */ }
                    var row = new[]
                    {
                        Naming.Now(), status, filePath, drawingPath, partName, thickness, material, weight, docNumber, revision,
                        Naming.LeafName(outputPath), outputFolder, outputPath, optionsText,
                        Naming.FileSize(filePath), Naming.FileModified(filePath), note
                    };
                    rows.Add(row);
                    monitor.Log("DWG " + status + " | " + filePath + (note.Length > 0 ? " | " + note : ""));
                    CaptureSnapshot(sw, row, snapshots);
                    sw.CloseProcessingDocuments();
                    monitor.EndItem(i + 1, successCount, failedCount);
                }
            }
            finally
            {
                dwgVersion.Restore(sw);
            }

            bool cancelled = monitor.CancelRequested;
            monitor.Status("Writing Excel reports...");
            var summary = new List<KeyValuePair<string, object>>
            {
                Pair("Run status", cancelled ? "CANCELLED - partial results" : "Completed"),
                Pair("Operation", "DWG Export"), Pair("Method", methodName), Pair("Source Folder", folderPath),
                Pair("Method Output Folder", methodFolder), Pair("Selected Drawings", selected.Count),
                Pair("Successful DWG exports", successCount), Pair("Failed", failedCount),
                Pair("Already exported / existing output skipped", alreadyExportedCount),
                Pair("Drawings without a Part (no DWG)", noPartCount),
                Pair("Others folder: DWG of the Drawing (Part without Sheet-Metal)", fromDrawingCount),
                Pair("Missing or invalid required properties", missingPropertiesCount),
                Pair("Sample: sent to Layout (no valid thickness)", sentToLayoutCount),
                Pair("Output name conflicts", outputConflictCount), Pair("Duplicate selections", duplicateCount),
                Pair("Export-history write failures", historyWriteFailures), Pair("Detail rows", rows.Count)
            };
            reportPath = Path.Combine(reportFolder, "DWG_" + methodName + "_Report_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".xlsx");
            reportSaved = Reports.CreateDetailedReport(rows, reportPath, "DWG Export Report", methodName, Headers,
                summary, snapshots, out reportError, out partsWarning);
            result.ReportPath = reportSaved ? reportPath : "";

            string nl = Environment.NewLine;
            string message = "DWG export finished." + nl + nl +
                "DWGs created: " + successCount + nl +
                "Failed: " + failedCount + nl +
                "Drawings without a Part (no DWG): " + noPartCount + nl +
                "Others folder (Part without Sheet-Metal, DWG of the Drawing): " + fromDrawingCount + nl +
                "Already exported / existing output skipped: " + alreadyExportedCount + nl +
                "Missing or invalid required properties: " + missingPropertiesCount + nl +
                (request.Method == NamingMethod.Sample ? "Sent to Layout (no valid thickness): " + sentToLayoutCount + nl : "") +
                "Output name conflicts: " + outputConflictCount + nl +
                "Duplicates skipped: " + duplicateCount + nl +
                "History write failures: " + historyWriteFailures + nl + nl +
                (reportSaved ? "Excel report: " + reportPath : "Excel report could not be created: " + reportError);
            if (partsWarning.Length > 0) message += nl + partsWarning;
            if (cancelled) message = "CANCELLED: only completed items are included in the reports." + nl + message;
            result.Message = message;
            result.Cancelled = cancelled;
            result.Summarize("DWG (" + methodName + ")", "DWG", rows, successCount, failedCount, sentToLayoutCount);
            result.FromDrawing = fromDrawingCount;
            if (!reportSaved) result.Warnings.Add("Excel report could not be created: " + reportError);
            if (partsWarning.Length > 0) result.Warnings.Add(partsWarning);
            if (historyWriteFailures > 0) result.Warnings.Add("Export-history write failures: " + historyWriteFailures);
            return result;
        }

        /// <summary>
        /// Saves the Drawing as a DWG copy (used for Parts without Sheet-Metal). The Drawing itself is not
        /// changed. Several documented SOLIDWORKS methods are tried in turn, so one refusing method
        /// does not make the file fail.
        /// </summary>
        private static bool SaveDrawingAsDwg(object drawing, string dwgPath, out string problem, Action<string> log)
        {
            var problems = new List<string>();
            // 1) ModelDocExtension.SaveAs: current version, Silent | Copy
            // 2) ModelDocExtension.SaveAs: current version, Silent
            // 3) ModelDoc2.SaveAs4:        current version, Silent
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    if (File.Exists(dwgPath)) File.Delete(dwgPath);
                    bool ok;
                    object[] args;
                    if (attempt <= 2)
                    {
                        args = new object[] { dwgPath, 0, attempt == 1 ? (1 | 2) : 1, null, 0, 0 };
                        ok = Com.Bool(Com.CallRef(Com.Get(drawing, "Extension"), "SaveAs", args, 4, 5));
                        args = new object[] { args[4], args[5] };
                    }
                    else
                    {
                        args = new object[] { dwgPath, 0, 1, 0, 0 };
                        ok = Com.Bool(Com.CallRef(drawing, "SaveAs4", args, 3, 4));
                        args = new object[] { args[3], args[4] };
                    }
                    if (ok && File.Exists(dwgPath) && new FileInfo(dwgPath).Length > 0)
                    {
                        problem = "";
                        if (attempt > 1) log("Drawing saved as DWG with method " + attempt + ": " + dwgPath);
                        return true;
                    }
                    problems.Add("method " + attempt + ": errors=" + Com.Int(args[0]) + ", warnings=" + Com.Int(args[1]));
                }
                catch (Exception ex)
                {
                    problems.Add("method " + attempt + ": " + ex.Message);
                }
            }
            problem = "SOLIDWORKS could not save the Drawing as DWG (" + string.Join("; ", problems) + ").";
            return false;
        }

        private static string[] SkipRow(string drawingPath, string optionsText, string status, string note) =>
            new[]
            {
                Naming.Now(), status, "", drawingPath, Naming.FileNameWithoutExtension(drawingPath), "", "", "", "", "",
                "", "", "", optionsText, Naming.FileSize(drawingPath), Naming.FileModified(drawingPath), note
            };

        private static KeyValuePair<string, object> Pair(string key, object value) => new KeyValuePair<string, object>(key, value);

        private static string DescribeOptions(int options)
        {
            var parts = new List<string>();
            if ((options & ExportGeometry) != 0) parts.Add("Geometry");
            if ((options & ExportHiddenEdges) != 0) parts.Add("Hidden Edges");
            if ((options & ExportBendLines) != 0) parts.Add("Bend Lines");
            if ((options & ExportSketches) != 0) parts.Add("Sketches");
            if ((options & ExportLibraryFeatures) != 0) parts.Add("Library Features");
            if ((options & ExportFormingTools) != 0) parts.Add("Forming Tools");
            if ((options & ExportBoundingBox) != 0) parts.Add("Bounding Box");
            return string.Join("; ", parts);
        }


        /// <summary>CapturePartsSnapshot (DWG): row[2] = Part (primary), row[3] = Drawing (secondary).</summary>
        private void CaptureSnapshot(SwSession sw, string[] row, PartsSnapshots snapshots)
        {
            if (!PartsSnapshots.IsListedStatus(row[1])) return;
            try
            {
                object primary = sw.GetOrOpen(row[2]);
                object secondary = sw.GetOrOpen(row[3]);
                string docNumber = row[8];
                if (Naming.IsBlank(docNumber)) docNumber = sw.GetPropertyAlias(primary, "Doc Number", "Document Number", "DocumentNumber");
                string material = row[6], thickness = row[5], weight = row[7];
                if (Naming.IsBlank(material)) material = sw.GetPropertyAlias(primary, "Material");
                if (Naming.IsBlank(thickness)) thickness = Naming.NormalizeThicknessPdf(sw.GetPropertyAlias(primary, "Thickness"));
                if (Naming.IsBlank(weight)) weight = sw.GetPropertyAlias(primary, "Weight");
                string qty = sw.GetPropertyAlias(primary, "QTY", "Quantity", "QYT");
                if (Naming.IsBlank(qty)) qty = sw.GetPropertyAlias(secondary, "QTY", "Quantity", "QYT");
                // PartNo: Drawing first, then Part.
                string partNo = sw.GetPropertyAlias(secondary, "PartNo");
                if (Naming.IsBlank(partNo)) partNo = sw.GetPropertyAlias(primary, "PartNo");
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
