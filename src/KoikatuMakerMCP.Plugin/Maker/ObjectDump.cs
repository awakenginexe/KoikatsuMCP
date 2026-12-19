using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>Read-only reflection dump of game data classes into JSON-friendly values. Depth and size limited.</summary>
    internal static class ObjectDump
    {
        private const int MaxItems = 300;

        public static object Dump(object o, int maxDepth)
        {
            return Walk(o, 0, maxDepth);
        }

        private static double R(float f) { return Math.Round((double)f, 5); }

        private static object Walk(object o, int depth, int maxDepth)
        {
            if (o == null) return null;
            Type t = o.GetType();
            if (o is string || o is bool) return o;
            if (t.IsEnum) return o.ToString();
            if (o is float) return R((float)o);
            if (o is double) return Math.Round((double)o, 5);
            if (o is char) return o.ToString();
            if (t.IsPrimitive) return o;
            if (o is Color) { Color c = (Color)o; return new object[] { R(c.r), R(c.g), R(c.b), R(c.a) }; }
            if (o is Vector2) { Vector2 v = (Vector2)o; return new object[] { R(v.x), R(v.y) }; }
            if (o is Vector3) { Vector3 v = (Vector3)o; return new object[] { R(v.x), R(v.y), R(v.z) }; }
            if (o is Vector4) { Vector4 v = (Vector4)o; return new object[] { R(v.x), R(v.y), R(v.z), R(v.w) }; }
            if (o is Quaternion) { Vector3 e = ((Quaternion)o).eulerAngles; return new object[] { R(e.x), R(e.y), R(e.z) }; }
            if (o is byte[]) return "<" + ((byte[])o).Length + " bytes>";
            if (o is UnityEngine.Object) return "<" + t.Name + ">";
            if (depth >= maxDepth) return "<" + t.Name + ">";

            Array arr = o as Array;
            if (arr != null)
            {
                List<object> list = new List<object>();
                if (arr.Rank == 1)
                {
                    int n = Math.Min(arr.Length, MaxItems);
                    for (int i = 0; i < n; i++) list.Add(Walk(arr.GetValue(i), depth + 1, maxDepth));
                    if (arr.Length > n) list.Add("<" + (arr.Length - n) + " more>");
                    return list;
                }
                if (arr.Rank == 2)
                {
                    int a = Math.Min(arr.GetLength(0), 40), b = Math.Min(arr.GetLength(1), 40);
                    for (int i = 0; i < a; i++)
                    {
                        List<object> row = new List<object>();
                        for (int j = 0; j < b; j++) row.Add(Walk(arr.GetValue(i, j), depth + 1, maxDepth));
                        list.Add(row);
                    }
                    return list;
                }
                return "<array of rank " + arr.Rank + ">";
            }

            IDictionary dict = o as IDictionary;
            if (dict != null)
            {
                Dictionary<string, object> dd = new Dictionary<string, object>();
                int n = 0;
                foreach (DictionaryEntry e in dict)
                {
                    if (n++ >= MaxItems) break;
                    dd[Convert.ToString(e.Key)] = Walk(e.Value, depth + 1, maxDepth);
                }
                return dd;
            }

            IEnumerable en = o as IEnumerable;
            if (en != null)
            {
                List<object> list = new List<object>();
                int n = 0;
                foreach (object item in en)
                {
                    if (n++ >= MaxItems) break;
                    list.Add(Walk(item, depth + 1, maxDepth));
                }
                return list;
            }

            Dictionary<string, object> d = new Dictionary<string, object>();
            foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                try { d[f.Name] = Walk(f.GetValue(o), depth + 1, maxDepth); }
                catch (Exception) { d[f.Name] = "<error>"; }
            }
            foreach (PropertyInfo p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!p.CanRead || d.ContainsKey(p.Name) || p.GetIndexParameters().Length != 0) continue;
                try { d[p.Name] = Walk(p.GetValue(o, null), depth + 1, maxDepth); }
                catch (Exception) { d[p.Name] = "<error>"; }
            }
            return d;
        }
    }
}
