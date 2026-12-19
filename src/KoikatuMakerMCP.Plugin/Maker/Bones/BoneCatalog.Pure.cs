using System;
using System.Collections.Generic;

namespace KoikatuMakerMCP.Maker.Bones
{
    /// <summary>One curated bone (or an L/R pair, listed once). Ranges are the hard limits bone.set enforces.</summary>
    internal sealed class BoneEntry
    {
        /// <summary>Bone name; for pairs the name without the _L/_R suffix.</summary>
        public string Id;
        public bool Pair;
        public string Group;
        public string Label;
        public string Effect;
        public double ScaleMin;
        public double ScaleMax;
        /// <summary>Largest allowed length factor; 0 = ABMX does not offer length for this bone (length stays 1).</summary>
        public double LengthMax;
        /// <summary>Which native sliders also move this bone ("chara.shape body 1"); null = none known.</summary>
        public string Vanilla;

        /// <summary>The name shown in lists and accepted by bone.set for both sides at once: "cf_s_arm01_LR".</summary>
        public string ListName { get { return Pair ? Id + "_LR" : Id; } }

        public string[] Names()
        {
            return Pair ? new[] { Id + "_L", Id + "_R" } : new[] { Id };
        }

        /// <summary>"body", "head", "hand" (a native shape system writes this bone) or null.</summary>
        public string Driver { get { return VanillaBones.Driver(Pair ? Id + "_L" : Id); } }

        /// <summary>Animated joints (cf_j_*): position/rotation edits pin that part of the pose to the baseline ABMX measured.</summary>
        public bool IsJoint { get { return Id.StartsWith("cf_j_", StringComparison.Ordinal); } }
    }

    /// <summary>A client-supplied bone key resolved to concrete bone names.</summary>
    internal sealed class ResolvedBone
    {
        public BoneEntry Entry;
        public string[] Names;
    }

    /// <summary>
    /// Curated, AI-friendly bone catalog: the body/face/limb bones whose ABMX scale or length visibly changes proportions.
    /// Source: ABMX GUI catalogue (InterfaceData.cs: labels, slider maxima, which bones offer length) and BoneTooltips.txt;
    /// vanilla-driven flags come from the game's own shape enums (VanillaBones). Collision, nipple, genital and skirt bones
    /// are deliberately left out. Which bones exist on a given body is checked at run time (uncensor bodies differ).
    /// </summary>
    internal static class BoneCatalog
    {
        public static readonly string[] Groups =
        {
            "body", "head", "face", "neck", "shoulder", "chest", "torso", "waist", "hip", "arm", "hand", "finger", "leg", "foot"
        };

        public const double DefaultScaleMin = 0.05;
        public const double ExtraScaleMax = 6.0;

        public static readonly List<BoneEntry> All = Build();

