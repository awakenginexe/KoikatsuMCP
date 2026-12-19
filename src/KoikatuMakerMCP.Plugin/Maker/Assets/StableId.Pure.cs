using System.Globalization;

namespace KoikatuMakerMCP.Maker.Assets
{
    public enum StableKind
    {
        Invalid,
        /// <summary>"vanilla:12" - a list id of the base game (ids below Sideloader's 100000000).</summary>
        Vanilla,
        /// <summary>"some.mod.guid:7" - slot 7 of the CSV of the zipmod with that manifest GUID.</summary>
        Mod,
        /// <summary>"runtime:100000123" - a runtime list id; only valid in the launch that produced it.</summary>
        Runtime,
        /// <summary>"12" or 12 - a bare number, taken as the runtime list id.</summary>
        Numeric
    }

    /// <summary>
    /// Parsed form of an asset id string. The category is NOT part of the string: the same "guid:slot" or "vanilla:n"
    /// can exist in several categories, so every command that takes an id also takes (or implies) a category.
    /// The GUID is split at the LAST ':' and compared case-sensitively (Sideloader keys are case-sensitive).
    /// </summary>
    public struct StableId
    {
        public StableKind Kind;
        public string Guid;
        public int Slot;

        public const string VanillaPrefix = "vanilla";
        public const string RuntimePrefix = "runtime";

        public static string Format(string guid, int slot)
        {
            return (string.IsNullOrEmpty(guid) ? VanillaPrefix : guid) + ":" + slot.ToString(CultureInfo.InvariantCulture);
        }

        public static string FormatRuntime(int runtimeId)
        {
            return RuntimePrefix + ":" + runtimeId.ToString(CultureInfo.InvariantCulture);
        }

        public static StableId Parse(string text)
        {
            StableId r = new StableId();
            if (text == null) return r;
            string s = text.Trim();
            if (s.Length == 0) return r;

            int n;
            if (TryNonNegative(s, out n)) { r.Kind = StableKind.Numeric; r.Slot = n; return r; }

            int colon = s.LastIndexOf(':');
            if (colon <= 0 || colon == s.Length - 1) return r;
            string guid = s.Substring(0, colon).Trim();
            if (guid.Length == 0 || !TryNonNegative(s.Substring(colon + 1).Trim(), out n)) return r;

            r.Slot = n;
            if (guid == VanillaPrefix) { r.Kind = StableKind.Vanilla; return r; }
            if (guid == RuntimePrefix) { r.Kind = StableKind.Runtime; return r; }
            r.Kind = StableKind.Mod;
            r.Guid = guid;
            return r;
        }

        private static bool TryNonNegative(string s, out int n)
        {
            return int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n);
        }

        public bool IsValid { get { return Kind != StableKind.Invalid; } }

        public override string ToString()
        {
            switch (Kind)
            {
                case StableKind.Vanilla: return Format(null, Slot);
                case StableKind.Mod: return Format(Guid, Slot);
                case StableKind.Runtime: return FormatRuntime(Slot);
                case StableKind.Numeric: return Slot.ToString(CultureInfo.InvariantCulture);
                default: return "";
            }
        }
    }
}
