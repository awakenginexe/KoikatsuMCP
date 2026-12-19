using KoikatuMakerMCP.Core;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace KoikatuMakerMCP.Maker.Assets
{
    /// <summary>
    /// Sideloader's UniversalAutoResolver and manifest registry, reached by reflection so the plugin still loads without Sideloader.
    /// Sideloader lives in Sideloader.dll (namespaces Sideloader / Sideloader.AutoResolver); the types are located by scanning the loaded assemblies.
    /// Every member used here was read in the Sideloader 21.x decompile; behaviour at runtime is UNVERIFIED until the assets runtime plan has run.
    /// </summary>
    internal static class SideloaderBridge
    {
        internal sealed class Resolved
        {
            public string Guid, Name, Author, Website;
            public int Slot, LocalSlot;
        }

        private static bool probed;
        private static MethodInfo byLocal;     // TryGetResolutionInfo(CategoryNo, int localSlot)
        private static MethodInfo bySlotGuid;  // TryGetResolutionInfo(int slot, CategoryNo, string guid)
        private static MethodInfo getManifest; // Sideloader.GetManifest(string)
        private static object zipArchives;     // Dictionary<string,string> guid -> zip path
        private static PropertyInfo piGuid, piSlot, piLocal, piName, piAuthor, piWebsite;
        private static PropertyInfo mVersion, mName, mAuthor, mWebsite;
        private static string modsDirectory;

        public static bool Available
        {
            get { Probe(); return byLocal != null && bySlotGuid != null; }
        }

        public static string ModsDirectory
        {
            get { Probe(); return modsDirectory; }
        }

        private static Type FindType(string fullName)
        {
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = null;
                try { t = a.GetType(fullName, false); }
                catch (Exception) { }
                if (t != null) return t;
            }
            return null;
        }

        private static void Probe()
        {
            if (probed) return;
            probed = true;
            if (SimulatedMissing.Has("sideloader")) return;
            try
            {
                Type uar = FindType("Sideloader.AutoResolver.UniversalAutoResolver");
                Type resolveInfo = FindType("Sideloader.AutoResolver.ResolveInfo");
                Type side = FindType("Sideloader.Sideloader");
                if (uar == null || resolveInfo == null) return;
                Type cat = typeof(ChaListDefine.CategoryNo);
                byLocal = uar.GetMethod("TryGetResolutionInfo", BindingFlags.Public | BindingFlags.Static, null, new[] { cat, typeof(int) }, null);
                bySlotGuid = uar.GetMethod("TryGetResolutionInfo", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(int), cat, typeof(string) }, null);
                piGuid = resolveInfo.GetProperty("GUID");
                piSlot = resolveInfo.GetProperty("Slot");
                piLocal = resolveInfo.GetProperty("LocalSlot");
                piName = resolveInfo.GetProperty("Name");
                piAuthor = resolveInfo.GetProperty("Author");
                piWebsite = resolveInfo.GetProperty("Website");
                if (side == null) return;
                getManifest = side.GetMethod("GetManifest", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
                FieldInfo fz = side.GetField("ZipArchives", BindingFlags.Public | BindingFlags.Static);
                if (fz != null) zipArchives = fz.GetValue(null);
                PropertyInfo pm = side.GetProperty("ModsDirectory", BindingFlags.Public | BindingFlags.Static);
                if (pm != null) modsDirectory = pm.GetValue(null, null) as string;
                Type manifest = FindType("Sideloader.Manifest");
                if (manifest != null)
                {
                    mVersion = manifest.GetProperty("Version");
                    mName = manifest.GetProperty("Name");
                    mAuthor = manifest.GetProperty("Author");
                    mWebsite = manifest.GetProperty("Website");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Sideloader bridge probe failed: " + e.GetType().Name + ": " + e.Message);
                byLocal = null;
                bySlotGuid = null;
            }
        }

        private static string Text(PropertyInfo p, object o)
        {
            if (p == null || o == null) return "";
            object v = p.GetValue(o, null);
            return v == null ? "" : v.ToString();
        }

        /// <summary>Item identity for a runtime list id, or null when Sideloader has no entry (a base game item).</summary>
        public static Resolved Reverse(int category, int runtimeId)
        {
            if (!Available) return null;
            object r;
            try { r = byLocal.Invoke(null, new object[] { (ChaListDefine.CategoryNo)category, runtimeId }); }
            catch (TargetInvocationException) { return null; }
            if (r == null) return null;
            Resolved x = new Resolved();
            x.Guid = Text(piGuid, r);
            x.Name = Text(piName, r);
            x.Author = Text(piAuthor, r);
            x.Website = Text(piWebsite, r);
            object s = piSlot == null ? null : piSlot.GetValue(r, null);
            object l = piLocal == null ? null : piLocal.GetValue(r, null);
            x.Slot = s is int ? (int)s : -1;
            x.LocalSlot = l is int ? (int)l : -1;
            return x;
        }

        /// <summary>This launch's runtime list id of (guid, slot) in a category, or -1 when that mod or slot is not installed.</summary>
        public static int Forward(int category, string guid, int slot)
        {
            if (!Available) return -1;
            object r;
            try { r = bySlotGuid.Invoke(null, new object[] { slot, (ChaListDefine.CategoryNo)category, guid }); }
            catch (TargetInvocationException) { return -1; }
            if (r == null) return -1;
            object l = piLocal == null ? null : piLocal.GetValue(r, null);
            return l is int ? (int)l : -1;
        }

        private static object Manifest(string guid)
        {
            Probe();
            if (getManifest == null || string.IsNullOrEmpty(guid)) return null;
            try { return getManifest.Invoke(null, new object[] { guid }); }
            catch (TargetInvocationException) { return null; }
        }

        public static bool IsInstalled(string guid)
        {
            return Manifest(guid) != null;
        }

        /// <summary>Display data of an installed mod; falls back to the resolve info when the manifest is unavailable.</summary>
        public static ModInfo Mod(string guid, Resolved fallback)
        {
            object m = Manifest(guid);
            string name = m != null ? Text(mName, m) : (fallback != null ? fallback.Name : "");
            string author = m != null ? Text(mAuthor, m) : (fallback != null ? fallback.Author : "");
            return new ModInfo(guid, CardDeps.Printable(name, 80), CardDeps.Printable(m != null ? Text(mVersion, m) : "", 24), CardDeps.Printable(author, 60));
        }

        public static string ZipPath(string guid)
        {
            Probe();
            IDictionary d = zipArchives as IDictionary;
            if (d == null || guid == null || !d.Contains(guid)) return null;
            return d[guid] as string;
        }

        /// <summary>Size and last-write time of a mod's archive: the cache key part that changes when the mod is updated.</summary>
        public static string ZipSignature(string guid)
        {
            string path = ZipPath(guid);
            try
            {
                if (path != null && File.Exists(path))
                {
                    FileInfo fi = new FileInfo(path);
                    return ThumbKey.Signature(fi.Length, fi.LastWriteTimeUtc.Ticks);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return "unknown";
        }

        /// <summary>Every archive path Sideloader has loaded this launch (values of ZipArchives).</summary>
        public static HashSet<string> LoadedArchivePaths()
        {
            Probe();
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            IDictionary d = zipArchives as IDictionary;
            if (d == null) return set;
            foreach (object v in d.Values)
            {
                string s = v as string;
                if (s != null) set.Add(s);
            }
            return set;
        }
    }
}
