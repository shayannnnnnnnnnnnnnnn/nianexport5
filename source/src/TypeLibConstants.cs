using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace NianExport
{
    /// <summary>
    /// Reads enum constants (e.g. swCommands_PmOK, swPrintAll) from the type libraries installed with
    /// SOLIDWORKS, so the exact values of the installed version are used - nothing is guessed.
    /// </summary>
    internal static class TypeLibConstants
    {
        [DllImport("oleaut32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern ITypeLib LoadTypeLibEx(string fileName, int regKind);

        private const int REGKIND_NONE = 2;

        public static Dictionary<string, int> Load(IEnumerable<string> typeLibraryPaths, Action<string> log)
        {
            var result = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string path in typeLibraryPaths)
            {
                if (!File.Exists(path))
                {
                    log("Type library not found: " + path);
                    continue;
                }
                try
                {
                    ReadEnums(LoadTypeLibEx(path, REGKIND_NONE), result);
                    log("Type library loaded: " + path);
                }
                catch (Exception ex)
                {
                    log("Type library could not be read: " + path + " - " + ex.Message);
                }
            }
            return result;
        }

        private static void ReadEnums(ITypeLib library, Dictionary<string, int> result)
        {
            int count = library.GetTypeInfoCount();
            for (int i = 0; i < count; i++)
            {
                library.GetTypeInfo(i, out ITypeInfo info);
                info.GetTypeAttr(out IntPtr attrPointer);
                try
                {
                    var attr = Marshal.PtrToStructure<TYPEATTR>(attrPointer);
                    if (attr.typekind != TYPEKIND.TKIND_ENUM) continue;
                    for (int j = 0; j < attr.cVars; j++)
                    {
                        info.GetVarDesc(j, out IntPtr varPointer);
                        try
                        {
                            var variable = Marshal.PtrToStructure<VARDESC>(varPointer);
                            var names = new string[1];
                            info.GetNames(variable.memid, names, 1, out int found);
                            if (found < 1 || variable.desc.lpvarValue == IntPtr.Zero) continue;
                            object value = Marshal.GetObjectForNativeVariant(variable.desc.lpvarValue);
                            if (value != null && !result.ContainsKey(names[0])) result.Add(names[0], Convert.ToInt32(value));
                        }
                        finally
                        {
                            info.ReleaseVarDesc(varPointer);
                        }
                    }
                }
                finally
                {
                    info.ReleaseTypeAttr(attrPointer);
                }
            }
        }
    }
}
