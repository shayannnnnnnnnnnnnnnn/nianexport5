using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// Simulated SOLIDWORKS objects. The exporter calls them by member name (late binding),
// exactly as it calls the real SOLIDWORKS COM objects.
namespace FakeSw
{
    public sealed class DocDef
    {
        public Dictionary<string, string> Props = new Dictionary<string, string>();
        public Dictionary<string, string> ConfigProps = new Dictionary<string, string>();
        public string ReferencedModel = "";
        public double SheetMetalThickness;
        public bool OpenThrows;
        public bool ExportFails;
        public bool PrintFails;
        public bool SaveAsCopyFails; // Extension.SaveAs with the Copy option refused -> fallback method must be used
        public string HiddenReference = "";
        public List<string> ExtraViewModels = new List<string>(); // further models shown in the drawing // loaded invisibly with the document, not reported as dependency
    }

    public sealed class FakeApp
    {
        public readonly Dictionary<string, DocDef> Db = new Dictionary<string, DocDef>(StringComparer.OrdinalIgnoreCase);
        public readonly List<FakeDoc> OpenDocs = new List<FakeDoc>();
        public readonly List<string> Violations = new List<string>();
        public readonly FakeFrame FrameObject = new FakeFrame();
        public int MaxOpenDocs;
        public bool HiddenReferenceLoaded;
        public readonly List<string> PrintedPaths = new List<string>();
        public readonly List<string> ExportedPaths = new List<string>();
        public bool Visible { get; set; } = true;
        public bool UserControl { get; set; } = true;

        // User preferences (DXF/DWG version): the exporter must set R2007 and put the old value back.
        public readonly Dictionary<int, int> IntPrefs = new Dictionary<int, int> { { 9001, 2013 } };
        public readonly List<string> PrefLog = new List<string>();
        public int GetUserPreferenceIntegerValue(int pref) => IntPrefs.TryGetValue(pref, out int v) ? v : 0;
        public bool SetUserPreferenceIntegerValue(int pref, int value) { IntPrefs[pref] = value; PrefLog.Add(pref + "=" + value); return true; }

        public FakeFrame Frame() => FrameObject;
        public string RevisionNumber() => "26.5.0";
        public bool StartupProcessCompleted => true;
        public string GetExecutablePath() => @"C:\NoSolidWorksHere";
        public int GetDocumentCount() => OpenDocs.Count;
        public object GetDocuments() => OpenDocs.Cast<object>().ToArray();
        public object GetOpenDocumentByName(string path) => OpenDocs.FirstOrDefault(d => string.Equals(d.Path, path, StringComparison.OrdinalIgnoreCase));
        public bool RunCommand(int command, string title) => true;

        public object OpenDoc6(string path, int type, int options, string configuration, ref int errors, ref int warnings)
        {
            if (Visible || UserControl || !FrameObject.KeepInvisible) Violations.Add("Document opened while SOLIDWORKS was visible: " + path);
            if (options != 3) Violations.Add("OpenDoc6 options must be silent+read-only (3): " + options);
            if (!Db.TryGetValue(path, out DocDef def) || !File.Exists(path)) { errors = 2; warnings = 0; return null; }
            if (def.OpenThrows) throw new InvalidOperationException("Could not confirm Annotation Update: " + path);
            var doc = new FakeDoc(this, path, def);
            OpenDocs.Add(doc);
            if (def.HiddenReference.Length > 0 && GetOpenDocumentByName(def.HiddenReference) == null)
            {
                OpenDocs.Add(new FakeDoc(this, def.HiddenReference, new DocDef()) { Visible = false });
                HiddenReferenceLoaded = true;
            }
            MaxOpenDocs = Math.Max(MaxOpenDocs, OpenDocs.Count);
            return doc;
        }

        public object ActivateDoc3(string title, bool useUserPreferences, int option, ref int errors)
        {
            // Like real SOLIDWORKS: a Drawing cannot be activated by its title "Name - Sheet1".
            if (title.EndsWith(" - Sheet1")) { errors = 2; Violations.Add("Drawing activation attempted: " + title); return null; }
            var doc = OpenDocs.FirstOrDefault(d => d.GetTitle() == title);
            if (doc == null) errors = 1;
            return doc;
        }

        public bool CloseDoc(string title)
        {
            OpenDocs.RemoveAll(d => d.GetTitle() == title);
            return true;
        }
    }

    public sealed class FakeFrame
    {
        public bool KeepInvisible { get; set; }
        public long GetHWndx64() => 0;
    }

    public sealed class FakeDoc
    {
        private readonly FakeApp app;
        public FakeApp App => app;
        public readonly string Path;
        public readonly DocDef Def;

        public FakeDoc(FakeApp app, string path, DocDef def)
        {
            this.app = app;
            Path = path;
            Def = def;
        }

        public string GetTitle() => System.IO.Path.GetFileName(Path) + (Path.EndsWith(".slddrw", StringComparison.OrdinalIgnoreCase) ? " - Sheet1" : "");
        public string GetPathName() => Path;
        public bool Visible { get; set; } = true;
        public object GetDependencies2(bool traverse, bool search, bool addReadOnlyInfo) =>
            Def.ReferencedModel.Length > 0 ? new object[] { System.IO.Path.GetFileName(Def.ReferencedModel), Def.ReferencedModel } : new object[0];
        public FakeExtension Extension => new FakeExtension(this);

