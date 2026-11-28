using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace ManifestChecker
{
    public class LibraryEntry
    {
        public string path = "";
        public bool enabled = true;
    }

    internal class LibYtyp
    {
        public string Name;           // ytyp name without extension, lower case
        public string Display;        // full path (inside an archive: archive path + path inside it)
        public string FullPath;       // path of the loose file, or of the archive it lives in
        public Func<byte[]> Read;
        public RpfFileEntry Entry;    // set for files inside an archive
        public YtypFile Parsed;       // filled on demand
        public bool ParseTried;
    }

    // Libraries are extra folders / .rpf archives. They are only used to read prop names
    // (file names -> hash dictionary) and, if enabled, to find ytyp files that are missing elsewhere.
    internal static class Library
    {
        private class Ctx
        {
            public List<LibYtyp> Ytyps = new List<LibYtyp>();
            public List<string> Errors = new List<string>();
            public HashSet<string> Skip;
            public int Names;
        }

        public static readonly object SyncRoot = new object();
        public static volatile bool Dirty = true;
        public static volatile bool Building;
        public static volatile bool Built;
        public static int NameCount;
        public static double Seconds;
        public static List<string> Errors = new List<string>();
        public static List<LibYtyp> Ytyps = new List<LibYtyp>();
        public static Dictionary<string, List<LibYtyp>> ByName = new Dictionary<string, List<LibYtyp>>(StringComparer.OrdinalIgnoreCase);

        // Builds the index if it is out of date
        public static void EnsureBuilt(AppSettings s)
        {
            lock (SyncRoot)
            {
                if (!Dirty && Built) { Building = false; return; }
                Building = true;
                try { Build(s); }
                finally { Building = false; }
            }
        }

        public static void BuildAsync(AppSettings s)
        {
            Dirty = true;
            Building = true;
            var t = new Thread(() => { try { EnsureBuilt(s); } catch { } }) { IsBackground = true };
            t.Start();
        }

        private static void Build(AppSettings s)
        {
            var sw = Stopwatch.StartNew();
            var c = new Ctx { Skip = new HashSet<string>(s.libraryExcludeDirs ?? new List<string>(), StringComparer.OrdinalIgnoreCase) };

            foreach (var e in (s.libraries ?? new List<LibraryEntry>()).ToList())
            {
                if (e == null || !e.enabled || string.IsNullOrWhiteSpace(e.path)) continue;
                try
                {
                    if (File.Exists(e.path))
                    {
                        if (e.path.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase)) IndexRpf(e.path, c);
                        else c.Errors.Add(e.path + ": not an .rpf file");
                    }
                    else if (Directory.Exists(e.path)) WalkFolder(e.path, c);
                    else c.Errors.Add(e.path + ": not found");
                }
                catch (Exception ex)
                {
                    c.Errors.Add(e.path + ": " + ex.Message);
                }
            }

            var byName = new Dictionary<string, List<LibYtyp>>(StringComparer.OrdinalIgnoreCase);
            foreach (var y in c.Ytyps)
            {
                List<LibYtyp> list;
                if (!byName.TryGetValue(y.Name, out list))
                {
                    list = new List<LibYtyp>();
                    byName[y.Name] = list;
                }
                list.Add(y);
            }

            Ytyps = c.Ytyps;
            ByName = byName;
            Errors = c.Errors;
            NameCount = c.Names;
            Seconds = sw.Elapsed.TotalSeconds;
            Built = true;
            Dirty = false;
        }

        private static void AddName(string fileName, Ctx c)
        {
            try
            {
                JenkIndex.Ensure(fileName);
                JenkIndex.Ensure(Path.GetFileNameWithoutExtension(fileName));
                c.Names++;
            }
            catch { }
        }

        private static void WalkFolder(string dir, Ctx c)
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir))
                {
                    var fn = Path.GetFileName(f);
                    AddName(fn, c);
                    var ext = Path.GetExtension(fn).ToLowerInvariant();
                    if (ext == ".ytyp")
                    {
                        var path = f;
                        c.Ytyps.Add(new LibYtyp
                        {
                            Name = Path.GetFileNameWithoutExtension(fn).ToLowerInvariant(),
                            Display = f,
                            FullPath = f,
                            Read = () => File.ReadAllBytes(path)
                        });
                    }
                    else if (ext == ".rpf")
                    {
                        IndexRpf(f, c);
                    }
                }
            }
            catch { }

            try
            {
                foreach (var d in Directory.EnumerateDirectories(dir))
                {
                    var n = Path.GetFileName(d);
                    if (c.Skip.Contains(n)) continue;
                    try { if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue; }
                    catch { continue; }
                    WalkFolder(d, c);
                }
            }
            catch { }
        }

        private static void IndexRpf(string path, Ctx c)
        {
            try
            {
                var rpf = new RpfFile(path, path);
                rpf.ScanStructure(msg => { }, err => c.Errors.Add(err));
                IndexRpfEntries(rpf, path, c);
            }
            catch (Exception ex)
            {
                c.Errors.Add(path + ": " + ex.Message);
            }
        }

        private static void IndexRpfEntries(RpfFile rpf, string rootPath, Ctx c)
        {
            if (rpf.AllEntries != null)
            {
                foreach (var e in rpf.AllEntries)
                {
                    var fe = e as RpfFileEntry;
                    if (fe == null || string.IsNullOrEmpty(fe.Name)) continue;

                    AddName(fe.Name, c);

                    var n = fe.NameLower ?? fe.Name.ToLowerInvariant();
                    if (!n.EndsWith(".ytyp")) continue;

                    var owner = rpf;
                    var entry = fe;
                    c.Ytyps.Add(new LibYtyp
                    {
                        Name = Path.GetFileNameWithoutExtension(fe.Name).ToLowerInvariant(),
                        Display = fe.Path ?? fe.Name,
                        FullPath = rootPath,
                        Entry = fe,
                        Read = () => owner.ExtractFile(entry)
                    });
                }
            }
            if (rpf.Children != null)
            {
                foreach (var child in rpf.Children) IndexRpfEntries(child, rootPath, c);
            }
        }

        // Parses the library ytyp files (once, then cached until the index is rebuilt)
        public static List<LibYtyp> GetParsed()
        {
            var list = Ytyps;
            foreach (var ly in list)
            {
                if (ly.ParseTried) continue;
                ly.ParseTried = true;
                try
                {
                    var data = ly.Read();
                    if (data == null) continue;
                    var y = new YtypFile();
                    if (ly.Entry != null)
                    {
                        y.Load(data, ly.Entry);
                    }
                    else
                    {
                        var fn = Path.GetFileName(ly.FullPath);
                        y.RpfFileEntry = new RpfResourceFileEntry();
                        y.RpfFileEntry.Name = fn;
                        y.RpfFileEntry.NameLower = fn.ToLowerInvariant();
                        y.FilePath = ly.FullPath;
                        y.Name = fn;
                        y.Load(data);
                    }
                    ly.Parsed = y;
                }
                catch { }
            }
            return list.Where(l => l.Parsed != null).ToList();
        }

        public static bool IsUnder(string root, string path)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(path)) return false;
            if (string.Equals(root, path, StringComparison.OrdinalIgnoreCase)) return true;
            var r = root.TrimEnd('\\', '/') + "\\";
            return path.StartsWith(r, StringComparison.OrdinalIgnoreCase);
        }

        // Other places where a ytyp with this name lives (the scanned folder itself and the chosen file are not counted)
        public static List<string> CopiesOf(string name, string chosenPath, string scannedRoot)
        {
            var res = new List<string>();
            List<LibYtyp> list;
            if (name != null && ByName.TryGetValue(name, out list))
            {
                foreach (var ly in list)
                {
                    if (string.Equals(ly.Display, chosenPath, StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsUnder(scannedRoot, ly.FullPath)) continue;
                    res.Add(ly.Display);
                }
            }
            return res;
        }

        public static string Summary(AppSettings s, bool justBuilt)
        {
            if (!Built || !(s.libraries ?? new List<LibraryEntry>()).Any(l => l != null && l.enabled)) return "";
            var txt = "library: " + NameCount + " names, " + Ytyps.Count + " ytyp";
            if (justBuilt) txt += ", indexed in " + Math.Round(Seconds, 1).ToString(CultureInfo.InvariantCulture) + " s";
            return txt;
        }
    }
}
