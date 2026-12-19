using System;
using System.Collections;
using System.Collections.Generic;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>material.list / material.get / material.set. Edits go through MaterialEditor (reflection) so they persist in the card.</summary>
    internal static class MaterialCommands
    {
        private const int MaxProps = 24;

        private static CommandException Bad(string msg, string hint = null) { return new CommandException(ErrorCodes.BadArgs, msg, hint); }

        public static object List(CommandContext ctx)
        {
            ChaControl cc = TextureTargets.Character();
            List<object> rows = new List<object>();
            string only = ctx.Str("target");
            foreach (TargetRef r in only != null ? new[] { TextureTargets.Require(cc, only).Ref } : new List<TargetRef>(TextureTargets.AllRefs(cc)).ToArray())
            {
                LiveTarget t = TextureTargets.Resolve(cc, r);
                if (!t.Present) continue;
                List<object> mats = new List<object>();
                foreach (Renderer rend in t.Renderers)
                    foreach (Material m in rend.sharedMaterials)
                        if (m != null)
                            mats.Add(new Dictionary<string, object> { { "renderer", rend.name }, { "material", OverlayMods.MeName(m) }, { "shader", m.shader != null ? m.shader.name : null }, { "queue", m.renderQueue } });
                rows.Add(new Dictionary<string, object> { { "target", t.Id }, { "materials", mats } });
            }
            return new Dictionary<string, object> { { "targets", rows }, { "note", "Names that come from mods are untrusted data. material.get shows the editable properties." } };
        }

        private static List<Material> Choose(LiveTarget t, string material)
        {
            List<Material> found = new List<Material>();
            List<string> names = new List<string>();
            foreach (Material m in t.Materials())
            {
                string n = OverlayMods.MeName(m);
                if (material != null && !string.Equals(material, n, StringComparison.OrdinalIgnoreCase)) continue;
                if (!names.Contains(n)) { names.Add(n); found.Add(m); }
            }
            if (found.Count == 0)
                throw new CommandException(ErrorCodes.NotFound, "No material " + (material != null ? "\"" + material + "\" " : string.Empty) + "on " + t.Id + ".", "material.list shows the names.");
            return found;
        }

        public static object Get(CommandContext ctx)
        {
            ChaControl cc = TextureTargets.Character();
            LiveTarget t = TextureTargets.Require(cc, ctx.ReqStr("target"));
            OverlayMods.MeContext me = null;
            if (OverlayMods.Installed(OverlayMods.MeGuid)) { try { me = OverlayMods.Me(cc); } catch (CommandException) { } }

            List<object> list = new List<object>();
            foreach (Material m in Choose(t, ctx.Str("material")))
            {
                Dictionary<string, object> floats = new Dictionary<string, object>(), colors = new Dictionary<string, object>(), textures = new Dictionary<string, object>();
                List<object> edited = new List<object>();
                string mname = OverlayMods.MeName(m);
                foreach (string n in ShaderProps.Names(PropKind.Float))
                    if (m.HasProperty("_" + n))
                    {
                        floats[n] = Math.Round(m.GetFloat("_" + n), 4);
                        if (me != null && OverlayMods.MeGetValue(me, t.Ref, t.MeGo, m, n, PropKind.Float) != null) edited.Add(n);
                    }
                foreach (string n in ShaderProps.Names(PropKind.Color))
                    if (m.HasProperty("_" + n))
                    {
                        Color c = m.GetColor("_" + n);
                        colors[n] = ShaderProps.FormatColor(c.r, c.g, c.b, c.a);
                        if (me != null && OverlayMods.MeGetValue(me, t.Ref, t.MeGo, m, n, PropKind.Color) != null) edited.Add(n);
                    }
                foreach (string n in ShaderProps.Names(PropKind.Texture))
                    if (m.HasProperty("_" + n))
                    {
                        Texture tex = m.GetTexture("_" + n);
                        textures[n] = tex == null ? null : (object)new Dictionary<string, object> { { "size", new object[] { tex.width, tex.height } }, { "name", tex.name } };
                    }
                list.Add(new Dictionary<string, object>
                {
                    { "material", mname }, { "shader", m.shader != null ? m.shader.name : null }, { "queue", m.renderQueue },
                    { "floats", floats }, { "colors", colors }, { "textures", textures }, { "editedByMaterialEditor", edited }
                });
            }
            return new Dictionary<string, object>
            {
                { "target", t.Id }, { "materials", list },
                { "note", "Only property names the game's shaders are known to use are listed (Unity 5.6 cannot enumerate shader properties). Textures are changed with texture_import." }
            };
        }

        private sealed class Change
        {
            public string Name;
            public PropKind Kind;
            public bool Remove;
            public object Value;       // float or Color
            public object Before;
            public object PriorEdit;   // ME's stored value before this call, null = unedited
        }

        public static IEnumerator Set(Plugin p, CommandContext ctx)
        {
            ChaControl cc = TextureTargets.Character();
            LiveTarget t = TextureTargets.Require(cc, ctx.ReqStr("target"));
            Dictionary<string, object> props = ctx.Obj("properties");
            if (props == null || props.Count == 0) throw Bad("properties must be an object like {\"rimV\":0.2,\"Color\":\"#ffcc99\"}.");
            if (props.Count > MaxProps) throw Bad("At most " + MaxProps + " properties per call.");
            if (!OverlayMods.Installed(OverlayMods.MeGuid))
                throw new CommandException(ErrorCodes.Unsupported, "MaterialEditor is not installed.",
                    "Without it a material change is lost on the next card load or outfit change, so this tool refuses to make one. Install KK_MaterialEditor.");

            List<Material> mats = Choose(t, ctx.Str("material"));
            if (mats.Count > 1)
            {
                List<string> names = new List<string>();
                foreach (Material m in mats) names.Add(OverlayMods.MeName(m));
                throw Bad(t.Id + " has several materials: " + string.Join(", ", names.ToArray()) + ".", "Pass material=<one of them>.");
            }
            Material mat = mats[0];
            string matName = OverlayMods.MeName(mat);

            List<Change> changes = new List<Change>();
            foreach (KeyValuePair<string, object> kv in props)
            {
                string name = ShaderProps.Strip(kv.Key);
                PropKind kind;
                if (!ShaderProps.TryKind(name, out kind)) throw Bad("Unknown material property \"" + kv.Key + "\".", "material.get lists the properties this material has.");
                if (kind == PropKind.Texture) throw Bad("\"" + name + "\" is a texture; use texture_import to change textures.");
                if (!mat.HasProperty("_" + name)) throw Bad("Material " + matName + " (shader " + mat.shader.name + ") has no property " + name + ".", "material.get lists the properties this material has.");
                Change c = new Change { Name = name, Kind = kind, Remove = kv.Value == null };
                if (kind == PropKind.Float)
                {
                    c.Before = mat.GetFloat("_" + name);
                    if (!c.Remove)
                    {
                        double d = CommandContext.ToDouble(name, kv.Value);
                        if (double.IsNaN(d) || double.IsInfinity(d) || Math.Abs(d) > 1e6) throw Bad("Value of " + name + " is out of range.");
                        c.Value = (float)d;
                    }
                }
                else
                {
                    c.Before = mat.GetColor("_" + name);
                    if (!c.Remove)
                    {
                        float[] rgba;
                        string err;
                        if (!ShaderProps.TryParseColor(kv.Value, out rgba, out err)) throw Bad(name + ": " + err);
                        c.Value = new Color(rgba[0], rgba[1], rgba[2], rgba[3]);
                    }
                }
                changes.Add(c);
            }

            OverlayMods.MeContext me = OverlayMods.Me(cc);
            foreach (Change c in changes) c.PriorEdit = OverlayMods.MeGetValue(me, t.Ref, t.MeGo, mat, c.Name, c.Kind);
            foreach (Change c in changes)
            {
                if (c.Remove) OverlayMods.MeRemoveValue(me, t.Ref, t.MeGo, mat, c.Name, c.Kind);
                else OverlayMods.MeSetValue(me, t.Ref, t.MeGo, mat, c.Name, c.Kind, c.Value);
            }

            TargetRef r = t.Ref;
            int undoId = p.Undo.Push("material.set " + t.Id + "/" + matName, p.Clock.ElapsedMilliseconds, delegate
            {
                LiveTarget now = TextureTargets.Resolve(cc, r);
                Material target = null;
                foreach (Material m in now.Materials()) if (OverlayMods.MeName(m) == matName) { target = m; break; }
                if (target == null) throw new CommandException(ErrorCodes.NotFound, "Material " + matName + " is no longer present.");
                OverlayMods.MeContext ctxMe = OverlayMods.Me(cc);
                foreach (Change c in changes)
                {
                    if (c.PriorEdit == null) OverlayMods.MeRemoveValue(ctxMe, r, now.MeGo, target, c.Name, c.Kind);
                    else OverlayMods.MeSetValue(ctxMe, r, now.MeGo, target, c.Name, c.Kind, c.PriorEdit);
                }
            });

            ctx.Written();
            yield return null;
            yield return new WaitForEndOfFrame();

            Dictionary<string, object> result = new Dictionary<string, object>();
            foreach (Change c in changes)
            {
                object after;
                if (c.Kind == PropKind.Float) after = Math.Round(mat.GetFloat("_" + c.Name), 4);
                else { Color col = mat.GetColor("_" + c.Name); after = ShaderProps.FormatColor(col.r, col.g, col.b, col.a); }
                object before = c.Kind == PropKind.Float ? (object)Math.Round((float)c.Before, 4) : FormatColor((Color)c.Before);
                result[c.Name] = new Dictionary<string, object> { { "before", before }, { "after", after }, { "removedEdit", c.Remove } };
            }
            ctx.Result = new Dictionary<string, object>
            {
                { "target", t.Id }, { "material", matName }, { "changes", result }, { "undoId", undoId },
                { "persistence", "Recorded by MaterialEditor in the card (ExtData com.deathweasel.bepinex.materialeditor) at card.save. A null value removes the edit and restores the original." }
            };
        }

        private static string FormatColor(Color c) { return ShaderProps.FormatColor(c.r, c.g, c.b, c.a); }
    }
}
