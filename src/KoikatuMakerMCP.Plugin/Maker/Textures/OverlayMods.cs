using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Bootstrap;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>
    /// Reflection-only bridge to KSOX (skin/eye overlays), KCOX (clothes overlays) and MaterialEditor. Both overlay mods and
    /// MaterialEditor are GPL: nothing is referenced at compile time and a fixed set of members is called by name
    /// (signatures checked against the installed 7.0.3 / 3.13.5 builds, see docs/modules/textures.md).
    /// Persistence is the mods' own job: their KKAPI controllers write ExtData "KSOX", "KCOX" and
    /// "com.deathweasel.bepinex.materialeditor" when the card is saved and restore it on every card load.
    /// </summary>
    internal static class OverlayMods
    {
        public const string KsoxGuid = "KSOX";
        public const string KcoxGuid = "KCOX";
        public const string MeGuid = "com.deathweasel.bepinex.materialeditor";

        private static readonly Dictionary<string, MethodInfo> methodCache = new Dictionary<string, MethodInfo>();

        public static bool Installed(string guid)
        {
            string sim = guid == KsoxGuid ? "ksox" : guid == KcoxGuid ? "kcox" : guid == MeGuid ? "materialeditor" : guid;
            return !SimulatedMissing.Has(sim) && Chainloader.PluginInfos.ContainsKey(guid);
        }

        public static Type Find(string fullName)
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = null;
                try { t = a.GetType(fullName, false); } catch (Exception) { }
                if (t != null) return t;
            }
            return null;
        }

        public static string Version(string guid)
        {
            BepInEx.PluginInfo info;
            return Installed(guid) && Chainloader.PluginInfos.TryGetValue(guid, out info) ? info.Metadata.Version.ToString() : null;
        }

        // ---------- reflection helpers ----------

        internal static object Call(object target, string method, params object[] args)
        {
            Type type = target.GetType();
            string key = type.FullName + "." + method + "/" + args.Length;
            MethodInfo m;
            if (!methodCache.TryGetValue(key, out m))
            {
                foreach (MethodInfo c in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                    if (c.Name == method && c.GetParameters().Length == args.Length) { m = c; break; }
                if (m == null)
                    throw new CommandException(ErrorCodes.Unsupported, "The installed mod has no member " + type.Name + "." + method + "(" + args.Length + " args).",
                        "The mod version differs from the one this plugin was written for. Run texture.probe {\"which\":\"overlays\"} and report the result.");
                methodCache[key] = m;
            }
            try { return m.Invoke(target, args); }
            catch (TargetInvocationException e)
            {
                Exception inner = e.InnerException ?? e;
                throw new CommandException(ErrorCodes.Failed, type.Name + "." + method + " failed: " + inner.Message, "Check sys.log for the mod's own error.");
            }
        }

        internal static object GetMember(object target, string name)
        {
            Type type = target.GetType();
            PropertyInfo p = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (p != null) return p.GetValue(target, null);
            FieldInfo f = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (f != null) return f.GetValue(target);
            throw new CommandException(ErrorCodes.Unsupported, "The installed mod has no member " + type.Name + "." + name + ".", "Run texture.probe {\"which\":\"overlays\"}.");
        }

        internal static void SetMember(object target, string name, object value)
        {
            Type type = target.GetType();
            PropertyInfo p = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (p != null) { p.SetValue(target, value, null); return; }
            FieldInfo f = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (f != null) { f.SetValue(target, value); return; }
            throw new CommandException(ErrorCodes.Unsupported, "The installed mod has no member " + type.Name + "." + name + ".", "Run texture.probe {\"which\":\"overlays\"}.");
        }

        private static object Controller(ChaControl cc, string guid, string typeName, string modName)
        {
            if (!Installed(guid))
                throw new CommandException(ErrorCodes.Unsupported, modName + " is not installed.", "Install the mod, or choose a different kind of target (texture.targets shows the mechanism per target).");
            Type t = Find(typeName);
            if (t == null)
                throw new CommandException(ErrorCodes.Unsupported, modName + " is installed but " + typeName + " was not found.", "Its version differs from the supported one; run texture.probe {\"which\":\"overlays\"}.");
            object c = cc.GetComponent(t);
            if (c == null)
                throw new CommandException(ErrorCodes.NotReady, modName + " has no controller on this character yet.", "Wait a second after entering Chara Maker or loading a card, then retry.");
            return c;
        }

        // ---------- KSOX ----------

        private static object KsoxCtrl(ChaControl cc)
        {
            return Controller(cc, KsoxGuid, "KoiSkinOverlayX.KoiSkinOverlayController", "Skin Overlay Mod (KSOX)");
        }

        private static object TexType(string name)
        {
            Type t = Find("KoiSkinOverlayX.TexType");
            if (t == null) throw new CommandException(ErrorCodes.Unsupported, "KSOX TexType enum not found.", "Run texture.probe {\"which\":\"overlays\"}.");
            return Enum.Parse(t, name);
        }

        /// <summary>The overlay Texture2D the current outfit holds for a TexType member name, or null.</summary>
        public static Texture2D KsoxGet(ChaControl cc, string typeName)
        {
            object storage = GetMember(KsoxCtrl(cc), "OverlayStorage");
            return Call(storage, "GetTexture", TexType(typeName)) as Texture2D;
        }

        /// <summary>Stores <paramref name="png"/> (null clears) for the current outfit; copies to all outfits when the user keeps them identical (what the KSOX GUI does).</summary>
        public static void KsoxSet(ChaControl cc, string typeName, byte[] png)
        {
            object ctrl = KsoxCtrl(cc);
            object storage = GetMember(ctrl, "OverlayStorage");
            bool perCoord = (bool)Call(storage, "IsPerCoord");
            Call(ctrl, "SetOverlayTex", png, TexType(typeName));
            if (!perCoord) Call(storage, "CopyToOtherCoords");
        }

        public static bool KsoxPerCoord(ChaControl cc)
        {
            return (bool)Call(GetMember(KsoxCtrl(cc), "OverlayStorage"), "IsPerCoord");
        }

        // Compare stored edits, without exporting pixels, baking textures or saving a card.
        internal static string EditStamp(ChaControl cc)
        {
            var stamp = new System.Text.StringBuilder();
            bool skin = Installed(KsoxGuid), clothes = Installed(KcoxGuid);
            foreach (TargetRef r in TextureTargets.AllRefs(cc))
            {
                if (skin && TargetIds.MechanismOf(r.Kind) == Mechanism.Ksox)
                    foreach (string mode in TargetIds.Modes(r.Kind))
                    {
                        Texture2D tex = KsoxGet(cc, TargetIds.KsoxTypeName(r.Kind, mode));
                        stamp.Append(tex == null ? 0 : tex.GetInstanceID()).Append(',');
                    }
                if (clothes && (r.Kind == TexTargetKind.Clothes || r.Kind == TexTargetKind.ClothesSub))
                {
                    ClothesState state = KcoxGet(cc, TargetIds.KcoxId(r));
                    stamp.Append(state.Override).Append(state.Png == null ? 0 :
                        System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(state.Png)).Append(',');
                }
            }
            if (Installed(MeGuid))
            {
                object controller = Me(cc).Controller;
                foreach (string name in new[] { "MaterialFloatPropertyList", "MaterialColorPropertyList", "MaterialTexturePropertyList" })
                {
                    FieldInfo field = HarmonyLib.AccessTools.Field(controller.GetType(), name);
                    if (field == null) throw new CommandException(ErrorCodes.Unsupported, "Cannot inspect MaterialEditor " + name);
                    var rows = (System.Collections.IEnumerable)field.GetValue(controller);
                    // Native coordinate rollback can reinsert the same entries in a different order.
                    var values = new List<string>();
                    foreach (object row in rows)
                    {
                        object value = GetMember(row, name == "MaterialTexturePropertyList" ? "TexID" : "Value");
                        values.Add(Json.Serialize(new object[] { GetMember(row, "ObjectType").ToString(),
                            GetMember(row, "CoordinateIndex"), GetMember(row, "Slot"), GetMember(row, "MaterialName"),
                            GetMember(row, "Property"), value is Color ? ((Color)value).ToString("R") : value }));
                    }
                    values.Sort(StringComparer.Ordinal);
                    stamp.Append(name).Append(string.Join(";", values.ToArray()));
                }
            }
            return Bones.Fingerprint.Hash(stamp.ToString());
        }

        // ---------- KCOX ----------

        private static object KcoxCtrl(ChaControl cc)
        {
            return Controller(cc, KcoxGuid, "KoiClothesOverlayX.KoiClothesOverlayController", "Clothes Overlay Mod (KCOX)");
        }

        public sealed class ClothesState
        {
            public byte[] Png;
            public bool Override;
            public bool Exists;
        }

        public static ClothesState KcoxGet(ChaControl cc, string id)
        {
            object d = Call(KcoxCtrl(cc), "GetOverlayTex", id, false);
            if (d == null) return new ClothesState();
            return new ClothesState { Exists = true, Png = (byte[])GetMember(d, "TextureBytes"), Override = (bool)GetMember(d, "Override") };
        }

        /// <summary>Sets (or, with a null state / empty state, clears) the overlay of a KCOX clothes id for the current outfit and refreshes the clothes.</summary>
        public static void KcoxApply(ChaControl cc, string id, ClothesState state)
        {
            object ctrl = KcoxCtrl(cc);
            bool empty = state == null || (state.Png == null && !state.Override);
            object d = Call(ctrl, "GetOverlayTex", id, !empty);
            if (d != null)
            {
                SetMember(d, "TextureBytes", empty ? null : state.Png);
                SetMember(d, "Override", !empty && state.Override);
                Type blend = Find("KoiClothesOverlayX.OverlayBlendingMode");
                if (blend != null && !empty) SetMember(d, "BlendingMode", Enum.Parse(blend, "LinearAlpha"));
            }
            Call(ctrl, "RefreshTexture", id);
        }

        /// <summary>Renderers KCOX draws onto for a clothes id (empty when the part is not worn).</summary>
        public static List<Renderer> KcoxRenderers(ChaControl cc, string id)
        {
            List<Renderer> list = new List<Renderer>();
            System.Collections.IEnumerable e = Call(KcoxCtrl(cc), "GetApplicableRenderers", id) as System.Collections.IEnumerable;
            if (e != null)
                foreach (object o in e)
                {
                    Renderer r = o as Renderer;
                    if (r != null) list.Add(r);
                }
            return list;
        }

        /// <summary>PNG bytes of an original item texture ("Override_"/"Colormask_" + id); null when KCOX cannot supply it.</summary>
        public static byte[] KcoxDumpOriginal(ChaControl cc, string prefix, string id)
        {
            byte[] result = null;
            Action<byte[]> cb = delegate(byte[] b) { result = b; };
            try { Call(KcoxCtrl(cc), "DumpBaseTexture", prefix + id, cb); }
            catch (CommandException) { return null; }
            return result;
        }

        // ---------- MaterialEditor ----------

        public sealed class MeContext
        {
            public object Controller;
            public Type ObjectType;
        }

        public static MeContext Me(ChaControl cc)
        {
            object c = Controller(cc, MeGuid, "KK_Plugins.MaterialEditor.MaterialEditorCharaController", "MaterialEditor");
            Type ot = c.GetType().GetNestedType("ObjectType", BindingFlags.Public | BindingFlags.NonPublic);
            if (ot == null) throw new CommandException(ErrorCodes.Unsupported, "MaterialEditor's ObjectType enum was not found.", "Run texture.probe {\"which\":\"me\"}.");
            return new MeContext { Controller = c, ObjectType = ot };
        }

        private static object Ot(MeContext me, TargetRef r) { return Enum.Parse(me.ObjectType, TargetIds.MeObjectType(r.Kind)); }

        public static bool MeHasTextureOverride(MeContext me, TargetRef r, GameObject go, Material m, string prop)
        {
            return !(bool)Call(me.Controller, "GetMaterialTextureOriginal", TargetIds.MeSlot(r), Ot(me, r), m, prop, go);
        }

        public static void MeSetTexture(MeContext me, TargetRef r, GameObject go, Material m, string prop, byte[] png)
        {
            Call(me.Controller, "SetMaterialTexture", TargetIds.MeSlot(r), Ot(me, r), m, prop, png, go);
        }

        public static void MeRemoveTexture(MeContext me, TargetRef r, GameObject go, Material m, string prop)
        {
            Call(me.Controller, "RemoveMaterialTexture", TargetIds.MeSlot(r), Ot(me, r), m, prop, go, false);
        }

        /// <summary>The value ME has stored for a float/color edit, or null when the property is unedited.</summary>
        public static object MeGetValue(MeContext me, TargetRef r, GameObject go, Material m, string prop, PropKind kind)
        {
            return Call(me.Controller, kind == PropKind.Float ? "GetMaterialFloatPropertyValue" : "GetMaterialColorPropertyValue", TargetIds.MeSlot(r), Ot(me, r), m, prop, go);
        }

        public static void MeSetValue(MeContext me, TargetRef r, GameObject go, Material m, string prop, PropKind kind, object value)
        {
            Call(me.Controller, kind == PropKind.Float ? "SetMaterialFloatProperty" : "SetMaterialColorProperty", TargetIds.MeSlot(r), Ot(me, r), m, prop, value, go, true);
        }

        public static void MeRemoveValue(MeContext me, TargetRef r, GameObject go, Material m, string prop, PropKind kind)
        {
            Call(me.Controller, kind == PropKind.Float ? "RemoveMaterialFloatProperty" : "RemoveMaterialColorProperty", TargetIds.MeSlot(r), Ot(me, r), m, prop, go, true);
        }

        public static string MeName(Material m)
        {
            return m == null ? string.Empty : m.name.Replace("(Instance)", string.Empty).Replace(" Instance", string.Empty).Trim();
        }
    }

    /// <summary>
    /// The original textures ME replaced. ME does not keep them and its "remove" does not restore live, so the plugin remembers the
    /// material's texture the first time it replaces it. Key = target id, outfit (clothes and accessories are per outfit), material, property.
    /// </summary>
    internal static class OriginalTextures
    {
        private static readonly Dictionary<string, Texture> originals = new Dictionary<string, Texture>();
        private static readonly Dictionary<string, byte[]> applied = new Dictionary<string, byte[]>();

        // A reload can reuse a stock texture, never an earlier character's custom PNG.
        public static void ClearEdits() { applied.Clear(); }
        public static void Clear() { originals.Clear(); ClearEdits(); }

        public static string Key(ChaControl cc, TargetRef r, string material, string prop)
        {
            bool perOutfit = r.Kind == TexTargetKind.Clothes || r.Kind == TexTargetKind.ClothesSub || r.Kind == TexTargetKind.Accessory;
            string asset = "";
            switch (r.Kind)
            {
                case TexTargetKind.Hair: asset = cc.fileHair.parts[r.Index].id.ToString(); break;
                case TexTargetKind.Clothes: asset = cc.nowCoordinate.clothes.parts[r.Index].id.ToString(); break;
                case TexTargetKind.ClothesSub:
                    asset = cc.nowCoordinate.clothes.parts[0].id + "/" + cc.nowCoordinate.clothes.subPartsId[r.Index];
                    break;
                case TexTargetKind.Accessory:
                    var part = cc.nowCoordinate.accessory.parts[r.Index];
                    asset = part.type + "/" + part.id;
                    break;
            }
            return TargetIds.Format(r) + "|" + asset + "|" + (perOutfit ? cc.fileStatus.coordinateType : 0) + "|" + material + "|" + prop;
        }

        public static Texture Original(string key)
        {
            Texture t;
            return originals.TryGetValue(key, out t) && t != null ? t : null;
        }

        public static void Remember(string key, Texture t) { if (t != null && Original(key) == null) originals[key] = t; }

        public static void Forget(string key) { originals.Remove(key); applied.Remove(key); }

        public static byte[] AppliedBytes(string key)
        {
            byte[] b;
            return applied.TryGetValue(key, out b) ? b : null;
        }

        public static void SetApplied(string key, byte[] png) { applied[key] = png; }
    }
}
