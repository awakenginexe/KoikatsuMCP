using System;
using System.Collections.Generic;
using System.Reflection;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>texture.probe: read-only diagnostics for the facts that could not be settled from source code. Fixed topics only.</summary>
    internal static class TextureProbe
    {
        public static object Run(CommandContext ctx)
        {
            string which = ctx.ReqStr("which");
            switch (which)
            {
                case "overlays": return Overlays();
                case "me": return MaterialEditor();
                case "readable": return Readable();
                case "colorspace": return ColorSpace();
            }
            throw new CommandException(ErrorCodes.BadArgs, "Unknown probe \"" + which + "\".", "Use overlays, me, readable or colorspace.");
        }

        private static bool Has(Type t, string method)
        {
            if (t == null) return false;
            foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
                if (m.Name == method) return true;
            return false;
        }

        private static Dictionary<string, object> Mod(string guid, string typeName, params string[] methods)
        {
            Type t = OverlayMods.Find(typeName);
            Dictionary<string, object> d = new Dictionary<string, object>
            {
                { "installed", OverlayMods.Installed(guid) }, { "version", OverlayMods.Version(guid) }, { "controllerType", t != null }
            };
            if (t != null)
            {
                d["assembly"] = t.Assembly.GetName().Name + " " + t.Assembly.GetName().Version;
                Dictionary<string, object> m = new Dictionary<string, object>();
                foreach (string name in methods) m[name] = Has(t, name);
                d["methods"] = m;
                ChaControl cc = TextureTargets.Character();
                d["controllerOnCharacter"] = cc != null && cc.GetComponent(t) != null;
            }
            return d;
        }

        private static object Overlays()
        {
            Dictionary<string, object> ksox = Mod(OverlayMods.KsoxGuid, "KoiSkinOverlayX.KoiSkinOverlayController", "SetOverlayTex", "UpdateTexture");
            Type tex = OverlayMods.Find("KoiSkinOverlayX.TexType");
            if (tex != null) ksox["texTypes"] = new List<string>(Enum.GetNames(tex));
            Type storage = OverlayMods.Find("KoiSkinOverlayX.OverlayStorage");
            Dictionary<string, object> st = new Dictionary<string, object>();
            foreach (string n in new[] { "GetTexture", "SetTexture", "IsPerCoord", "CopyToOtherCoords" }) st[n] = Has(storage, n);
            ksox["storageMethods"] = st;
            Dictionary<string, object> kcox = Mod(OverlayMods.KcoxGuid, "KoiClothesOverlayX.KoiClothesOverlayController", "GetOverlayTex", "RefreshTexture", "DumpBaseTexture", "GetApplicableRenderers");
            Type data = OverlayMods.Find("KoiClothesOverlayX.ClothesTexData");
            kcox["clothesTexData"] = data != null;
            return new Dictionary<string, object> { { "ksox", ksox }, { "kcox", kcox } };
        }

        private static object MaterialEditor()
        {
            Dictionary<string, object> me = Mod(OverlayMods.MeGuid, "KK_Plugins.MaterialEditor.MaterialEditorCharaController",
                "SetMaterialTexture", "GetMaterialTextureOriginal", "RemoveMaterialTexture", "SetMaterialFloatProperty", "GetMaterialFloatPropertyValue",
                "RemoveMaterialFloatProperty", "SetMaterialColorProperty", "GetMaterialColorPropertyValue", "RemoveMaterialColorProperty");
            Type ctrl = OverlayMods.Find("KK_Plugins.MaterialEditor.MaterialEditorCharaController");
            if (ctrl != null)
            {
                Type ot = ctrl.GetNestedType("ObjectType", BindingFlags.Public | BindingFlags.NonPublic);
                if (ot != null) me["objectTypes"] = new List<string>(Enum.GetNames(ot));
                Dictionary<string, object> flags = new Dictionary<string, object>();
                ChaControl cc = TextureTargets.Character();
                object c = cc != null ? cc.GetComponent(ctrl) : null;
                if (c != null)
                    foreach (string n in new[] { "CoordinateChanging", "ClothesChanging", "CharacterLoading", "RefreshingTextures" })
                    {
                        PropertyInfo pi = ctrl.GetProperty(n, BindingFlags.Public | BindingFlags.Instance);
                        flags[n] = pi == null ? null : pi.GetValue(c, null);
                    }
                me["busyFlags"] = flags;
            }
            Type basePlugin = OverlayMods.Find("MaterialEditorAPI.MaterialEditorPluginBase");
            if (basePlugin != null)
            {
                object xml = null;
                PropertyInfo p = basePlugin.GetProperty("XMLShaderProperties", BindingFlags.Public | BindingFlags.Static);
                FieldInfo f = basePlugin.GetField("XMLShaderProperties", BindingFlags.Public | BindingFlags.Static);
                if (p != null) xml = p.GetValue(null, null); else if (f != null) xml = f.GetValue(null);
                System.Collections.IDictionary dict = xml as System.Collections.IDictionary;
                if (dict != null)
                {
                    List<object> names = new List<object>();
                    foreach (object k in dict.Keys) { names.Add(k); if (names.Count >= 40) break; }
                    me["xmlShaderTable"] = new Dictionary<string, object> { { "shaders", dict.Count }, { "first", names } };
                }
                else me["xmlShaderTable"] = "not found";
            }
            return me;
        }

        private static object Readable()
        {
            ChaControl cc = TextureTargets.Character();
            List<object> rows = new List<object>();
            foreach (TargetRef r in TextureTargets.AllRefs(cc))
            {
                LiveTarget t = TextureTargets.Resolve(cc, r);
                if (!t.Present) continue;
                List<object> rend = new List<object>();
                foreach (Renderer x in t.Renderers)
                {
                    Dictionary<string, object> facts = TextureIO.MeshFacts(x);
                    facts["name"] = x.name;
                    Mesh m = TextureIO.MeshOf(x);
                    if (m != null && m.isReadable) facts["uvCount"] = m.uv.Length;
                    rend.Add(facts);
                }
                List<object> tex = new List<object>();
                foreach (TexSlot s in TextureTargets.Slots(t))
                {
                    Texture show = s.Current ?? s.Original;
                    Texture2D t2 = show as Texture2D;
                    tex.Add(new Dictionary<string, object>
                    {
                        { "id", s.Id }, { "type", show == null ? null : show.GetType().Name },
                        { "format", t2 != null ? t2.format.ToString() : null }, { "mips", t2 != null ? (object)t2.mipmapCount : null },
                        { "size", show == null ? null : new object[] { show.width, show.height } }
                    });
                }
                rows.Add(new Dictionary<string, object> { { "target", t.Id }, { "renderers", rend }, { "textures", tex } });
            }
            return new Dictionary<string, object> { { "targets", rows } };
        }

        private static object ColorSpace()
        {
            // A 4x1 grey ramp through the same blit used for exports: tells whether colour and data exports are gamma-shifted.
            Texture2D ramp = new Texture2D(4, 1, TextureFormat.ARGB32, false);
            ramp.SetPixels32(new[] { new Color32(0, 0, 0, 255), new Color32(64, 64, 64, 255), new Color32(128, 128, 128, 255), new Color32(255, 255, 255, 255) });
            ramp.Apply(false);
            try
            {
                return new Dictionary<string, object>
                {
                    { "activeColorSpace", QualitySettings.activeColorSpace.ToString() },
                    { "inputGrey", new object[] { 0, 64, 128, 255 } },
                    { "exportedAsColor", Grey(TextureIO.Read(ramp, false)) },
                    { "exportedAsData", Grey(TextureIO.Read(ramp, true)) },
                    { "reading", "Equal to the input = no shift. If the colour export matches and the data export differs (or the other way round) the colour-space rule in TextureIO.Read is wrong for that kind." }
                };
            }
            finally { UnityEngine.Object.Destroy(ramp); }
        }

        private static List<object> Grey(Texture2D t)
        {
            try
            {
                List<object> l = new List<object>();
                foreach (Color32 c in t.GetPixels32()) l.Add((int)c.r);
                return l;
            }
            finally { UnityEngine.Object.Destroy(t); }
        }
    }
}
