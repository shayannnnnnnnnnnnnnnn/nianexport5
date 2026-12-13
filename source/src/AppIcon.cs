using System;
using System.Drawing;
using System.Reflection;

namespace NianExport
{
    /// <summary>Loads the Nian Export icon (embedded in the program) for the window and task bar.</summary>
    internal static class AppIcon
    {
        public static Icon Load()
        {
            try
            {
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("NianExport.ico"))
                {
                    if (stream != null) return new Icon(stream);
                }
            }
            catch { /* fall back below */ }
            try { return Icon.ExtractAssociatedIcon(System.Windows.Forms.Application.ExecutablePath); }
            catch { return null; }
        }
    }
}
