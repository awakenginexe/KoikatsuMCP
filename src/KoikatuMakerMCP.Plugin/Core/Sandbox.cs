using System;
using System.Collections.Generic;
using System.IO;

namespace KoikatuMakerMCP.Core
{
    /// <summary>
    /// Single place that decides which files the remote client may touch.
    /// Writes: only inside the workspace folder, never overwriting unless the caller opts in per file.
    /// Reads: workspace plus the game's own user data folders (read-only).
    /// </summary>
    public sealed class Sandbox
    {
        public readonly string WorkspaceDir;
        public readonly string GameDir;
        private readonly PathPolicy writePolicy;
        private readonly PathPolicy readPolicy;

        public Sandbox(string workspaceDir, string gameDir)
        {
            WorkspaceDir = Path.GetFullPath(workspaceDir);
            GameDir = Path.GetFullPath(gameDir);
            Directory.CreateDirectory(WorkspaceDir);
            writePolicy = new PathPolicy(new[] { WorkspaceDir });
            var readRoots = new List<string> { WorkspaceDir };
            string userData = Path.Combine(GameDir, "UserData");
            if (Directory.Exists(userData)) readRoots.Add(userData);
            readPolicy = new PathPolicy(readRoots);
        }

        public IList<string> ReadRoots { get { return readPolicy.Roots; } }
        public IList<string> WriteRoots { get { return writePolicy.Roots; } }

        public string ResolveRead(string path, params string[] extensions)
        {
            return readPolicy.Resolve(path, extensions, true, false, false);
        }

        public string ResolveWrite(string path, bool allowOverwrite, params string[] extensions)
        {
            string full = writePolicy.Resolve(path, extensions, false, true, allowOverwrite);
            string dir = Path.GetDirectoryName(full);
            if (dir != null && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return full;
        }

        /// <summary>A workspace sub-folder (created on demand), e.g. "screenshots".</summary>
        public string Sub(string name)
        {
            string p = Path.Combine(WorkspaceDir, name);
            Directory.CreateDirectory(p);
            return p;
        }
    }
}
