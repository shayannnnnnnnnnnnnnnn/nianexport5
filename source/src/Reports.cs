using System;
using System.Collections.Generic;
using System.IO;
using ClosedXML.Excel;

namespace NianExport
{
    internal static class Reports
    {
        private static readonly XLColor HeaderFill = XLColor.FromArgb(30, 58, 95);
        private static readonly XLColor SubHeaderFill = XLColor.FromArgb(71, 85, 105);
        private static readonly XLColor ZebraFill = XLColor.FromArgb(248, 250, 252);
        private static readonly XLColor BorderColor = XLColor.FromArgb(203, 213, 225);

        public static bool CreateDetailedReport(
            IList<string[]> rows, string reportPath, string titleText, string methodName,
            string[] headers, IList<KeyValuePair<string, object>> summary,
            PartsSnapshots snapshots, out string errorText, out string partsListWarning)
        {
            errorText = "";
            partsListWarning = "";
            try
            {
                using (var book = new XLWorkbook())
                {
                    var summarySheet = book.Worksheets.Add("Summary");
                    int lastCol = Math.Max(2, headers != null ? headers.Length : 2);
                    summarySheet.Range(1, 1, 1, lastCol).Merge();
                    var title = summarySheet.Cell(1, 1);
                    title.Value = titleText + " - " + methodName;
                    title.Style.Font.Bold = true;
                    title.Style.Font.FontSize = 14;
                    title.Style.Font.FontColor = XLColor.White;
                    title.Style.Fill.BackgroundColor = HeaderFill;
                    title.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    title.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    summarySheet.Row(1).Height = 30;

                    summarySheet.Cell(3, 1).Value = "Metric";
                    summarySheet.Cell(3, 2).Value = "Value";
                    var sumHead = summarySheet.Range("A3:B3");
                    sumHead.Style.Font.Bold = true;
                    sumHead.Style.Font.FontColor = XLColor.White;
                    sumHead.Style.Fill.BackgroundColor = SubHeaderFill;
                    sumHead.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                    sumHead.Style.Border.OutsideBorderColor = BorderColor;

                    int r = 4;
                    if (summary != null)
                    {
                        foreach (var item in summary)
                        {
                            summarySheet.Cell(r, 1).Value = item.Key;
                            SetValue(summarySheet.Cell(r, 2), item.Value);
                            var rowRange = summarySheet.Range(r, 1, r, 2);
                            if (r % 2 == 1)
                                rowRange.Style.Fill.BackgroundColor = ZebraFill;
                            rowRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                            rowRange.Style.Border.OutsideBorderColor = BorderColor;
                            r++;
                        }
                    }

                    summarySheet.Columns().AdjustToContents();

                    var detailSheet = book.Worksheets.Add("Details");
                    int columns = headers != null ? headers.Length : 0;
                    int rowCount = rows != null ? rows.Count : 0;

                    if (columns > 0)
                    {
                        for (int c = 0; c < columns; c++)
                            detailSheet.Cell(1, c + 1).Value = headers[c] ?? "";

                        var headRange = detailSheet.Range(1, 1, 1, columns);
                        headRange.Style.Font.Bold = true;
                        headRange.Style.Font.FontColor = XLColor.White;
                        headRange.Style.Fill.BackgroundColor = HeaderFill;
                        headRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                        headRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                        headRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                        headRange.Style.Border.OutsideBorderColor = BorderColor;
                        detailSheet.Row(1).Height = 26;

                        if (rows != null)
                        {
                            for (int i = 0; i < rowCount; i++)
                            {
                                string[] row = rows[i] ?? Array.Empty<string>();
                                int rowIndex = i + 2;
                                for (int c = 0; c < columns; c++)
                                    detailSheet.Cell(rowIndex, c + 1).Value = c < row.Length ? row[c] ?? "" : "";

                                var dataRange = detailSheet.Range(rowIndex, 1, rowIndex, columns);
                                if (rowIndex % 2 == 1)
                                    dataRange.Style.Fill.BackgroundColor = ZebraFill;
                                dataRange.Style.Border.InsideBorder = XLBorderStyleValues.Hair;
                                dataRange.Style.Border.InsideBorderColor = BorderColor;
                                dataRange.Style.Border.OutsideBorder = XLBorderStyleValues.Hair;
                                dataRange.Style.Border.OutsideBorderColor = BorderColor;
                            }
                        }

                        int lastRow = Math.Max(1, rowCount + 1);
                        detailSheet.Range(1, 1, lastRow, columns).SetAutoFilter();
                        detailSheet.SheetView.FreezeRows(1);
                        detailSheet.Columns().AdjustToContents();
                    }

                    book.SaveAs(reportPath);
                }
            }
            catch (Exception ex)
            {
                errorText = ex.Message;
                return false;
            }

            try
            {
                SavePartsList(rows, reportPath, snapshots);
            }
            catch (Exception ex)
            {
                partsListWarning = "Parts List generation failed: " + ex.Message;
            }

            return true;
        }