        private static List<BoneEntry> Build()
        {
            List<BoneEntry> l = new List<BoneEntry>();
            // body
            Add(l, "cf_n_height", false, "body", "Entire body", "Uniform size of the whole character.", 1.5, 0, "chara.shape body 0").ScaleMin = 0.5;

            // head
            Add(l, "cf_s_head", false, "head", "Head + upper neck", "Head size relative to the body (also thickens the upper neck).", 3, 0, "chara.shape body 1");
            Add(l, "cf_J_FaceBase", false, "head", "Head base", "Whole skull/face block; length moves the head along the neck.", 3, 5, "chara.shape face 0");
            Add(l, "cf_J_FaceUp_ty", false, "head", "Upper head", "Forehead and eye-region block.", 3, 0, "chara.shape face 2,3");
            Add(l, "cf_J_FaceUp_tz", false, "head", "Upper front head", "Brow ridge and eye plate (forehead depth).", 3, 0, "chara.shape face 1");
            Add(l, "cf_J_FaceLow_tz", false, "head", "Lower face", "Lower face block including the mouth.", 3, 0, "chara.shape face 4");
            Add(l, "cf_J_FaceLow_sx", false, "head", "Lower face (no mouth)", "Lower face width without moving the mouth.", 3, 0, "chara.shape face 5");

            // neck
            Add(l, "cf_s_neck", false, "neck", "Neck thickness", "Neck girth.", 4, 0, "chara.shape body 2,3");
            Add(l, "cf_j_neck", false, "neck", "Neck length", "Neck joint: length stretches the neck (head moves with it); scale also scales the head.", 3, 2, null);

            // face: jaw and chin
            Add(l, "cf_J_Chin_Base", false, "face", "Jaw", "Jaw and chin base.", 3, 0, "chara.shape face 8,9,10");
            Add(l, "cf_J_ChinLow", false, "face", "Under-jaw", "Under-jaw / chin block.", 3, 0, "chara.shape face 6");
            Add(l, "cf_J_ChinTip_Base", false, "face", "Chin tip", "Chin tip size.", 3, 0, "chara.shape face 11,12,13");
            Add(l, "cf_J_MouthCavity", false, "face", "Mouth interior", "Mouth interior; shrink it to stop teeth clipping when the mouth is scaled.", 1.5, 0, null);

            // face: cheeks
            Add(l, "cf_J_CheekUpBase", false, "face", "Cheek (all)", "All cheek bones as a group.", 3, 0, "chara.shape face 18");
            Add(l, "cf_J_CheekUp2", true, "face", "Cheekbone", "Cheekbone (zygomatic) size.", 3, 0, "chara.shape face 14,15");
            Add(l, "cf_J_CheekUp_s", true, "face", "Lower cheek", "Cheek below the cheekbone (the game names it 'up').", 3, 0, "chara.shape face 16,17");
            Add(l, "cf_J_CheekLow_s", true, "face", "Jaw-side cheek", "Lowest cheek part around the jaw.", 3, 0, "chara.shape face 7");

            // face: ears
            Add(l, "cf_J_EarBase_ry", true, "face", "Ear", "Whole ear; length offsets it from the head.", 3, 1.5, "chara.shape face 47,48,49");
            Add(l, "cf_J_EarUp", true, "face", "Upper ear", "Top of the ear.", 3, 0, "chara.shape face 50");
            Add(l, "cf_J_EarLow", true, "face", "Ear lobe", "Lower ear / lobe.", 3, 0, "chara.shape face 51");

            // face: eyebrows
            Add(l, "cf_J_Mayu", true, "face", "Eyebrow", "Whole eyebrow.", 5, 0, "chara.shape face 19,20,21");
            Add(l, "cf_J_MayuMid_s", true, "face", "Inner brow", "Inner end of the eyebrow.", 5, 0, "chara.shape face 22");
            Add(l, "cf_J_MayuTip_s", true, "face", "Outer brow", "Outer end (tip) of the eyebrow.", 5, 0, "chara.shape face 23");

            // face: eyes
            Add(l, "cf_J_Eye_tz", false, "face", "Both eyes", "Base of both eyeballs (scales both eyes together).", 3, 0, "chara.shape face 32");
            Add(l, "cf_J_Eye_rz", true, "face", "Eye shape A", "Eye opening size (game label: eyeball scale 1).", 3, 0, "chara.shape face 31,34,35");
            Add(l, "cf_J_Eye_tx", true, "face", "Eye shape B", "Eye block placement/size (game label: eyeball scale 2).", 3, 0, "chara.shape face 30,33");
            string[] lids =
            {
                "inner upper corner", "upper lid, inner third", "upper lid, middle", "upper lid, outer third", "outer corner",
                "lower lid, outer third", "lower lid, middle", "lower lid, inner third"
            };
            string[] lidSliders = { "36", "24", "25", "26", "37", "29", "28", "27" };
            for (int i = 0; i < lids.Length; i++)
                Add(l, "cf_J_Eye0" + (i + 1) + "_s", true, "face", "Eyelid point " + (i + 1),
                    "Eyelid/eyelash contour point at the " + lids[i] + " (numbered clockwise).", 5, 0, "chara.shape face " + lidSliders[i]);

            // face: nose
            Add(l, "cf_J_NoseBase_rx", false, "face", "Nose", "Nose block size.", 3, 0, "chara.shape face 39");
            Add(l, "cf_J_Nose_tip", false, "face", "Nose tip", "Tip of the nose.", 3, 0, "chara.shape face 38");
            Add(l, "cf_J_NoseBridge_rx", false, "face", "Nose ridge", "Nose ridge (bridge height).", 3, 0, "chara.shape face 40");
            Add(l, "cf_J_NoseBridge_ty", false, "face", "Nose bridge root", "Root of the nose bridge between the eyes.", 3, 0, "chara.shape face 1,2");

            // face: mouth
            Add(l, "cf_J_MouthBase_rx", false, "face", "Mouth A", "Whole mouth size (one of two mouth base bones).", 6, 0, "chara.shape face 43");
            Add(l, "cf_J_MouthBase_ty", false, "face", "Mouth B", "Whole mouth size (the other mouth base bone).", 6, 0, "chara.shape face 41");
            Add(l, "cf_J_Mouth", true, "face", "Mouth corner", "Mouth corner; helps against odd wrinkles at the corners.", 6, 0, "chara.shape face 42,46");
            Add(l, "cf_J_Mouthup", false, "face", "Upper lip", "Upper lip thickness/size.", 6, 0, "chara.shape face 44");
            Add(l, "cf_J_MouthLow", false, "face", "Lower lip", "Lower lip thickness/size (also moves the lower teeth a bit).", 6, 0, "chara.shape face 45");

            // shoulders, chest
            Add(l, "cf_s_shoulder02", true, "shoulder", "Shoulder muscle", "Shoulder/trapezius mass and shoulder line.", 3, 10, "chara.shape body 37,38");
            Add(l, "cf_j_shoulder", true, "shoulder", "Shoulder + whole arm", "Shoulder and the whole arm hanging from it (arm length changes too).", 3, 0, null);
            Add(l, "cf_d_bust01", true, "chest", "Breast base", "Breast, first segment (scales the segments below it too).", 3, 0, "chara.shape body 4");
            Add(l, "cf_d_bust02", true, "chest", "Breast mid", "Breast, middle segment.", 3, 0, "chara.shape body 4");
            Add(l, "cf_d_bust03", true, "chest", "Breast front", "Breast, front segment.", 3, 0, "chara.shape body 4");

            // torso, waist, hip
            Add(l, "cf_s_spine03", false, "torso", "Shoulder girdle", "Upper chest / shoulder girdle width and depth.", 3, 0, "chara.shape body 14,15");
            Add(l, "cf_s_spine02", false, "torso", "Ribcage", "Ribcage width and depth; length curves the spine.", 3, 4, "chara.shape body 16,17");
            Add(l, "cf_s_spine01", false, "torso", "Lower torso", "Lower torso; length curves the spine.", 3, 4, "chara.shape body 18,19,20");
            Add(l, "cf_s_waist01", false, "waist", "Upper waist", "Waist / upper hip width and depth.", 3, 4, "chara.shape body 22,23");
            Add(l, "cf_s_waist02", false, "waist", "Lower waist", "Lower hip width and depth.", 3, 4, "chara.shape body 24,25");
            Add(l, "cf_j_waist01", false, "waist", "Lower body", "Everything below the waist, legs included.", 3, 0, null);
            Add(l, "cf_j_waist02", false, "waist", "Hips and below", "Hips and everything below.", 3, 0, null);
            Add(l, "cf_s_siri", true, "hip", "Buttock", "Buttock size; length moves it.", 3, 10, "chara.shape body 26,27");
            Add(l, "cf_d_siri01", true, "hip", "Buttock base", "Buttock base bone (the parent of the one above).", 3, 0, null);

            // arms, hands
            Add(l, "cf_j_arm00", true, "arm", "Whole arm", "Whole arm scale; length changes the spacing from the torso.", 3, 2, null);
            Add(l, "cf_s_arm01", true, "arm", "Upper arm 1", "Upper arm, shoulder end.", 3, 0, null);
            Add(l, "cf_s_arm02", true, "arm", "Upper arm 2", "Upper arm, middle (thickness).", 3, 0, "chara.shape body 39,40");
            Add(l, "cf_s_arm03", true, "arm", "Upper arm 3", "Upper arm, elbow end.", 3, 0, null);
            Add(l, "cf_j_forearm01", true, "arm", "Forearm", "Whole forearm (and hand beyond it).", 3, 0, null);
            Add(l, "cf_s_forearm01", true, "arm", "Forearm 1", "Forearm, elbow end.", 3, 0, "chara.shape body 41,42");
            Add(l, "cf_s_forearm02", true, "arm", "Forearm 2", "Forearm, wrist end.", 3, 0, "chara.shape body 43");
            Add(l, "cf_s_wrist", true, "hand", "Wrist", "Wrist size.", 3, 0, null);
            Add(l, "cf_j_hand", true, "hand", "Hand A", "Hand and fingers together.", 3, 0, null);
            Add(l, "cf_s_hand", true, "hand", "Hand B", "Hand and fingers together (second hand bone).", 3, 0, null);
            string[] fingers = { "thumb", "index", "middle", "ring", "little" };
            foreach (string f in fingers)
                Add(l, "cf_j_" + f + "01", true, "finger", f.Substring(0, 1).ToUpperInvariant() + f.Substring(1) + " finger",
                    "Whole " + f + " finger; its other segments hang below this bone and follow it.", 3, 0, null);

            // legs, feet
            Add(l, "cf_j_thigh00", true, "leg", "Whole leg", "Whole leg scale; length changes leg spacing.", 3, 2, null);
            Add(l, "cf_s_thigh01", true, "leg", "Upper thigh", "Upper thigh width/depth.", 3, 3, "chara.shape body 28,29");
            Add(l, "cf_s_thigh02", true, "leg", "Mid thigh", "Mid thigh.", 3, 3.5, null);
            Add(l, "cf_s_thigh03", true, "leg", "Lower thigh", "Lower thigh width/depth.", 3, 4, "chara.shape body 30,31");
            Add(l, "cf_j_leg01", true, "leg", "Lower leg", "Whole lower leg (calf, ankle and foot hang below it).", 3, 0, null);
            Add(l, "cf_s_leg01", true, "leg", "Upper calf", "Shin top / upper calf.", 3, 0, "chara.shape body 32,33");
            Add(l, "cf_s_leg02", true, "leg", "Lower calf", "Calf.", 3, 0, "chara.shape body 34");
            Add(l, "cf_s_leg03", true, "leg", "Ankle", "Ankle thickness.", 3, 0, "chara.shape body 35,36");
            Add(l, "cf_j_foot", true, "foot", "Foot", "Foot scale; length changes ankle height.", 3, 2, null);
            Add(l, "cf_j_leg03", true, "foot", "Foot and lower ankle", "Foot together with the lower ankle.", 3, 0, null);
            Add(l, "cf_j_toes", true, "foot", "Toes", "Toes; length changes toe length.", 3, 2, null);
            return l;
        }

