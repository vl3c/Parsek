using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Parsek.Tests
{
    /// <summary>
    /// The committed fixture saves (harness/fixtures/saves and Source/Parsek.Tests/Fixtures),
    /// read once per test process and shared by the sweep classes that walk them.
    ///
    /// Rules every member keeps:
    /// - A caller always gets a FRESH object it may mutate (rebuilt from the packed parse the
    ///   way ConfigNode.CreateCopy builds a copy; the first caller gets the parse itself, which
    ///   the cache does not keep). The optimizer, the forced split rule
    ///   versions and the sidecar loaders mutate what they are handed, so a cached object is
    ///   never given out.
    /// - The cache holds parsed files only, packed (see <see cref="Packed"/>), and the outputs of
    ///   the snapshot sidecar loader, never a Recording, a RecordingTree or a test result.
    /// - A file that is missing or fails to read is not cached: the caller sees exactly what the
    ///   uncached read gives it, every time.
    /// - One lock guards the maps: a class outside the Sequential collection may run in
    ///   parallel with one inside it on a host that parallelizes collections.
    /// </summary>
    internal static class FixtureCorpus
    {
        private static readonly object Gate = new object();

        private static List<string> saveDirs;
        private static List<string> fixturesWithTrees;
        private static readonly Dictionary<string, Packed[]> scenarioNodes =
            new Dictionary<string, Packed[]>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Packed> textNodes =
            new Dictionary<string, Packed>(StringComparer.Ordinal);
        private static readonly Dictionary<string, SnapshotResult> snapshots =
            new Dictionary<string, SnapshotResult>(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> strings =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// A cached ConfigNode in the smallest form that still rebuilds it exactly: its three
        /// fields, its values as name / value pairs (comments only where one exists) and its
        /// children, every string shared through one pool. A parsed ConfigNode spends an object
        /// and a list slot per value on top of the strings, and the snapshot and sidecar texts
        /// repeat most names and many values, so this form is several times smaller.
        /// </summary>
        private sealed class Packed
        {
            internal string Name, Id, Comment;
            internal string[] Pairs;
            internal string[] ValueComments;
            internal Packed[] Children;
        }

        private static string Pooled(string s)
        {
            if (s == null) return null;
            if (strings.TryGetValue(s, out string p)) return p;
            strings[s] = s;
            return s;
        }

        private static Packed Pack(ConfigNode node)
        {
            if (node == null) return null;
            int count = node.values.Count;
            var packed = new Packed
            {
                Name = Pooled(node.name),
                Id = Pooled(node.id),
                Comment = node.comment,
                Pairs = new string[count * 2],
            };
            for (int i = 0; i < count; i++)
            {
                ConfigNode.Value v = node.values[i];
                packed.Pairs[2 * i] = Pooled(v.name);
                packed.Pairs[2 * i + 1] = Pooled(v.value);
                if (v.comment != null)
                {
                    if (packed.ValueComments == null) packed.ValueComments = new string[count];
                    packed.ValueComments[i] = v.comment;
                }
            }
            packed.Children = new Packed[node.nodes.Count];
            for (int i = 0; i < packed.Children.Length; i++)
                packed.Children[i] = Pack(node.nodes[i]);
            return packed;
        }

        /// <summary>What ConfigNode.CreateCopy() of the packed node returns: stock's
        /// CopyToRecursive into a new ConfigNode (name and id taken while the copy's are "",
        /// the comment when it is not empty, each value through AddValue(name, value, comment),
        /// each child through AddNode(child.name) and a recursive copy).</summary>
        private static ConfigNode Unpack(Packed packed)
        {
            if (packed == null) return null;
            var node = new ConfigNode();
            UnpackInto(packed, node);
            return node;
        }

        private static void UnpackInto(Packed packed, ConfigNode node)
        {
            if (node.name == "") node.name = packed.Name;
            if (node.id == "") node.id = packed.Id;
            if (!string.IsNullOrEmpty(packed.Comment)) node.comment = packed.Comment;
            string[] pairs = packed.Pairs;
            for (int i = 0; i < pairs.Length; i += 2)
                node.AddValue(pairs[i], pairs[i + 1], packed.ValueComments?[i / 2]);
            foreach (Packed child in packed.Children)
                UnpackInto(child, node.AddNode(child.Name));
        }

        internal static string RepoRoot()
        {
            return Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
        }

        internal static string HarnessSavesRoot()
            => Path.Combine(RepoRoot(), "harness", "fixtures", "saves");

        /// <summary>Every fixture save folder (one per persistent.sfs) under both roots, sorted
        /// on the '/' form of the path so the order is the same on every host.</summary>
        internal static IReadOnlyList<string> SaveDirs()
        {
            lock (Gate)
            {
                if (saveDirs != null) return saveDirs;
                var list = new List<string>();
                var roots = new[]
                {
                    HarnessSavesRoot(),
                    Path.Combine(RepoRoot(), "Source", "Parsek.Tests", "Fixtures"),
                };
                foreach (string root in roots)
                {
                    if (!Directory.Exists(root)) continue;
                    // '\' (0x5C) sorts after the letters and '/' (0x2F) before them, so the raw
                    // Windows path would put C2CareerPostFix\ before C2Career\.
                    foreach (string sfs in Directory.GetFiles(root, "persistent.sfs", SearchOption.AllDirectories)
                        .OrderBy(p => p.Replace('\\', '/'), StringComparer.Ordinal))
                        list.Add(Path.GetDirectoryName(sfs));
                }
                saveDirs = list;
                return saveDirs;
            }
        }

        /// <summary>The harness fixture names (folder names under harness/fixtures/saves) whose
        /// persistent.sfs holds a RECORDING_TREE, sorted ordinally.</summary>
        internal static IReadOnlyList<string> FixturesWithTrees()
        {
            lock (Gate)
            {
                if (fixturesWithTrees != null) return fixturesWithTrees;
                var list = new List<string>();
                foreach (string dir in Directory.GetDirectories(HarnessSavesRoot()))
                {
                    string sfs = Path.Combine(dir, "persistent.sfs");
                    if (File.Exists(sfs) && File.ReadAllText(sfs).Contains("RECORDING_TREE"))
                        list.Add(Path.GetFileName(dir));
                }
                list.Sort(StringComparer.Ordinal);
                fixturesWithTrees = list;
                return fixturesWithTrees;
            }
        }

        /// <summary>Fresh copies of every ParsekScenario node of the save's persistent.sfs, in
        /// file order (GAME's SCENARIO children, or the root's when there is no GAME node).
        /// Null when the file does not load.</summary>
        internal static ConfigNode[] ScenarioNodes(string saveDir)
        {
            string key = Path.GetFullPath(saveDir);
            lock (Gate)
            {
                if (!scenarioNodes.TryGetValue(key, out Packed[] cached))
                {
                    string sfs = Path.Combine(key, "persistent.sfs");
                    if (!File.Exists(sfs))
                        return null;
                    ConfigNode root = ConfigNode.Load(sfs);
                    if (root == null)
                        return null;
                    ConfigNode game = root.GetNode("GAME") ?? root;
                    cached = game.GetNodes("SCENARIO")
                        .Where(n => n.GetValue("name") == "ParsekScenario")
                        .Select(Pack)
                        .ToArray();
                    scenarioNodes[key] = cached;
                }
                return cached.Select(Unpack).ToArray();
            }
        }

        /// <summary>A fresh copy of the save's first ParsekScenario node, or null.</summary>
        internal static ConfigNode ScenarioNode(string saveDir)
        {
            ConfigNode[] all = ScenarioNodes(saveDir);
            return all != null && all.Length > 0 ? all[0] : null;
        }

        /// <summary>The scenario node of a harness fixture by its folder name.</summary>
        internal static ConfigNode HarnessScenarioNode(string fixture)
            => ScenarioNode(Path.Combine(HarnessSavesRoot(), fixture));

        /// <summary>A fresh copy of a ConfigNode text file (a .prec.txt sidecar) as
        /// ConfigNode.Load reads it. A missing file goes straight to ConfigNode.Load, uncached.</summary>
        internal static ConfigNode LoadTextNode(string path)
        {
            string key = Path.GetFullPath(path);
            lock (Gate)
            {
                if (!textNodes.TryGetValue(key, out Packed cached))
                {
                    if (!File.Exists(key))
                        return ConfigNode.Load(path);
                    ConfigNode loaded = ConfigNode.Load(key);
                    if (loaded == null)
                        return null;
                    cached = Pack(loaded);
                    textNodes[key] = cached;
                    return loaded;
                }
                return Unpack(cached);
            }
        }

        private static string KeyOf(string path)
            => string.IsNullOrEmpty(path) ? "" : Path.GetFullPath(path);

        private sealed class SnapshotResult
        {
            internal Packed Vessel;
            internal Packed Ghost;
            internal GhostSnapshotMode Mode;
            internal string Guid;
        }

        /// <summary>
        /// RecordingSidecarStore.LoadSnapshotSidecarsFromPaths with its decoded result kept per
        /// input: the two paths, the recording's ghost snapshot mode and, when the recording
        /// carries no launch guid yet, the guid the load backfills. Those are every input the
        /// production loader reads besides the files and its log context, so a hit writes the
        /// same four fields the loader would (as fresh copies). A load that throws is not
        /// cached and throws again on the next call.
        /// </summary>
        internal static void LoadSnapshotSidecars(Recording rec, string vesselPath, string ghostPath)
        {
            if (rec == null)
            {
                RecordingSidecarStore.LoadSnapshotSidecarsFromPaths(rec, vesselPath, ghostPath);
                return;
            }
            bool guidUnknown = string.IsNullOrEmpty(rec.RecordedVesselGuid);
            string key = KeyOf(vesselPath) + "|" + KeyOf(ghostPath) + "|" + (int)rec.GhostSnapshotMode + "|" + (guidUnknown ? "?" : "known");
            lock (Gate)
            {
                if (!snapshots.TryGetValue(key, out SnapshotResult r))
                {
                    RecordingSidecarStore.LoadSnapshotSidecarsFromPaths(rec, vesselPath, ghostPath);
                    snapshots[key] = new SnapshotResult
                    {
                        Vessel = Pack(rec.VesselSnapshot),
                        Ghost = Pack(rec.GhostVisualSnapshot),
                        Mode = rec.GhostSnapshotMode,
                        Guid = rec.RecordedVesselGuid,
                    };
                    return;
                }
                rec.VesselSnapshot = Unpack(r.Vessel);
                rec.GhostVisualSnapshot = Unpack(r.Ghost);
                rec.GhostSnapshotMode = r.Mode;
                if (guidUnknown && !string.IsNullOrEmpty(r.Guid))
                    rec.RecordedVesselGuid = r.Guid;
            }
        }
    }
}