        public bool SaveAs4(string name, int version, int options, ref int errors, ref int warnings)
        {
            int e = 0, w = 0;
            bool ok = Extension.SaveAs(name, version, options, null, ref e, ref w);
            errors = e; warnings = w;
            return ok;
        }
        public object GetConfigurationNames() => Path.EndsWith(".slddrw", StringComparison.OrdinalIgnoreCase) ? null : new object[] { "Default" };
        public int GetSheetCount() => 2;

        public bool ExportToDWG2(string outputPath, string modelName, int action, bool singleFile, object alignment,
            bool flipX, bool flipY, int options, object views)
        {
            if (!(alignment is double[] a) || a.Length != 12) app.Violations.Add("Alignment must be double[12]");
            if (action != 1 || !singleFile || options != (1 | 2 | 32 | 64) || views != null) app.Violations.Add("ExportToDWG2 arguments changed");
            if (!string.Equals(modelName, Path, StringComparison.OrdinalIgnoreCase)) app.Violations.Add("ExportToDWG2 model mismatch");
            app.ExportedPaths.Add(outputPath);
            // Like real SOLIDWORKS: a flat pattern only exists for Sheet-Metal Parts.
            if (Def.SheetMetalThickness <= 0) { app.Violations.Add("Flat-pattern export called for a non-sheet-metal Part: " + Path); return false; }
            if (Def.ExportFails) return false;
            File.WriteAllText(outputPath, "NEW DWG of " + modelName);
            return true;
        }

        public object GetViews()
        {
            if (Def.ReferencedModel.Length == 0) return null; // drawing without views
            var views = new List<object> { new FakeView("", null), new FakeView(Def.ReferencedModel, null) };
            foreach (string extra in Def.ExtraViewModels) views.Add(new FakeView(extra, null));
            return new object[] { views.ToArray() };
        }

        public object GetFirstView() => new FakeView("", new FakeView(Def.ReferencedModel, null));

        public object FirstFeature()
        {
            var last = new FakeFeature("Material", 0, null);
            return Def.SheetMetalThickness > 0 ? new FakeFeature("SheetMetal", Def.SheetMetalThickness, last) : (object)last;
        }
    }

    public sealed class FakeExtension
    {
        private readonly FakeDoc doc;
        public FakeExtension(FakeDoc doc) { this.doc = doc; }
        public FakeManager CustomPropertyManager(string configuration) =>
            new FakeManager(configuration.Length == 0 ? doc.Def.Props : doc.Def.ConfigProps);
        public FakePrintSpec GetPrintSpecification() => new FakePrintSpec();

        public bool SaveAs(string name, int version, int options, object exportData, ref int errors, ref int warnings)
        {
            doc.App.ExportedPaths.Add(name);
            if (!doc.Path.EndsWith(".slddrw", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase))
            {
                errors = 1;
                return false;
            }
            if ((options & 2) != 0 && doc.Def.SaveAsCopyFails) { errors = 1; return false; }
            File.WriteAllText(name, "DRAWING DWG of " + doc.Path);
            return true;
        }

        public void PrintOut4(string printer, string outputPath, object spec)
        {
            if (printer != "Microsoft Print To PDF") throw new InvalidOperationException("wrong printer");
            var s = (FakePrintSpec)spec;
            if (!s.PrintToFile || !s.ConvertToHighQuality || s.RangeTo != 2) throw new InvalidOperationException("print spec not configured");
            doc.App.PrintedPaths.Add(outputPath);
            if (!doc.Def.PrintFails) File.WriteAllText(outputPath, "%PDF-1.7 NEW");
        }
    }

    public sealed class FakeManager
    {
        private readonly Dictionary<string, string> props;
        public FakeManager(Dictionary<string, string> props) { this.props = props; }

        public bool Get4(string name, bool useCached, ref string value, ref string resolved)
        {
            if (!props.TryGetValue(name, out string v)) return false;
            value = "\"" + name + "@x\"";
            resolved = v;
            return true;
        }
    }

    public sealed class FakePrintSpec
    {
        public bool ConvertToHighQuality { get; set; }
        public bool PrintToFile { get; set; }
        public int ScaleMethod { get; set; }
        public int RangeTo;
        public void AddPrintRange(int from, int to) { RangeTo = to; }
        public void RestoreDefaults() { }
        public void ResetPrintRange() { }
    }

    public sealed class FakeView
    {
        private readonly string model;
        private readonly FakeView next;
        public FakeView(string model, FakeView next) { this.model = model; this.next = next; }
        public string GetReferencedModelName() => model;
        public object GetNextView() => next;
    }

    public sealed class FakeFeature
    {
        private readonly string type;
        private readonly double thickness;
        private readonly FakeFeature next;
        public FakeFeature(string type, double thickness, FakeFeature next) { this.type = type; this.thickness = thickness; this.next = next; }
        public string GetTypeName2() => type;
        public object GetDefinition() => new FakeSheetMetalData { Thickness = thickness };
        public object GetNextFeature() => next;
    }

    public sealed class FakeSheetMetalData
    {
        public double Thickness { get; set; }
    }
}
