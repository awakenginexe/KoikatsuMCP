using System;
using System.Collections.Generic;
using System.Reflection;
using KKABMX.Core;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker.Bones
{
    /// <summary>One existing ABMX modifier, copied into plain values.</summary>
    internal sealed class ModInfo
    {
        public string Name;
        public int Location;
        public bool BoneFound;
        public BoneValues[] Slots;

        public bool IsEmpty
        {
            get { foreach (BoneValues v in Slots) if (!v.IsDefault) return false; return true; }
        }

        /// <summary>Values of one outfit; a single-slot (all-outfits) modifier answers with its only slot.</summary>
        public BoneValues For(int outfit)
        {
            return Slots.Length > 1 ? Slots[Math.Min(Math.Max(outfit, 0), Slots.Length - 1)] : Slots[0];
        }
    }

    /// <summary>The validated write for one bone, produced by <see cref="AbmxOps.Plan"/> and applied by <see cref="AbmxOps.Apply"/>.</summary>
    internal sealed class SetItem
    {
        public BoneEdit Edit;
        public bool MakeSpecific;
        public int[] Slots;
        public BoneValues[] NewValues;
    }

    /// <summary>
    /// Every call into ABMX (KKABMX.dll) lives here, and these methods are only reached after the Chainloader says ABMX is loaded.
    /// Public signatures use plain types only, so callers never load ABMX types themselves.
    /// Edits are made in place on the existing modifier objects: ABMX applies them in its next LateUpdate and keeps its baselines.
    /// </summary>
    internal static class AbmxOps
    {
        private static FieldInfo baselineField;
        private static bool baselineFieldLooked;

        private static BoneController Ctrl(ChaControl cc)
        {
            BoneController bc = cc != null ? cc.GetComponent<BoneController>() : null;
            if (bc == null)
                throw new CommandException(ErrorCodes.NotReady, "ABMX has no bone controller on this character yet.",
                    "Wait a moment after entering the Maker or loading a card, then retry.");
            return bc;
        }

        private static IDictionary<string, GameObject> BodyBones(BoneController bc)
        {
            IDictionary<string, GameObject> bones = bc.BoneSearcher != null ? bc.BoneSearcher.GetAllBones(BoneLocation.BodyTop) : null;
            if (bones == null) throw new CommandException(ErrorCodes.NotReady, "The character's body skeleton is not available yet.", "Retry in a moment.");
            return bones;
        }

        /// <summary>Body-side modifier by bone name. Location Unknown (legacy cards) counts as body, so no duplicate is ever created.</summary>
        private static BoneModifier FindBody(BoneController bc, string name)
        {
            foreach (BoneModifier m in bc.GetAllModifiers())
                if (m.BoneLocation <= BoneLocation.BodyTop && m.BoneName == name) return m;
            return null;
        }

        private static BoneValues Read(BoneModifierData d)
        {
            return new BoneValues
            {
                Scale = new V3(d.ScaleModifier.x, d.ScaleModifier.y, d.ScaleModifier.z),
                Length = d.LengthModifier,
                Position = new V3(d.PositionModifier.x, d.PositionModifier.y, d.PositionModifier.z),
                Rotation = new V3(d.RotationModifier.x, d.RotationModifier.y, d.RotationModifier.z)
            };
        }

        private static void Write(BoneModifierData d, BoneValues v)
        {
            d.ScaleModifier = new Vector3((float)v.Scale.X, (float)v.Scale.Y, (float)v.Scale.Z);
            d.LengthModifier = (float)v.Length;
            d.PositionModifier = new Vector3((float)v.Position.X, (float)v.Position.Y, (float)v.Position.Z);
            d.RotationModifier = new Vector3((float)v.Rotation.X, (float)v.Rotation.Y, (float)v.Rotation.Z);
        }

        private static BoneModifierData[] CloneAll(BoneModifierData[] src)
        {
            BoneModifierData[] r = new BoneModifierData[src.Length];
            for (int i = 0; i < src.Length; i++) r[i] = src[i].Clone();
            return r;
        }

        /// <summary>All ABMX modifiers of the character (empty ones included).</summary>
        public static List<ModInfo> All(ChaControl cc)
        {
            List<ModInfo> l = new List<ModInfo>();
            foreach (BoneModifier m in Ctrl(cc).GetAllModifiers())
            {
                BoneModifierData[] data = m.CoordinateModifiers;
                BoneValues[] slots = new BoneValues[data.Length];
                for (int i = 0; i < data.Length; i++) slots[i] = Read(data[i]);
                l.Add(new ModInfo { Name = m.BoneName, Location = (int)m.BoneLocation, BoneFound = m.BoneTransform != null, Slots = slots });
            }
            return l;
        }

        public static Dictionary<string, object> Status(ChaControl cc)
        {
            BoneController bc = Ctrl(cc);
            int total = 0, nonEmpty = 0, accessory = 0, perOutfit = 0, unresolved = 0;
            foreach (BoneModifier m in bc.GetAllModifiers())
            {
                total++;
                if (m.IsEmpty()) continue;
                nonEmpty++;
                if (m.BoneLocation >= BoneLocation.Accessory) accessory++;
                if (m.IsCoordinateSpecific()) perOutfit++;
                if (m.BoneTransform == null) unresolved++;
            }
            Dictionary<string, object> d = new Dictionary<string, object>
            {
                { "modifiers", total }, { "nonEmpty", nonEmpty }, { "accessoryLocated", accessory }, { "outfitSpecific", perOutfit },
                { "unresolved", unresolved }, { "needsFullRefresh", bc.NeedsFullRefresh }, { "needsBaselineUpdate", bc.NeedsBaselineUpdate },
                { "baselineKnown", BaselineKnown(bc) }
            };
            return d;
        }

        private static FieldInfo uiEventField;
        private static bool uiEventLooked;

        /// <summary>
        /// Raises the controller's NewDataLoaded event, which ABMX's Maker sliders listen to. Used instead of NeedsFullRefresh because that
        /// path also calls MakeModifiersBackup, which would change what ABMX's own Reset button restores. False when the event cannot be raised.
        /// </summary>
        public static bool NotifyUi(ChaControl cc)
        {
            BoneController bc = cc != null ? cc.GetComponent<BoneController>() : null;
            if (bc == null) return false;
            if (!uiEventLooked)
            {
                uiEventLooked = true;
                uiEventField = typeof(BoneController).GetField("NewDataLoaded", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            }
            EventHandler h = uiEventField != null ? uiEventField.GetValue(bc) as EventHandler : null;
            if (h == null) return false;
            h(bc, EventArgs.Empty);
            return true;
        }

        /// <summary>
        /// Diagnostic: ABMX slider groups whose bone modifier holds a non-default value that none of the group's sliders currently shows
        /// (a stale ABMX panel). Plain-type result.
        /// </summary>
        public static Dictionary<string, object> UiCheck(ChaControl cc)
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            List<KKABMX.GUI.KKABMX_GUI.SliderData> groups = KKABMX.GUI.KKABMX_GUI.SpawnedSliders;
            res["slider_groups"] = groups == null ? 0 : groups.Count;
            if (groups == null) return res;
            BoneController bc = Ctrl(cc);
            ChaFileDefine.CoordinateType coord = (ChaFileDefine.CoordinateType)cc.fileStatus.coordinateType;
            int modified = 0, stale = 0;
            List<object> examples = new List<object>();
            foreach (KKABMX.GUI.KKABMX_GUI.SliderData g in groups)
            {
                foreach (string bone in g.GetAffectedBones())
                {
                    BoneModifier m = FindBody(bc, bone);
                    BoneModifierData d = m != null ? (m.GetModifier(coord) ?? m.CoordinateModifiers[0]) : null;
                    if (d == null || Read(d).IsDefault) break;
                    modified++;
                    bool shown = false;
                    foreach (KKAPI.Maker.UI.MakerSlider s in g.Sliders)
                    {
                        float v = s.Value;
                        if (Math.Abs(v - d.ScaleModifier.x) < 0.011f || Math.Abs(v - d.ScaleModifier.y) < 0.011f
                            || Math.Abs(v - d.ScaleModifier.z) < 0.011f || Math.Abs(v - d.LengthModifier) < 0.011f) shown = true;
                    }
                    if (!shown)
                    {
                        stale++;
                        if (examples.Count < 5) examples.Add(new Dictionary<string, object> { { "bone", bone }, { "scale", Read(d).ToJson() } });
                    }
                    break;
                }
            }
            res["groups_with_modifier"] = modified;
            res["stale"] = stale;
            res["examples"] = examples;
            return res;
        }

        /// <summary>Diagnostic: moves the ABMX Maker slider that edits <paramref name="bone"/> the way a person dragging it would. Null on success, else the reason.</summary>
        public static string TouchSlider(string bone, float value)
        {
            List<KKABMX.GUI.KKABMX_GUI.SliderData> groups = KKABMX.GUI.KKABMX_GUI.SpawnedSliders;
            if (groups == null) return "ABMX has no Maker sliders (outside the Maker, or sliders disabled in its config)";
            foreach (KKABMX.GUI.KKABMX_GUI.SliderData g in groups)
                foreach (string b in g.GetAffectedBones())
                {
                    if (b != bone) continue;
                    if (g.Sliders.Length == 0) return "the slider group of " + bone + " has no sliders";
                    g.Sliders[0].Value = value; // raises ValueChanged, which ABMX's own handler writes into the bone modifier
                    return null;
                }
            return "no ABMX slider group edits " + bone;
        }

        /// <summary>ABMX measures its baselines a couple of frames after a card load; edits made earlier would be measured wrongly.</summary>
        public static bool BaselineKnown(ChaControl cc)
        {
            BoneController bc = cc != null ? cc.GetComponent<BoneController>() : null;
            return bc == null || BaselineKnown(bc); // no controller: nothing to wait for
        }

        private static bool BaselineKnown(BoneController bc)
        {
            if (!baselineFieldLooked)
            {
                baselineFieldLooked = true;
                baselineField = typeof(BoneController).GetField("_baselineKnown", BindingFlags.Instance | BindingFlags.NonPublic);
            }
            if (baselineField == null) return true; // cannot tell; callers still wait a fixed number of frames
            object v = baselineField.GetValue(bc);
            return v is bool && (bool)v;
        }

        /// <summary>Names from <paramref name="names"/> that do not exist in this body's skeleton.</summary>
        public static List<string> MissingBones(ChaControl cc, ICollection<string> names)
        {
            IDictionary<string, GameObject> bones = BodyBones(Ctrl(cc));
            List<string> missing = new List<string>();
            foreach (string n in names) if (!bones.ContainsKey(n)) missing.Add(n);
            return missing;
        }

        // ----- set -----

        /// <summary>Validate everything before touching anything: bones exist on this body, results are inside the allowed ranges.</summary>
        public static List<SetItem> Plan(ChaControl cc, List<BoneEdit> edits, bool relative, CoordSel sel)
        {
            BoneController bc = Ctrl(cc);
            IDictionary<string, GameObject> bones = BodyBones(bc);
            int outfit = cc.fileStatus.coordinateType;
            int count = cc.chaFile.coordinate.Length;

            List<string> missing = new List<string>();
            List<string> errors = new List<string>();
            List<SetItem> plan = new List<SetItem>();
            foreach (BoneEdit e in edits)
            {
                if (!bones.ContainsKey(e.Name)) { missing.Add(e.Name); continue; }
                BoneModifier m = FindBody(bc, e.Name);
                int len = m != null ? m.CoordinateModifiers.Length : 1;
                bool make;
                int[] slots = sel.PlanSlots(len, outfit, count, out make);
                BoneValues[] values = new BoneValues[slots.Length];
                for (int i = 0; i < slots.Length; i++)
                {
                    BoneValues current = m == null ? new BoneValues() : Read(m.CoordinateModifiers[make ? 0 : slots[i]]);
                    values[i] = BoneRules.Compose(current, e, relative);
                    errors.AddRange(BoneRules.Validate(e.Name, e.Entry, values[i]));
                }
                plan.Add(new SetItem { Edit = e, MakeSpecific = make, Slots = slots, NewValues = values });
            }
            if (missing.Count > 0)
                throw new CommandException(ErrorCodes.NotFound, "This character's skeleton has no bone named: " + string.Join(", ", missing.ToArray()) + ".",
                    "Uncensor/body mods can rename or drop bones. Nothing was changed.", new Dictionary<string, object> { { "missing", missing } });
            if (errors.Count > 0)
                throw new CommandException(ErrorCodes.BadArgs, errors[0] + (errors.Count > 1 ? " (+" + (errors.Count - 1) + " more)" : ""),
                    "Nothing was changed. Fix the values and resend the whole call.", new Dictionary<string, object> { { "errors", errors } });
            return plan;
        }

        private static bool SameData(BoneModifierData[] a, BoneModifierData[] b)
        {
            if (a == null) a = new[] { new BoneModifierData() };
            if (b == null) b = new[] { new BoneModifierData() };
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (Vector3.Distance(a[i].ScaleModifier, b[i].ScaleModifier) > 1e-4f) return false;
                if (Vector3.Distance(a[i].PositionModifier, b[i].PositionModifier) > 1e-4f) return false;
                if (Vector3.Distance(a[i].RotationModifier, b[i].RotationModifier) > 1e-4f) return false;
                if (Math.Abs(a[i].LengthModifier - b[i].LengthModifier) > 1e-4f) return false;
            }
            return true;
        }

        /// <summary>
        /// Snapshot of the named modifiers taken now. <paramref name="undo"/> puts them back (and empties ones that did not exist before),
        /// except a bone that was changed after <paramref name="seal"/> ran (a person moved its ABMX slider): that one is left alone and reported.
        /// Call <paramref name="seal"/> once the edit and the UI refresh are done.
        /// </summary>
        public static void CaptureUndo(ChaControl cc, ICollection<string> names, out Action<List<string>> undo, out Action seal)
        {
            BoneController bc = Ctrl(cc);
            List<string> order = new List<string>();
            Dictionary<string, BoneModifierData[]> before = new Dictionary<string, BoneModifierData[]>();
            Dictionary<string, BoneModifierData[]> after = new Dictionary<string, BoneModifierData[]>();
            foreach (string n in names)
            {
                BoneModifier m = FindBody(bc, n);
                order.Add(n);
                before[n] = m != null ? CloneAll(m.CoordinateModifiers) : null;
            }
            bool sealedOnce = false;
            seal = delegate
            {
                BoneController c = Ctrl(cc);
                foreach (string n in order)
                {
                    BoneModifier m = FindBody(c, n);
                    after[n] = m != null ? CloneAll(m.CoordinateModifiers) : null;
                }
                sealedOnce = true;
            };
            undo = delegate (List<string> notes)
            {
                BoneController c = Ctrl(cc);
                foreach (string n in order)
                {
                    BoneModifier m = FindBody(c, n);
                    BoneModifierData[] snap = before[n];
                    BoneModifierData[] now = m != null ? m.CoordinateModifiers : null;
                    if (SameData(now, snap)) continue;
                    if (sealedOnce && !SameData(now, after[n]))
                    {
                        notes.Add("Bone " + n + " was changed after this edit, so undo left it alone.");
                        continue;
                    }
                    if (snap != null)
                    {
                        if (m == null) m = c.GetOrAddModifier(n, BoneLocation.BodyTop);
                        m.CoordinateModifiers = CloneAll(snap);
                    }
                    else if (m != null) m.CoordinateModifiers = new[] { new BoneModifierData() };
                }
            };
        }

        public static void Apply(ChaControl cc, List<SetItem> plan)
        {
            BoneController bc = Ctrl(cc);
            int count = cc.chaFile.coordinate.Length;
            foreach (SetItem it in plan)
            {
                BoneModifier m = FindBody(bc, it.Edit.Name) ?? bc.GetOrAddModifier(it.Edit.Name, BoneLocation.BodyTop);
                if (it.MakeSpecific && m.CoordinateModifiers.Length <= 1) m.MakeCoordinateSpecific(count);
                for (int i = 0; i < it.Slots.Length; i++) Write(m.CoordinateModifiers[it.Slots[i]], it.NewValues[i]);
            }
        }

        /// <summary>What ABMX now holds for the bone (current outfit) and what the transform actually looks like right now.</summary>
        public static Dictionary<string, object> Describe(ChaControl cc, string name)
        {
            BoneController bc = Ctrl(cc);
            BoneModifier m = FindBody(bc, name);
            Dictionary<string, object> d = new Dictionary<string, object>();
            if (m == null) return d;
            BoneModifierData cur = m.GetModifier((ChaFileDefine.CoordinateType)cc.fileStatus.coordinateType) ?? m.CoordinateModifiers[0];
            d = Read(cur).ToJson();
            if (m.IsCoordinateSpecific()) d["perOutfit"] = true;
            if (m.BoneTransform != null)
            {
                Vector3 s = m.BoneTransform.localScale;
                d["liveLocalScale"] = new V3(s.x, s.y, s.z).ToJson();
            }
            if (cur.HasLength() && !m.CanApplyLength())
                d["lengthNote"] = "length has no visible effect on this bone (its local position is zero).";
            return d;
        }

        /// <summary>Clear the named body modifiers (all non-empty body modifiers when null). Returns the names that really changed.</summary>
        public static List<string> Reset(ChaControl cc, List<string> names, out Action<List<string>> undo, out Action seal)
        {
            BoneController bc = Ctrl(cc);
            List<string> targets = new List<string>();
            if (names == null)
            {
                foreach (BoneModifier m in bc.GetAllModifiers())
                    if (m.BoneLocation <= BoneLocation.BodyTop && !m.IsEmpty()) targets.Add(m.BoneName);
            }
            else
            {
                foreach (string n in names)
                {
                    BoneModifier m = FindBody(bc, n);
                    if (m != null && !m.IsEmpty()) targets.Add(n);
                }
            }
            undo = null;
            seal = null;
            if (targets.Count > 0) CaptureUndo(cc, targets, out undo, out seal);
            foreach (string n in targets)
                foreach (BoneModifierData d in FindBody(bc, n).CoordinateModifiers) d.Clear();
            return targets;
        }

        // ----- checkpoints -----

        /// <summary>Digest of the native shape values and the saved-to-card ABMX modifiers (same rule ABMX uses when it writes the card).</summary>
        public static void Digest(ChaControl cc, out string shapes, out string abmx, out int abmxCount)
        {
            shapes = Fingerprint.Shapes(cc.fileFace.shapeValueFace, cc.fileBody.shapeValueBody);
            BoneController bc = Ctrl(cc);
            List<ModLine> lines = new List<ModLine>();
            foreach (BoneModifier m in bc.GetAllModifiers())
            {
                if (m.BoneTransform == null && m.BoneLocation < BoneLocation.Accessory) continue;
                ModLine ml = new ModLine { Name = m.BoneName, Location = (int)m.BoneLocation };
                foreach (BoneModifierData d in m.CoordinateModifiers) ml.Slots.Add(Read(d));
                lines.Add(ml);
            }
            abmx = Fingerprint.Modifiers(lines, out abmxCount);
        }
    }
}
