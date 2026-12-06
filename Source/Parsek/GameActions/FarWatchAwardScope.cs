using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The far-watch award belt (docs/dev/design-far-watch.md 10.3). The career fences stop
    /// the stock conditions upstream; this catches a fence that did not hold. It keys on the
    /// vessel an award is FOR, never on "a drone exists": the parked ship crossing an SOI on
    /// rails earns a genuine award mid-watch, and that award is booked as always.
    ///
    /// Attribution: a prefix on <c>ProgressNode.CrewSensitiveComplete(Vessel / ProtoVessel)</c>,
    /// which every vessel node calls with its host just before it completes and pays in the
    /// same call, stamps {node, host pid + guid, frame}. The records nodes pay without a host
    /// and track only the active vessel, so their award is the active vessel's.
    ///
    /// The same belt refuses an award whose host is a ghost map vessel, at any time (todo
    /// GHOST-MAP-VESSEL-NEVER-LOADED): a ghost replays a flight that already happened, so a
    /// milestone stock pays for it is never the player's. The host is stamped whenever it is a
    /// ghost map vessel, drone or no drone.
    ///
    /// Lifetime (scripts/arch/lifetimes.toml, scene): a stamp is only ever read in its own
    /// frame, so a stale one is inert; the far-watch teardown and the test reset clear it.
    /// </summary>
    internal static class FarWatchAwardScope
    {
        internal const string Tag = "FarWatchFence";

        private static object stampNode;
        private static int stampFrame = -1;
        private static uint stampPid;
        private static Guid stampGuid;
        private static bool stampIsGhost;

        /// <summary>
        /// Stamps the host a vessel node is about to complete for (while a drone exists, or
        /// when the host is a ghost map vessel).
        /// </summary>
        internal static void Stamp(object node, uint hostPid, Guid hostGuid, int frame,
            bool hostIsGhostMapVessel = false)
        {
            stampNode = node;
            stampFrame = frame;
            stampPid = hostPid;
            stampGuid = hostGuid;
            stampIsGhost = hostIsGhostMapVessel;
        }

        internal static void Clear()
        {
            stampNode = null;
            stampFrame = -1;
            stampPid = 0;
            stampGuid = Guid.Empty;
            stampIsGhost = false;
        }

        /// <summary>Pure: stamp a vessel node's host while a drone exists or when it is a ghost.</summary>
        internal static bool ShouldStamp(bool droneExists, bool hostIsGhostMapVessel)
        {
            return droneExists || hostIsGhostMapVessel;
        }

        /// <summary>Pure: an award is a ghost's when this node's stamp, taken this frame, names a ghost.</summary>
        internal static bool IsGhostAttributed(bool stampIsThisNode, bool stampIsThisFrame, bool stampNamesGhost)
        {
            return stampIsThisNode && stampIsThisFrame && stampNamesGhost;
        }

        internal static string FormatGhostRefused(string site, string milestoneId, uint hostPid)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "award not booked: {0} node={1} is a ghost map vessel's (pid={2}); a replay is not career progress",
                site ?? "?", milestoneId ?? "?", hostPid);
        }

        /// <summary>
        /// Pure: an award is the drone's when this node's stamp, taken in this frame, names the
        /// drone, or when it is a records node (active vessel only) and the drone is active.
        /// </summary>
        internal static bool IsDroneAttributed(
            bool stampIsThisNode, bool stampIsThisFrame, bool stampNamesDrone,
            bool isRecordsNode, bool droneActive)
        {
            if (stampIsThisNode && stampIsThisFrame && stampNamesDrone)
                return true;
            return isRecordsNode && droneActive;
        }

        internal static bool IsRecordsNode(ProgressNode node)
        {
            return node is KSPAchievements.RecordsSpeed
                || node is KSPAchievements.RecordsAltitude
                || node is KSPAchievements.RecordsDistance
                || node is KSPAchievements.RecordsDepth;
        }

        /// <summary>
        /// The belt both capture sites call: true means do not book this award. Returns false
        /// at once with no drone and no stamp, so the headless paths never touch Unity. A ghost
        /// map vessel's stamp is judged first; the drone's judgement after it is unchanged.
        /// </summary>
        internal static bool ShouldRefuseAward(ProgressNode node, string site, string milestoneId)
        {
            if (node == null)
                return false;
            if (!CameraDroneIdentity.Exists && stampNode == null)
                return false;
            bool thisNode = ReferenceEquals(stampNode, node);
            bool thisFrame = thisNode && stampFrame == ReadFrameCount();
            if (IsGhostAttributed(thisNode, thisFrame, stampIsGhost))
            {
                // Info, not Warn: a designed refusal (a ghost crossing an SOI on rails reaches
                // stock's progress nodes with no upstream fence), not a fence that failed.
                ParsekLog.Info(Tag, FormatGhostRefused(site, milestoneId, stampPid));
                return true;
            }
            bool namesDrone = CameraDroneIdentity.IsDrone(stampPid, stampGuid);
            bool records = IsRecordsNode(node);
            bool droneActive = records && CameraDroneIdentity.Exists && ReadDroneActiveCore();
            if (!IsDroneAttributed(thisNode, thisFrame, namesDrone, records, droneActive))
                return false;
            ParsekLog.Warn(Tag, string.Format(CultureInfo.InvariantCulture,
                "award not booked: {0} node={1} is the camera drone's (dronePid={2} stamp={3} records={4}); " +
                "a career fence did not hold",
                site ?? "?", milestoneId ?? "?", CameraDroneIdentity.DronePid, thisNode && thisFrame, records));
            return true;
        }

        /// <summary>
        /// The guarded frame read: -2 when Unity is absent. The try must sit in the CALLER of
        /// the core, because the Windows .NET host refuses the Unity internalcall when it
        /// compiles the core (SecurityException at the call site), so a try inside the core
        /// never runs there; mono throws inside the core instead.
        /// </summary>
        private static int ReadFrameCount()
        {
            try
            {
                return ReadFrameCountCore();
            }
            catch (Exception)
            {
                return -2;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int ReadFrameCountCore()
        {
            return UnityEngine.Time.frameCount;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadDroneActiveCore()
        {
            try
            {
                Vessel av = FlightGlobals.ActiveVessel;
                return av != null && CameraDroneIdentity.IsDrone(av.persistentId, av.id);
            }
            catch (Exception)
            {
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int ReadFrameCountForStamp()
        {
            return ReadFrameCount();
        }

        internal static void ResetForTesting()
        {
            Clear();
        }
    }
}
