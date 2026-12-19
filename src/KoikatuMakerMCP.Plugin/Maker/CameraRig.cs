using System;
using System.Collections.Generic;
using KoikatuMakerMCP.Core;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>Drives the Maker's orbit camera: named views framed from the live character's bounds.</summary>
    internal static class CameraRig
    {
        /// <summary>yaw: degrees around the character's vertical axis, 0 = in front, positive = toward the character's RIGHT side.</summary>
        private static readonly KeyValuePair<string, float>[] NamedYaw =
        {
            new KeyValuePair<string, float>("front", 0f),
            new KeyValuePair<string, float>("three_quarter_right", 35f),
            new KeyValuePair<string, float>("right", 90f),
            new KeyValuePair<string, float>("back", 180f),
            new KeyValuePair<string, float>("left", -90f),
            new KeyValuePair<string, float>("three_quarter_left", -35f),
        };

        public static readonly string[] Focuses = { "full", "upper", "head", "face", "eyes" };

        public sealed class ViewSpec
        {
            public string View = "front";
            public string Focus = "full";
            public float Yaw;
            public float Pitch;
            public float Fov;      // 0 = default for the focus
            public float Zoom = 1f; // > 1 moves closer
            public string Label;
        }

        public static CameraControl_Ver2 Get()
        {
            CameraControl_Ver2 cam = UnityEngine.Object.FindObjectOfType<CameraControl_Ver2>();
            if (cam == null)
                throw new CommandException(ErrorCodes.NotReady, "The Maker camera was not found.", "Poll maker.status until ready=true.");
            return cam;
        }

        /// <summary>Make the camera ignore mouse/keys; the Maker re-enables input itself on the next user mouse event.</summary>
        public static void Own(CameraControl_Ver2 cam)
        {
            cam.NoCtrlCondition = () => true;
            cam.KeyCondition = () => false;
        }

        public static ViewSpec ParseView(object o)
        {
            ViewSpec v = new ViewSpec();
            Dictionary<string, object> d = o as Dictionary<string, object>;
            string s = o as string;
            if (s != null)
            {
                int c = s.IndexOf(':');
                if (c >= 0) { v.View = s.Substring(0, c).Trim(); v.Focus = s.Substring(c + 1).Trim(); }
                else v.View = s.Trim();
            }
            else if (d != null)
            {
                if (d.ContainsKey("view")) v.View = Convert.ToString(d["view"]);
                if (d.ContainsKey("focus")) v.Focus = Convert.ToString(d["focus"]);
                if (d.ContainsKey("yaw")) { v.Yaw = (float)CommandContext.ToDouble("yaw", d["yaw"]); v.View = null; }
                if (d.ContainsKey("pitch")) v.Pitch = (float)CommandContext.ToDouble("pitch", d["pitch"]);
                if (d.ContainsKey("fov")) v.Fov = (float)CommandContext.ToDouble("fov", d["fov"]);
                if (d.ContainsKey("zoom")) v.Zoom = (float)CommandContext.ToDouble("zoom", d["zoom"]);
            }
            else throw new CommandException(ErrorCodes.BadArgs, "A view must be a string like \"front\" / \"left:face\" or an object.");

            if (!string.IsNullOrEmpty(v.View))
            {
                bool found = false;
                for (int i = 0; i < NamedYaw.Length; i++)
                    if (NamedYaw[i].Key == v.View) { v.Yaw = NamedYaw[i].Value; found = true; }
                if (!found)
                    throw new CommandException(ErrorCodes.BadArgs, "Unknown view \"" + v.View + "\".",
                        "Use front, back, left, right, three_quarter_left, three_quarter_right, or pass a numeric yaw.");
            }
            if (Array.IndexOf(Focuses, v.Focus) < 0)
                throw new CommandException(ErrorCodes.BadArgs, "Unknown focus \"" + v.Focus + "\".", "Use one of: " + string.Join(", ", Focuses) + ".");
            if (v.Zoom <= 0.05f || v.Zoom > 20f) throw new CommandException(ErrorCodes.BadArgs, "zoom must be between 0.05 and 20.");
            if (v.Pitch < -80f || v.Pitch > 80f) throw new CommandException(ErrorCodes.BadArgs, "pitch must be between -80 and 80 degrees.");
            if (v.Fov != 0f && (v.Fov < 4f || v.Fov > 60f)) throw new CommandException(ErrorCodes.BadArgs, "fov must be between 4 and 60 degrees.");
            if (v.Label == null) v.Label = (v.View ?? ("yaw" + v.Yaw.ToString("0"))) + (v.Focus == "full" ? "" : ":" + v.Focus);
            return v;
        }

        /// <summary>Union of the renderers' bounds. Diagnostics only: skinned meshes report a fixed 2 m cube, so this is far larger than the visible character.</summary>
        public static Bounds CharaBounds(ChaControl cc)
        {
            Bounds b = new Bounds();
            bool has = false;
            Renderer[] rs = cc.objTop.GetComponentsInChildren<Renderer>();
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i];
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
            }
            if (!has) b = new Bounds(cc.objTop.transform.position + Vector3.up * 0.8f, new Vector3(0.6f, 1.6f, 0.4f));
            return b;
        }

        /// <summary>Exact current world-space bounds of a skinned mesh (baked pose). SkinnedMeshRenderer.bounds is useless in this game (fixed 2 m cube).</summary>
        public static bool BakedBounds(Renderer rend, out Bounds b)
        {
            b = new Bounds();
            SkinnedMeshRenderer r = rend as SkinnedMeshRenderer;
            if (r == null || !r.gameObject.activeInHierarchy) return false;
            Mesh m = new Mesh();
            try
            {
                r.BakeMesh(m);
                Vector3[] v = m.vertices;
                if (v.Length == 0) return false;
                Transform t = r.transform;
                b = new Bounds(t.TransformPoint(v[0]), Vector3.zero);
                for (int i = 1; i < v.Length; i++) b.Encapsulate(t.TransformPoint(v[i]));
                return true;
            }
            finally { UnityEngine.Object.Destroy(m); }
        }

        private static Transform FindDeep(Transform root, string name)
        {
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++) if (all[i].name == name) return all[i];
            return null;
        }

        /// <summary>Measured landmarks of the live character (world space, metres).</summary>
        public sealed class Landmarks
        {
            public Vector3 Root;
            public Vector3 FaceCenter;
            public float FaceTop, FaceBottom;
            public float EyeY;
        }

        public static Landmarks Measure(ChaControl cc)
        {
            Landmarks m = new Landmarks();
            m.Root = cc.objTop.transform.position;
            Bounds fb;
            if (BakedBounds(cc.rendFace, out fb))
            {
                m.FaceCenter = fb.center; m.FaceTop = fb.max.y; m.FaceBottom = fb.min.y;
            }
            else
            {
                // Fallback from the head bone: the face mesh centre sits about 7 cm above it for a default head.
                Vector3 hp = cc.objHeadBone != null ? cc.objHeadBone.transform.position : m.Root + Vector3.up * 1.35f;
                float s = cc.objHeadBone != null ? cc.objHeadBone.transform.lossyScale.y : 0.9f;
                m.FaceCenter = hp + Vector3.up * (0.08f * s);
                m.FaceTop = m.FaceCenter.y + 0.10f * s; m.FaceBottom = m.FaceCenter.y - 0.10f * s;
            }
            Transform eye = FindDeep(cc.objTop.transform, "cf_J_Eye_tz");
            m.EyeY = eye != null ? eye.position.y : m.FaceCenter.y - 0.008f;
            return m;
        }

        /// <summary>
        /// Camera pose that frames <paramref name="v"/> on the live character. Framing uses FIXED visible heights in metres
        /// (full body 1.75 m, upper body 0.95 m, head 0.40 m, face 0.28 m, eyes 0.12 m) centred on measured landmarks, so
        /// a taller or bigger-headed character really looks taller/bigger in before/after comparisons. Only a character
        /// taller than the full-body frame grows the frame so nothing is cut off.
        /// </summary>
        public static void Compute(ChaControl cc, ViewSpec v, out Vector3 target, out Quaternion look, out float dist, out float fov)
        {
            Landmarks m = Measure(cc);
            float visH, defFov;
            switch (v.Focus)
            {
                case "upper": target = new Vector3(m.Root.x, m.FaceCenter.y - 0.30f, m.Root.z); visH = 0.95f; defFov = 20f; break;
                case "head": target = new Vector3(m.FaceCenter.x, m.FaceCenter.y + 0.02f, m.FaceCenter.z); visH = 0.40f; defFov = 16f; break;
                case "face": target = m.FaceCenter; visH = 0.28f; defFov = 14f; break;
                case "eyes": target = new Vector3(m.FaceCenter.x, m.EyeY, m.FaceCenter.z); visH = 0.12f; defFov = 10f; break;
                default:
                    {
                        float bottom = m.Root.y - 0.07f;
                        float top = Mathf.Max(m.FaceTop + 0.10f + 0.06f, bottom + 1.75f);
                        visH = top - bottom;
                        target = new Vector3(m.Root.x, (top + bottom) * 0.5f, m.Root.z);
                        defFov = 23f;
                        break;
                    }
            }

            fov = v.Fov > 0f ? v.Fov : defFov;
            dist = Mathf.Max(0.12f, (visH * 0.5f) / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) / v.Zoom);

            Vector3 f = cc.objTop.transform.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
            f.Normalize();
            Vector3 fromChara = Quaternion.AngleAxis(v.Yaw, Vector3.up) * f;
            look = Quaternion.LookRotation(-fromChara, Vector3.up) * Quaternion.Euler(v.Pitch, 0f, 0f);
        }

        /// <summary>
        /// Maker helper meshes that would show up in renders (the "Height floor bar indicator" plate under the feet, layer 12).
        /// Disables them and returns the list; pass it to <see cref="Restore"/> in a finally block.
        /// </summary>
        public static List<Renderer> HideHelpers(ChaControl cc)
        {
            List<Renderer> hidden = new List<Renderer>();
            Renderer[] all = UnityEngine.Object.FindObjectsOfType<Renderer>();
            for (int i = 0; i < all.Length; i++)
            {
                Renderer r = all[i];
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (r.gameObject.layer != 12 || r.transform.IsChildOf(cc.objTop.transform)) continue;
                r.enabled = false;
                hidden.Add(r);
            }
            return hidden;
        }

        public static void Restore(List<Renderer> hidden)
        {
            for (int i = 0; i < hidden.Count; i++) if (hidden[i] != null) hidden[i].enabled = true;
        }

        /// <summary>Apply a pose immediately (same frame).</summary>
        public static void Apply(CameraControl_Ver2 cam, Vector3 target, Quaternion look, float dist, float fov)
        {
            Transform tb = cam.transBase;
            BaseCameraControl_Ver2.CameraData d = new BaseCameraControl_Ver2.CameraData();
            d.Pos = tb != null ? tb.InverseTransformPoint(target) : target;
            d.Rot = (tb != null ? Quaternion.Inverse(tb.rotation) * look : look).eulerAngles;
            d.Dir = new Vector3(0f, 0f, -dist);
            d.Fov = fov;
            cam.SetCameraData(d);
        }

        public static Dictionary<string, object> Place(CameraControl_Ver2 cam, ChaControl cc, ViewSpec v)
        {
            Vector3 target; Quaternion look; float dist, fov;
            Compute(cc, v, out target, out look, out dist, out fov);
            Apply(cam, target, look, dist, fov);
            return Describe(cam);
        }

        public static Dictionary<string, object> Describe(CameraControl_Ver2 cam)
        {
            Camera c = cam.thisCmaera;
            BaseCameraControl_Ver2.CameraData d = cam.GetCameraData();
            Transform tb = cam.transBase;
            Vector3 target = tb != null ? tb.TransformPoint(d.Pos) : d.Pos;
            return new Dictionary<string, object>
            {
                { "target", Vec(target) },
                { "rotation", Vec(d.Rot) },
                { "distance", -d.Dir.z },
                { "fov", d.Fov },
                { "position", Vec(cam.transform.position) },
                { "rect", new object[] { c.rect.x, c.rect.y, c.rect.width, c.rect.height } },
                { "relativeToBase", tb != null },
                { "limits", new Dictionary<string, object>
                    {
                        { "pos", cam.isLimitPos ? (object)cam.limitPos : false },
                        { "dir", cam.isLimitDir ? (object)cam.limitDir : false },
                        { "fov", cam.limitFov },
                    } },
            };
        }

        public static object[] Vec(Vector3 v) { return new object[] { v.x, v.y, v.z }; }
    }
}
