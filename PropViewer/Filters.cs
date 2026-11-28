using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PropViewer
{
    public class FilterDef
    {
        public string id;
        public string kind;          // "ytyp" = decides about a whole ytyp, "prop" = matches prop (archetype) names
        public string target = "name"; // ytyp filters only: "name" = ytyp name, "archive" = any folder / archive name in the ytyp path
        public string label;
        public string pattern;       // wildcards (*), several patterns separated by ;
        public bool defaultOn;
        public int bit;              // prop filters only: bit in the mask
    }

    internal static class Filters
    {
        public static readonly List<FilterDef> All = new List<FilterDef>
        {
            new FilterDef { id = "ytyp_strm",     kind = "ytyp", label = "Streamed map sections", pattern = "*_strm",      defaultOn = true },
            new FilterDef { id = "ytyp_metadata", kind = "ytyp", label = "Map metadata",          pattern = "*_metadata*",  defaultOn = true },
            new FilterDef { id = "ytyp_metadata_rpf", kind = "ytyp", target = "archive", label = "Metadata archives", pattern = "*_metadata.rpf", defaultOn = true },
            new FilterDef { id = "prop_lod",      kind = "prop", label = "LOD models",            pattern = "*_lod;*_lod_*;*_slod*", defaultOn = true },
            new FilterDef { id = "prop_hash",     kind = "prop", label = "Unresolved names",      pattern = "0x*",          defaultOn = false },
        };

        static readonly Dictionary<string, List<Regex>> Matchers = new Dictionary<string, List<Regex>>();

        static Filters()
        {
            int bit = 0;
            foreach (var f in All)
            {
                if (f.kind == "prop") f.bit = bit++;
                Matchers[f.id] = f.pattern.Split(';')
                    .Select(p => new Regex("^" + Regex.Escape(p.Trim()).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase | RegexOptions.Compiled))
                    .ToList();
            }
        }

        public static bool Matches(FilterDef f, string name)
        {
            return Matchers[f.id].Any(r => r.IsMatch(name));
        }

        // bit mask of all prop filters that match this prop name
        public static int PropMask(string name)
        {
            int m = 0;
            foreach (var f in All)
                if (f.kind == "prop" && Matches(f, name)) m |= 1 << f.bit;
            return m;
        }

        public static int MaskFor(IEnumerable<string> ids)
        {
            int m = 0;
            foreach (var id in ids)
            {
                var f = All.FirstOrDefault(x => x.kind == "prop" && string.Equals(x.id, id, StringComparison.OrdinalIgnoreCase));
                if (f != null) m |= 1 << f.bit;
            }
            return m;
        }
    }
}
