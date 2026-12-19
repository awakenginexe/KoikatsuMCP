using System;
using System.Collections.Generic;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>
    /// Reads and writes registry parameters on the live ChaControl. A write stores the card value, then calls the same
    /// ChaControl refresh methods the Maker UI calls (docs/reference/maker-parameters.md sections 6 and 7). Heavy refreshes
    /// (composite skin textures, eye materials) are batched once per call. Main thread only.
    /// </summary>
    internal sealed class ParamApplier
    {
        private static readonly Dictionary<string, Action<ChaControl>> Methods = BuildMethods();

        private readonly ChaControl cc;

        public ParamApplier(ChaControl cc) { this.cc = cc; }

        private static Dictionary<string, Action<ChaControl>> BuildMethods()
        {
            Dictionary<string, Action<ChaControl>> m = new Dictionary<string, Action<ChaControl>>();
            m["ChangeSettingFaceDetail"] = c => c.ChangeSettingFaceDetail();
            m["ChangeSettingFaceDetailPower"] = c => c.ChangeSettingFaceDetailPower();
            m["ChangeSettingCheekGlossPower"] = c => c.ChangeSettingCheekGlossPower();
            m["ChangeSettingEyebrow"] = c => c.ChangeSettingEyebrow();
            m["ChangeSettingEyebrowColor"] = c => c.ChangeSettingEyebrowColor();
            m["ChangeSettingNose"] = c => c.ChangeSettingNose();
            m["ChangeSettingEyeHiUp"] = c => c.ChangeSettingEyeHiUp();
            m["ChangeSettingEyeHiUpColor"] = c => c.ChangeSettingEyeHiUpColor();
            m["ChangeSettingEyeHiDown"] = c => c.ChangeSettingEyeHiDown();
            m["ChangeSettingEyeHiDownColor"] = c => c.ChangeSettingEyeHiDownColor();
            m["ChangeSettingEyeHLUpPosY"] = c => c.ChangeSettingEyeHLUpPosY();
            m["ChangeSettingEyeHLDownPosY"] = c => c.ChangeSettingEyeHLDownPosY();
            m["ChangeSettingEyePosX"] = c => c.ChangeSettingEyePosX();
            m["ChangeSettingEyePosY"] = c => c.ChangeSettingEyePosY();
            m["ChangeSettingEyeScaleWidth"] = c => c.ChangeSettingEyeScaleWidth();
            m["ChangeSettingEyeScaleHeight"] = c => c.ChangeSettingEyeScaleHeight();
            m["ChangeSettingEyelineUp"] = c => c.ChangeSettingEyelineUp();
            m["ChangeSettingEyelineDown"] = c => c.ChangeSettingEyelineDown();
            m["ChangeSettingEyelineColor"] = c => c.ChangeSettingEyelineColor();
            m["VisibleDoubleTooth"] = c => c.VisibleDoubleTooth();
            m["ChangeSettingEyeShadow"] = c => c.ChangeSettingEyeShadow();
            m["ChangeSettingEyeShadowColor"] = c => c.ChangeSettingEyeShadowColor();
            m["ChangeSettingLip"] = c => c.ChangeSettingLip();
            m["ChangeSettingLipColor"] = c => c.ChangeSettingLipColor();
            m["ChangeSettingLipGlossPower"] = c => c.ChangeSettingLipGlossPower();
            m["ChangeSettingNip"] = c => c.ChangeSettingNip();
            m["ChangeSettingNipColor"] = c => c.ChangeSettingNipColor();
            m["ChangeSettingNipGlossPower"] = c => c.ChangeSettingNipGlossPower();
            m["ChangeSettingAreolaSize"] = c => c.ChangeSettingAreolaSize();
            m["ChangeSettingUnderhair"] = c => c.ChangeSettingUnderhair();
            m["ChangeSettingUnderhairColor"] = c => c.ChangeSettingUnderhairColor();
            m["VisibleAddBodyLine"] = c => c.VisibleAddBodyLine();
            m["ChangeSettingBodyDetail"] = c => c.ChangeSettingBodyDetail();
            m["ChangeSettingBodyDetailPower"] = c => c.ChangeSettingBodyDetailPower();
            m["ChangeSettingSkinGlossPower"] = c => c.ChangeSettingSkinGlossPower();
            m["ChangeSettingNailGlossPower"] = c => c.ChangeSettingNailGlossPower();
            m["UpdateBustSoftness"] = c => c.UpdateBustSoftness();
            m["UpdateBustGravity"] = c => c.UpdateBustGravity();
            m["SetForegroundEyesAndEyebrow"] = c => c.SetForegroundEyesAndEyebrow();
            foreach (string name in ApplyTokens.Methods)
                if (!m.ContainsKey(name)) throw new InvalidOperationException("ParamApplier has no call for apply method " + name);
            if (m.Count != ApplyTokens.Methods.Length) throw new InvalidOperationException("ParamApplier and ApplyTokens.Methods disagree.");
            return m;
        }

        // ------------------------------------------------------------------ read

        private object Root(char root)
        {
            switch (root)
            {
                case 'F': return cc.fileFace;
                case 'B': return cc.fileBody;
                default: return cc.fileFace.baseMakeup;
            }
        }

        /// <summary>Current stored value in canonical form (double, long, bool, float[4]).</summary>
        public object Read(ParamDef d)
        {
            switch (d.Kind)
            {
                case TargetKind.ShapeFace: return (double)cc.GetShapeFaceValue(d.ShapeIndex);
                case TargetKind.ShapeBody: return (double)cc.GetShapeBodyValue(d.ShapeIndex);
            }
            object raw = FieldPath.Get(Root(d.Root), d.Path);
            switch (d.Type)
            {
                case ParamType.Float: return (double)Convert.ToSingle(raw);
                case ParamType.Bool: return (bool)raw;
                case ParamType.Color:
                    Color c = (Color)raw;
                    return new[] { c.r, c.g, c.b, c.a };
                default: return Convert.ToInt64(raw);
            }
        }

        public Dictionary<string, object> Snapshot(IList<ParamDef> defs)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            foreach (ParamDef d in defs) res[d.Key] = Read(d);
            return res;
        }

        // ------------------------------------------------------------------ write

        /// <summary>
        /// Writes the plan (already validated and in apply order). If a step throws, the values in <paramref name="rollback"/> are written back
        /// (best effort) and the exception propagates, so a failure never leaves a half-applied batch behind.
        /// </summary>
        public void Apply(IList<PlanItem> plan, IList<PlanItem> rollback)
        {
            try
            {
                Write(plan);
            }
            catch
            {
                try { Write(rollback); }
                catch (Exception) { /* the original failure is the useful one */ }
                throw;
            }
        }

        private sealed class Batch
        {
            public readonly bool[] FaceTex = new bool[7], FaceCol = new bool[7], FaceLay = new bool[7];
            public readonly bool[] BodyTex = new bool[6], BodyCol = new bool[6], BodyLay = new bool[6];
            public readonly bool[][] Eye = { new bool[3], new bool[3] };
            public bool WhiteTex, WhiteColor, AnyWhite, ShapeUpdate;
            public readonly List<string> Methods = new List<string>();
        }

        private void Write(IList<PlanItem> plan)
        {
            Batch b = new Batch();
            foreach (PlanItem item in plan)
            {
                ParamDef d = item.Def;
                bool isHead = false;
                foreach (ApplyOp op in d.Ops) if (op.Kind == ApplyKind.Head) isHead = true;

                if (d.Kind == TargetKind.ShapeFace) cc.SetShapeFaceValue(d.ShapeIndex, (float)(double)item.Value);
                else if (d.Kind == TargetKind.ShapeBody) cc.SetShapeBodyValue(d.ShapeIndex, (float)(double)item.Value);
                else if (isHead) cc.ChangeHead((int)(long)item.Value, false); // assigns fileFace.headId itself
                else FieldPath.Set(Root(d.Root), d.Path, ToGame(d, item.Value));

                foreach (ApplyOp op in d.Ops) Collect(b, op);
            }

            foreach (string name in b.Methods) Methods[name](cc);
            for (int lr = 0; lr < 2; lr++)
            {
                bool[] e = b.Eye[lr];
                if (e[0] || e[1] || e[2]) cc.ChangeSettingEye((byte)lr, e[0], e[1], e[2]);
            }
            if (b.AnyWhite) cc.ChangeSettingWhiteOfEye(b.WhiteTex, b.WhiteColor);

            if (Any(b.FaceTex) || Any(b.FaceCol) || Any(b.FaceLay))
            {
                cc.AddUpdateCMFaceTexFlags(b.FaceTex[0], b.FaceTex[1], b.FaceTex[2], b.FaceTex[3], b.FaceTex[4], b.FaceTex[5], b.FaceTex[6]);
                cc.AddUpdateCMFaceColorFlags(b.FaceCol[0], b.FaceCol[1], b.FaceCol[2], b.FaceCol[3], b.FaceCol[4], b.FaceCol[5], b.FaceCol[6]);
                cc.AddUpdateCMFaceLayoutFlags(b.FaceLay[2], b.FaceLay[3], b.FaceLay[6]);
                cc.CreateFaceTexture();
                cc.SetFaceBaseMaterial();
            }
            if (Any(b.BodyTex) || Any(b.BodyCol) || Any(b.BodyLay))
            {
                cc.AddUpdateCMBodyTexFlags(b.BodyTex[0], b.BodyTex[1], b.BodyTex[2], b.BodyTex[3], b.BodyTex[4]);
                cc.AddUpdateCMBodyColorFlags(b.BodyCol[0], b.BodyCol[1], b.BodyCol[2], b.BodyCol[3], b.BodyCol[4], b.BodyCol[5]);
                cc.AddUpdateCMBodyLayoutFlags(b.BodyLay[2], b.BodyLay[3]);
                cc.CreateBodyTexture();
                cc.SetBodyBaseMaterial();
            }
            if (b.ShapeUpdate) cc.updateShape = true;
        }

        private void Collect(Batch b, ApplyOp op)
        {
            switch (op.Kind)
            {
                case ApplyKind.Method:
                    if (!b.Methods.Contains(op.Method)) b.Methods.Add(op.Method);
                    break;
                case ApplyKind.Eye:
                    b.Eye[op.Slot][0] |= op.A; b.Eye[op.Slot][1] |= op.B; b.Eye[op.Slot][2] |= op.C;
                    break;
                case ApplyKind.White:
                    b.AnyWhite = true; b.WhiteTex |= op.A; b.WhiteColor |= op.B;
                    break;
                case ApplyKind.FaceTex: b.FaceTex[op.Bit] = true; break;
                case ApplyKind.FaceColor: b.FaceCol[op.Bit] = true; break;
                case ApplyKind.FaceLayout: b.FaceLay[op.Bit] = true; break;
                case ApplyKind.BodyTex: b.BodyTex[op.Bit] = true; break;
                case ApplyKind.BodyColor: b.BodyCol[op.Bit] = true; break;
                case ApplyKind.BodyLayout: b.BodyLay[op.Bit] = true; break;
                case ApplyKind.ShapeUpdate: b.ShapeUpdate = true; break;
                case ApplyKind.LayoutPreset:
                    // what the Maker's tattoo list does: the preset id also replaces the stored placement
                    cc.fileBody.paintLayout[op.Slot] = cc.GetLayoutInfo(cc.fileBody.paintLayoutId[op.Slot]);
                    break;
            }
        }

        private static bool Any(bool[] flags)
        {
            foreach (bool f in flags) if (f) return true;
            return false;
        }

        private static object ToGame(ParamDef d, object canonical)
        {
            if (d.Type == ParamType.Color)
            {
                float[] c = (float[])canonical;
                return new Color(c[0], c[1], c[2], c[3]);
            }
            return canonical;
        }

        // ------------------------------------------------------------------ context

        /// <summary>Notes about live state that hides or changes the effect of the written rows. One line per cause.</summary>
        public List<string> Warnings(IEnumerable<ParamDef> defs)
        {
            List<string> res = new List<string>();
            List<string> seen = new List<string>();
            foreach (ParamDef d in defs)
                foreach (string m in d.Masks)
                {
                    if (seen.Contains(m)) continue;
                    seen.Add(m);
                    string w = Mask(m);
                    if (w != null) res.Add(w);
                }
            return res;
        }

        private string Mask(string mask)
        {
            ChaFileStatus st = cc.fileStatus;
            switch (mask)
            {
                case "makeup_coordinate":
                    return cc.nowCoordinate.enableMakeup
                        ? "The current outfit has its own makeup (coordinate makeup is on): the render shows that, not the base makeup written here."
                        : null;
                case "skin_gloss_status": return st.skinTuyaRate > 0f ? "status.skinTuyaRate=" + st.skinTuyaRate + " adds shine on top of body.skin.gloss." : null;
                case "nip_stand_status": return st.nipStandRate > 0f ? "status.nipStandRate=" + st.nipStandRate + " is mixed into the nipple erection." : null;
                case "mouth_mask": return st.disableMouthShapeMask ? "The mouth shape mask is on (status.disableMouthShapeMask): mouth shape sliders are ignored while it is on." : null;
                case "highlight_hidden": return st.hideEyesHighlight ? "Eye highlights are hidden (status.hideEyesHighlight), so highlight changes are not visible." : null;
                case "blush_status": return st.hohoAkaRate > 0f ? "status.hohoAkaRate=" + st.hohoAkaRate + " adds blush on top of the makeup blush." : null;
                default: return null;
            }
        }
    }
}