        private static BoneEntry Add(List<BoneEntry> l, string id, bool pair, string group, string label, string effect, double smax, double lmax, string vanilla)
        {
            BoneEntry e = new BoneEntry
            {
                Id = id, Pair = pair, Group = group, Label = label, Effect = effect,
                ScaleMin = DefaultScaleMin, ScaleMax = smax, LengthMax = lmax, Vanilla = vanilla
            };
            l.Add(e);
            return e;
        }

        private static Dictionary<string, ResolvedBone> byName;

        private static Dictionary<string, ResolvedBone> Index()
        {
            if (byName != null) return byName;
            Dictionary<string, ResolvedBone> d = new Dictionary<string, ResolvedBone>(StringComparer.Ordinal);
            foreach (BoneEntry e in All)
            {
                if (e.Pair)
                {
                    d[e.Id + "_LR"] = new ResolvedBone { Entry = e, Names = e.Names() };
                    d[e.Id + "_L"] = new ResolvedBone { Entry = e, Names = new[] { e.Id + "_L" } };
                    d[e.Id + "_R"] = new ResolvedBone { Entry = e, Names = new[] { e.Id + "_R" } };
                }
                else d[e.Id] = new ResolvedBone { Entry = e, Names = new[] { e.Id } };
            }
            byName = d;
            return d;
        }

