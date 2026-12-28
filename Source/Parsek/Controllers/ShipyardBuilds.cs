using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>One ship a base built, waiting for its recording to start.</summary>
    internal sealed class ShipyardBuild
    {
        public uint ShipPid;
        public string ShipGuid;
        public uint YardPid;
        public string YardGuid;
        public string YardName;
        public string Mod;
        public double UT;
        // The start at the build was tried once and refused: the ship waits for its first change.
        public bool StartTried;
    }

    /// <summary>
    /// Ships built away from the space center by Konstruction or Extraplanetary Launchpads
    /// (todo USI-KONSTRUCTION-AND-MKS, design 4.12). The base pays the ship's parts at the build, so
    /// a rewind to before it must not hand the parts back beside the ship. The ship's recording starts
    /// at the build, through the post-switch watch, and the base joins its tree as an
    /// <see cref="BranchPointType.InventoryTransfer"/> member marked
    /// <see cref="BranchPoint.ShipyardSplitCause"/>: held after a rewind until the member ends, then
    /// back as it was left, like a base a kerbal took parts from. The wait lives in memory only: a
    /// build moves the focus to its ship at once (Konstruction through a reload of the flight scene).
    /// </summary>
    internal static class ShipyardBuilds
    {
        internal const string Tag = "Shipyard";
        internal const string DetailsPrefix = "shipyard";

        private static readonly List<ShipyardBuild> waiting = new List<ShipyardBuild>();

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
            waiting.RemoveAll(b => IsShip(b, build.ShipPid, build.ShipGuid));
            waiting.Add(build);
            ParsekLog.Info(Tag, "Ship built: " + Describe(build));
        }

        /// <summary>Why a build cannot be linked, or null. Pure.</summary>
        internal static string Refusal(ShipyardBuild b)
        {
            if (b.ShipPid == 0 || b.YardPid == 0) return "no ship or no base";
            return !string.IsNullOrEmpty(b.ShipGuid)
                && string.Equals(b.ShipGuid, b.YardGuid, StringComparison.OrdinalIgnoreCase)
                ? "the ship is the base" : null;
        }

        /// <summary>The build this vessel came from, or null. The guid decides when both are known.</summary>
        internal static ShipyardBuild Find(uint pid, string guid)
        {
            for (int i = 0; i < waiting.Count; i++)
                if (IsShip(waiting[i], pid, guid)) return waiting[i];
            return null;
        }

        private static bool IsShip(ShipyardBuild b, uint pid, string guid)
            => string.IsNullOrEmpty(b.ShipGuid) || string.IsNullOrEmpty(guid)
                ? pid != 0 && b.ShipPid == pid
                : string.Equals(b.ShipGuid, guid, StringComparison.OrdinalIgnoreCase);

        /// <summary>The live vessel's build, or null; reads its guid only while a build waits.</summary>
        internal static ShipyardBuild Of(Vessel v)
            => waiting.Count == 0 || v == null ? null : Find(v.persistentId, AnchorDetector.TryReadLiveVesselGuid(v));

        /// <summary>Does the watched ship start recording now, without waiting for its first change?</summary>
        internal static bool StartsAtOnce(ShipyardBuild b, bool trackedInActiveTree)
            => b != null && !b.StartTried && !trackedInActiveTree;

        internal static void Remove(ShipyardBuild build) => waiting.Remove(build);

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
            waiting.Clear();
            attachingGuid = null;
        }

        /// <summary>The event that claims the base: it gave the ship's parts.</summary>
        internal static SegmentEvent BuildEvent(ShipyardBuild b, double ut) => new SegmentEvent
        {
            ut = ut,
            type = SegmentEventType.PartRemoved,
            details = DetailsPrefix + " ship=" + (string.IsNullOrEmpty(b.ShipGuid) ? "unknown" : b.ShipGuid)
                + " mod=" + b.Mod
        };

        internal static string Describe(ShipyardBuild b) => string.Format(CultureInfo.InvariantCulture,
            "shipPid={0} shipGuid={1} base='{2}' basePid={3} mod={4} ut={5:F2}",
            b.ShipPid, b.ShipGuid ?? "none", b.YardName ?? "", b.YardPid, b.Mod, b.UT);
    }
}
