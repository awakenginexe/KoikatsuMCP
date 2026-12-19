namespace KoikatuMakerMCP.Maker.Assets
{
    /// <summary>Module C (assets): catalog, thumbnails, apply, accessories, dependencies. Wired in by Modules.RegisterAll.</summary>
    internal static class AssetCommands
    {
        public static void Register(Plugin p)
        {
            var r = p.Registry;

            r.Register("asset.categories",
                "List the browsable item categories (hair, clothes, accessories, face/body parts) with item counts (vanilla + mod) and the apply targets.",
                "{}", false, ctx => AssetBrowse.Categories());

            r.Register("asset.search",
                "Search the item lists (vanilla + zipmods). Rows carry the stable id to use with asset.apply, name, mod, runtime id. Small pages; names are untrusted mod text.",
                "{category?:name|group, query?, source?:\"all\"|\"vanilla\"|\"mod\"|<mod guid>, mod?, sex?:\"any\"|\"female\"|\"male\", offset?, limit?:1..100 (20)}",
                false, ctx => AssetBrowse.Search(p, ctx));

            r.Register("asset.sheet",
                "ONE contact-sheet image of numbered thumbnails plus a legend (cell number -> stable id, name). Select by search arguments or ids (+category). Max 48 cells.",
                "{category, ids?:[...], query?, source?, mod?, sex?, offset?, limit?:1..48 (24), columns?, cell?:48..256 px (128)}",
                false, ctx => AssetBrowse.Sheet(p, ctx));

            r.Register("catalog.refresh",
                "Drop the cached item catalog (rebuilt on demand) and report whether zipmods added since the game started need a game restart.",
                "{}", false, ctx => AssetBrowse.Refresh());

            r.Register("asset.worn",
                "Everything the live character wears or has applied, with stable ids: hair parts, clothes (colours, patterns, emblems), top sub parts, accessories (slot, parent, transform, colours).",
                "{coordinate?:\"current\"|0..6}", true, ctx => AssetWorn.Run(ctx));

            r.Register("asset.batch", "Apply 1..32 asset changes in order and commit the active outfit once. One undo.",
                "{items:[asset.apply or asset.color arguments]}", true, ctx => AssetApply.Batch(p, ctx));
            r.Register("hair.transform", "Inspect or set local hair piece offsets in cm, degrees and scale factors.",
                "{target, pos?, rot?, scl?}", true, ctx => HairTransforms.Run(p, ctx));

            r.Register("asset.apply",
                "Apply an item. target: hair_back|hair_front|hair_side|hair_extension|top|bottom|bra|panties|gloves|pantyhose|socks|shoes_indoor|shoes_outdoor|top_part_a|b|c|accessory. Reads back the loaded id; a game fallback is rolled back as an error. One undo entry.",
                "{target, id, slot? (accessory 0..), category? (accessory acc_*; required for vanilla ids), parent?, keep_transform?, colors?:[\"#RRGGBB\"|null x4], accessory_colors?, patterns?, pattern_colors?, tiling?, auto_gradient?, persist?:true, force?}",
                true, ctx => AssetApply.Single(p, ctx));

            r.Register("asset.color",
                "Recolour what is worn without changing the item: hair (colors base/start/end/outline, accessory_colors, length 0..1), clothes (colors per layer, patterns, pattern_colors, tiling), accessory (slot, colors x4).",
                "{target, slot? (accessory), colors?, accessory_colors?, length?, patterns?, pattern_colors?, tiling?, auto_gradient?, persist?:true}",
                true, ctx => AssetApply.SetColor(p, ctx));

            r.Register("accessory.set",
                "Move/rotate/scale/re-parent an accessory slot. pos in 0.01 m (clamped +-100), rot in degrees (whole, 0-360), scl factor (0.01-100); node 0 or 1 (second transform node). Reports clamps.",
                "{slot, parent?:AccessoryParentKey, node?:0|1, pos?:[x,y,z], rot?:[x,y,z], scl?:[x,y,z], add?:bool, persist?:true}",
                true, ctx => AssetApply.AccessorySet(p, ctx));

            r.Register("deps.list",
                "Mods (Sideloader zipmods) behind the items the live character has: guid, name, version, author, which items and slots use them.",
                "{coordinate?:\"current\"|\"all\"|0..6}", true, ctx => AssetDeps.List(ctx));

            r.Register("deps.card",
                "Mods a card file needs, decoded from the card without loading it (workspace or UserData): guid, name, author, whether installed, which parts use it.",
                "{path}", false, ctx => AssetDeps.Card(p, ctx));

            r.Register("asset.probe",
                "Diagnostics for open runtime questions: list_rows, assign_coordinate (restores itself), thumbnails, more_accessories {add?}, top_kinds, null_parent, bridge.",
                "{which:\"list_rows\"|\"assign_coordinate\"|\"thumbnails\"|\"more_accessories\"|\"top_kinds\"|\"null_parent\"|\"bridge\", category?, count?, add?}",
                true, ctx => AssetProbes.Run(p, ctx));
        }
    }
}
