using CodeWalker.GameFiles;
using CodeWalker.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PropViewer
{
    internal class ExportResult
    {
        public string Folder;
        public string XmlPath;
        public string MainPath;     // the file that was written: the xml or the original model file
        public int Textures;
        public List<string> Missing = new List<string>();
    }

    /// <summary>Exports a prop as xml or as its original game file; textures are always written as .dds.</summary>
    internal static class Exporter
    {
        static string Safe(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }

        // Finds the one model file of a prop (ydr / yft / ydd), from the game archives or custom content.
        static bool TryGetModelFile(GameFileCache cache, PropItem p, out string fileName, out byte[] data,
                                    out CustomFile custom, out RpfFileEntry entry, out string error)
        {
            fileName = null; data = null; custom = null; entry = null; error = null;
            bool yddKind = p.HiddenKind == HiddenKind.Ydd;

            if (p.Custom != null)
            {
                custom = p.Custom;
                fileName = custom.Name;
                data = custom.Read();
            }
            else if (yddKind)
            {
                uint key = (p.Arch != null && p.Arch.DrawableDict.Hash != 0) ? p.Arch.DrawableDict.Hash : p.FileHash;
                if (key == 0 || !Library.CustomYdd.TryGetValue(key, out custom))
                {
                    custom = null;
                    uint nameHash = p.Arch != null ? p.Arch._BaseArchetypeDef.name.Hash : 0;
                    if (nameHash != 0) Library.CustomYdd.TryGetValue(nameHash, out custom);
                }
                if (custom != null)
                {
                    fileName = custom.Name;
                    data = custom.Read();
                }
                else if (!cache.YddDict.TryGetValue(key, out entry))
                {
                    error = "The ydd file was not found in the archives.";
                    return false;
                }
            }
            else
            {
                var dict = p.Fragment ? cache.YftDict : cache.YdrDict;
                if (!dict.TryGetValue(p.FileHash, out entry))
                {
                    error = "The model file was not found in the archives.";
                    return false;
                }
            }

            if (entry != null)
            {
                fileName = entry.Name;
                data = entry.File.ExtractFile(entry);
            }
            if (data == null)
            {
                error = "Could not extract the file.";
                return false;
            }
            return true;
        }

        static T ParseFile<T>(byte[] data, CustomFile custom, RpfFileEntry entry, uint version) where T : GameFile, PackedFile, new()
        {
            try
            {
                if (custom != null && custom.Entry == null)
                {
                    var f = new T();
                    RpfFile.LoadResourceFile(f, data, version);
                    return f;
                }
                return RpfFile.GetFile<T>(custom != null ? custom.Entry : entry, data);
            }
            catch { return null; }
        }

        static void CollectDrawables(PropItem p, byte[] data, CustomFile custom, RpfFileEntry entry, List<DrawableBase> drawables)
        {
            if (p.HiddenKind == HiddenKind.Ydd)
            {
                var ydd = ParseFile<YddFile>(data, custom, entry, 165);
                if (ydd != null && ydd.Drawables != null)
                    foreach (var d in ydd.Drawables) if (d != null) drawables.Add(d);
            }
            else if (!p.Fragment)
            {
                var ydr = ParseFile<YdrFile>(data, custom, entry, 165);
                if (ydr != null && ydr.Drawable != null) drawables.Add(ydr.Drawable);
            }
            else
            {
                var yft = ParseFile<YftFile>(data, custom, entry, 162);
                if (yft != null && yft.Fragment != null) drawables.Add(yft.Fragment.Drawable);
            }
        }

        public static ExportResult Export(GameFileCache cache, PropItem p, string baseFolder, bool withTextures, bool subfolder)
        {
            string fileName, error;
            byte[] data;
            CustomFile custom;
            RpfFileEntry entry;
            if (!TryGetModelFile(cache, p, out fileName, out data, out custom, out entry, out error))
                throw new Exception(error);

            string xml;
            if (p.HiddenKind == HiddenKind.Ydd)
            {
                var ydd = ParseFile<YddFile>(data, custom, entry, 165);
                if (ydd == null || ydd.Drawables == null) throw new Exception("Could not read the drawable dictionary.");
                xml = YddXml.GetXml(ydd, "");
            }
            else if (!p.Fragment)
            {
                var ydr = ParseFile<YdrFile>(data, custom, entry, 165);
                if (ydr == null || ydr.Drawable == null) throw new Exception("Could not read the drawable.");
                xml = YdrXml.GetXml(ydr, "");
            }
            else
            {
                var yft = ParseFile<YftFile>(data, custom, entry, 162);
                if (yft == null || yft.Fragment == null) throw new Exception("Could not read the fragment.");
                xml = YftXml.GetXml(yft, "");
            }

            string dir = subfolder ? Path.Combine(baseFolder, Safe(p.Name)) : baseFolder;
            Directory.CreateDirectory(dir);

            var res = new ExportResult { Folder = dir, XmlPath = Path.Combine(dir, Safe(fileName) + ".xml") };
            res.MainPath = res.XmlPath;
            File.WriteAllText(res.XmlPath, xml, new UTF8Encoding(false));

            if (withTextures)
            {
                var drawables = new List<DrawableBase>();
                CollectDrawables(p, data, custom, entry, drawables);
                ExportTextures(cache, p, drawables, dir, res);
            }
            return res;
        }

        // Produces a standalone resource file (with the RSC7 header) from the bytes of a model in an archive.
        static byte[] BuildResourceFile(PropItem p, byte[] data, CustomFile custom, RpfFileEntry entry)
        {
            GameFile file = null;
            if (p.HiddenKind == HiddenKind.Ydd) file = ParseFile<YddFile>(data, custom, entry, 165);
            else if (!p.Fragment) file = ParseFile<YdrFile>(data, custom, entry, 165);
            else file = ParseFile<YftFile>(data, custom, entry, 162);
            if (file == null) throw new Exception("Could not read the model file.");

            try
            {
                var ydr = file as YdrFile; if (ydr != null) return ydr.Save();
                var yft = file as YftFile; if (yft != null) return yft.Save();
                var ydd = file as YddFile; if (ydd != null) return ydd.Save();
            }
            catch (Exception ex) { throw new Exception("Could not build the game file: " + ex.Message); }
            return null;
        }

        // The same export, but the model is written as a valid game resource file instead of xml.
        public static ExportResult ExportRaw(GameFileCache cache, PropItem p, string baseFolder, bool withTextures, bool subfolder)
        {
            string fileName, error;
            byte[] data;
            CustomFile custom;
            RpfFileEntry entry;
            if (!TryGetModelFile(cache, p, out fileName, out data, out custom, out entry, out error))
                throw new Exception(error);

            string dir = subfolder ? Path.Combine(baseFolder, Safe(p.Name)) : baseFolder;
            Directory.CreateDirectory(dir);

            // A loose custom file is already a standalone resource; data from an .rpf/archive needs
            // the RSC7 header rebuilt, otherwise tools reject the file.
            byte[] output = (custom != null && custom.Entry == null) ? data : BuildResourceFile(p, data, custom, entry);
            if (output == null || output.Length == 0) throw new Exception("Could not create the game file.");

            var res = new ExportResult { Folder = dir, XmlPath = Path.Combine(dir, Safe(fileName)) };
            res.MainPath = res.XmlPath;
            File.WriteAllBytes(res.MainPath, output);

            if (withTextures)
            {
                var drawables = new List<DrawableBase>();
                CollectDrawables(p, data, custom, entry, drawables);
                ExportTextures(cache, p, drawables, dir, res);
            }
            return res;
        }

        // ------------------------------------------------------------------
        //  textures
        // ------------------------------------------------------------------

        static YtdFile LoadYtd(GameFileCache cache, RpfFileEntry entry)
        {
            try
            {
                var data = entry.File.ExtractFile(entry);
                return data == null ? null : RpfFile.GetFile<YtdFile>(entry, data);
            }
            catch { return null; }
        }

        static void ExportTextures(GameFileCache cache, PropItem p, List<DrawableBase> drawables, string dir, ExportResult res)
        {
            // 1. the textures the shaders of the model refer to
            var wanted = new Dictionary<uint, string>();
            var embedded = new List<TextureDictionary>();
            foreach (var d in drawables)
            {
                var sg = d != null ? d.ShaderGroup : null;
                if (sg == null) continue;
                if (sg.TextureDictionary != null) embedded.Add(sg.TextureDictionary);

                var shaders = sg.Shaders != null ? sg.Shaders.data_items : null;
                if (shaders == null) continue;
                foreach (var sh in shaders)
                {
                    var prms = (sh != null && sh.ParametersList != null) ? sh.ParametersList.Parameters : null;
                    if (prms == null) continue;
                    foreach (var prm in prms)
                    {
                        var tb = prm != null ? prm.Data as TextureBase : null;
                        if (tb == null) continue;
                        uint h = tb.NameHash != 0 ? tb.NameHash : JenkHash.GenHash((tb.Name ?? "").ToLowerInvariant());
                        string n = tb.Name;
                        if (string.IsNullOrEmpty(n))
                        {
                            var s = JenkIndex.TryGetString(h);
                            n = string.IsNullOrEmpty(s) ? "0x" + h.ToString("X8") : s;
                        }
                        wanted[h] = n;
                    }
                }
            }

            // 2. where the textures can be: embedded, custom ytd, the ytd of the archetype with its parents, any ytd
            TextureDictionary custom = null;
            if (p.Txd != null)
            {
                try
                {
                    var t = p.Txd.Load<YtdFile>(13);
                    if (t != null) custom = t.TextureDict;
                }
                catch { }
            }

            var starts = new List<uint>();
            if (p.Arch != null && p.Arch._BaseArchetypeDef.textureDictionary.Hash != 0) starts.Add(p.Arch._BaseArchetypeDef.textureDictionary.Hash);
            starts.Add(p.FileHash);

            var loaded = new Dictionary<uint, YtdFile>();
            Func<uint, YtdFile> ytdByHash = h =>
            {
                YtdFile y;
                if (loaded.TryGetValue(h, out y)) return y;
                RpfFileEntry e;
                y = cache.YtdDict.TryGetValue(h, out e) ? LoadYtd(cache, e) : null;
                loaded[h] = y;
                return y;
            };

            foreach (var kv in wanted)
            {
                Texture tex = null;

                foreach (var td in embedded)
                {
                    tex = td.Lookup(kv.Key);
                    if (tex != null) break;
                }
                if (tex == null && custom != null) tex = custom.Lookup(kv.Key);

                for (int s = 0; s < starts.Count && tex == null; s++)
                {
                    uint cur = starts[s];
                    for (int guard = 0; guard < 12 && cur != 0 && tex == null; guard++)
                    {
                        var y = ytdByHash(cur);
                        if (y != null && y.TextureDict != null) tex = y.TextureDict.Lookup(kv.Key);
                        cur = cache.TryGetParentYtdHash(cur);
                    }
                }

                if (tex == null)
                {
                    var g = cache.TryGetTextureDictForTexture(kv.Key);   // any ytd that has a texture with this name
                    if (g != null && g.RpfFileEntry != null)
                    {
                        var y = LoadYtd(cache, g.RpfFileEntry);
                        if (y != null && y.TextureDict != null) tex = y.TextureDict.Lookup(kv.Key);
                    }
                }

                if (tex == null) { res.Missing.Add(kv.Value); continue; }

                try
                {
                    var dds = DDSIO.GetDDSFile(tex);
                    if (dds == null) { res.Missing.Add(kv.Value); continue; }
                    File.WriteAllBytes(Path.Combine(dir, Safe(kv.Value) + ".dds"), dds);
                    res.Textures++;
                }
                catch { res.Missing.Add(kv.Value); }
            }
        }
    }
}
