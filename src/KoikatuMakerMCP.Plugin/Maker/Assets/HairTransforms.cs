using System.Collections.Generic;
using ChaCustom;
using HarmonyLib;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker.Assets
{
    internal static class HairTransforms
    {
        // ChangeHair creates a fresh root but does not apply PartsInfo.pos/rot/scl.
        // A gameplay scene can have several characters using the same hair slot.
        private sealed class Basis : MonoBehaviour
        {
            public Vector3 Pos, Scale;
            public Quaternion Rotation;
        }
        internal static void Register()
        {
            // Both sync and async ChangeHair finish with this call after creating the part.
            new Harmony(Plugin.GUID).Patch(AccessTools.Method(typeof(ChaControl), nameof(ChaControl.ChangeShakeHair)),
                postfix: new HarmonyMethod(typeof(HairTransforms), nameof(ApplyLoadedPart)));
        }

        private static bool Supported(ChaControl cc, int k)
        {
            return cc.objHair[k] != null && cc.cusHairCmp[k] != null
                && cc.objHair[k].GetComponentInChildren<Renderer>(true) != null;
        }

        public static object Describe(ChaControl cc, int k)
        {
            var h = cc.fileHair.parts[k];
            bool supported = Supported(cc, k);
            return new Dictionary<string, object> {
                { "target", AssetWorn.HairNames[k] }, { "supported", supported }, { "applied", supported && Applied(cc.objHair[k].transform, h) },
                { "pos", AssetWorn.Vec(h.pos * 100f) }, { "rot", AssetWorn.Vec(h.rot) }, { "scl", AssetWorn.Vec(h.scl) }
            };
        }

        private static bool Within(Vector3 v, float min, float max)
        {
            return v.x >= min && v.x <= max && v.y >= min && v.y <= max && v.z >= min && v.z <= max;
        }

        public static void Set(ChaControl cc, int k, Vector3 pos, Vector3 rot, Vector3 scale)
        {
            var h = cc.fileHair.parts[k];
            h.pos = pos; h.rot = rot; h.scl = scale;
            ApplyLoadedPart(cc, k);
        }

        private static bool IsDefault(ChaFileHair.PartsInfo h)
        {
            return h.pos == Vector3.zero && h.rot == Vector3.zero && h.scl == Vector3.one;
        }

        private static bool Applied(Transform root, ChaFileHair.PartsInfo h)
        {
            Basis b = root.GetComponent<Basis>();
            if (b == null) return IsDefault(h);
            return root.localPosition == b.Pos + h.pos && root.localScale == Vector3.Scale(b.Scale, h.scl)
                && Quaternion.Angle(root.localRotation, b.Rotation * Quaternion.Euler(h.rot)) < .1f;
        }

        private static void ApplyLoadedPart(ChaControl __instance, int parts)
        {
            var cc = __instance;
            if (parts < 0 || parts >= cc.fileHair.parts.Length || cc.objHair[parts] == null) return;
            var h = cc.fileHair.parts[parts];
            if (!Within(h.pos, -.5f, .5f) || !Within(h.rot, -360, 360) || !Within(h.scl, .1f, 3f)) return;
            Transform root = cc.objHair[parts].transform;
            Basis b = root.GetComponent<Basis>();
            if (b == null)
            {
                if (IsDefault(h) || !Supported(cc, parts)) return;
                b = root.gameObject.AddComponent<Basis>();
                b.Pos = root.localPosition;
                b.Rotation = root.localRotation;
                b.Scale = root.localScale;
            }
            root.localPosition = b.Pos + h.pos;
            root.localRotation = b.Rotation * Quaternion.Euler(h.rot);
            root.localScale = Vector3.Scale(b.Scale, h.scl);
        }

        private static Vector3 Read(CommandContext ctx, string key, Vector3 current, float min, float max)
        {
            float[] v = AssetApply.Vec3(ctx, key);
            if (v == null) return current;
            Vector3 value = new Vector3(v[0], v[1], v[2]);
            if (!Within(value, min, max)) throw new CommandException(ErrorCodes.BadArgs, key + " must be in " + min + ".." + max + ".");
            return value;
        }

        public static object Run(Plugin p, CommandContext ctx)
        {
            AssetTarget target = AssetApply.RequireTarget(ctx);
            if (target.Kind != "hair") throw new CommandException(ErrorCodes.BadArgs, "Choose a hair part from asset_worn.");
            ChaControl cc = CustomBase.Instance.chaCtrl;
            int k = target.Index;
            if (ctx.Has("pos") || ctx.Has("rot") || ctx.Has("scl"))
            {
                if (!Supported(cc, k)) throw new CommandException(ErrorCodes.Unsupported, "This hair slot has no movable piece.");
                var h = cc.fileHair.parts[k];
                Vector3 pos = h.pos, rot = h.rot, scale = h.scl;
                int id = h.id;
                Set(cc, k, Read(ctx, "pos", pos * 100f, -50, 50) * 0.01f, Read(ctx, "rot", rot, -360, 360), Read(ctx, "scl", scale, .1f, 3f));
                Vector3 writtenPos = h.pos, writtenRot = h.rot, writtenScale = h.scl;
                p.Undo.PushNoted("hair.transform " + target.Name, p.Clock.ElapsedMilliseconds, delegate(List<string> notes)
                {
                    if (!Supported(cc, k) || cc.fileHair.parts[k].id != id)
                        throw new CommandException(ErrorCodes.Conflict, "The hair piece changed.");
                    var now = cc.fileHair.parts[k];
                    if (now.pos != writtenPos || now.rot != writtenRot || now.scl != writtenScale)
                        notes.Add("Kept later edits to " + target.Name + " placement.");
                    Set(cc, k, now.pos == writtenPos ? pos : now.pos, now.rot == writtenRot ? rot : now.rot,
                        now.scl == writtenScale ? scale : now.scl);
                });
            }
            return Describe(cc, k);
        }
    }
}
