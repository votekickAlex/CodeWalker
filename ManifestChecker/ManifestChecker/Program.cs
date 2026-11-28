using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ManifestChecker
{
    public class AppSettings
    {
        public string gtaFolder = "";
        public string mapsFolder = "";
        public string aesKey = "";
        public string aesKeyTag = "";
        public string dlc = "";        // optional: DLC name (empty = latest)
        public List<LibraryEntry> libraries = new List<LibraryEntry>();   // folders / .rpf archives used to read prop names
        public bool libraryYtyps = false;                                // also look for missing ytyp files in the libraries
        public bool librariesInitialized = false;                        // the default library is added only once
        public List<string> libraryExcludeDirs = new List<string> { "cache", "node_modules", ".git" };
    }

    internal static class Program
    {
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };
        static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory;
        static readonly string SettingsPath = Path.Combine(BaseDir, "settings.json");
        static readonly string WebRoot = Path.Combine(BaseDir, "wwwroot");

        // Default paths shown when nothing is saved yet. They can be changed on the page
        // (the last used paths are remembered in settings.json and win over these defaults).
        const string DefaultGtaFolder = "G:/Steam/steamapps/common/Grand Theft Auto V";
        const string DefaultMapsFolder = "S:/servers/fivem";

        static AppSettings Settings = new AppSettings();
        static volatile string State = "idle";   // idle | loading | ready | error
        static volatile string Message = "";
        static GameFileCache Cache;
        static readonly object StateLock = new object();
        static readonly object ScanLock = new object();
        static readonly object BrowseLock = new object();
        static string ServerOrigin;
        static int cacheErrors;

        static int Main(string[] args)
        {
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }
            try { Console.Title = "Manifest checker"; } catch { }
            LoadSettings();
            CloseOtherInstances();

            int port = 5757;
            bool openBrowser = true;
            foreach (var a in args)
            {
                int p;
                if (a == "--no-browser") openBrowser = false;
                else if (int.TryParse(a, out p)) port = p;
            }

            HttpListener listener = null;
            for (int p = port; p < port + 20; p++)
            {
                var l = new HttpListener();
                l.Prefixes.Add("http://localhost:" + p + "/");
                try
                {
                    l.Start();
                    listener = l;
                    port = p;
                    break;
                }
                catch (HttpListenerException)
                {
                    l.Close();
                }
            }
            if (listener == null)
            {
                Console.WriteLine("Could not bind to any port near " + port);
                return 1;
            }

            ServerOrigin = "http://localhost:" + port;
            var url = ServerOrigin + "/";
            Console.WriteLine("Manifest checker: " + url);
            Console.WriteLine("Use the Close button on the page (or close this window) to stop the server.");
            // Start loading the game right away (no need to press "Load game")
            if (!string.IsNullOrEmpty(Settings.gtaFolder) && Directory.Exists(Settings.gtaFolder)) StartLoad(Settings.gtaFolder);

            if (openBrowser)
            {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
            }

            while (true)
            {
                HttpListenerContext ctx;
                try { ctx = listener.GetContext(); }
                catch { break; }
                ThreadPool.QueueUserWorkItem(_ => Handle(ctx));
            }
            return 0;
        }

        // ---------- HTTP ----------

        static void Handle(HttpListenerContext ctx)
        {
            try
            {
                var req = ctx.Request;
                var path = req.Url.AbsolutePath;

                var reqOrigin = req.Headers["Origin"];
                if (!string.IsNullOrEmpty(reqOrigin) && reqOrigin != ServerOrigin)
                {
                    Send(ctx, 403, "text/plain", "Forbidden");
                    return;
                }

                if (req.HttpMethod == "GET" && (path == "/" || path == "/index.html"))
                {
                    var file = Path.Combine(WebRoot, "index.html");
                    if (!File.Exists(file)) { Send(ctx, 404, "text/plain", "wwwroot/index.html not found"); return; }
                    Send(ctx, 200, "text/html", File.ReadAllText(file, Encoding.UTF8));
                }
                else if (req.HttpMethod == "GET" && path == "/favicon.ico")
                {
                    var icon = GetFavicon();
                    if (icon == null) Send(ctx, 404, "text/plain", "No icon");
                    else SendBytes(ctx, 200, faviconType, icon);
                }
                else if (req.HttpMethod == "GET" && path == "/api/state")
                {
                    SendJson(ctx, 200, StateObject());
                }
                else if (req.HttpMethod == "POST" && path == "/api/load")
                {
                    var d = ReadJson(req);
                    var folder = d.ContainsKey("gtaFolder") ? Convert.ToString(d["gtaFolder"]) : "";
                    StartLoad(folder);
                    SendJson(ctx, 200, StateObject());
                }
                else if (req.HttpMethod == "POST" && path == "/api/scan")
                {
                    var d = ReadJson(req);
                    var folder = d.ContainsKey("mapsFolder") ? Convert.ToString(d["mapsFolder"]) : "";
                    SendJson(ctx, 200, DoScan(folder));
                }
                else if (req.HttpMethod == "POST" && path == "/api/browse")
                {
                    var d = ReadJson(req);
                    var initial = d.ContainsKey("initial") ? NormalizePath(Convert.ToString(d["initial"])) : "";
                    var title = d.ContainsKey("title") ? Convert.ToString(d["title"]) : "Select folder";
                    // if the folder does not exist, start from the nearest existing parent
                    while (!string.IsNullOrEmpty(initial) && !Directory.Exists(initial))
                        initial = Path.GetDirectoryName(initial);
                    string picked;
                    lock (BrowseLock) { picked = FolderPicker.Pick(initial, title); }
                    SendJson(ctx, 200, new Dictionary<string, object> { { "path", picked } });
                }
                else if (req.HttpMethod == "GET" && path == "/api/libraries")
                {
                    SendJson(ctx, 200, LibraryState());
                }
                else if (req.HttpMethod == "POST" && path == "/api/libraries")
                {
                    SaveLibraries(ReadJson(req));
                    SendJson(ctx, 200, LibraryState());
                }
                else if (req.HttpMethod == "POST" && path == "/api/libraries/refresh")
                {
                    Library.Dirty = true;
                    if (State == "ready") Library.BuildAsync(Settings);
                    SendJson(ctx, 200, LibraryState());
                }
                else if (req.HttpMethod == "POST" && path == "/api/browsefile")
                {
                    var d = ReadJson(req);
                    var initial = d.ContainsKey("initial") ? NormalizePath(Convert.ToString(d["initial"])) : "";
                    var title = d.ContainsKey("title") ? Convert.ToString(d["title"]) : "Select file";
                    bool multi = !d.ContainsKey("multi") || Convert.ToBoolean(d["multi"]);
                    while (!string.IsNullOrEmpty(initial) && !Directory.Exists(initial))
                        initial = Path.GetDirectoryName(initial);
                    List<string> picked;
                    lock (BrowseLock) { picked = FolderPicker.PickFiles(initial, title, multi); }
                    SendJson(ctx, 200, new Dictionary<string, object> { { "paths", picked } });
                }
                else if (req.HttpMethod == "POST" && path == "/api/shutdown")
                {
                    SendJson(ctx, 200, new Dictionary<string, object> { { "ok", true } });
                    // give the response time to reach the browser, then stop the whole process (closes the console too)
                    new Thread(() => { Thread.Sleep(500); Environment.Exit(0); }).Start();
                }
                else
                {
                    Send(ctx, 404, "text/plain", "Not found");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                try { SendJson(ctx, 500, new Dictionary<string, object> { { "error", ex.Message } }); } catch { }
            }
            finally
            {
                try { ctx.Response.Close(); } catch { }
            }
        }

        static object StateObject()
        {
            return new Dictionary<string, object>
            {
                { "state", State },
                { "message", Message },
                { "gtaFolder", Settings.gtaFolder },
                { "mapsFolder", Settings.mapsFolder },
                { "defaultGtaFolder", NormalizePath(DefaultGtaFolder) },
                { "defaultMapsFolder", NormalizePath(DefaultMapsFolder) }
            };
        }

        // The request body is always UTF-8 (HttpListener would otherwise fall back to the system code page)
        static Dictionary<string, object> ReadJson(HttpListenerRequest req)
        {
            string body;
            using (var sr = new StreamReader(req.InputStream, Encoding.UTF8))
                body = sr.ReadToEnd();
            if (string.IsNullOrWhiteSpace(body)) return new Dictionary<string, object>();
            return Json.Deserialize<Dictionary<string, object>>(body) ?? new Dictionary<string, object>();
        }

        static void SendJson(HttpListenerContext ctx, int status, object obj)
        {
            Send(ctx, status, "application/json", Json.Serialize(obj));
        }

        static void Send(HttpListenerContext ctx, int status, string contentType, string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = contentType + "; charset=utf-8";
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.ContentLength64 = bytes.Length;
            ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
        }

        static void SendBytes(HttpListenerContext ctx, int status, string contentType, byte[] bytes)
        {
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = contentType;
            ctx.Response.ContentLength64 = bytes.Length;
            ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
        }

        // The tab icon is the same icon that is embedded into the exe (ApplicationIcon in the csproj)
        static byte[] faviconBytes;
        static string faviconType = "image/png";
        static bool faviconTried;

        static byte[] GetFavicon()
        {
            if (faviconTried) return faviconBytes;
            faviconTried = true;
            try
            {
                // Best quality: the original .ico file next to the exe (all sizes, transparency untouched)
                var file = Path.Combine(BaseDir, "app.ico");
                if (File.Exists(file))
                {
                    faviconBytes = File.ReadAllBytes(file);
                    faviconType = "image/x-icon";
                    return faviconBytes;
                }

                // Fallback: the icon embedded into the exe, drawn onto a transparent 32-bit bitmap
                // (Icon.ToBitmap() can lose the alpha channel for icons taken from an exe)
                using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location))
                using (var bmp = new System.Drawing.Bitmap(icon.Width, icon.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (var g = System.Drawing.Graphics.FromImage(bmp))
                    {
                        g.Clear(System.Drawing.Color.Transparent);
                        g.DrawIcon(icon, 0, 0);
                    }
                    using (var ms = new MemoryStream())
                    {
                        bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                        faviconBytes = ms.ToArray();
                    }
                }
            }
            catch { }
            return faviconBytes;
        }

        // ---------- Game loading ----------

        static void StartLoad(string gtaFolder)
        {
            gtaFolder = NormalizePath(gtaFolder);
            lock (StateLock)
            {
                if (State == "loading") return;
                State = "loading";
                Message = "Starting...";
            }
            Settings.gtaFolder = gtaFolder;
            SaveSettings();
            cacheErrors = 0;
            var t = new Thread(() => LoadGame(gtaFolder)) { IsBackground = true };
            t.Start();
        }

        static void LoadGame(string folder)
        {
            try
            {
                var sw = Stopwatch.StartNew();
                if (!Directory.Exists(folder)) throw new Exception("Folder not found: " + folder);
                bool gen9 = File.Exists(Path.Combine(folder, "gta5_enhanced.exe"));
                if (!gen9 && !File.Exists(Path.Combine(folder, "GTA5.exe")))
                    throw new Exception("GTA5.exe (or gta5_enhanced.exe) not found in: " + folder);

                Message = "Reading keys from the game exe...";
                var tag = folder.ToLowerInvariant() + (gen9 ? "|enhanced" : "|legacy");
                string key = (Settings.aesKeyTag == tag && !string.IsNullOrEmpty(Settings.aesKey)) ? Settings.aesKey : null;
                try
                {
                    GTA5Keys.LoadFromPath(folder, gen9, key);
                }
                catch
                {
                    if (string.IsNullOrEmpty(key)) throw;
                    GTA5Keys.LoadFromPath(folder, gen9, null); // saved key did not work - search again
                }
                if (GTA5Keys.PC_AES_KEY != null)
                {
                    Settings.aesKey = Convert.ToBase64String(GTA5Keys.PC_AES_KEY);
                    Settings.aesKeyTag = tag;
                    SaveSettings();
                }

                var cache = new GameFileCache(2147483648L, 10, folder, gen9, Settings.dlc ?? "", false, "Installers;_CommonRedist");
                // Without this only the base game is indexed, and every DLC prop (ba_*, h4_*, vw_*, sf_*, ...) is reported as missing.
                // With an empty "dlc" setting the latest DLC level is used.
                cache.EnableDlc = true;
                cache.Init(
                    s => { Message = s; },
                    e =>
                    {
                        cacheErrors++;
                        if (cacheErrors <= 10) Console.WriteLine("[cache] " + e);
                    });

                // Numbers that show what was actually loaded (DLC packs, ytyp files, props)
                int ytypCount = 0, propCount = 0;
                try
                {
                    if (cache.YtypDict != null)
                    {
                        ytypCount = cache.YtypDict.Count;
                        foreach (var y in cache.YtypDict.Values)
                        {
                            if (y != null && y.AllArchetypes != null) propCount += y.AllArchetypes.Length;
                        }
                    }
                }
                catch { }
                var info = "DLC packs: " + cache.DlcNameList.Count + ", latest: " + cache.SelectedDlc +
                           ", ytyp files: " + ytypCount + ", props: " + propCount;

                var secs = Math.Round(sw.Elapsed.TotalSeconds, 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

                Cache = cache;
                Message = "Game loaded in " + secs + " s (" + info + ")";
                State = "ready";
                if (Settings.libraries.Any(l => l != null && l.enabled)) Library.BuildAsync(Settings);   // index the libraries in the background
                Console.WriteLine("Game loaded in " + secs + " s. " + info + ". Cache warnings: " + cacheErrors +
                    " (harmless: a few base-game .ytyp files are not in meta format and are skipped)");
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex);
                Message = ex.Message;
                State = "error";
            }
        }

        // ---------- Scanning ----------

        static object DoScan(string folder)
        {
            if (State != "ready" || Cache == null)
                throw new Exception("Load the game first (\"Load game\" button).");

            folder = NormalizePath(folder);
            lock (ScanLock)
            {
                bool needBuild = Library.Dirty || !Library.Built;
                Library.EnsureBuilt(Settings);
                var result = Scanner.Run(Cache, folder, Settings.libraryYtyps);
                result.library = Library.Summary(Settings, needBuild);
                Settings.mapsFolder = folder;
                SaveSettings();
                return result;
            }
        }

        // ---------- Libraries ----------

        static string LibSig(List<LibraryEntry> list)
        {
            var sb = new StringBuilder();
            foreach (var e in list) sb.Append(e.enabled ? "1" : "0").Append(e.path).Append('|');
            return sb.ToString();
        }

        static void SaveLibraries(Dictionary<string, object> d)
        {
            var before = LibSig(Settings.libraries ?? new List<LibraryEntry>());
            var list = new List<LibraryEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var arr = d.ContainsKey("libraries") ? d["libraries"] as System.Collections.IEnumerable : null;
            if (arr != null)
            {
                foreach (var o in arr)
                {
                    var item = o as Dictionary<string, object>;
                    if (item == null || !item.ContainsKey("path")) continue;
                    var p = NormalizePath(Convert.ToString(item["path"]));
                    if (string.IsNullOrEmpty(p) || !seen.Add(p)) continue;
                    bool en = !item.ContainsKey("enabled") || Convert.ToBoolean(item["enabled"]);
                    list.Add(new LibraryEntry { path = p, enabled = en });
                }
            }
            Settings.libraries = list;
            Settings.librariesInitialized = true;
            if (d.ContainsKey("libraryYtyps")) Settings.libraryYtyps = Convert.ToBoolean(d["libraryYtyps"]);
            SaveSettings();

            if (LibSig(list) != before)
            {
                Library.Dirty = true;
                if (State == "ready") Library.BuildAsync(Settings);
            }
        }

        static object LibraryState()
        {
            var items = new List<object>();
            foreach (var l in Settings.libraries)
            {
                string kind = File.Exists(l.path) ? "file" : (Directory.Exists(l.path) ? "folder" : "missing");
                items.Add(new Dictionary<string, object> { { "path", l.path }, { "enabled", l.enabled }, { "kind", kind } });
            }
            return new Dictionary<string, object>
            {
                { "libraries", items },
                { "libraryYtyps", Settings.libraryYtyps },
                { "building", Library.Building },
                { "built", Library.Built },
                { "names", Library.NameCount },
                { "ytyps", Library.Ytyps.Count },
                { "seconds", Math.Round(Library.Seconds, 1) },
                { "errors", Library.Errors.Take(20).ToList() },
                { "defaultPath", NormalizePath(DefaultMapsFolder) }
            };
        }

        // ---------- Helpers ----------

        // A new launch closes the previous copy of this program (this also frees its port)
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
                if (closedAny)
                {
                    Console.WriteLine("Closed the previous copy.");
                    Thread.Sleep(300);
                }
            }
            catch { }
        }

        // Accepts G:\Steam\..., G:/Steam/..., quoted paths, environment variables, or a file path (uses its folder)
        static string NormalizePath(string p)
        {
            p = (p ?? "").Trim().Trim('"').Trim();
            if (p.Length == 0) return "";
            try
            {
                p = Environment.ExpandEnvironmentVariables(p);
                p = Path.GetFullPath(p.Replace('/', '\\'));
                if (File.Exists(p) && !p.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase)) p = Path.GetDirectoryName(p);
            }
            catch
            {
                p = p.Replace('/', '\\');
            }
            var root = Path.GetPathRoot(p);
            if (!string.Equals(p, root, StringComparison.OrdinalIgnoreCase)) p = p.TrimEnd('\\', '/');
            return p;
        }

        // ---------- Settings ----------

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

            if (string.IsNullOrWhiteSpace(Settings.gtaFolder)) Settings.gtaFolder = NormalizePath(DefaultGtaFolder);
            if (string.IsNullOrWhiteSpace(Settings.mapsFolder)) Settings.mapsFolder = NormalizePath(DefaultMapsFolder);

            if (Settings.libraries == null) Settings.libraries = new List<LibraryEntry>();
            if (Settings.libraryExcludeDirs == null) Settings.libraryExcludeDirs = new List<string> { "cache", "node_modules", ".git" };
            if (!Settings.librariesInitialized)
            {
                Settings.libraries = new List<LibraryEntry> { new LibraryEntry { path = NormalizePath(DefaultMapsFolder), enabled = true } };
                Settings.librariesInitialized = true;
            }
        }

        static void SaveSettings()
        {
            try { File.WriteAllText(SettingsPath, Json.Serialize(Settings), Encoding.UTF8); }
            catch { }
        }
    }
}
