using System;
using System.Collections.Generic;

namespace KoikatuMakerMCP.Maker.Bones
{
    /// <summary>
    /// Bones the vanilla shape-slider code may write (membership of the game's own shape enums, read from the decompiled
    /// ShapeBodyInfoFemale.DstName, ShapeHeadInfoFemale.DstBoneName and ShapeHandInfo.DstName). A bone listed here can be
    /// moved by the native sliders, so an ABMX edit on it composes with them and ABMX re-baselines it after slider writes.
    /// </summary>
    internal static class VanillaBones
    {
        public static readonly string[] Body =
        {
            "cf_d_bnip01_L", "cf_d_bnip01_R", "cf_d_bust01_L", "cf_d_bust01_R",
            "cf_d_bust02_L", "cf_d_bust02_R", "cf_d_bust03_L", "cf_d_bust03_R",
            "cf_d_kokan", "cf_d_sk_00_00", "cf_d_sk_01_00", "cf_d_sk_02_00",
            "cf_d_sk_03_00", "cf_d_sk_04_00", "cf_d_sk_05_00", "cf_d_sk_06_00",
            "cf_d_sk_07_00", "cf_d_sk_top", "cf_hit_arm_L", "cf_hit_arm_R",
            "cf_hit_berry", "cf_hit_bust02_L", "cf_hit_bust02_R", "cf_hit_shoulder_L",
            "cf_hit_shoulder_R", "cf_hit_siri_L", "cf_hit_siri_R", "cf_hit_spine01",
            "cf_hit_spine02_L", "cf_hit_waist_L", "cf_n_height", "cf_s_arm01_L",
            "cf_s_arm01_R", "cf_s_arm02_L", "cf_s_arm02_R", "cf_s_arm03_L",
            "cf_s_arm03_R", "cf_s_bnip015_L", "cf_s_bnip015_R", "cf_s_bnip01_L",
            "cf_s_bnip01_R", "cf_s_bnip025_L", "cf_s_bnip025_R", "cf_s_bnip02_L",
            "cf_s_bnip02_R", "cf_s_bnipacc_L", "cf_s_bnipacc_R", "cf_s_bust00_L",
            "cf_s_bust00_R", "cf_s_bust01_L", "cf_s_bust01_R", "cf_s_bust02_L",
            "cf_s_bust02_R", "cf_s_bust03_L", "cf_s_bust03_R", "cf_s_forearm01_L",
            "cf_s_forearm01_R", "cf_s_forearm02_L", "cf_s_forearm02_R", "cf_s_hand_L",
            "cf_s_hand_R", "cf_s_head", "cf_s_leg01_L", "cf_s_leg01_R",
            "cf_s_leg02_L", "cf_s_leg02_R", "cf_s_leg03_L", "cf_s_leg03_R",
            "cf_s_neck", "cf_s_shoulder02_L", "cf_s_shoulder02_R", "cf_s_siri_L",
            "cf_s_siri_R", "cf_s_spine01", "cf_s_spine02", "cf_s_spine03",
            "cf_s_thigh01_L", "cf_s_thigh01_R", "cf_s_thigh02_L", "cf_s_thigh02_R",
            "cf_s_thigh03_L", "cf_s_thigh03_R", "cf_s_waist01", "cf_s_waist02",
            "cf_s_wrist_L", "cf_s_wrist_R",
        };

        public static readonly string[] Head =
        {
            "cf_J_CheekLow_s_L", "cf_J_CheekLow_s_R", "cf_J_CheekUp2_L", "cf_J_CheekUp2_R",
            "cf_J_CheekUpBase", "cf_J_CheekUp_s_L", "cf_J_CheekUp_s_R", "cf_J_ChinLow",
            "cf_J_ChinTip_Base", "cf_J_Chin_Base", "cf_J_EarBase_ry_L", "cf_J_EarBase_ry_R",
            "cf_J_EarLow_L", "cf_J_EarLow_R", "cf_J_EarUp_L", "cf_J_EarUp_R",
            "cf_J_Eye01_s_L", "cf_J_Eye01_s_R", "cf_J_Eye02_s_L", "cf_J_Eye02_s_R",
            "cf_J_Eye03_s_L", "cf_J_Eye03_s_R", "cf_J_Eye04_s_L", "cf_J_Eye04_s_R",
            "cf_J_Eye05_s_L", "cf_J_Eye05_s_R", "cf_J_Eye06_s_L", "cf_J_Eye06_s_R",
            "cf_J_Eye07_s_L", "cf_J_Eye07_s_R", "cf_J_Eye08_s_L", "cf_J_Eye08_s_R",
            "cf_J_Eye_rz_L", "cf_J_Eye_rz_R", "cf_J_Eye_tx_L", "cf_J_Eye_tx_R",
            "cf_J_Eye_tz", "cf_J_FaceBase", "cf_J_FaceLow_sx", "cf_J_FaceLow_tz",
            "cf_J_FaceUp_ty", "cf_J_FaceUp_tz", "cf_J_MayuMid_s_L", "cf_J_MayuMid_s_R",
            "cf_J_MayuTip_s_L", "cf_J_MayuTip_s_R", "cf_J_Mayu_L", "cf_J_Mayu_R",
            "cf_J_MouthBase_rx", "cf_J_MouthBase_ty", "cf_J_MouthLow", "cf_J_Mouth_L",
            "cf_J_Mouth_R", "cf_J_Mouthup", "cf_J_NoseBase_rx", "cf_J_NoseBridge_rx",
            "cf_J_NoseBridge_ty", "cf_J_Nose_tip", "cf_J_megane_rx_ear",
        };

        public static readonly string[] Hand =
        {
            "cf_j_index01_L", "cf_j_index01_R", "cf_j_index02_L", "cf_j_index02_R",
            "cf_j_index03_L", "cf_j_index03_R", "cf_j_little01_L", "cf_j_little01_R",
            "cf_j_little02_L", "cf_j_little02_R", "cf_j_little03_L", "cf_j_little03_R",
            "cf_j_middle01_L", "cf_j_middle01_R", "cf_j_middle02_L", "cf_j_middle02_R",
            "cf_j_middle03_L", "cf_j_middle03_R", "cf_j_ring01_L", "cf_j_ring01_R",
            "cf_j_ring02_L", "cf_j_ring02_R", "cf_j_ring03_L", "cf_j_ring03_R",
            "cf_j_thumb01_L", "cf_j_thumb01_R", "cf_j_thumb02_L", "cf_j_thumb02_R",
            "cf_j_thumb03_L", "cf_j_thumb03_R",
        };

        private static HashSet<string> body, head, hand;

        public static bool IsBody(string name) { return Contains(ref body, Body, name); }
        public static bool IsHead(string name) { return Contains(ref head, Head, name); }
        public static bool IsHand(string name) { return Contains(ref hand, Hand, name); }

        /// <summary>"body", "head", "hand" or null when no native shape system writes the bone.</summary>
        public static string Driver(string name)
        {
            if (IsBody(name)) return "body";
            if (IsHead(name)) return "head";
            if (IsHand(name)) return "hand";
            return null;
        }

        private static bool Contains(ref HashSet<string> cache, string[] source, string name)
        {
            if (cache == null) cache = new HashSet<string>(source, StringComparer.Ordinal);
            return cache.Contains(name);
        }
    }
}
