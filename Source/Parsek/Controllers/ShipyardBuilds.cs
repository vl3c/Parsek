using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>One ship a base built.</summary>
    internal sealed class ShipyardBuild
    {
        public uint ShipPid;
        public string ShipGuid;
        public uint YardPid;
        public string YardGuid;
        public string YardName;
        public string Mod;
        public double UT;
        // The start at the build was tried; from then on, and after a load of the save, the ship
        // waits for its first change like any other.
        public bool StartTried;
    }

    /// <summary>
    /// Ships built away from the space center by Konstruction or Extraplanetary Launchpads
    /// (todo USI-KONSTRUCTION-AND-MKS, design 4.12). The base pays the ship's parts at the build, so
    /// a rewind to before it must not hand the parts back beside the ship. The ship's recording starts
    /// at the build, through the post-switch watch, and the base joins its tree as an
    /// <see cref="BranchPointType.InventoryTransfer"/> member marked
    /// <see cref="BranchPoint.ShipyardSplitCause"/>: held after a rewind until the member ends, then
    /// back as it was left, like a base a kerbal took parts from. A build is kept, and saved
    /// (SHIPYARD_BUILDS), for as long as the save lives: the player can throw the ship's first
    /// recording away, or never have started one, and fly the ship days later. The ship's launch
    /// guid is new with every build, so a row whose ship is gone matches nothing.
    /// </summary>
    internal static class ShipyardBuilds
    {
        internal const string Tag = "Shipyard";
        internal const string DetailsPrefix = "shipyard";

        internal const string NodeName = "SHIPYARD_BUILDS";
        internal const string EntryNodeName = "BUILD";

        private static readonly List<ShipyardBuild> builds = new List<ShipyardBuild>();

        // The craft Extraplanetary Launchpads is about to join to its dock. The join ends that
        // vessel, and the release makes one with a new guid, so a stale value matches nothing.
        private static string attachingGuid;

        internal static void Note(ShipyardBuild build)
        {
            if (build == null) return;
            string refusal = Refusal(build);
            if (refusal != null)
            {
                ParsekLog.Warn(Tag, "Build not noted: " + refusal + " " + Describe(build));
                return;
            }
            builds.RemoveAll(b => SameGuid(b.ShipGuid, build.ShipGuid));
            builds.Add(build);
            ParsekLog.Info(Tag, "Ship built: " + Describe(build));
        }

        /// <summary>Why a build cannot be linked, or null. Pure.</summary>
        internal static string Refusal(ShipyardBuild b)
        {
            if (string.IsNullOrEmpty(b.ShipGuid) || b.YardPid == 0) return "no ship or no base";
            return SameGuid(b.ShipGuid, b.YardGuid) ? "the ship is the base" : null;
        }

        /// <summary>The build this vessel came from, or null: by launch guid alone, the pid is the craft file's.</summary>
        internal static ShipyardBuild Find(string shipGuid)
        {
            for (int i = 0; i < builds.Count; i++)
                if (SameGuid(builds[i].ShipGuid, shipGuid)) return builds[i];
            return null;
        }

        private static bool SameGuid(string a, string b)
            => !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>The live vessel's build, or null.</summary>
        internal static ShipyardBuild Of(Vessel v)
            => builds.Count == 0 || v == null ? null : Find(AnchorDetector.TryReadLiveVesselGuid(v));

        /// <summary>
        /// The build whose ship starts recording now, without waiting for its first change, or null.
        /// Asked every physics frame of a watched ship, so it reads a guid only while a start is due.
        /// </summary>
        internal static ShipyardBuild DueToStart(Vessel v, bool trackedInActiveTree)
            => !trackedInActiveTree && AnyStartDue() && Of(v) is ShipyardBuild b && !b.StartTried ? b : null;

        internal static bool AnyStartDue()
        {
            for (int i = 0; i < builds.Count; i++)
                if (!builds[i].StartTried) return true;
            return false;
        }

        /// <summary>
        /// Does another recording know this ship already? The base was linked, or was in the flight
        /// itself, when that one started, so a later flight of the ship must not claim the base again. Pure.
        /// </summary>
        internal static bool IsAccountedFor(ShipyardBuild b, string startedRecordingId, IEnumerable<RecordingTree> trees)
        {
            foreach (RecordingTree tree in trees)
                foreach (Recording rec in tree.Recordings.Values)
                    if (rec != null && rec.RecordingId != startedRecordingId && SameGuid(b.ShipGuid, rec.RecordedVesselGuid))
                        return true;
            return false;
        }

        internal static void NoteAttaching(string craftGuid)
        {
            attachingGuid = craftGuid;
            ParsekLog.Info(Tag, "Built craft joins its dock, not a launch: guid=" + (craftGuid ?? "none"));
        }

        /// <summary>Is this the built craft on its way onto the dock (no flight of its own yet)?</summary>
        internal static bool IsAttaching(Vessel v)
            => attachingGuid != null && IsAttaching(AnchorDetector.TryReadLiveVesselGuid(v));

        internal static bool IsAttaching(string guid)
            => !string.IsNullOrEmpty(guid) && string.Equals(attachingGuid, guid, StringComparison.OrdinalIgnoreCase);

        internal static void Forget()
        {
            builds.Clear();
            attachingGuid = null;
        }

        internal static void SaveInto(ConfigNode parsekNode)
        {
            parsekNode.RemoveNodes(NodeName);
            if (builds.Count == 0) return;
            ConfigNode root = parsekNode.AddNode(NodeName);
            foreach (ShipyardBuild b in builds)
            {
                ConfigNode n = root.AddNode(EntryNodeName);
                n.AddValue("ship", b.ShipGuid);
                n.AddValue("shipPid", b.ShipPid.ToString(CultureInfo.InvariantCulture));
                n.AddValue("base", b.YardGuid ?? "");
                n.AddValue("basePid", b.YardPid.ToString(CultureInfo.InvariantCulture));
                n.AddValue("baseName", b.YardName ?? "");
                n.AddValue("mod", b.Mod ?? "");
                n.AddValue("ut", b.UT.ToString("R", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Installs what <see cref="SaveInto"/> wrote; an entry without a ship or a base is skipped.</summary>
        internal static void LoadFrom(ConfigNode parsekNode, string reason)
        {
            Forget();
            ConfigNode[] nodes = parsekNode?.GetNode(NodeName)?.GetNodes(EntryNodeName) ?? new ConfigNode[0];
            foreach (ConfigNode n in nodes)
            {
                uint.TryParse(n.GetValue("shipPid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint shipPid);
                uint.TryParse(n.GetValue("basePid"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint yardPid);
                double.TryParse(n.GetValue("ut"), NumberStyles.Float, CultureInfo.InvariantCulture, out double ut);
                var build = new ShipyardBuild
                {
                    ShipPid = shipPid, ShipGuid = n.GetValue("ship"), YardPid = yardPid, YardGuid = n.GetValue("base"),
                    YardName = n.GetValue("baseName"), Mod = n.GetValue("mod"), UT = ut, StartTried = true
                };
                if (Refusal(build) == null) builds.Add(build);
            }
            if (nodes.Length > 0)
                ParsekLog.Info(Tag, "Built ships loaded (" + reason + "): " + builds.Count + " of " + nodes.Length);
        }

        /// <summary>The event that claims the base: it gave the ship's parts.</summary>
        internal static SegmentEvent BuildEvent(ShipyardBuild b, double ut) => new SegmentEvent
        {
            ut = ut,
            type = SegmentEventType.PartRemoved,
            details = DetailsPrefix + " ship=" + b.ShipGuid + " mod=" + b.Mod
        };

        internal static string Describe(ShipyardBuild b) => string.Format(CultureInfo.InvariantCulture,
            "shipPid={0} shipGuid={1} base='{2}' basePid={3} mod={4} ut={5:F2}",
            b.ShipPid, b.ShipGuid ?? "none", b.YardName ?? "", b.YardPid, b.Mod, b.UT);
    }
}