        /// <summary>Resolve "cf_s_arm01_L", "cf_s_arm01_LR" (both sides) or a single bone. Returns null when it is not curated.</summary>
        public static ResolvedBone Find(string name)
        {
            ResolvedBone r;
            if (name == null || !Index().TryGetValue(name, out r)) return null;
            return r;
        }

        public static IEnumerable<string> AllNames()
        {
            foreach (BoneEntry e in All) foreach (string n in e.Names()) yield return n;
        }

        public static bool IsGroup(string group)
        {
            return Array.IndexOf(Groups, group) >= 0;
        }

        /// <summary>Case-insensitive; every whitespace-separated token must occur in the name, label, effect or group.</summary>
        public static bool Matches(BoneEntry e, string query)
        {
            if (string.IsNullOrEmpty(query)) return true;
            string hay = (e.ListName + " " + e.Label + " " + e.Effect + " " + e.Group).ToLowerInvariant();
            foreach (string t in query.ToLowerInvariant().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                if (hay.IndexOf(t, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        /// <summary>Closest curated names for a mistyped bone name (edit distance, substring and token hits), best first.</summary>
        public static List<string> Suggest(string name, int max)
        {
            return Suggest(name, AllNames(), max);
        }

        public static List<string> Suggest(string name, IEnumerable<string> pool, int max)
        {
            string q = (name ?? "").ToLowerInvariant();
            List<KeyValuePair<int, string>> scored = new List<KeyValuePair<int, string>>();
            foreach (string cand in pool)
            {
                string c = cand.ToLowerInvariant();
                int d = Distance(q, c);
                if (q.Length >= 3 && (c.IndexOf(q, StringComparison.Ordinal) >= 0 || q.IndexOf(c, StringComparison.Ordinal) >= 0)) d = Math.Min(d, 1);
                int limit = Math.Max(3, q.Length / 3);
                if (d <= limit) scored.Add(new KeyValuePair<int, string>(d, cand));
            }
            scored.Sort(delegate(KeyValuePair<int, string> a, KeyValuePair<int, string> b)
            {
                int c = a.Key.CompareTo(b.Key);
                return c != 0 ? c : string.CompareOrdinal(a.Value, b.Value);
            });
            List<string> r = new List<string>();
            foreach (KeyValuePair<int, string> kv in scored)
            {
                if (r.Count >= max) break;
                r.Add(kv.Value);
            }
            return r;
        }

        private static int Distance(string a, string b)
        {
            int[] prev = new int[b.Length + 1];
            int[] cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                }
                int[] t = prev; prev = cur; cur = t;
            }
            return prev[b.Length];
        }
    }
}
