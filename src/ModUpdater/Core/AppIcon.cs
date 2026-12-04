using System.Drawing;
using System.Reflection;

namespace ModUpdater.Core
{
    /// <summary>Lädt das in die EXE eingebettete App-Icon (alle Größen) für die Fenster.</summary>
    public static class AppIcon
    {
        public static Icon Load()
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ModUpdater.app.ico"))
                {
                    if (s != null) return new Icon(s);
                }
            }
            catch { /* Fallback unten */ }
            return SystemIcons.Application;
        }
    }
}
