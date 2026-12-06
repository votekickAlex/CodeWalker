using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PropViewer
{
    public class FilterDef
    {
        public string id;
        public string kind;          // "normal" = normal ytyp props, "ytyp" = whole ytyp group,
                                     // "prop" = prop names, "special" = hidden archetype kind
        public string target = "name"; // ytyp filters: "name" or "archive"
        public string label;
        public string pattern;       // wildcards (*), several patterns separated by ;
        public bool defaultOn;
        public bool noButton;        // used by matching only, merged into another button
        public int bit;              // prop filters only
    }

    internal static class Filters
    {
        // Order here is also the order of the buttons in the filter bar.
        public static readonly List<FilterDef> All = new List<FilterDef>
        {
            new FilterDef { id = "show_ytyp",     kind = "normal",   label = "YTYP",          pattern = "",              defaultOn = true },
            new FilterDef { id = "show_strm",     kind = "ytyp",     label = "Streamed map",  pattern = "*_strm",        defaultOn = false, noButton = true },
            new FilterDef { id = "show_map",      kind = "ytyp",     label = "Map",           pattern = "*_metadata*",   defaultOn = false },
            new FilterDef { id = "show_meta",     kind = "ytyp",     target = "archive", label = "Metadata", pattern = "*_metadata.rpf", defaultOn = false, noButton = true },
            new FilterDef { id = "show_lod",      kind = "prop",     label = "LOD",           pattern = "*_lod;*_lod_*;*_slod*", defaultOn = false, noButton = true },
            new FilterDef { id = "show_mlo",      kind = "special",  label = "MLO",           pattern = "",              defaultOn = false },
            new FilterDef { id = "show_ydd",      kind = "special",  label = "YDD",           pattern = "",              defaultOn = false },
            new FilterDef { id = "show_peds",     kind = "special",  label = "Peds",           pattern = "",              defaultOn = false },
            new FilterDef { id = "show_models",   kind = "special",  label = "Models",        pattern = "",              defaultOn = false },
            new FilterDef { id = "show_hash",     kind = "prop",     label = "Unresolved",    pattern = "0x*",           defaultOn = false },
        };

        static readonly Dictionary<string, List<Regex>> Matchers = new Dictionary<string, List<Regex>>();

        static Filters()
        {
            int bit = 0;
            foreach (var f in All)
            {
                if (f.kind == "prop") f.bit = bit++;
                if (f.kind == "normal" || f.kind == "special") continue;
                Matchers[f.id] = f.pattern.Split(';')
                    .Select(p => new Regex("^" + Regex.Escape(p.Trim()).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase | RegexOptions.Compiled))
                    .ToList();
            }
        }

        public static FilterDef Find(string id)
        {
            return All.FirstOrDefault(f => string.Equals(f.id, id, StringComparison.OrdinalIgnoreCase));
        }

        public static bool Matches(FilterDef f, string name)
        {
            List<Regex> regexes;
            return Matchers.TryGetValue(f.id, out regexes) && regexes.Any(r => r.IsMatch(name ?? ""));
        }

        // bit mask of all prop filters that match this prop name (kept for the prop data model)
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
                var f = Find(id);
                if (f != null && f.kind == "prop") m |= 1 << f.bit;
            }
            return m;
        }
    }
}
