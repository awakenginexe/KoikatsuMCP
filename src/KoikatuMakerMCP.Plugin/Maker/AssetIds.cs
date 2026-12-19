using KoikatuMakerMCP.Core;
using KoikatuMakerMCP.Maker.Assets;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>
    /// Stable asset identity. Zipmod items get new runtime list ids on every game launch (Sideloader), so anything the AI
    /// stores or compares must use the stable form.
    ///
    /// Format (category is NOT part of the string; every command that takes an id also takes or implies a category):
    ///   "&lt;guid&gt;:&lt;slot&gt;"   zipmod item; guid is the manifest GUID (case-sensitive, split at the last colon), slot the id in the mod's list CSV.
    ///   "vanilla:&lt;id&gt;"      base game item (list id below 100000000 that Sideloader does not manage).
    ///   "runtime:&lt;id&gt;"      a list id valid only in the current launch (fallback when an item cannot be mapped).
    ///   "&lt;id&gt;" or a number  taken as the runtime list id.
    /// Lookups go through Sideloader's UniversalAutoResolver (reflection). Unit-tested parsing lives in Assets/StableId.Pure.cs.
    /// </summary>
    internal static class AssetIds
    {
        /// <summary>Accepts a runtime id (number or numeric string) or a stable id string; returns the runtime list id for <paramref name="category"/> (ChaListDefine.CategoryNo).</summary>
        public static int Resolve(int category, object idOrStable)
        {
            string text = idOrStable as string;
            if (text == null) return CommandContext.ToInt("asset id", idOrStable);
            StableId id = StableId.Parse(text);
            switch (id.Kind)
            {
                case StableKind.Numeric:
                case StableKind.Runtime:
                case StableKind.Vanilla:
                    return id.Slot;
                case StableKind.Mod:
                    {
                        if (!SideloaderBridge.Available)
                            throw new CommandException(ErrorCodes.Unsupported, "Sideloader is not available, so mod item ids cannot be resolved: \"" + CardDeps.Printable(text, 80) + "\".",
                                "Use a vanilla:<id> or a numeric runtime id.");
                        int rid = SideloaderBridge.Forward(category, id.Guid, id.Slot);
                        if (rid < 0)
                            throw new CommandException(ErrorCodes.NotFound,
                                "No installed mod item \"" + CardDeps.Printable(text, 80) + "\" in category " + AssetCategories.NameOf(category) + ".",
                                SideloaderBridge.IsInstalled(id.Guid)
                                    ? "The mod is installed but has no such slot in this category. Search the category again."
                                    : "Mod \"" + CardDeps.Printable(id.Guid, 80) + "\" is not installed (or needs a game restart after adding it).");
                        return rid;
                    }
            }
            throw new CommandException(ErrorCodes.BadArgs, "Unrecognised asset id \"" + CardDeps.Printable(text, 80) + "\".",
                "Use \"<mod guid>:<slot>\", \"vanilla:<id>\" or a number; take ids from asset_search.");
        }

        /// <summary>Stable id string for a runtime id, e.g. "vanilla:12" or "some.mod.guid:7".</summary>
        public static string Stable(int category, int runtimeId)
        {
            SideloaderBridge.Resolved r = SideloaderBridge.Reverse(category, runtimeId);
            if (r != null && !string.IsNullOrEmpty(r.Guid) && r.Slot >= 0) return StableId.Format(r.Guid, r.Slot);
            ChaListControl lc = Manager.Character.Instance != null ? Manager.Character.Instance.chaListCtrl : null;
            bool exists = lc != null && lc.GetListInfo((ChaListDefine.CategoryNo)category, runtimeId) != null;
            return exists && runtimeId < 100000000 ? StableId.Format(null, runtimeId) : StableId.FormatRuntime(runtimeId);
        }
    }
}