        private static void SavePartsList(IList<string[]> rows, string detailedPath, PartsSnapshots snapshots)
        {
            if (rows == null || string.IsNullOrEmpty(detailedPath)) return;

            string reportsDir = Path.GetDirectoryName(detailedPath);
            string excelReportsDir = !string.IsNullOrEmpty(reportsDir) ? Path.GetDirectoryName(reportsDir) : null;
            if (string.IsNullOrEmpty(excelReportsDir)) return;

            string partsFolder = Path.Combine(excelReportsDir, "Parts Lists");
            Naming.EnsureFolder(partsFolder);
            string outputPath = Path.Combine(partsFolder, Path.GetFileNameWithoutExtension(detailedPath) + "_PartsList.xlsx");

            using (var book = new XLWorkbook())
            {
                var sheet = book.Worksheets.Add("Parts List");
                string[] headers = { "ITEM NO", "PART NUMBER", "MATERIAL", "THICKNESS", "WEIGHT", "QTY", "PartNo" };
                for (int j = 0; j < headers.Length; j++)
                    sheet.Cell(1, j + 1).Value = headers[j];

                var headRange = sheet.Range(1, 1, 1, headers.Length);
                headRange.Style.Font.Bold = true;
                headRange.Style.Font.FontColor = XLColor.White;
                headRange.Style.Fill.BackgroundColor = HeaderFill;
                headRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                headRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                sheet.Row(1).Height = 26;

                int n = 1;
                foreach (string[] row in rows)
                {
                    if (row == null || row.Length < 2 || !PartsSnapshots.IsListedStatus(row[1])) continue;
                    n++;
                    string[] values = (snapshots != null && snapshots.TryGet(row, out string[] snapValues))
                        ? snapValues
                        : PartsSnapshots.FromRow(row);

                    sheet.Cell(n, 1).Value = (n - 1).ToString();
                    for (int j = 0; j < Math.Min(6, values.Length); j++)
                        sheet.Cell(n, j + 2).Value = values[j] ?? "";

                    var dataRange = sheet.Range(n, 1, n, headers.Length);
                    if (n % 2 == 1)
                        dataRange.Style.Fill.BackgroundColor = ZebraFill;
                    dataRange.Style.Border.InsideBorder = XLBorderStyleValues.Hair;
                    dataRange.Style.Border.InsideBorderColor = BorderColor;
                }

                sheet.Range(1, 1, Math.Max(1, n), headers.Length).SetAutoFilter();
                sheet.SheetView.FreezeRows(1);
                sheet.Columns().AdjustToContents();
                book.SaveAs(outputPath);
            }
        }

        private static void SetValue(IXLCell cell, object value)
        {
            if (value is int i) cell.Value = i;
            else if (value is long l) cell.Value = l;
            else if (value is double d) cell.Value = d;
            else if (value is decimal dec) cell.Value = dec;
            else cell.Value = Convert.ToString(value) ?? "";
        }
    }
}
