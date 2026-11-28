using CodeWalker.GameFiles;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ManifestChecker
{
    public class DepInfo
    {
        public string ytyp;
        public bool custom;               // the ytyp comes from the scanned folder (not from the game files)
        public string path;               // where the ytyp file lives
        public string source;             // folder | library | game
        public List<string> copies;       // other places where a ytyp with this name lives
        public List<string> props = new List<string>();
    }

    public class YmapInfo
    {
        public string name;
        public string file;
        public bool isMlo;
        public int entities;
        public int manifestCount = -1;    // items in itypDepArray of an existing _manifest.ymf (-1 = no manifest entry)
        public string manifestPath;
        public List<string> notInManifest;     // ytyp needed by the props but missing from the manifest
        public List<string> unusedInManifest;  // ytyp listed in the manifest but not used by any found prop
        public List<DepInfo> deps = new List<DepInfo>();
        public List<string> missing = new List<string>();   // archetypes whose ytyp could not be found
    }

    public class InteriorInfo
    {
        public string ytyp;
        public int entities;              // total entities inside the interior (all nested ytyp, entity sets included)
        public int manifestCount = -1;    // items in itypDepArray of an existing _manifest.ymf (-1 = no manifest entry)
        public string manifestPath;
        public List<string> notInManifest;
        public List<string> unusedInManifest;
        public List<DepInfo> deps = new List<DepInfo>();
        public List<string> missing = new List<string>();
    }

    public class ScanResult
    {
        public string folder;
        public int ytypCount;
        public int ymapCount;
        public double seconds;
        public string library;            // short note about the libraries that were used
        public List<YmapInfo> ymaps = new List<YmapInfo>();
        public List<InteriorInfo> interiors = new List<InteriorInfo>();
        public List<string> interiorNames = new List<string>();
        public List<string> errors = new List<string>();
    }

    internal static class Scanner
    {
        private class DepAcc
        {
            public bool Custom;
            public SortedSet<string> Props = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        private class DepSet
        {
            public readonly Dictionary<string, DepAcc> Map = new Dictionary<string, DepAcc>(StringComparer.OrdinalIgnoreCase);
            public readonly SortedSet<string> Missing = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

            // entities counted from the interior's own definition (its ytyp is in the scanned folder)
            public int DefEntities;
            // fallback: entities seen through MLO instances in ymap files, per MLO archetype
            public readonly Dictionary<string, int> InstEntities = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public int TotalEntities { get { return DefEntities > 0 ? DefEntities : InstEntities.Values.Sum(); } }

            public void Touch(string ytyp, bool custom)
            {
                if (!Map.ContainsKey(ytyp)) Map[ytyp] = new DepAcc { Custom = custom };
            }

            public void Add(string ytyp, bool custom, string prop)
            {
                Touch(ytyp, custom);
                if (!string.IsNullOrEmpty(prop)) Map[ytyp].Props.Add(prop);
            }

            public List<DepInfo> ToList()
            {
                return Map.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
                          .Select(k => new DepInfo { ytyp = k.Key, custom = k.Value.Custom, path = PathOf(k.Key), source = KindOf(k.Key), copies = CopiesFor(k.Key), props = k.Value.Props.ToList() })
                          .ToList();
            }
        }

        // Compares the ytyp needed by the props with the items of the manifest
        private static void CompareManifest(ManDep md, List<DepInfo> deps, out List<string> notInManifest, out List<string> unusedInManifest)
        {
            var inManifest = new HashSet<uint>(md.Items);
            var needed = new HashSet<uint>();
            notInManifest = new List<string>();
            foreach (var d in deps)
            {
                var h = JenkHash.GenHash(d.ytyp);
                needed.Add(h);
                if (!inManifest.Contains(h)) notInManifest.Add(d.ytyp);
            }
            unusedInManifest = md.Items.Distinct().Where(h => !needed.Contains(h))
                .Select(h => HashName(h)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private class ManDep
        {
            public string Source;   // path of the _manifest.ymf
            public int Count;       // items in itypDepArray
            public List<uint> Items;   // hashes of the ytyp names listed there
        }

        private class Src
        {
            public string Display;       // path shown in the results
            public string FullPath;      // path on disk (loose files only)
            public string Name;          // file name
            public Func<byte[]> Read;    // reads the file data
            public RpfFileEntry Entry;   // set for files that live inside an RPF archive
        }

        // Opens an RPF archive (e.g. dlc.rpf) and collects its ymap/ytyp files, nested archives included
        private static void CollectRpf(string folder, string path, List<Src> ytyps, List<Src> ymaps, List<Src> manifests, List<string> errors)
        {
            var rel = Rel(folder, path);
            if (string.IsNullOrEmpty(rel)) rel = Path.GetFileName(path);
            try
            {
                var rpf = new RpfFile(path, rel);
                rpf.ScanStructure(msg => { }, err => errors.Add(err));
                CollectRpfEntries(rpf, ytyps, ymaps, manifests);
            }
            catch (Exception ex)
            {
                errors.Add(rel + ": " + ex.Message);
            }
        }

        private static void CollectRpfEntries(RpfFile rpf, List<Src> ytyps, List<Src> ymaps, List<Src> manifests)
        {
            if (rpf.AllEntries != null)
            {
                foreach (var e in rpf.AllEntries)
                {
                    var fe = e as RpfFileEntry;
                    if (fe == null || string.IsNullOrEmpty(fe.Name)) continue;

                    // file names -> hash dictionary, so prop hashes become readable names
                    JenkIndex.Ensure(fe.Name);
                    JenkIndex.Ensure(Path.GetFileNameWithoutExtension(fe.Name));

                    var n = fe.NameLower ?? fe.Name.ToLowerInvariant();
                    bool isYtyp = n.EndsWith(".ytyp");
                    bool isYmap = n.EndsWith(".ymap");
                    bool isYmf = n == "_manifest.ymf";
                    if (!isYtyp && !isYmap && !isYmf) continue;

                    var owner = rpf;
                    var entry = fe;
                    var src = new Src { Display = fe.Path ?? fe.Name, Name = fe.Name, Entry = fe, Read = () => owner.ExtractFile(entry) };
                    if (isYtyp) ytyps.Add(src); else if (isYmap) ymaps.Add(src); else manifests.Add(src);
                }
            }
            if (rpf.Children != null)
            {
                foreach (var child in rpf.Children) CollectRpfEntries(child, ytyps, ymaps, manifests);
            }
        }

        // where each ytyp lives (filled while the scan resolves ytyp names)
        private static readonly Dictionary<YtypFile, string> ytypDisplay = new Dictionary<YtypFile, string>();
        private static readonly Dictionary<string, string> ytypPathByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static string PathOf(string ytypName)
        {
            string p;
            return ytypPathByName.TryGetValue(ytypName, out p) ? p : "";
        }

        private static string YtypPath(YtypFile ytyp)
        {
            string p;
            if (ytypDisplay.TryGetValue(ytyp, out p)) return p;      // from the scanned folder / archive
            return ytyp.RpfFileEntry?.Path ?? ytyp.Name ?? "";        // from the game files
        }

        // ytyp name without extension (no side effects)
        private static string BaseName(YtypFile ytyp)
        {
            if (ytyp == null) return null;
            var n = ytyp.RpfFileEntry?.NameLower;
            if (string.IsNullOrEmpty(n))
            {
                n = ytyp.RpfFileEntry?.Name?.ToLowerInvariant() ?? "";
            }
            if (n.EndsWith(".ytyp")) n = n.Substring(0, n.Length - 5);
            return n;
        }

        // where each ytyp comes from / lives (filled while the scan resolves ytyp names)
        private static readonly Dictionary<string, string> ytypKindByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> gameYtypPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static HashSet<YtypFile> curCustom = new HashSet<YtypFile>();
        private static HashSet<YtypFile> curLib = new HashSet<YtypFile>();
        private static string scanRoot = "";

        private static string KindOf(string name)
        {
            string k;
            return (name != null && ytypKindByName.TryGetValue(name, out k)) ? k : "game";
        }

        private static List<string> CopiesFor(string name)
        {
            var chosen = PathOf(name);
            var res = Library.CopiesOf(name, chosen, scanRoot);
            string gp;
            if (name != null && gameYtypPaths.TryGetValue(name, out gp) && !string.Equals(gp, chosen, StringComparison.OrdinalIgnoreCase))
                res.Insert(0, gp);
            return res.Take(50).ToList();
        }

        private static string YtypName(YtypFile ytyp)
        {
            var n = BaseName(ytyp);
            if (n == null) return null;
            if (!ytypPathByName.ContainsKey(n))
            {
                ytypPathByName[n] = YtypPath(ytyp);
                ytypKindByName[n] = curCustom.Contains(ytyp) ? "folder" : (curLib.Contains(ytyp) ? "library" : "game");
            }
            return n;
        }

        private static string HashName(uint hash)
        {
            var s = JenkIndex.TryGetString(hash);
            if (!string.IsNullOrEmpty(s)) return s;
            return "0x" + hash.ToString("X8");
        }

        private static string PropName(Archetype a)
        {
            if (a == null) return null;
            var h = a._BaseArchetypeDef.name;
            var s = JenkIndex.TryGetString(h.Hash);
            if (!string.IsNullOrEmpty(s)) return s;
            s = a.Name;
            if (!string.IsNullOrEmpty(s) && !s.All(char.IsDigit)) return s;
            return "0x" + h.Hex;
        }

        private static string Rel(string folder, string path)
        {
            try
            {
                if (path.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                    return path.Substring(folder.Length).TrimStart('\\', '/');
            }
            catch { }
            return path;
        }

        public static ScanResult Run(GameFileCache cache, string folder, bool useLibraryYtyps)
        {
            var sw = Stopwatch.StartNew();
            var res = new ScanResult { folder = folder };
            ytypDisplay.Clear();
            ytypPathByName.Clear();
            ytypKindByName.Clear();
            gameYtypPaths.Clear();
            scanRoot = folder;
            try
            {
                if (cache.YtypDict != null)
                {
                    foreach (var gy in cache.YtypDict.Values)
                    {
                        var gn = BaseName(gy);
                        if (!string.IsNullOrEmpty(gn) && !gameYtypPaths.ContainsKey(gn)) gameYtypPaths[gn] = gy.RpfFileEntry?.Path ?? gy.Name ?? "";
                    }
                }
            }
            catch { }

            bool singleRpf = !string.IsNullOrWhiteSpace(folder) && File.Exists(folder) &&
                             folder.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(folder) || (!singleRpf && !Directory.Exists(folder)))
                throw new Exception("Folder not found: " + folder);

            var files = singleRpf
                ? new List<string> { folder }
                : Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToList();

            // Add all file names from the folder (ydr/yft/ytd/...) to the hash dictionary,
            // so prop hashes can be turned into readable names
            foreach (var f in files)
            {
                try
                {
                    var fn = Path.GetFileName(f);
                    JenkIndex.Ensure(fn);
                    JenkIndex.Ensure(Path.GetFileNameWithoutExtension(fn));
                }
                catch { }
            }

            var ytypPaths = files.Where(f => f.EndsWith(".ytyp", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            var ymapPaths = files.Where(f => f.EndsWith(".ymap", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();

            var ytypSrcs = ytypPaths.Select(p => new Src { Display = Rel(folder, p), FullPath = p, Name = Path.GetFileName(p), Read = () => File.ReadAllBytes(p) }).ToList();
            var ymapSrcs = ymapPaths.Select(p => new Src { Display = Rel(folder, p), FullPath = p, Name = Path.GetFileName(p), Read = () => File.ReadAllBytes(p) }).ToList();

            var manifestSrcs = files.Where(f => string.Equals(Path.GetFileName(f), "_manifest.ymf", StringComparison.OrdinalIgnoreCase))
                .Select(p => new Src { Display = Rel(folder, p), FullPath = p, Name = Path.GetFileName(p), Read = () => File.ReadAllBytes(p) }).ToList();

            // DLC archives (dlc.rpf or any other .rpf): their ymap/ytyp files are checked like loose files
            foreach (var rpfPath in files.Where(f => f.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase)))
            {
                CollectRpf(folder, rpfPath, ytypSrcs, ymapSrcs, manifestSrcs, res.errors);
            }

            // existing _manifest.ymf files: the real number of ytyp listed in each itypDepArray
            var manImap = new Dictionary<uint, ManDep>();
            var manTyp = new Dictionary<uint, ManDep>();
            foreach (var msrc in manifestSrcs)
            {
                try
                {
                    var mdata = msrc.Read();
                    if (mdata == null) continue;
                    var ymf = new YmfFile();
                    var mentry = msrc.Entry ?? new RpfBinaryFileEntry { Name = msrc.Name, NameLower = msrc.Name.ToLowerInvariant() };
                    ymf.Load(mdata, mentry);
                    if (ymf.imapDependencies2 != null)
                    {
                        foreach (var mdep in ymf.imapDependencies2)
                        {
                            if (mdep == null || mdep.itypDepArray == null) continue;
                            uint mh = mdep.Dep.imapName;
                            if (!manImap.ContainsKey(mh)) manImap[mh] = new ManDep { Source = msrc.Display, Count = mdep.itypDepArray.Length, Items = mdep.itypDepArray.Select(x => x.Hash).ToList() };
                        }
                    }
                    if (ymf.itypDependencies2 != null)
                    {
                        foreach (var mdep in ymf.itypDependencies2)
                        {
                            if (mdep == null || mdep.itypDepArray == null) continue;
                            uint mh = mdep.Dep.itypName;
                            if (!manTyp.ContainsKey(mh)) manTyp[mh] = new ManDep { Source = msrc.Display, Count = mdep.itypDepArray.Length, Items = mdep.itypDepArray.Select(x => x.Hash).ToList() };
                        }
                    }
                }
                catch (Exception ex)
                {
                    res.errors.Add(msrc.Display + ": " + ex.Message);
                }
            }
            Func<Dictionary<uint, ManDep>, string, ManDep> findMan = (dict, nm) =>
            {
                ManDep found;
                return dict.TryGetValue(JenkHash.GenHash(nm), out found) ? found : null;
            };

            // 1) ytyp files from the folder -> registered as "project" archetypes (same as a project in the original editor)
            cache.ClearProjectArchetypes();
            var ytyps = new List<YtypFile>();
            var custom = new HashSet<YtypFile>();
            curCustom = custom;
            var libSet = new HashSet<YtypFile>();
            curLib = libSet;
            if (useLibraryYtyps)
            {
                // ytyp files from the libraries: only archetypes the game (or an earlier library) does not know yet are added.
                // The scanned files are added after this and override them.
                foreach (var ly in Library.GetParsed())
                {
                    if (Library.IsUnder(folder, ly.FullPath)) continue;
                    var arr = ly.Parsed.AllArchetypes;
                    if (arr == null) continue;
                    bool any = false;
                    foreach (var a in arr)
                    {
                        if (a == null || a.Hash == 0) continue;
                        if (cache.GetArchetype(a.Hash) != null) continue;
                        cache.AddProjectArchetype(a);
                        any = true;
                    }
                    if (any)
                    {
                        libSet.Add(ly.Parsed);
                        ytypDisplay[ly.Parsed] = ly.Display;
                    }
                }
            }
            foreach (var src in ytypSrcs)
            {
                try
                {
                    var data = src.Read();
                    if (data == null) throw new Exception("could not read the file");
                    var ytyp = new YtypFile();
                    if (src.Entry != null)
                    {
                        ytyp.Load(data, src.Entry);   // file inside an RPF archive
                    }
                    else
                    {
                        var fn = src.Name;
                        ytyp.RpfFileEntry = new RpfResourceFileEntry();
                        ytyp.RpfFileEntry.Name = fn;
                        ytyp.RpfFileEntry.NameLower = fn.ToLowerInvariant();
                        ytyp.FilePath = src.FullPath;
                        ytyp.Name = fn;
                        ytyp.Load(data);
                    }
                    if (ytyp.AllArchetypes != null)
                    {
                        foreach (var a in ytyp.AllArchetypes) cache.AddProjectArchetype(a);
                    }
                    ytypDisplay[ytyp] = src.Display;
                    ytyps.Add(ytyp);
                    custom.Add(ytyp);
                }
                catch (Exception ex)
                {
                    res.errors.Add(src.Display + ": " + ex.Message);
                }
            }
            res.ytypCount = ytyps.Count;

            // typdeps: ytyp that contains an interior -> ytyp files its props come from
            // (shared by all ymap files, same as in the original manifest generator)
            var typdeps = new Dictionary<string, DepSet>(StringComparer.OrdinalIgnoreCase);
            Func<string, DepSet> getTypDeps = (name) =>
            {
                DepSet ds;
                if (!typdeps.TryGetValue(name, out ds))
                {
                    ds = new DepSet();
                    typdeps[name] = ds;
                }
                return ds;
            };

            // 2) ymap files
            foreach (var src in ymapSrcs)
            {
                try
                {
                    var data = src.Read();
                    if (data == null) throw new Exception("could not read the file");
                    var fn = src.Name;
                    var ymap = new YmapFile();
                    if (src.Entry != null)
                    {
                        ymap.Load(data, src.Entry);   // file inside an RPF archive
                    }
                    else
                    {
                        ymap.RpfFileEntry = new RpfResourceFileEntry();
                        ymap.RpfFileEntry.Name = fn;
                        ymap.RpfFileEntry.NameLower = fn.ToLowerInvariant();
                        ymap.FilePath = src.FullPath;
                        ymap.Name = fn;
                        ymap.Load(data);
                    }
                    ymap.InitYmapEntityArchetypes(cache); // only after Load()

                    var ymapname = fn.ToLowerInvariant();
                    if (ymapname.EndsWith(".ymap")) ymapname = ymapname.Substring(0, ymapname.Length - 5);

                    var mapdeps = new DepSet();
                    bool ismlo = false;
                    int entCount = 0;

                    if (ymap.AllEntities != null)
                    {
                        foreach (var ent in ymap.AllEntities)
                        {
                            entCount++;
                            var arch = ent.Archetype;
                            var ytyp = arch?.Ytyp;
                            var ytypname = YtypName(ytyp);

                            if (arch == null)
                            {
                                uint ah = ent._CEntityDef.archetypeName;
                                mapdeps.Missing.Add(HashName(ah));
                            }
                            if (ytyp != null)
                            {
                                mapdeps.Add(ytypname, custom.Contains(ytyp), PropName(arch));
                            }

                            if (ent.IsMlo)
                            {
                                ismlo = true;
                                if ((ytyp != null) && (ent.MloInstance?.Entities != null))
                                {
                                    var td = getTypDeps(ytypname);
                                    td.Touch(ytypname, custom.Contains(ytyp));
                                    int instCount = 0;
                                    foreach (var ient in ent.MloInstance.Entities)
                                    {
                                        instCount++;
                                        var iarch = ient.Archetype;
                                        var iytyp = iarch?.Ytyp;
                                        var iytypname = YtypName(iytyp);
                                        if (iarch == null)
                                        {
                                            uint iah = ient._CEntityDef.archetypeName;
                                            td.Missing.Add(HashName(iah));
                                        }
                                        if ((iytyp != null) && (iytypname != ytypname))
                                        {
                                            td.Add(iytypname, custom.Contains(iytyp), PropName(iarch));
                                        }
                                    }
                                    var mloKey = PropName(arch) ?? "";
                                    int prevInst;
                                    td.InstEntities.TryGetValue(mloKey, out prevInst);
                                    if (instCount > prevInst) td.InstEntities[mloKey] = instCount;
                                }
                            }
                        }
                    }

                    if (ymap.GrassInstanceBatches != null)
                    {
                        foreach (var batch in ymap.GrassInstanceBatches)
                        {
                            var arch = batch.Archetype;
                            var ytyp = arch?.Ytyp;
                            var ytypname = YtypName(ytyp);
                            if (arch == null)
                            {
                                uint bah = batch.Batch.archetypeName;
                                mapdeps.Missing.Add(HashName(bah));
                            }
                            if (ytyp != null)
                            {
                                mapdeps.Add(ytypname, custom.Contains(ytyp), PropName(arch));
                            }
                        }
                    }

                    var ydeps = mapdeps.ToList();
                    var man = findMan(manImap, ymapname);
                    List<string> notIn = null, unused = null;
                    if (man != null) CompareManifest(man, ydeps, out notIn, out unused);

                    res.ymaps.Add(new YmapInfo
                    {
                        name = ymapname,
                        file = src.Display,
                        manifestCount = man?.Count ?? -1,
                        manifestPath = man?.Source,
                        notInManifest = notIn,
                        unusedInManifest = unused,
                        isMlo = ismlo,
                        entities = entCount,
                        deps = ydeps,
                        missing = mapdeps.Missing.ToList()
                    });
                }
                catch (Exception ex)
                {
                    res.errors.Add(src.Display + ": " + ex.Message);
                }
            }
            res.ymapCount = res.ymaps.Count;

            // 3) MLO archetypes from the folder's ytyp files (entities + entity sets)
            foreach (var ytyp in ytyps)
            {
                if (ytyp.AllArchetypes == null) continue;
                var ytypname = YtypName(ytyp);
                foreach (var archm in ytyp.AllArchetypes)
                {
                    var mloa = archm as MloArchetype;
                    if (mloa == null) continue;

                    res.interiorNames.Add(PropName(mloa));
                    var td = getTypDeps(ytypname);
                    td.Touch(ytypname, true);

                    Action<uint> addByHash = (ah) =>
                    {
                        td.DefEntities++;
                        var arch = cache.GetArchetype(ah);
                        var iytyp = arch?.Ytyp;
                        var iytypname = YtypName(iytyp);
                        if (arch == null) td.Missing.Add(HashName(ah));
                        if ((iytyp != null) && (iytypname != ytypname))
                        {
                            td.Add(iytypname, custom.Contains(iytyp), PropName(arch));
                        }
                    };

                    if (mloa.entities != null)
                    {
                        foreach (var ent in mloa.entities)
                        {
                            uint ah = ent._Data.archetypeName;
                            addByHash(ah);
                        }
                    }
                    if (mloa.entitySets != null)
                    {
                        foreach (var entset in mloa.entitySets)
                        {
                            if (entset.Entities == null) continue;
                            foreach (var ent in entset.Entities)
                            {
                                uint ah = ent._Data.archetypeName;
                                addByHash(ah);
                            }
                        }
                    }
                }
            }

            foreach (var kvp in typdeps.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            {
                // the interior's own ytyp is not listed among its dependencies (same as the manifest: iytypname != ytypname)
                var deps = kvp.Value.ToList().Where(d => !string.Equals(d.ytyp, kvp.Key, StringComparison.OrdinalIgnoreCase)).ToList();
                var iman = findMan(manTyp, kvp.Key);
                List<string> inNot = null, inUnused = null;
                if (iman != null) CompareManifest(iman, deps, out inNot, out inUnused);

                res.interiors.Add(new InteriorInfo
                {
                    ytyp = kvp.Key,
                    manifestCount = iman?.Count ?? -1,
                    manifestPath = iman?.Source,
                    notInManifest = inNot,
                    unusedInManifest = inUnused,
                    entities = kvp.Value.TotalEntities,
                    deps = deps,
                    missing = kvp.Value.Missing.ToList()
                });
            }

            res.ymaps = res.ymaps.OrderBy(y => y.name, StringComparer.OrdinalIgnoreCase).ToList();
            res.interiorNames = res.interiorNames.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            res.seconds = Math.Round(sw.Elapsed.TotalSeconds, 2);
            return res;
        }
    }
}
