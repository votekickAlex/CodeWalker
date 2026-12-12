using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PropViewer
{
    // A file that comes from outside the game archives: a loose file in a folder, or an entry of an extra .rpf
    internal class CustomFile
    {
        public string Name;          // file name with extension, lower case
        public string Source;        // folder / archive it came from (for the list)
        public string Path;          // loose file
        public RpfFileEntry Entry;   // entry inside an extra .rpf

        public long Size
        {
            get
            {
                if (Entry != null) return Entry.GetFileSize();
                try { return new FileInfo(Path).Length; } catch { return 0; }
            }
        }

        public byte[] Read()
        {
            if (Entry != null) return Entry.File.ExtractFile(Entry);
            return File.ReadAllBytes(Path);
        }

        public T Load<T>(uint version) where T : class, PackedFile, new()
        {
            var data = Read();
            if (data == null) return null;
            if (Entry != null) return RpfFile.GetFile<T>(Entry, data);
            var f = new T();
            RpfFile.LoadResourceFile(f, data, version);   // loose resource file (openIV format)
            return f;
        }
    }

    internal enum HiddenKind
    {
        None,
        Mlo,        // interior definition
        Ydd,        // drawable dictionary
        Ped,        // ped model
        NoModel     // uninitialized / assetless / missing model file
    }

    internal class PropItem
    {
        public static bool ShowYtyp;     // list display mode: also show the category (used by the search in all categories)

        public string Name;          // archetype name
        public string Ytyp;          // category it belongs to
        public bool Fragment;        // true = yft, false = ydr
        public uint FileHash;        // key of the model file
        public long FileSize;        // size of the model file (ydr / yft), 0 when unknown
        public int Mask;             // prop name filters that match this prop
        public Archetype Arch;       // null for models that have no ytyp
        public CustomFile Custom;    // model file when it is custom content (null = game archives)
        public CustomFile Txd;       // custom texture dictionary for the model (null = none)
        public string Source;        // "game" or the custom source
        public HiddenKind HiddenKind;
        public string HiddenReason;  // why this archetype is normally hidden
        public CPedModelInfo__InitData PedInit;   // vanilla ped data
        public CustomFile PedYft;                // custom ped files (ydd comes in Custom)
        public CustomFile PedYmt;                // custom peds.ymt

        public override string ToString()
        {
            var t = Fragment ? Name + "   [yft]" : Name;
            if (HiddenKind == HiddenKind.Mlo) t += "   [MLO]";
            if (HiddenKind != HiddenKind.None && HiddenKind != HiddenKind.Ped && HiddenKind != HiddenKind.Ydd && HiddenKind != HiddenKind.Mlo) t += "   [hidden]";
            if (ShowYtyp && !string.IsNullOrEmpty(Ytyp)) t += "   [" + Ytyp + "]";
            return Favorites.IsProp(this) ? "\u2605 " + t : t;
        }
    }

    internal class Category
    {
        public string Name;          // ytyp name
        public string Archive;       // path of the .ytyp inside the game archives
        public bool Custom;          // comes from custom content
        public List<PropItem> Props = new List<PropItem>();   // all props with a model file
        public List<PropItem> Shown = new List<PropItem>();   // props left after the prop name filters

        public override string ToString()
        {
            return (Favorites.IsCat(this) ? "\u2605 " : "") + (Custom ? "[custom] " : "") + Name + "   (" + Shown.Count + ")";
        }
    }

    internal static class Library
    {
        enum Kind { Ydr, Yft, Ydd, Other }

        static string YtypName(YtypFile ytyp)
        {
            var n = ytyp.RpfFileEntry != null ? ytyp.RpfFileEntry.NameLower : null;
            if (string.IsNullOrEmpty(n) && ytyp.RpfFileEntry != null && ytyp.RpfFileEntry.Name != null) n = ytyp.RpfFileEntry.Name.ToLowerInvariant();
            if (n == null) n = "";
            if (n.EndsWith(".ytyp")) n = n.Substring(0, n.Length - 5);
            if (string.IsNullOrEmpty(n))
            {
                var s = JenkIndex.TryGetString(ytyp.NameHash);
                n = string.IsNullOrEmpty(s) ? "0x" + ytyp.NameHash.ToString("X8") : s;
            }
            return n;
        }

        static Kind KindOf(Archetype a)
        {
            if (a is MloArchetype) return Kind.Other;
            switch (a._BaseArchetypeDef.assetType)
            {
                case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_DRAWABLE: return Kind.Ydr;
                case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_FRAGMENT: return Kind.Yft;
                case rage__fwArchetypeDef__eAssetType.ASSET_TYPE_DRAWABLEDICTIONARY: return Kind.Ydd;
                default: return Kind.Other;
            }
        }

        static HiddenKind HiddenKindOf(Archetype a, Kind kind)
        {
            if (a is MloArchetype) return HiddenKind.Mlo;
            if (kind == Kind.Ydd) return HiddenKind.Ydd;
            if (kind == Kind.Other) return HiddenKind.NoModel;   // uninitialized / assetless
            return HiddenKind.None;
        }

        static string HiddenReason(Archetype a, Kind kind, bool missingFile)
        {
            if (a is MloArchetype) return "MLO interior definition";
            if (kind == Kind.Ydd) return "drawable dictionary (ydd)";
            if (kind == Kind.Other) return "asset type: " + a._BaseArchetypeDef.assetType;
            if (missingFile) return "model file not found in archives";
            return null;
        }

        // The model file is named after the asset name (or after the archetype name when there is no asset name)
        static bool FindKey<T>(Dictionary<uint, T> dict, Archetype a, out uint key)
        {
            key = a.Hash.Hash;
            if (dict.ContainsKey(key)) return true;
            key = a._BaseArchetypeDef.name.Hash;
            return dict.ContainsKey(key);
        }

        public static string ArchetypeName(Archetype a)
        {
            var s = JenkIndex.TryGetString(a._BaseArchetypeDef.name.Hash);
            if (!string.IsNullOrEmpty(s)) return s;
            s = a.Name;
            if (!string.IsNullOrEmpty(s) && !s.All(char.IsDigit)) return s;
            return "0x" + a._BaseArchetypeDef.name.Hex;
        }

        public static string HashName(MetaHash h)
        {
            if (h.Hash == 0) return "-";
            var s = JenkIndex.TryGetString(h.Hash);
            return string.IsNullOrEmpty(s) ? "0x" + h.Hex : s;
        }

        // Size of a model file in the game archives (compressed size when the entry has one)
        static long GameFileSize(GameFileCache cache, uint key, bool fragment)
        {
            var dict = fragment ? cache.YftDict : cache.YdrDict;
            if (dict == null) return 0;
            RpfFileEntry e;
            return (dict.TryGetValue(key, out e) && e != null) ? e.GetFileSize() : 0;
        }

        // ------------------------------------------------------------------
        //  game archives
        // ------------------------------------------------------------------

        // All ytyp that contain props with a model file in the archives (ydr / yft), sorted by name
        public static List<Category> Build(GameFileCache cache)
        {
            var byName = new Dictionary<string, Category>(StringComparer.OrdinalIgnoreCase);
            AllArchetypes = new Dictionary<uint, Archetype>();
            if (cache.YtypDict == null || cache.YdrDict == null || cache.YftDict == null) return new List<Category>();

            foreach (var y in cache.YtypDict.Values)
            {
                if (y == null) continue;
                var list = y.AllArchetypes;
                if (list == null || list.Length == 0) continue;
                foreach (var a in list)
                {
                    if (a == null) continue;
                    if (a.Hash.Hash != 0) AllArchetypes[a.Hash.Hash] = a;
                    if (a._BaseArchetypeDef.name.Hash != 0) AllArchetypes[a._BaseArchetypeDef.name.Hash] = a;
                    if (a._BaseArchetypeDef.assetName.Hash != 0) AllArchetypes[a._BaseArchetypeDef.assetName.Hash] = a;
                }

                var cat = new Category
                {
                    Name = YtypName(y),
                    Archive = (y.RpfFileEntry != null && y.RpfFileEntry.Path != null) ? y.RpfFileEntry.Path : ""
                };

                foreach (var a in list)
                {
                    if (a == null) continue;
                    var kind = KindOf(a);
                    uint key = 0;
                    bool found = false;
                    if (kind == Kind.Ydr || kind == Kind.Yft)
                        found = FindKey(kind == Kind.Ydr ? cache.YdrDict : cache.YftDict, a, out key);

                    var hidden = HiddenKindOf(a, kind);
                    if (hidden == HiddenKind.None && !found) hidden = HiddenKind.NoModel;

                    var name = ArchetypeName(a);
                    cat.Props.Add(new PropItem
                    {
                        Name = name,
                        Ytyp = cat.Name,
                        Fragment = (kind == Kind.Yft),
                        FileHash = found ? key : 0,
                        FileSize = found ? GameFileSize(cache, key, kind == Kind.Yft) : 0,
                        Mask = Filters.PropMask(name.ToLowerInvariant()),
                        Arch = a,
                        Source = "game",
                        HiddenKind = hidden,
                        HiddenReason = hidden == HiddenKind.None ? null : HiddenReason(a, kind, !found)
                    });
                }

                if (cat.Props.Count == 0) continue;
                cat.Props = cat.Props.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
                byName[cat.Name] = cat;
            }

            if (cache.PedsInitDict != null && cache.PedsInitDict.Count > 0)
            {
                var peds = new Category { Name = "Peds", Archive = "" };
                foreach (var kvp in cache.PedsInitDict)
                {
                    var name = !string.IsNullOrEmpty(kvp.Value?.Name) ? kvp.Value.Name :
                               (JenkIndex.TryGetString(kvp.Key.Hash) ?? "0x" + kvp.Key.Hex);
                    peds.Props.Add(new PropItem
                    {
                        Name = name,
                        Ytyp = "Peds",
                        FileHash = kvp.Key.Hash,
                        Mask = Filters.PropMask(name.ToLowerInvariant()),
                        Source = "game",
                        HiddenKind = HiddenKind.Ped,
                        HiddenReason = "ped model",
                        PedInit = kvp.Value
                    });
                }
                peds.Props = peds.Props.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
                byName[peds.Name] = peds;
            }

            return byName.Values.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        // ------------------------------------------------------------------
        //  custom content: folders, .rpf archives (dlc packs) and loose files
        // ------------------------------------------------------------------

        static bool Wanted(string nameLower)
        {
            return nameLower.EndsWith(".ytyp") || nameLower.EndsWith(".ydr") || nameLower.EndsWith(".yft") || nameLower.EndsWith(".ytd") || nameLower.EndsWith(".ydd") || nameLower.EndsWith(".ymt") || nameLower.EndsWith(".meta");
        }

        static string NoExt(string name)
        {
            int i = name.LastIndexOf('.');
            return i > 0 ? name.Substring(0, i) : name;
        }

        static System.Text.StringBuilder scanLog;

        static void CollectRpf(string path, string source, List<CustomFile> files, Action<string> status)
        {
            // The relative path must not contain a drive ("G:\..."): the archive reader skips nested archives
            // (dlc packs keep their props in .rpf files inside dlc.rpf) when a path contains ':'.
            var rpf = new RpfFile(path, "custom\\" + Path.GetFileName(path));
            if (status != null) status("Reading " + Path.GetFileName(path) + "...");
            rpf.ScanStructure(s => { }, e => { if (scanLog != null) scanLog.AppendLine("  rpf error: " + e); });

            int before = files.Count;
            AddRpfEntries(rpf, source, files);
            if (scanLog != null)
            {
                scanLog.AppendLine("rpf " + path + ": " + (rpf.AllEntries != null ? rpf.AllEntries.Count : 0) + " entries, " +
                                   (rpf.Children != null ? rpf.Children.Count : 0) + " nested archives, " + (files.Count - before) + " usable files" +
                                   (rpf.LastError != null ? ", error: " + rpf.LastError : ""));
            }
        }

        static void AddRpfEntries(RpfFile rpf, string source, List<CustomFile> files)
        {
            if (rpf.AllEntries != null)
            {
                foreach (var e in rpf.AllEntries)
                {
                    var fe = e as RpfFileEntry;
                    if (fe == null || fe.NameLower == null || !Wanted(fe.NameLower)) continue;
                    files.Add(new CustomFile { Name = fe.NameLower, Source = source, Entry = fe });
                }
            }
            if (rpf.Children != null)
                foreach (var c in rpf.Children) AddRpfEntries(c, source, files);
        }

        static void CollectFolder(string dir, string source, List<CustomFile> files, Action<string> status)
        {
            string[] list;
            try { list = Directory.GetFiles(dir); }
            catch { list = new string[0]; }

            foreach (var f in list)
            {
                var n = Path.GetFileName(f).ToLowerInvariant();
                try
                {
                    if (n.EndsWith(".rpf")) CollectRpf(f, source + "/" + Path.GetFileName(f), files, status);
                    else if (Wanted(n)) files.Add(new CustomFile { Name = n, Source = source, Path = f });
                }
                catch { }
            }

            string[] dirs;
            try { dirs = Directory.GetDirectories(dir); }
            catch { dirs = new string[0]; }
            foreach (var d in dirs) CollectFolder(d, source, files, status);
        }

        // Summary of the last custom content scan (shown in the status line)
        public static string LastReport = "";

        // Lookups for archetypes / files coming from custom content. The MLO preview needs them
        // to resolve the entities of an interior that references custom models.
        // Every archetype from the game ytyp, keyed by hash / name / asset name.
        // Entity definitions reference archetypes by name, which is not always the same as Archetype.Hash.
        public static Dictionary<uint, Archetype> AllArchetypes = new Dictionary<uint, Archetype>();
        public static Dictionary<uint, Archetype> CustomArchetypes = new Dictionary<uint, Archetype>();
        public static Dictionary<uint, YtypFile> CustomYtyps = new Dictionary<uint, YtypFile>();
        public static Dictionary<uint, CustomFile> CustomYdr = new Dictionary<uint, CustomFile>();
        public static Dictionary<uint, CustomFile> CustomYft = new Dictionary<uint, CustomFile>();
        public static Dictionary<uint, CustomFile> CustomYtd = new Dictionary<uint, CustomFile>();
        public static Dictionary<uint, CustomFile> CustomYdd = new Dictionary<uint, CustomFile>();

        public static List<Category> BuildCustom(GameFileCache cache, List<string> paths, Action<string> status)
        {
            CustomArchetypes = new Dictionary<uint, Archetype>();
            CustomYtyps = new Dictionary<uint, YtypFile>();
            CustomYdr = new Dictionary<uint, CustomFile>();
            CustomYft = new Dictionary<uint, CustomFile>();
            CustomYtd = new Dictionary<uint, CustomFile>();
            CustomYdd = new Dictionary<uint, CustomFile>();
            var log = new System.Text.StringBuilder();
            int failedYtyp = 0, emptyYtyp = 0, loadedYtyp = 0;
            try
            {
                return BuildCustomInner(cache, paths, status, log, ref failedYtyp, ref emptyYtyp, ref loadedYtyp);
            }
            catch (Exception ex)
            {
                log.AppendLine("Scan failed: " + ex);
                LastReport = "Custom content scan failed: " + ex.Message;
                return new List<Category>();
            }
        }

        static List<Category> BuildCustomInner(GameFileCache cache, List<string> paths, Action<string> status, System.Text.StringBuilder log,
                                               ref int failedYtyp, ref int emptyYtyp, ref int loadedYtyp)
        {
            var files = new List<CustomFile>();
            scanLog = log;
            log.AppendLine("Sources: " + paths.Count);
            foreach (var pp in paths) log.AppendLine("  " + pp + (File.Exists(pp) ? "   [file]" : Directory.Exists(Program.NormalizePath(pp)) ? "   [folder]" : "   [NOT FOUND]"));
            foreach (var raw in paths)
            {
                try
                {
                    // A file is checked first: NormalizePath turns a file path into the path of its folder,
                    // which made the whole folder of an .rpf be scanned.
                    if (File.Exists(raw))
                    {
                        if (status != null) status("Scanning " + raw + "...");
                        var n = Path.GetFileName(raw).ToLowerInvariant();
                        if (n.EndsWith(".rpf")) CollectRpf(raw, Path.GetFileName(raw), files, status);
                        else if (Wanted(n)) files.Add(new CustomFile { Name = n, Source = "loose files", Path = raw });
                    }
                    else
                    {
                        var p = Program.NormalizePath(raw);
                        if (Directory.Exists(p))
                        {
                            if (status != null) status("Scanning " + p + "...");
                            var src = Path.GetFileName(p);
                            CollectFolder(p, string.IsNullOrEmpty(src) ? p : src, files, status);
                        }
                    }
                }
                catch (Exception ex) { log.AppendLine("Could not read " + raw + ": " + ex.Message); }
            }
            log.AppendLine("Files found: " + files.Count);

            var ydr = new Dictionary<uint, CustomFile>();
            var yft = new Dictionary<uint, CustomFile>();
            var ytd = new Dictionary<uint, CustomFile>();
            var ydd = new Dictionary<uint, CustomFile>();
            var ytyps = new List<CustomFile>();

            foreach (var f in files)
            {
                var name = NoExt(f.Name);
                JenkIndex.Ensure(name);                      // so the name shows up instead of a hash
                uint h = JenkHash.GenHash(name);
                if (f.Name.EndsWith(".ydr")) ydr[h] = f;
                else if (f.Name.EndsWith(".yft")) yft[h] = f;
                else if (f.Name.EndsWith(".ytd")) ytd[h] = f;
                else if (f.Name.EndsWith(".ydd")) ydd[h] = f;
                else if (f.Name.EndsWith(".ytyp")) ytyps.Add(f);
            }

            var used = new HashSet<CustomFile>();
            var res = new List<Category>();

            // Custom peds: any peds.ymt found by the custom-content scan.
            var customPedProps = new List<PropItem>();
            foreach (var f in files)
            {
                if (!f.Name.EndsWith(".ymt") && !f.Name.EndsWith(".meta")) continue;
                PedsFile pf = null;
                try { pf = RpfFile.GetFile<PedsFile>(null, f.Read()); } catch { }
                if (pf?.InitDataList?.InitDatas == null) continue;
                foreach (var init in pf.InitDataList.InitDatas)
                {
                    if (init == null || string.IsNullOrEmpty(init.Name)) continue;
                    uint h = JenkHash.GenHash(init.Name.ToLowerInvariant());
                    CustomFile cydd, cyft, cytd;
                    if (!ydd.TryGetValue(h, out cydd)) ydd.TryGetValue(init.PropsName != null ? JenkHash.GenHash(init.PropsName.ToLowerInvariant()) : 0, out cydd);
                    if (!yft.TryGetValue(h, out cyft)) yft.TryGetValue(init.PropsName != null ? JenkHash.GenHash(init.PropsName.ToLowerInvariant()) : 0, out cyft);
                    if (!ytd.TryGetValue(h, out cytd)) ytd.TryGetValue(init.PropsName != null ? JenkHash.GenHash(init.PropsName.ToLowerInvariant()) : 0, out cytd);
                    if (cydd != null) used.Add(cydd);
                    if (cyft != null) used.Add(cyft);
                    if (cytd != null) used.Add(cytd);
                    customPedProps.Add(new PropItem
                    {
                        Name = init.Name,
                        Ytyp = "Peds",
                        FileHash = h,
                        Mask = Filters.PropMask(init.Name.ToLowerInvariant()),
                        Source = "custom: " + f.Source,
                        HiddenKind = HiddenKind.Ped,
                        HiddenReason = "ped model",
                        PedInit = init,
                        Custom = cydd,
                        PedYft = cyft,
                        Txd = cytd,
                        PedYmt = f
                    });
                }
            }
            if (customPedProps.Count > 0)
            {
                customPedProps = customPedProps.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
                res.Add(new Category { Name = "Peds", Archive = "", Custom = true, Props = customPedProps });
            }

            foreach (var yf in ytyps)
            {
                YtypFile y = null;
                try { y = yf.Load<YtypFile>(2); }
                catch (Exception ex) { log.AppendLine("ytyp load error " + yf.Name + ": " + ex.Message); }
                if (y == null) { failedYtyp++; continue; }
                if (y.AllArchetypes == null || y.AllArchetypes.Length == 0)
                {
                    emptyYtyp++;
                    log.AppendLine("ytyp without archetypes (not a resource ytyp or only mlo/maps): " + yf.Name);
                    continue;
                }
                loadedYtyp++;
                uint ytypKey = JenkHash.GenHash(NoExt(yf.Name).ToLowerInvariant());
                CustomYtyps[ytypKey] = y;
                if (y.NameHash != 0 && y.NameHash != ytypKey) CustomYtyps[y.NameHash] = y;

                if (y.AllArchetypes != null)
                    foreach (var ca in y.AllArchetypes)
                    {
                        if (ca == null) continue;
                        CustomArchetypes[ca.Hash.Hash] = ca;
                        CustomArchetypes[ca._BaseArchetypeDef.name.Hash] = ca;
                        CustomArchetypes[ca._BaseArchetypeDef.assetName.Hash] = ca;
                    }

                var cat = new Category { Name = NoExt(yf.Name), Archive = yf.Source, Custom = true };
                foreach (var a in y.AllArchetypes)
                {
                    if (a == null) continue;
                    var kind = KindOf(a);
                    uint key = 0;
                    CustomFile model = null;
                    bool found = false;
                    if (kind == Kind.Ydr || kind == Kind.Yft)
                    {
                        var cdict = kind == Kind.Ydr ? ydr : yft;
                        if (FindKey(cdict, a, out key)) { model = cdict[key]; found = true; }
                        else if (FindKey(kind == Kind.Ydr ? cache.YdrDict : cache.YftDict, a, out key)) found = true;
                    }

                    var hidden = HiddenKindOf(a, kind);
                    if (hidden == HiddenKind.None && !found) hidden = HiddenKind.NoModel;

                    var name = ArchetypeName(a);
                    CustomFile txd = null;
                    uint th = a._BaseArchetypeDef.textureDictionary.Hash;
                    if (th == 0 || !ytd.TryGetValue(th, out txd)) ytd.TryGetValue(key, out txd);

                    if (model != null) used.Add(model);
                    cat.Props.Add(new PropItem
                    {
                        Name = name,
                        Ytyp = cat.Name,
                        Fragment = (kind == Kind.Yft),
                        FileHash = found ? key : 0,
                        FileSize = model != null ? model.Size : (found ? GameFileSize(cache, key, kind == Kind.Yft) : 0),
                        Mask = Filters.PropMask(name.ToLowerInvariant()),
                        Arch = a,
                        Custom = model,
                        Txd = txd,
                        Source = "custom: " + yf.Source,
                        HiddenKind = hidden,
                        HiddenReason = hidden == HiddenKind.None ? null : HiddenReason(a, kind, !found)
                    });
                }
                if (cat.Props.Count == 0) continue;
                cat.Props = cat.Props.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
                res.Add(cat);
            }

            // models that no custom ytyp refers to: one category per source
            var orphanCats = new Dictionary<string, Category>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in ydr.Concat(yft))
            {
                if (used.Contains(pair.Value)) continue;
                bool isYft = pair.Value.Name.EndsWith(".yft");
                var src = pair.Value.Source;
                Category cat;
                if (!orphanCats.TryGetValue(src, out cat))
                {
                    cat = new Category { Name = src + " (models)", Archive = src, Custom = true };
                    orphanCats[src] = cat;
                }
                var name = NoExt(pair.Value.Name);
                CustomFile txd;
                ytd.TryGetValue(pair.Key, out txd);
                cat.Props.Add(new PropItem
                {
                    Name = name,
                    Ytyp = cat.Name,
                    Fragment = isYft,
                    FileHash = pair.Key,
                    FileSize = pair.Value.Size,
                    Mask = Filters.PropMask(name.ToLowerInvariant()),
                    Arch = null,
                    Custom = pair.Value,
                    Txd = txd,
                    Source = "custom: " + src
                });
            }
            foreach (var c in orphanCats.Values)
            {
                c.Props = c.Props.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
                res.Add(c);
            }

            res = res.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();

            int nydr = ydr.Count, nyft = yft.Count, nytd = ytd.Count;
            int props = res.Sum(c => c.Props.Count);
            CustomYdr = ydr;
            CustomYft = yft;
            CustomYtd = ytd;
            CustomYdd = ydd;

            LastReport = "Custom content: " + files.Count + " files (" + ytyps.Count + " ytyp, " + nydr + " ydr, " + nyft + " yft, " + nytd + " ytd, " + ydd.Count + " ydd) -> " +
                         res.Count + " categories, " + props + " props" +
                         ((failedYtyp + emptyYtyp) > 0 ? "; " + (failedYtyp + emptyYtyp) + " ytyp skipped" : "") + ".";
            log.AppendLine(LastReport);
            return res;
        }

        // ------------------------------------------------------------------
        //  filters
        // ------------------------------------------------------------------

        static bool IsOn(Dictionary<string, bool> on, FilterDef f)
        {
            bool v;
            return on.TryGetValue(f.id, out v) ? v : f.defaultOn;
        }

        enum YtypGroup { Normal, Strm, Map, Meta }

        static YtypGroup GroupOf(Category c)
        {
            if (c.Custom) return YtypGroup.Normal;
            if (Filters.Matches(Filters.Find("show_strm"), c.Name)) return YtypGroup.Strm;
            if (Filters.Matches(Filters.Find("show_map"), c.Name)) return YtypGroup.Map;
            var meta = Filters.Find("show_meta");
            foreach (var seg in (c.Archive ?? "").Split('\\', '/'))
                if (seg.Length > 0 && Filters.Matches(meta, seg)) return YtypGroup.Meta;
            return YtypGroup.Normal;
        }

        static string GroupId(YtypGroup g)
        {
            switch (g)
            {
                case YtypGroup.Strm: return "show_map";    // streamed map sections merged into Map
                case YtypGroup.Map: return "show_map";
                case YtypGroup.Meta: return "show_map";   // metadata archives merged into Map
                default: return "show_ytyp";
            }
        }

        // A filter button that is ON (lit) shows its group; OFF hides it.
        // Fills Category.Shown and returns the categories that are left.
        public static List<Category> Apply(List<Category> all, Dictionary<string, bool> on)
        {
            bool Show(string id)
            {
                var f = Filters.Find(id);
                return f != null && IsOn(on, f);
            }
            bool showMlo = Show("show_mlo"), showYdd = Show("show_ydd"), showPeds = Show("show_peds"), showModels = Show("show_models");
            bool showMap = Show("show_map"), showHash = Show("show_hash");
            int lodBit = 1 << Filters.Find("show_lod").bit;
            int hashBit = 1 << Filters.Find("show_hash").bit;

            var res = new List<Category>();
            foreach (var c in all)
            {
                var group = GroupOf(c);
                bool groupOn = Show(GroupId(group));

                c.Shown = c.Props.Where(p =>
                {
                    switch (p.HiddenKind)
                    {
                        case HiddenKind.Mlo: return showMlo;
                        case HiddenKind.Ydd: return showYdd;
                        case HiddenKind.Ped: return showPeds;
                        case HiddenKind.NoModel: return showModels;
                    }
                    bool lod = (p.Mask & lodBit) != 0;
                    bool hash = (p.Mask & hashBit) != 0;
                    if (lod || hash) return (lod && showMap) || (hash && showHash);
                    return groupOn;
                }).ToList();
                if (c.Shown.Count == 0) continue;
                res.Add(c);
            }
            return res;
        }
    }
}
