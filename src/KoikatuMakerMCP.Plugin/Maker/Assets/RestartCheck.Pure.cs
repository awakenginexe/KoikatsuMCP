using System;
using System.Collections.Generic;

namespace KoikatuMakerMCP.Maker.Assets
{
    public sealed class ArchiveFile
    {
        public string Path;
        /// <summary>The later of creation and last-write time: copying a zipmod into the folder keeps its old write time but gets a new creation time.</summary>
        public DateTime NewestUtc;
    }

    public sealed class RestartReport
    {
        public int Scanned;
        /// <summary>Archives created or modified after the game started: Sideloader reads archives only at startup, so these are not loaded yet.</summary>
        public List<string> ChangedSinceLaunch = new List<string>();
        public int ChangedCount;
        /// <summary>Archives whose path is not among the ones Sideloader loaded; includes older duplicate versions of a GUID and broken archives, so it is only a hint.</summary>
        public int NotLoadedByPath;

        public bool RestartNeeded { get { return ChangedCount > 0; } }
    }

    public static class RestartCheck
    {
        public static RestartReport Evaluate(IEnumerable<ArchiveFile> files, DateTime launchUtc, ICollection<string> loadedPaths, int maxNames)
        {
            RestartReport r = new RestartReport();
            HashSet<string> loaded = new HashSet<string>(loadedPaths ?? new string[0], StringComparer.OrdinalIgnoreCase);
            foreach (ArchiveFile f in files)
            {
                r.Scanned++;
                if (!loaded.Contains(f.Path)) r.NotLoadedByPath++;
                if (f.NewestUtc <= launchUtc) continue;
                r.ChangedCount++;
                if (r.ChangedSinceLaunch.Count < maxNames) r.ChangedSinceLaunch.Add(System.IO.Path.GetFileName(f.Path));
            }
            return r;
        }
    }
}
