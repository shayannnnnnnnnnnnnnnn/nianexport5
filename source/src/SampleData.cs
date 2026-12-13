using System;
using System.Collections.Generic;
using System.Linq;

namespace NianExport
{
    /// <summary>
    /// Thickness, Material and Weight for naming - one implementation for DWG and PDF, so both always
    /// read the same values from the same places:
    ///  - Thickness: 1) Sheet-Metal feature of the Part (real thickness, mm), 2) Part "Thickness" property,
    ///               3) Drawing "Thickness" property. Text such as "10u" is not accepted as a thickness.
    ///  - Material / Weight: Drawing property first, then the Part property.
    /// </summary>
    internal static class SampleData
    {
        public static void Read(SwSession sw, object drawing, object part, out string thickness, out string material, out string weight)
        {
            thickness = "";
            material = drawing != null ? sw.GetProperty(drawing, "Material") : "";
            weight = drawing != null ? sw.GetProperty(drawing, "Weight") : "";
            if (part != null)
            {
                thickness = SheetMetalThicknessMM(part);
                material = Naming.FirstNonBlank(material, sw.GetProperty(part, "Material"));
                weight = Naming.FirstNonBlank(weight, sw.GetProperty(part, "Weight"));
                if (Naming.IsBlank(thickness)) thickness = Naming.NormalizeThicknessPdf(sw.GetProperty(part, "Thickness"));
            }
            if (Naming.IsBlank(thickness) && drawing != null)
                thickness = Naming.NormalizeThicknessPdf(sw.GetProperty(drawing, "Thickness"));
        }

        /// <summary>
        /// The Part shown in the Drawing: the first view (sheet order) that references a .SLDPRT.
        /// Other models in the Drawing (Assemblies, further Parts) do not prevent the export; they are
        /// reported in "others". Returns "" only when the Drawing shows no Part at all.
        /// </summary>
        public static string ReferencedPart(object drawing, out List<string> others)
        {
            others = new List<string>();
            if (drawing == null) return "";
            string found = "";
            foreach (object sheet in Com.Array(Com.Call(drawing, "GetViews")))
            {
                foreach (object view in Com.Array(sheet))
                {
                    string path = Com.Str(Com.Call(view, "GetReferencedModelName"));
                    if (path.Length == 0) continue;
                    if (found.Length == 0 && path.EndsWith(".sldprt", StringComparison.OrdinalIgnoreCase)) found = path;
                    else if (!string.Equals(found, path, StringComparison.OrdinalIgnoreCase) && !others.Contains(path, StringComparer.OrdinalIgnoreCase))
                        others.Add(path);
                }
            }
            if (found.Length > 0) others.RemoveAll(o => string.Equals(o, found, StringComparison.OrdinalIgnoreCase));
            return found;
        }

        /// <summary>True when the Part has a Sheet-Metal feature (only then a flat-pattern DWG is possible).</summary>
        public static bool HasSheetMetal(object model)
        {
            try
            {
                object feature = Com.Call(model, "FirstFeature");
                while (feature != null)
                {
                    string typeName = "";
                    try { typeName = Com.Str(Com.Call(feature, "GetTypeName2")); } catch { /* ignore */ }
                    if (string.Equals(typeName, "SheetMetal", StringComparison.OrdinalIgnoreCase)) return true;
                    feature = Com.Call(feature, "GetNextFeature");
                }
            }
            catch
            {
                // Unknown: treated as not sheet metal (the Drawing is exported instead).
            }
            return false;
        }

        /// <summary>Physical thickness from the Sheet-Metal feature (meters -> mm), not from a custom property.</summary>
        public static string SheetMetalThicknessMM(object model)
        {
            try
            {
                object feature = Com.Call(model, "FirstFeature");
                while (feature != null)
                {
                    string typeName = "";
                    try { typeName = Com.Str(Com.Call(feature, "GetTypeName2")); } catch { /* ignore */ }
                    if (string.Equals(typeName, "SheetMetal", StringComparison.OrdinalIgnoreCase))
                    {
                        double meters = 0;
                        try
                        {
                            object definition = Com.Call(feature, "GetDefinition");
                            if (definition != null) meters = Convert.ToDouble(Com.Get(definition, "Thickness"));
                        }
                        catch { /* ignore */ }
                        if (meters > 0) return Naming.MillimetersText(meters);
                    }
                    feature = Com.Call(feature, "GetNextFeature");
                }
            }
            catch
            {
                // Same as the macro: no value on error.
            }
            return "";
        }
    }
}
