using System;
using System.Collections.Generic;
using System.Reflection;
using KKAPI.Maker;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>One texture of a target. Original/Current may be null when the game does not hold it.</summary>
    internal sealed class TexSlot
    {
        public string Id;
        public string Material;
        public string Property;
        public string Source;
        public bool Data;
        public Texture Original;
        public Texture Current;
        /// <summary>PNG bytes of the item's original texture, supplied lazily by KCOX for clothes.</summary>
        public Func<byte[]> OriginalPng;
        public bool OriginalKnown = true;
        /// <summary>MaterialEditor currently replaces this texture (ME targets only).</summary>
        public bool Edited;
    }

    internal sealed class LiveTarget
    {
        public TargetRef Ref;
        public string Id;
        public string Label;
        public ChaControl Cc;
        public bool Present;
        public List<Renderer> Renderers = new List<Renderer>();
        public GameObject MeGo;
        /// <summary>Composite chain of skin and iris textures (null for items).</summary>
        public CustomTextureCreate Create;
        public int BaseW, BaseH;

        public bool DirectTexture;
        public string RequiredPlugin { get { return Mechanism == Mechanism.Ksox ? OverlayMods.KsoxGuid : (Mechanism == Mechanism.Kcox ? OverlayMods.KcoxGuid : OverlayMods.MeGuid); } }
        public Mechanism Mechanism { get { return TargetIds.MechanismOf(Ref.Kind, DirectTexture); } }

        /// <summary>Distinct materials of the target's renderers (shared instances; never instantiates copies).</summary>
        public List<Material> Materials()
        {
            List<Material> list = new List<Material>();
            foreach (Renderer r in Renderers)
            {
                if (r == null) continue;
                foreach (Material m in r.sharedMaterials)
                    if (m != null && !list.Contains(m)) list.Add(m);
            }
            return list;
        }
    }

    internal static class TextureTargets
    {
        private static readonly BindingFlags NonPublic = BindingFlags.NonPublic | BindingFlags.Instance;

        public static ChaControl Character()
        {
            return ChaCustom.CustomBase.Instance.chaCtrl;
        }

        public static IEnumerable<TargetRef> AllRefs(ChaControl cc)
        {
            foreach (TexTargetKind k in new[] { TexTargetKind.Body, TexTargetKind.Face, TexTargetKind.EyeL, TexTargetKind.EyeR, TexTargetKind.Eyebrow, TexTargetKind.Eyeline })
                yield return new TargetRef { Kind = k };
            for (int i = 0; i < TargetIds.ClothesNames.Length; i++) yield return new TargetRef { Kind = TexTargetKind.Clothes, Index = i };
            for (int i = 0; i < TargetIds.ClothesSubNames.Length; i++) yield return new TargetRef { Kind = TexTargetKind.ClothesSub, Index = i };
            for (int i = 0; i < TargetIds.HairNames.Length; i++) yield return new TargetRef { Kind = TexTargetKind.Hair, Index = i };
            int acc = Math.Max(20, SafeAccessoryCount());
            for (int i = 0; i < acc; i++) yield return new TargetRef { Kind = TexTargetKind.Accessory, Index = i };
        }

        private static int SafeAccessoryCount()
        {
            try { return AccessoriesApi.GetMakerAccessoryCount(); }
            catch (Exception) { return 20; }
        }

        public static LiveTarget Require(ChaControl cc, string id)
        {
            string error;
            TargetRef r;
            if (!TargetIds.TryParse(id, out r, out error))
                throw new CommandException(ErrorCodes.BadArgs, error, "Valid targets: " + TargetIds.Syntax + ". texture.targets lists what the character wears.");
            LiveTarget t = Resolve(cc, r);
            if (!t.Present)
                throw new CommandException(ErrorCodes.NotFound, "Target " + t.Id + " is not present on the character right now.",
                    "Equip it first (or choose another target); texture.targets lists the present ones.");
            return t;
        }

        public static LiveTarget Resolve(ChaControl cc, TargetRef r)
        {
            LiveTarget t = new LiveTarget { Ref = r, Id = TargetIds.Format(r), Label = TargetIds.Label(r), Cc = cc };
            switch (r.Kind)
            {
                case TexTargetKind.Body: Add(t, cc.rendBody); t.Create = cc.customTexCtrlBody; t.MeGo = cc.gameObject; break;
                case TexTargetKind.Face: Add(t, cc.rendFace); t.Create = cc.customTexCtrlFace; t.MeGo = cc.gameObject; break;
                case TexTargetKind.EyeL: Add(t, At(cc.rendEye, 0)); t.Create = cc.ctCreateEyeL; t.MeGo = cc.gameObject; break;
                case TexTargetKind.EyeR: Add(t, At(cc.rendEye, 1)); t.Create = cc.ctCreateEyeR; t.MeGo = cc.gameObject; break;
                case TexTargetKind.Eyebrow: Add(t, cc.rendEyebrow); t.MeGo = cc.gameObject; break;
                case TexTargetKind.Eyeline: Add(t, cc.rendEyelineUp); t.MeGo = cc.gameObject; break;
                case TexTargetKind.Clothes:
                    {
                        ChaClothesComponent c = At(cc.cusClothesCmp, r.Index);
                        if (c != null) { AddClothes(t, c); t.MeGo = At(cc.objClothes, r.Index); }
                        break;
                    }
                case TexTargetKind.ClothesSub:
                    {
                        ChaClothesComponent c = At(cc.cusClothesSubCmp, r.Index);
                        if (c != null) { AddClothes(t, c); t.MeGo = At(cc.objClothes, 0); }
                        break;
                    }
                case TexTargetKind.Hair:
                    {
                        ChaCustomHairComponent c = At(cc.cusHairCmp, r.Index);
                        if (c != null) { AddAll(t, c.rendHair); AddAll(t, c.rendAccessory); t.MeGo = At(cc.objHair, r.Index); }
                        break;
                    }
                default:
                    {
                        GameObject go = null;
                        try { go = cc.GetAccessoryObject(r.Index); } catch (Exception) { }
                        if (go != null)
                        {
                            foreach (Renderer rend in go.GetComponentsInChildren<Renderer>(true))
                                if (rend.sharedMaterials.Length > 0) Add(t, rend);
                            t.MeGo = go;
                        }
                        break;
                    }
            }
            t.Present = t.Renderers.Count > 0 && (t.Mechanism != Mechanism.Ksox || t.Create != null || r.Kind == TexTargetKind.Eyebrow || r.Kind == TexTargetKind.Eyeline);
            if (t.Present) t.MeGo = t.MeGo ?? cc.gameObject;
            ReadBaseSize(t);
            return t;
        }

        private static T At<T>(T[] a, int i) where T : class
        {
            return a != null && i >= 0 && i < a.Length ? a[i] : null;
        }

        private static void Add(LiveTarget t, Renderer r)
        {
            if (r != null && !t.Renderers.Contains(r)) t.Renderers.Add(r);
        }

        private static void AddAll(LiveTarget t, Renderer[] rs)
        {
            if (rs != null) foreach (Renderer r in rs) Add(t, r);
        }

        private static void AddClothes(LiveTarget t, ChaClothesComponent c)
        {
            AddAll(t, c.rendNormal01); AddAll(t, c.rendNormal02); AddAll(t, c.rendNormal03);
            AddAll(t, c.rendAlpha01); AddAll(t, c.rendAlpha02);
        }

        /// <summary>The size an overlay for this target is measured against: the composite chain's render texture, or the item's main texture.</summary>
        private static void ReadBaseSize(LiveTarget t)
        {
            if (!t.Present) return;
            Texture tex = t.Create != null ? t.Create.GetCreateTexture() : null;
            if (tex == null)
                foreach (Material m in t.Materials())
                {
                    if (m.HasProperty("_MainTex")) tex = m.GetTexture("_MainTex");
                    if (tex == null) continue;
                    // KCOX skips Texture2D. MaterialEditor may turn it into a RenderTexture after replacement.
                    if (t.Mechanism == Mechanism.Kcox)
                        t.DirectTexture = tex is Texture2D || MeEdited(t, m, "MainTex");
                    break;
                }
            if (tex != null) { t.BaseW = tex.width; t.BaseH = tex.height; }
        }

        // ---------- texture slots ----------

        private static readonly string[] SkinCreateProps = { "ColorMask", "Texture2", "Texture3", "Texture4", "Texture5", "Texture6", "Texture7" };

        public static List<TexSlot> Slots(LiveTarget t)
        {
            List<TexSlot> slots = new List<TexSlot>();
            if (t.Create != null) AddCreateSlots(t, slots);
            foreach (Material m in t.Materials())
            {
                string mname = OverlayMods.MeName(m);
                foreach (string prop in ShaderProps.Names(PropKind.Texture))
                {
                    if (!m.HasProperty("_" + prop)) continue;
                    if (prop == "MainTex" && t.Create != null) continue; // the composite is listed above
                    Texture cur = m.GetTexture("_" + prop);
                    if (cur == null) continue;
                    string key = OriginalTextures.Key(t.Cc, t.Ref, mname, prop);
                    Texture orig = OriginalTextures.Original(key);
                    bool edited = t.Mechanism == Mechanism.Me && MeEdited(t, m, prop);
                    TexSlot s = new TexSlot
                    {
                        Id = mname + "/" + prop, Material = mname, Property = prop, Data = ShaderProps.IsDataMap(prop),
                        Source = "material", Current = cur, Original = orig ?? cur, Edited = edited, OriginalKnown = orig != null || !edited
                    };
                    if (t.Mechanism == Mechanism.Kcox && prop == "MainTex") AttachKcox(t, s, "Override_");
                    if (prop == "MainTex" && KsoxOverridesMaterial(t)) s.OriginalKnown = false; // KSOX swapped the asset for its own render texture
                    slots.Add(s);
                }
            }
            if (t.Mechanism == Mechanism.Kcox && OverlayMods.Installed(OverlayMods.KcoxGuid))
            {
                string id = TargetIds.KcoxId(t.Ref);
                ChaControl cc = t.Cc;
                slots.Add(new TexSlot
                {
                    Id = "item/ColorMask", Property = "ColorMask", Data = true, Source = "kcox-item", OriginalPng = () => OverlayMods.KcoxDumpOriginal(cc, "Colormask_", id)
                });
            }
            return slots;
        }

        private static bool KsoxOverridesMaterial(LiveTarget t)
        {
            if ((t.Ref.Kind != TexTargetKind.Eyebrow && t.Ref.Kind != TexTargetKind.Eyeline) || !OverlayMods.Installed(OverlayMods.KsoxGuid)) return false;
            try { return OverlayMods.KsoxGet(t.Cc, TargetIds.KsoxTypeName(t.Ref.Kind, "under")) != null; }
            catch (CommandException) { return false; }
        }

        private static void AttachKcox(LiveTarget t, TexSlot s, string prefix)
        {
            if (!OverlayMods.Installed(OverlayMods.KcoxGuid)) return;
            string id = TargetIds.KcoxId(t.Ref);
            ChaControl cc = t.Cc;
            s.OriginalPng = () => OverlayMods.KcoxDumpOriginal(cc, prefix, id);
            s.Source = "baked-by-game (original = item texture)";
        }

        private static bool MeEdited(LiveTarget t, Material m, string prop)
        {
            if (!OverlayMods.Installed(OverlayMods.MeGuid)) return false;
            try
            {
                OverlayMods.MeContext me = OverlayMods.Me(t.Cc);
                return OverlayMods.MeHasTextureOverride(me, t.Ref, t.MeGo, m, prop);
            }
            catch (CommandException) { return false; }
        }

        private static void AddCreateSlots(LiveTarget t, List<TexSlot> slots)
        {
            Texture main = Field(t.Create, "texMain") as Texture;
            slots.Add(new TexSlot
            {
                Id = "MainTex", Property = "MainTex", Source = "composite", Original = main, Current = t.Create.GetCreateTexture(), OriginalKnown = main != null
            });
            Material create = Field(t.Create, "matCreate") as Material;
            if (create == null) return;
            foreach (string prop in SkinCreateProps)
            {
                if (!create.HasProperty("_" + prop)) continue;
                Texture tex = create.GetTexture("_" + prop);
                if (tex == null) continue;
                slots.Add(new TexSlot { Id = "create/" + prop, Property = prop, Material = "create", Data = ShaderProps.IsDataMap(prop), Source = "composite-input", Original = tex, Current = tex });
            }
        }

        private static object Field(object o, string name)
        {
            FieldInfo f = typeof(CustomTextureCreate).GetField(name, NonPublic);
            return f == null ? null : f.GetValue(o);
        }

        public static TexSlot PickSlot(List<TexSlot> slots, string wanted)
        {
            if (slots.Count == 0) return null;
            if (string.IsNullOrEmpty(wanted))
            {
                foreach (TexSlot s in slots) if (s.Property == "MainTex") return s;
                return slots[0];
            }
            foreach (TexSlot s in slots) if (string.Equals(s.Id, wanted, StringComparison.OrdinalIgnoreCase)) return s;
            List<TexSlot> byProp = new List<TexSlot>();
            foreach (TexSlot s in slots) if (string.Equals(s.Property, ShaderProps.Strip(wanted), StringComparison.OrdinalIgnoreCase)) byProp.Add(s);
            if (byProp.Count == 1) return byProp[0];
            if (byProp.Count > 1)
                throw new CommandException(ErrorCodes.BadArgs, "\"" + wanted + "\" matches several textures; use the full id.", "Candidates: " + JoinIds(byProp));
            throw new CommandException(ErrorCodes.NotFound, "No texture \"" + wanted + "\" on this target.", "Available: " + JoinIds(slots));
        }

        private static string JoinIds(List<TexSlot> slots)
        {
            List<string> ids = new List<string>();
            foreach (TexSlot s in slots) ids.Add(s.Id);
            return string.Join(", ", ids.ToArray());
        }

        // ---------- listing ----------

        public static Dictionary<string, object> Describe(LiveTarget t, bool detail)
        {
            Dictionary<string, object> d = new Dictionary<string, object>
            {
                { "id", t.Id }, { "label", t.Label }, { "present", t.Present },
                { "mechanism", t.Mechanism == Mechanism.Ksox ? "KSOX overlay" : (t.Mechanism == Mechanism.Kcox ? "KCOX overlay" : "MaterialEditor texture replacement") },
                { "modes", TargetIds.Modes(t.Ref.Kind, t.DirectTexture) }
            };
            string needs = t.RequiredPlugin;
            d["requiredPlugin"] = needs;
            d["available"] = t.Present;
            d["sizeRule"] = t.Mechanism == Mechanism.Me ? "Same aspect, 0.25x to 2x the selected property" : "Base size or exactly 2x";
            if (t.DirectTexture) d["reason"] = "Direct clothing texture or existing material replacement. KCOX needs a game-rendered texture.";
            if (!t.Present) d["unavailable"] = "This item has no live texture target.";
            if (!OverlayMods.Installed(needs))
            {
                d["available"] = false;
                d["unavailable"] = "The mod that edits this target is not installed (" + (t.Mechanism == Mechanism.Ksox ? "Skin Overlay Mod KSOX" : (t.Mechanism == Mechanism.Kcox ? "Clothes Overlay Mod KCOX" : "MaterialEditor")) + "): texture_import and material changes are refused for it.";
            }
            if (!t.Present) return d;
            if (t.BaseW > 0) d["baseSize"] = new object[] { t.BaseW, t.BaseH };
            List<object> mats = new List<object>();
            foreach (Material m in t.Materials())
                mats.Add(detail ? (object)new Dictionary<string, object> { { "name", OverlayMods.MeName(m) }, { "shader", m.shader != null ? m.shader.name : null } } : OverlayMods.MeName(m));
            d["materials"] = mats;
            if (!detail) return d;

            List<object> rends = new List<object>();
            foreach (Renderer r in t.Renderers)
                rends.Add(new Dictionary<string, object> { { "name", r.name }, { "type", r.GetType().Name }, { "mesh", TextureIO.MeshFacts(r) } });
            d["renderers"] = rends;

            List<object> tex = new List<object>();
            foreach (TexSlot s in Slots(t))
            {
                Texture show = s.Current ?? s.Original;
                Dictionary<string, object> row = new Dictionary<string, object>
                {
                    { "id", s.Id }, { "source", s.Source }, { "data", s.Data }, { "originalKnown", s.OriginalKnown }
                };
                if (show != null) { row["size"] = new object[] { show.width, show.height }; row["type"] = show.GetType().Name; }
                if (s.Material != null) row["material"] = s.Material;
                if (s.Edited) row["edited"] = true; // a replacement from us / MaterialEditor is active (also true after card.load of a saved replacement)
                tex.Add(row);
            }
            d["textures"] = tex;
            return d;
        }
    }
}
