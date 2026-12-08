using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace PropViewer
{
    public class AppSettings
    {
        public string gtaFolder = "";
        public string exportFolder = "";
        public bool exportTextures = true;       // export dialog: with textures
        public bool exportSubfolder = true;      // export dialog: own folder per prop
        public bool exportOpen = false;          // export dialog: open the folder afterwards

        public bool exportRaw = false;           // export dialog: original game file instead of xml
        // [RENDER] settings of the render (P)
        public string renderAspect = "1:1";
        public int renderCustomW = 16;
        public int renderCustomH = 9;
        public int renderSide = 512;      // longer side of the render in pixels
        public bool renderTransparent = true;
        public bool renderHdr = true;
        public bool renderTrim = false;
        public string renderFolder = @"H:\pictures\";
        public string previewBgColor = "#7DB2B2";      // background of the 3D preview
        public bool previewHdrOn = true;               // HDR: the brightness is adjusted automatically (the background color then is not exact)
        public string aesKey = "";
        public string aesKeyTag = "";
        public string dlc = "";                                  // optional: DLC name (empty = latest)
        public List<string> favCategories = new List<string>();  // favorite ytyp
        public List<string> favProps = new List<string>();       // favorite archetypes
        public List<string> customPaths = new List<string>();    // extra folders / .rpf files / loose files with custom props
        public bool customPathsSet;                              // false until the user edits the list (default source is added once)
        public List<string> customDisabled = new List<string>(); // sources from customPaths that are switched off
        public Dictionary<string, bool> filters = new Dictionary<string, bool>();   // filter id -> on/off
    }

    internal static class Program
    {
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory;
        static readonly string SettingsPath = Path.Combine(BaseDir, "settings.json");

        // Shown when nothing is saved yet. The last used paths are remembered in settings.json and win over these defaults.
        const string DefaultGtaFolder = "G:/Steam/steamapps/common/Grand Theft Auto V";
        const string DefaultCustomPath = @"G:\Steam\steamapps\common\Grand Theft Auto V\mods\update\x64\dlcpacks";

        public static AppSettings Settings = new AppSettings();

        // the custom sources that are switched on
        public static List<string> EnabledCustomPaths()
        {
            var off = new HashSet<string>(Settings.customDisabled ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            return (Settings.customPaths ?? new List<string>()).Where(p => !off.Contains(p)).ToList();
        }

        // taken from <Version> in PropViewer.csproj
        public static string Version
        {
            get
            {
                var v = typeof(Program).Assembly.GetName().Version;
                return v.Major + "." + v.Minor + "." + v.Build;
            }
        }

        [STAThread]
        static void Main()
        {
            LoadSettings();
            Favorites.Load();
            CloseOtherInstances();

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => ShowError(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => ShowError(e.ExceptionObject as Exception);

            Application.Run(new MainForm());
        }

        static void ShowError(Exception ex)
        {
            try
            {
                var text = ex == null ? "Unknown error" : ex.ToString();
                try { File.WriteAllText(Path.Combine(BaseDir, "error.log"), text, Encoding.UTF8); } catch { }
                MessageBox.Show(text, "Prop Viewer - error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }

        // A new launch closes the previous running copy
        static void CloseOtherInstances()
        {
            try
            {
                var me = Process.GetCurrentProcess();
                bool closedAny = false;
                foreach (var p in Process.GetProcessesByName(me.ProcessName))
                {
                    try
                    {
                        if (p.Id == me.Id) continue;
                        p.Kill();
                        p.WaitForExit(3000);
                        closedAny = true;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
                if (closedAny) Thread.Sleep(300);
            }
            catch { }
        }

        // Accepts G:\Steam\..., G:/Steam/..., quoted paths, environment variables, or a file path (uses its folder)
        public static string NormalizePath(string p)
        {
            p = (p ?? "").Trim().Trim('"').Trim();
            if (p.Length == 0) return "";
            try
            {
                p = Environment.ExpandEnvironmentVariables(p);
                p = Path.GetFullPath(p.Replace('/', '\\'));
                if (File.Exists(p)) p = Path.GetDirectoryName(p);
            }
            catch
            {
                p = p.Replace('/', '\\');
            }
            var root = Path.GetPathRoot(p);
            if (!string.Equals(p, root, StringComparison.OrdinalIgnoreCase)) p = p.TrimEnd('\\', '/');
            return p;
        }

        static void LoadSettings()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var s = Json.Deserialize<AppSettings>(File.ReadAllText(SettingsPath, Encoding.UTF8));
                    if (s != null) Settings = s;
                }
            }
            catch { }

            if (Settings.filters == null) Settings.filters = new Dictionary<string, bool>();
            if (Settings.customPaths == null) Settings.customPaths = new List<string>();
            bool addedDefaultCustom = false;
            if (!Settings.customPathsSet && Settings.customPaths.Count == 0)
            {
                Settings.customPaths.Add(DefaultCustomPath);       // pre-added source, can be removed in Custom content
                addedDefaultCustom = true;
            }
            if (Settings.customDisabled == null) Settings.customDisabled = new List<string>();
            if (Settings.favCategories == null) Settings.favCategories = new List<string>();
            if (Settings.favProps == null) Settings.favProps = new List<string>();
            if (string.IsNullOrWhiteSpace(Settings.gtaFolder)) Settings.gtaFolder = NormalizePath(DefaultGtaFolder);
            if (string.IsNullOrWhiteSpace(Settings.exportFolder)) Settings.exportFolder = Path.Combine(BaseDir, "output");
            if (addedDefaultCustom) SaveSettings();
        }

        public static void SaveSettings()
        {
            try { File.WriteAllText(SettingsPath, Json.Serialize(Settings), Encoding.UTF8); }
            catch { }
        }
    }
}
