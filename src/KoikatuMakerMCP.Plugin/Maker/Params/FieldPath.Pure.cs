#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace KoikatuMakerMCP.Maker
{
    /// <summary>
    /// Reflection access by path ("pupil[1].baseColor", "paintLayout[0].z", "moleLayout.x") on card objects. Unity-free so it is
    /// tested with look-alike classes. Properties returning structs (Color, Vector4) are read-modify-written, array elements too.
    /// </summary>
    internal static class FieldPath
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.Instance;

        private sealed class Seg
        {
            public string Name;
            public int Index = -1;
        }

        private static List<Seg> Parse(string path)
        {
            List<Seg> segs = new List<Seg>();
            foreach (string part in path.Split('.'))
            {
                Seg s = new Seg();
                int b = part.IndexOf('[');
                if (b < 0) s.Name = part;
                else
                {
                    s.Name = part.Substring(0, b);
                    if (!part.EndsWith("]", StringComparison.Ordinal) || !int.TryParse(part.Substring(b + 1, part.Length - b - 2), NumberStyles.None, CultureInfo.InvariantCulture, out s.Index))
                        throw new ParamException("Bad path segment \"" + part + "\" in \"" + path + "\".");
                }
                if (s.Name.Length == 0) throw new ParamException("Empty path segment in \"" + path + "\".");
                segs.Add(s);
            }
            return segs;
        }

        private static object GetMember(object o, string name)
        {
            if (o == null) throw new ParamException("Path member \"" + name + "\" is read from null.");
            Type t = o.GetType();
            PropertyInfo p = t.GetProperty(name, Flags);
            if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(o, null);
            FieldInfo f = t.GetField(name, Flags);
            if (f != null) return f.GetValue(o);
            throw new ParamException(t.Name + " has no public member \"" + name + "\".");
        }

        private static Type MemberType(Type t, string name)
        {
            PropertyInfo p = t.GetProperty(name, Flags);
            if (p != null && p.GetIndexParameters().Length == 0) return p.PropertyType;
            FieldInfo f = t.GetField(name, Flags);
            if (f != null) return f.FieldType;
            throw new ParamException(t.Name + " has no public member \"" + name + "\".");
        }

        private static void SetMember(object o, string name, object value)
        {
            Type t = o.GetType();
            PropertyInfo p = t.GetProperty(name, Flags);
            if (p != null && p.GetIndexParameters().Length == 0)
            {
                if (!p.CanWrite) throw new ParamException(t.Name + "." + name + " is read-only.");
                p.SetValue(o, Convert(value, p.PropertyType), null);
                return;
            }
            FieldInfo f = t.GetField(name, Flags);
            if (f == null) throw new ParamException(t.Name + " has no public member \"" + name + "\".");
            f.SetValue(o, Convert(value, f.FieldType));
        }

        private static object Convert(object value, Type type)
        {
            if (value == null) throw new ParamException("A null value cannot be written to " + type.Name + ".");
            if (type.IsInstanceOfType(value)) return value;
            try { return System.Convert.ChangeType(value, type, CultureInfo.InvariantCulture); }
            catch (Exception e)
            {
                if (e is InvalidCastException || e is OverflowException || e is FormatException)
                    throw new ParamException("Value " + value + " does not fit " + type.Name + ".");
                throw;
            }
        }

        public static object Get(object root, string path)
        {
            object cur = root;
            foreach (Seg s in Parse(path))
            {
                cur = GetMember(cur, s.Name);
                if (s.Index >= 0)
                {
                    Array a = cur as Array;
                    if (a == null) throw new ParamException(s.Name + " is not an array in \"" + path + "\".");
                    if (s.Index >= a.Length) throw new ParamException(s.Name + "[" + s.Index + "] is outside the array of " + a.Length + ".");
                    cur = a.GetValue(s.Index);
                }
            }
            return cur;
        }

        public static void Set(object root, string path, object value)
        {
            SetRec(root, Parse(path), 0, value);
        }

        private static object SetRec(object container, List<Seg> segs, int i, object value)
        {
            Seg s = segs[i];
            bool last = i == segs.Count - 1;
            if (s.Index < 0)
            {
                if (last) { SetMember(container, s.Name, value); return container; }
                object child = GetMember(container, s.Name);
                if (child == null) throw new ParamException("Path member \"" + s.Name + "\" is null.");
                object changed = SetRec(child, segs, i + 1, value);
                if (child.GetType().IsValueType) SetMember(container, s.Name, changed);
                return container;
            }
            Array a = GetMember(container, s.Name) as Array;
            if (a == null) throw new ParamException(s.Name + " is not an array.");
            if (s.Index >= a.Length) throw new ParamException(s.Name + "[" + s.Index + "] is outside the array of " + a.Length + ".");
            if (last) { a.SetValue(Convert(value, a.GetType().GetElementType()), s.Index); return container; }
            object elem = a.GetValue(s.Index);
            if (elem == null) throw new ParamException(s.Name + "[" + s.Index + "] is null.");
            object nc = SetRec(elem, segs, i + 1, value);
            if (elem.GetType().IsValueType) a.SetValue(nc, s.Index);
            return container;
        }

        /// <summary>Type of the member at the end of the path, resolved on types only (no instance). Throws when a member is missing.</summary>
        public static Type LeafType(Type root, string path)
        {
            Type cur = root;
            foreach (Seg s in Parse(path))
            {
                cur = MemberType(cur, s.Name);
                if (s.Index >= 0)
                {
                    if (!cur.IsArray) throw new ParamException(s.Name + " is not an array in \"" + path + "\".");
                    cur = cur.GetElementType();
                }
            }
            return cur;
        }
    }
}
