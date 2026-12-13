using System;

namespace NianExport
{
    /// <summary>
    /// Makes SOLIDWORKS write DWG files as AutoCAD 2007 (R2007) and puts the previous setting back afterwards.
    /// Only the DXF/DWG "version" preference (swDxfVersion) is changed; every other export option is untouched.
    /// The constant names and values are read from the type libraries of the installed SOLIDWORKS
    /// (swconst.tlb) - nothing is guessed. If they cannot be read or the setting is not accepted, the export
    /// stops with a clear message instead of silently writing another DWG version.
    /// </summary>
    internal sealed class DwgVersionGuard
    {
        private const string PreferenceName = "swDxfVersion";
        private const string FormatName = "swDxfFormat_R2007";

        private readonly Action<string> log;
        private bool captured;
        private int original;
        private bool changed;

        public DwgVersionGuard(Action<string> log)
        {
            this.log = log;
        }

        /// <summary>Applies R2007 on this SOLIDWORKS instance (call again after a new instance was started).</summary>
        public void Apply(SwSession sw)
        {
            if (!sw.TryConstant(PreferenceName, out int preference))
                throw new UserFacingException("The DWG version setting (" + PreferenceName + ") could not be read from the installed SOLIDWORKS type library (swconst.tlb). DWG export was stopped so that no DWG with a wrong version is written.");
            if (!sw.TryConstant(FormatName, out int r2007))
                throw new UserFacingException("The installed SOLIDWORKS does not provide " + FormatName + ". DWG export was stopped so that no DWG with a wrong version is written.");

            int current = Com.Int(Com.Call(sw.App, "GetUserPreferenceIntegerValue", preference));
            if (!captured)
            {
                original = current;
                captured = true;
                log("DWG version before this run: " + original);
            }
            if (current != r2007)
            {
                changed = true; // from here on the previous value must be restored
                bool ok = Com.Bool(Com.Call(sw.App, "SetUserPreferenceIntegerValue", preference, r2007));
                int after = Com.Int(Com.Call(sw.App, "GetUserPreferenceIntegerValue", preference));
                if (!ok || after != r2007)
                    throw new UserFacingException("SOLIDWORKS did not accept the DWG version AutoCAD 2007 (R2007). DWG export was stopped.");
            }
            log("DWG version set to AutoCAD 2007 (R2007, value " + r2007 + ").");
        }

        /// <summary>Puts the setting that existed before the run back (never throws).</summary>
        public void Restore(SwSession sw)
        {
            if (!captured || !changed || sw == null) return;
            try
            {
                if (!sw.TryConstant(PreferenceName, out int preference)) return;
                int current = Com.Int(Com.Call(sw.App, "GetUserPreferenceIntegerValue", preference));
                if (current != original)
                    Com.Call(sw.App, "SetUserPreferenceIntegerValue", preference, original);
                log("DWG version restored to " + original + ".");
            }
            catch (Exception ex)
            {
                log("DWG version could not be restored: " + ex.Message);
            }
        }
    }
}
