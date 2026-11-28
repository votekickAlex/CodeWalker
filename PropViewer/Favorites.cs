using System;
using System.Collections.Generic;
using System.Linq;

namespace PropViewer
{
    /// <summary>Favorite categories (ytyp) and favorite archetypes, remembered in settings.json.</summary>
    internal static class Favorites
    {
        static HashSet<string> cats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static HashSet<string> props = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static void Load()
        {
            cats = new HashSet<string>(Program.Settings.favCategories ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            props = new HashSet<string>(Program.Settings.favProps ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
        }

        // game and custom content keep separate favorites even when a name repeats
        static string CatKey(Category c)
        {
            return (c.Custom ? "c:" : "g:") + c.Name;
        }

        static string PropKey(PropItem p)
        {
            bool custom = p.Source != null && p.Source.StartsWith("custom", StringComparison.Ordinal);
            return (custom ? "c:" : "g:") + p.Ytyp + "|" + p.Name;
        }

        public static bool IsCat(Category c)
        {
            return c != null && cats.Contains(CatKey(c));
        }

        public static bool IsProp(PropItem p)
        {
            return p != null && props.Contains(PropKey(p));
        }

        public static bool ToggleCat(Category c)
        {
            var k = CatKey(c);
            if (!cats.Remove(k)) cats.Add(k);
            Save();
            return cats.Contains(k);
        }

        public static bool ToggleProp(PropItem p)
        {
            var k = PropKey(p);
            if (!props.Remove(k)) props.Add(k);
            Save();
            return props.Contains(k);
        }

        static void Save()
        {
            Program.Settings.favCategories = cats.ToList();
            Program.Settings.favProps = props.ToList();
            Program.SaveSettings();
        }
    }
}
