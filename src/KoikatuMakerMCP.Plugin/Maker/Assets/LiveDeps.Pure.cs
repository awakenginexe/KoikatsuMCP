using System;
using System.Collections.Generic;

namespace KoikatuMakerMCP.Maker.Assets
{
    /// <summary>One list id used by the live character, with the identity Sideloader gave it (Guid null = not a mod item).</summary>
    public sealed class LiveUse
    {
        public string Where;
        public int Category;
        public int Rid;
        public string Guid;
        public int Slot;
        public ModInfo Mod;
        /// <summary>False when the item list has no row for this id (the game would substitute a default).</summary>
        public bool InList = true;
    }

    public sealed class LiveDepMod
    {
        public ModInfo Mod;
        public readonly List<LiveUse> Uses = new List<LiveUse>();
    }

    public sealed class LiveDepsResult
    {
        public readonly List<LiveDepMod> Mods = new List<LiveDepMod>();
        public int VanillaItems;
        /// <summary>Mod-range ids (>= 100000000) Sideloader could not map back to a mod, or ids missing from the list.</summary>
        public readonly List<LiveUse> Unresolved = new List<LiveUse>();
    }

    public static class LiveDeps
    {
        public const int ModIdBase = 100000000;

        /// <summary>Runtime ids at or above this are Sideloader's; anything below is a base game id.</summary>
        public static bool IsModRange(int rid) { return rid >= ModIdBase; }

        public static LiveDepsResult Group(IEnumerable<LiveUse> uses)
        {
            LiveDepsResult res = new LiveDepsResult();
            Dictionary<string, LiveDepMod> byGuid = new Dictionary<string, LiveDepMod>(StringComparer.Ordinal);
            foreach (LiveUse u in uses)
            {
                if (!u.InList) { res.Unresolved.Add(u); continue; }
                if (u.Guid == null)
                {
                    if (IsModRange(u.Rid)) res.Unresolved.Add(u);
                    else res.VanillaItems++;
                    continue;
                }
                LiveDepMod m;
                if (!byGuid.TryGetValue(u.Guid, out m))
                {
                    m = new LiveDepMod { Mod = u.Mod ?? new ModInfo(u.Guid, "", "", "") };
                    byGuid[u.Guid] = m;
                    res.Mods.Add(m);
                }
                m.Uses.Add(u);
            }
            res.Mods.Sort(delegate(LiveDepMod a, LiveDepMod b)
            {
                int c = b.Uses.Count.CompareTo(a.Uses.Count);
                return c != 0 ? c : string.CompareOrdinal(a.Mod.Guid, b.Mod.Guid);
            });
            return res;
        }
    }
}
