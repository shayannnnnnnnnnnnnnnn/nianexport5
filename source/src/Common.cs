using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace NianExport
{
    internal enum NamingMethod { Sample = 1, Production = 2 }
    internal enum SourceMode { Folder = 1, Files = 2 }

    /// <summary>Pure helpers ported 1:1 from the VBA macros (no SOLIDWORKS access).</summary>
    internal static class Naming
    {
        public static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;

        /// <summary>VBA Trim$ removes spaces only.</summary>
        public static string VbTrim(string value) => (value ?? "").Trim(' ');

        public static bool IsBlank(string value) => VbTrim(value).Length == 0;

        public static string FirstNonBlank(string first, string second) => IsBlank(first) ? second : first;

        /// <summary>Name after the last "\" and before the last ".", as in FileNameWithoutExtension.</summary>
        public static string FileNameWithoutExtension(string fullPath)
        {
            fullPath = fullPath ?? "";
            string nameOnly = fullPath.Substring(LastSeparator(fullPath) + 1);
            int dot = nameOnly.LastIndexOf('.');
            if (dot >= 0) nameOnly = nameOnly.Substring(0, dot);
            return nameOnly;
        }

        public static string LeafName(string fullPath)
        {
            if (IsBlank(fullPath)) return "";
            return fullPath.Substring(LastSeparator(fullPath) + 1);
        }

        public static string ParentFolder(string fullPath)
        {
            int slash = LastSeparator(fullPath ?? "");
            return slash > 0 ? fullPath.Substring(0, slash) : "";
        }

        /// <summary>Last "\\" or "/" (both are path separators on Windows).</summary>
        private static int LastSeparator(string path) => path.LastIndexOfAny(new[] { '\\', '/' });

        public static string SafeName(string value)
        {
            value = VbTrim(value);
            foreach (string bad in new[] { "\\", "/", ":", "*", "?", "\"", "<", ">", "|", "\r", "\n" })
                value = value.Replace(bad, "_");
            return value;
        }

        public static string CleanFileStem(string value)
        {
            value = value ?? "";
            while (value.Contains("--")) value = value.Replace("--", "-");
            while (value.Length > 0 && value[0] == '-') value = value.Substring(1);
            while (value.Length > 0 && value[value.Length - 1] == '-') value = value.Substring(0, value.Length - 1);
            if (value.Length == 0) value = "Unnamed";
            return value;
        }

        public static bool IsProductionIdentifier(string value, string prefix)
        {
            value = VbTrim(value);
            if (value.Length <= prefix.Length) return false;
            if (!string.Equals(value.Substring(0, prefix.Length), prefix, StringComparison.OrdinalIgnoreCase)) return false;
            for (int i = prefix.Length; i < value.Length; i++)
            {
                if (value[i] < '0' || value[i] > '9') return false;
            }
            return true;
        }

        /// <summary>DWG macro version: reads the leading number; "1_5" -> "1.5", "2_00" -> "2".</summary>
        public static string NormalizeThicknessDwg(string rawValue)
        {
            string s = VbTrim(rawValue).Replace("_", ".").Replace(",", ".");
            var numeric = new StringBuilder();
            bool decimalFound = false;
            foreach (char ch in s)
            {
                if (ch >= '0' && ch <= '9')
                {
                    numeric.Append(ch);
                }
                else if (ch == '.')
                {
                    if (!decimalFound && numeric.Length > 0)
                    {
                        numeric.Append('.');
                        decimalFound = true;
                    }
                    else if (decimalFound)
                    {
                        break;
                    }
                }
                else if (numeric.Length > 0)
                {
                    break;
                }
            }
            return TrimNumber(numeric.ToString());
        }

        /// <summary>PDF macro version: strict; any non-numeric character (e.g. "10u") gives "".</summary>
        public static string NormalizeThicknessPdf(string rawValue)
        {
            string s = VbTrim(rawValue);
            if (s.Length == 0) return "";
            s = s.Replace("_", ".").Replace(",", ".");
            var numeric = new StringBuilder();
            bool decimalFound = false;
            foreach (char ch in s)
            {
                if (ch >= '0' && ch <= '9')
                {
                    numeric.Append(ch);
                }
                else if (ch == '.')
                {
                    if (decimalFound || numeric.Length == 0) return "";
                    numeric.Append('.');
                    decimalFound = true;
                }
                else
                {
                    return "";
                }
            }
            return TrimNumber(numeric.ToString());
        }

        private static string TrimNumber(string numericPart)
        {
            if (numericPart.Length == 0) return "";
            if (numericPart.EndsWith(".")) numericPart = numericPart.Substring(0, numericPart.Length - 1);
            if (numericPart.Length == 0) return "";
            if (numericPart.Contains("."))
            {
                numericPart = numericPart.TrimEnd('0');
                if (numericPart.EndsWith(".")) numericPart = numericPart.Substring(0, numericPart.Length - 1);
            }
            return numericPart;
        }

        /// <summary>Sheet-metal thickness in meters -> normalized millimeters text.</summary>
        public static string MillimetersText(double meters)
        {
            if (meters <= 0) return "";
            return NormalizeThicknessPdf((meters * 1000.0).ToString("0.############", CultureInfo.InvariantCulture));
        }

        private static readonly string[] PlaceholderFragments =
        {
            "not specified", "not_specified", "notspecified", "unspecified", "not set", "not assigned", "undefined"
        };

        private static readonly string[] PlaceholderValues =
        {
            "n/a", "na", "-", "--", "---", "none", "<none>", "null", "?", "...", "0"
        };

        /// <summary>
        /// True for values that must not be used for the Sample folder/name: blank, SOLIDWORKS placeholders
        /// such as "Material &lt;not specified&gt;", and unresolved links such as "SW-Material@Part1.SLDPRT".
        /// </summary>
        public static bool IsPlaceholder(string value)
        {
            string text = (value ?? "").Trim().Trim('"').Trim();
            if (text.Length == 0) return true;
            string lower = text.ToLowerInvariant();
            foreach (string fragment in PlaceholderFragments)
            {
                if (lower.Contains(fragment)) return true;
            }
            foreach (string exact in PlaceholderValues)
            {
                if (lower == exact) return true;
            }
            return lower.Contains("@") && lower.Contains(".sld"); // unresolved property link
        }

        /// <summary>A weight is usable when it is not a placeholder and its number (if any) is not zero.</summary>
        public static bool IsValidWeight(string weight)
        {
            if (IsPlaceholder(weight)) return false;
            string number = NormalizeThicknessDwg(weight);
            return number.Length == 0 || number.Trim('0', '.').Length > 0;
        }

        public static bool IsValidThickness(string thickness) =>
            !IsBlank(thickness) && VbTrim(thickness).Trim('0', '.').Length > 0;

        /// <summary>
        /// Sample rule (DWG and PDF): every Drawing is exported; the folder depends only on the thickness:
        /// valid thickness -> "Th=" folder, otherwise Layout. Blank or meaningless Material/Weight values
        /// (e.g. "Material &lt;not specified&gt;") do not change the folder; they are only left out of the name.
        /// </summary>
        public static SampleTarget SampleTarget(string thickness, string material, string baseName, string weight)
        {
            bool validThickness = IsValidThickness(thickness);
            bool validMaterial = !IsPlaceholder(material);
            bool validWeight = IsValidWeight(weight);
            var target = new SampleTarget
            {
                UseThicknessFolder = validThickness,
                Stem = PdfSampleStem(validThickness ? thickness : "", validMaterial ? material : "", baseName,
                    validWeight ? weight : "")
            };
            if (!validThickness)
                target.LayoutReason = "Sent to Layout: " + (IsBlank(thickness) ? "no thickness" : "thickness is invalid (\"" + thickness + "\")") + ".";
            var omitted = new System.Collections.Generic.List<string>();
            if (!validMaterial && !IsBlank(material)) omitted.Add("Material \"" + VbTrim(material) + "\"");
            if (!validWeight && !IsBlank(weight)) omitted.Add("Weight \"" + VbTrim(weight) + "\"");
            if (omitted.Count > 0) target.NameNote = "Left out of the file name: " + string.Join(", ", omitted) + ".";
            return target;
        }

        /// <summary>PDF Sample naming (BuildSampleName).</summary>
        public static string PdfSampleStem(string thickness, string material, string drawingName, string weight)
        {
            string result = "";
            void Add(string part)
            {
                if (result.Length > 0) result += "   ";
                result += part;
            }
            if (!IsBlank(thickness)) Add("[" + SafeName(thickness) + "]");
            if (!IsBlank(material)) Add("[" + SafeName(material) + "]");
            if (!IsBlank(drawingName)) Add(SafeName(drawingName));
            if (!IsBlank(weight)) Add("[" + SafeName(weight) + "]");
            // The Drawing's own name is kept exactly as it is. CleanFileStem used to be applied here: it removed
            // leading/trailing "-" and merged "--", so "a-", "-a" and "a--" got the same output name as "a" and
            // were skipped as an "output name conflict". Sample names are built from "[..]" parts and the name
            // joined with spaces, so there is no generated hyphen to clean up.
            return result.Length == 0 ? "Unnamed" : result;
        }

        public static string Now() => DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        public static string FileSize(string path)
        {
            try { return !string.IsNullOrEmpty(path) && File.Exists(path) ? new FileInfo(path).Length.ToString(CultureInfo.InvariantCulture) : ""; }
            catch { return ""; }
        }

        public static string FileModified(string path)
        {
            try
            {
                return !string.IsNullOrEmpty(path) && File.Exists(path)
                    ? TruncateToSeconds(File.GetLastWriteTime(path)).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                    : "";
            }
            catch { return ""; }
        }

        public static DateTime TruncateToSeconds(DateTime value) => value.AddTicks(-(value.Ticks % TimeSpan.TicksPerSecond));

        /// <summary>Files with the given extension directly inside the folder (not recursive), sorted by name.</summary>
        public static List<string> FilesInFolder(string folder, string extension)
        {
            var files = new List<string>();
            if (!Directory.Exists(folder)) return files;
            // Only the selected folder itself - files in its subfolders are never exported.
            foreach (string path in Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly))
            {
                if (string.Equals(Path.GetExtension(path), "." + extension, StringComparison.OrdinalIgnoreCase) && IsRealDocument(path))
                    files.Add(path);
            }
            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files;
        }

        /// <summary>
        /// False for SOLIDWORKS lock/temporary files ("~$Name.SLDDRW", created while a document is open)
        /// and for hidden or system files - they are not real documents and are never processed.
        /// </summary>
        public static bool IsRealDocument(string path)
        {
            string name = Path.GetFileName(path);
            if (name.StartsWith("~$", StringComparison.Ordinal)) return false;
            try
            {
                FileAttributes attributes = File.GetAttributes(path);
                if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) return false;
            }
            catch
            {
                return false; // unreadable entry
            }
            return true;
        }

        public static void EnsureFolder(string folder)
        {
            if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
        }
    }

    internal sealed class SampleTarget
    {
        public bool UseThicknessFolder;
        public string Stem = "";
        public string LayoutReason = "";
        public string NameNote = "";
    }

    /// <summary>Export history TSV, file-compatible with the VBA macros (UTF-16 LE text).</summary>
    internal sealed class ExportHistory
    {
        private readonly string path;
        private readonly Dictionary<string, string> records = new Dictionary<string, string>(Naming.PathComparer);

        public ExportHistory(string historyPath)
        {
            path = historyPath;
            try
            {
                if (!File.Exists(path)) return;
                foreach (string line in File.ReadAllLines(path, Encoding.Unicode))
                {
                    string[] fields = line.Split('\t');
                    if (fields.Length >= 5) records[fields[0]] = string.Join("\t", fields, 1, fields.Length - 1);
                }
            }
            catch
            {
                // Same as the macro: an unreadable history is treated as empty.
            }
        }

        /// <summary>Output path -> source path, so two sources cannot silently target one output.</summary>
        public Dictionary<string, string> OutputOwners()
        {
            var owners = new Dictionary<string, string>(Naming.PathComparer);
            foreach (var pair in records)
            {
                string[] fields = pair.Value.Split('\t');
                if (fields.Length >= 4 && fields[3].Length > 0 && !owners.ContainsKey(fields[3])) owners.Add(fields[3], pair.Key);
            }
            return owners;
        }

        public static string Fingerprint(string sourcePath)
        {
            try
            {
                if (!File.Exists(sourcePath)) return "";
                var info = new FileInfo(sourcePath);
                double oaDate = Naming.TruncateToSeconds(info.LastWriteTime).ToOADate();
                return info.Length.ToString(CultureInfo.InvariantCulture) + "|" + oaDate.ToString("G15", CultureInfo.CurrentCulture);
            }
            catch
            {
                return "";
            }
        }

        public bool Save(string sourcePath, string dependencyPath, string outputPath,
            string thickness, string material, string weight, string docNumber, string revision)
        {
            try
            {
                string sourceFingerprint = Fingerprint(sourcePath);
                if (sourceFingerprint.Length == 0 || !File.Exists(outputPath)) return false;
                string dependencyFingerprint = string.IsNullOrEmpty(dependencyPath) ? "" : Fingerprint(dependencyPath);
                string record = string.Join("\t", sourceFingerprint, dependencyPath ?? "", dependencyFingerprint, outputPath,
                    thickness, material, weight, docNumber, revision, "META1");
                AppendUnicodeLine(path, sourcePath + "\t" + record);
                records[sourcePath] = record;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void AppendUnicodeLine(string filePath, string line)
        {
            // Same encoding as FileSystemObject.OpenTextFile(..., TristateTrue): UTF-16 LE with BOM.
            bool exists = File.Exists(filePath) && new FileInfo(filePath).Length > 0;
            using (var stream = new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.Read))
            using (var writer = new StreamWriter(stream, new UnicodeEncoding(false, !exists)))
            {
                writer.Write(line + "\r\n");
            }
        }
    }

    /// <summary>Parts List values captured while the documents are open (ported from CapturePartsSnapshot).</summary>
    internal sealed class PartsSnapshots
    {
        private readonly Dictionary<string, string[]> snapshots = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        private readonly string cachePath;

        public PartsSnapshots(string cacheFilePath)
        {
            cachePath = cacheFilePath;
        }

        public static string RowKey(string[] row) => (row[2] + "|" + row[3]).ToLowerInvariant();

        public static bool IsListedStatus(string status) =>
            status == "Success" || status == "Skipped - unchanged output already exists" ||
            status == "Skipped - existing DWG adopted" || status == "Skipped - existing PDF adopted";

        public bool TryGet(string[] row, out string[] values) => snapshots.TryGetValue(RowKey(row), out values);

        /// <summary>Values: Doc Number, Material, Thickness, Weight, QTY, PartNo.</summary>
        public void Store(string[] row, string[] values, bool persist)
        {
            snapshots[RowKey(row)] = values;
            if (!persist) return;
            try
            {
                var line = new StringBuilder(RowKey(row) + "|" + Stamp(row[2]) + "|" + Stamp(row[3]));
                foreach (string value in values) line.Append('\t').Append(Escape(value));
                ExportHistory.AppendUnicodeLine(cachePath, line.ToString());
            }
            catch
            {
                // Cache failure is non-fatal; the in-memory snapshot is complete.
            }
        }

        private static string Stamp(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            if (!File.Exists(path)) return "MISSING";
            var info = new FileInfo(path);
            return info.Length.ToString(CultureInfo.InvariantCulture) + ":" +
                   Naming.TruncateToSeconds(info.LastWriteTime).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        private static string Escape(string text) =>
            (text ?? "").Replace("%", "%25").Replace("\t", "%09").Replace("\r", "%0D").Replace("\n", "%0A");

        /// <summary>Fallback when capture failed: metadata already in the report row; QTY/PartNo blank.</summary>
        public static string[] FromRow(string[] row) => new[] { row[8], row[6], row[5], row[7], "", "" };
    }

    /// <summary>Moves an existing output aside and restores it if the replacement is not produced.</summary>
    internal static class SafeReplace
    {
        /// <summary>
        /// Moves a finished file from the temporary folder into the output folder. Retries for a few
        /// seconds in case the writer (SOLIDWORKS / printer) releases the file slightly later.
        /// </summary>
        public static void MoveIntoPlace(string tempPath, string outputPath)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(tempPath, outputPath);
                    return;
                }
                catch (IOException) when (attempt < 20 && File.Exists(tempPath) && !File.Exists(outputPath))
                {
                    System.Threading.Thread.Sleep(250);
                }
            }
        }

        public static string MoveAside(string outputPath)
        {
            if (!File.Exists(outputPath)) return "";
            string backup = outputPath + ".nian-replace.bak";
            if (File.Exists(backup)) File.Delete(backup);
            File.Move(outputPath, backup);
            return backup;
        }

        public static bool Restore(string outputPath, string backupPath)
        {
            try
            {
                if (string.IsNullOrEmpty(backupPath) || !File.Exists(backupPath)) return false;
                if (File.Exists(outputPath)) File.Delete(outputPath);
                File.Move(backupPath, outputPath);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void Discard(string backupPath)
        {
            try
            {
                if (!string.IsNullOrEmpty(backupPath) && File.Exists(backupPath)) File.Delete(backupPath);
            }
            catch
            {
                // Leftover backup is harmless.
            }
        }
    }
}
