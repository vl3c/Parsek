using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using HarmonyLib;
using KSP.UI.Screens.Mapview;
using UnityEngine;

namespace Parsek.Patches
{
    /// <summary>
    /// Stock per-frame work a ghost map vessel does not need (todo MAP-ICON-FRAME-COST, fourth
    /// round). Two skips, each behind one pure decision here, both for ghost map vessels only
    /// (<see cref="GhostMapPresence.IsGhostMapVessel"/>); every other vessel, the far-watch camera
    /// drone included, runs stock unchanged.
    ///
    /// <para><b>The physics precalculation</b> (<see cref="GhostPrecalcFastPathPatch"/>).
    /// <c>VesselPrecalculate.FixedUpdate</c> = <c>MainPhysics(true)</c> runs for every vessel every
    /// physics tick. For an unloaded, packed, airborne vessel (decompiled KSP 1.12.5) it updates
    /// the orbit (the icon drive and the dominant-body check run inside it), writes CoMD / CoM from
    /// the orbit driver, zeroes the rigidbody velocities, then runs <c>Vessel.UpdatePosVel</c>
    /// (lat / lon / alt, terrain height, orbital and surface velocities, up / north / east),
    /// <c>Vessel.UpdateAcceleration</c> and <c>Vessel.CheckKill</c>, and Parsek's recorder Postfix on
    /// <c>CalculatePhysicsStats</c> runs inside it. The fast path does the same writes in the same
    /// order and leaves out three things:
    /// (1) <c>CheckKill</c>, which <see cref="GhostCheckKillPatch"/> already skips for every ghost map
    /// vessel; (2) the recorder Postfix (<see cref="PhysicsFramePatch"/>), whose only reach for a
    /// vessel that is not the active vessel is <c>BackgroundRecorder.OnBackgroundPhysicsFrame</c>,
    /// which returns on a pid the tree's BackgroundMap does not hold, and a ghost map vessel's pid
    /// is minted unique by KSP (<c>CreateVesselNode</c>) and is never the active vessel; (3)
    /// <c>UpdatePosVel</c> while nothing reads its fields: every stock reader of them on an
    /// unloaded vessel that is not the active vessel reads them only through targeting (the
    /// navball's target velocity, <c>FlightGlobals.UpdateInformation</c>, SAS target modes), the
    /// map caption and the vessel info app read the orbit for an airborne vessel and a ghost is
    /// never landed (<see cref="GhostMapSituationPolicy"/>), and Parsek's own readers skip ghost
    /// map vessels. A ghost that is the flight target or the target of a loaded vessel runs it
    /// every tick (and once at the moment it becomes the target,
    /// <see cref="GhostTargetPosVelRefreshPatch"/>); every other ghost runs it once every
    /// <see cref="PosVelRefreshFrames"/> frames, staggered by pid, so a mod that reads it stays
    /// close.</para>
    ///
    /// <para><b>The orbit nodes</b> (<see cref="GhostOrbitNodeSkipPatch"/>).
    /// <c>OrbitRendererBase.LateUpdate</c> calls <c>DrawNodes</c>, which calls
    /// <c>MapNode.NodeUpdate</c> on the vessel icon and on the AN, DN, Ap and Pe nodes every frame.
    /// A node stock hides does nothing in <c>NodeUpdate</c> but run its visibility handler and
    /// deactivate itself. The skip leaves a node's <c>NodeUpdate</c> out only when stock's own
    /// handler must answer hidden (the map is off, the renderer draws no nodes, or the draw mode
    /// does not reach that node: AN / DN need ALL, Ap / Pe need OBJ_PE_AP, a landed vessel draws
    /// OBJ) and the node already is hidden (inactive, its last visibility false, not hovered,
    /// not pinned), so a skipped update would have changed nothing. The vessel icon node always
    /// updates; a node that should show runs stock the same frame.</para>
    ///
    /// <para>Measured by the FrameProbe's stock timers: <c>stkPrecalcFixedGhostMsAvg</c> and
    /// <c>stkNodeUpdateGhostCallsAvg</c> / <c>stkOrbitRendererGhostMsAvg</c>. Logged as one
    /// rate-limited summary of cumulative counts (tag <see cref="Tag"/>).</para>
    /// </summary>
    internal static class GhostMapStockCost
    {
        internal const string Tag = "GhostStockSkip";

        /// <summary>Physics ticks between two <c>UpdatePosVel</c> runs of a ghost nothing reads, staggered
        /// by pid.</summary>
        internal const int PosVelRefreshFrames = 50;

        /// <summary>Which way one physics tick of a ghost's precalculation goes.</summary>
        internal enum PrecalcPath
        {
            NotGhost = 0,
            Fast = 1,
            StockLoaded = 2,
            StockUnpacked = 3,
            StockLanded = 4,
            StockNoDriver = 5,
            StockDriverNotReady = 6,
            StockNotUpdateMode = 7,
            StockRigidbody = 8,
        }

        /// <summary>The orbit node a <c>DrawNodes</c> call updates after the vessel icon.</summary>
        internal enum OrbitNodeKind
        {
            AscDesc = 0,
            ApPe = 1,
        }

        // Cumulative counts for the summary line (process lifetime, never reset).
        internal static long precalcFastTicks;
        internal static long precalcStockTicks;
        internal static long posVelRuns;
        internal static long posVelSkips;
        internal static long orbitNodesSkipped;
        internal static long orbitNodesRun;
        internal static long targetRefreshes;
        internal static PrecalcPath lastStockPath;

        // Physics tick index for the UpdatePosVel stagger: advances once per fixed tick, so the
        // stagger cannot alias with the render frame rate (Time.frameCount can, when fixed ticks
        // fall on frames of one parity and the refresh window is even).
        private static float lastPosVelFixedTime = float.NaN;
        private static int posVelTickIndex;

        // The vessels that target something this frame, read once per frame in flight.
        private static int targetsFrame = -1;
        private static readonly List<Vessel> targetedVessels = new List<Vessel>();

        internal struct SummaryLine
        {
            public long Fast;
            public long Stock;
            public PrecalcPath LastStock;
            public long PosVelRuns;
            public long PosVelSkips;
            public long NodesSkipped;
            public long NodesRun;
            public long TargetRefreshes;
        }

        internal static readonly string SummaryKey = ParsekLog.ComposeKey(Tag, "summary");

        internal static readonly System.Func<SummaryLine, string> SummaryFormatter = s => string.Format(
            CultureInfo.InvariantCulture,
            "Ghost stock-cost skips (cumulative): precalcFast={0} precalcStock={1} lastStockPath={2} "
            + "posVelRun={3} posVelSkipped={4} orbitNodesSkipped={5} orbitNodesRun={6} targetRefresh={7}",
            s.Fast, s.Stock, s.LastStock, s.PosVelRuns, s.PosVelSkips, s.NodesSkipped, s.NodesRun,
            s.TargetRefreshes);

        /// <summary>The one ghost map vessel test both skips go through.</summary>
        internal static bool IsGhostMapVesselPid(uint persistentId)
        {
            return GhostMapPresence.IsGhostMapVessel(persistentId);
        }

        /// <summary>
        /// PURE: can a ghost's precalculation tick take the fast path? Only an unloaded, packed,
        /// airborne vessel on rails (orbit driver ready, in UPDATE mode, orbit updates on) with no
        /// root rigidbody: the one branch of stock <c>MainPhysics</c> / <c>CalculatePhysicsStats</c>
        /// the fast path replicates. Anything else runs stock.
        /// </summary>
        internal static PrecalcPath DecidePrecalcPath(
            bool isGhostMapVessel,
            bool loaded,
            bool packed,
            bool landedOrSplashed,
            bool hasDriver,
            bool driverReady,
            bool driverInUpdateMode,
            bool updateOrbit,
            bool rootHasRigidbody)
        {
            if (!isGhostMapVessel) return PrecalcPath.NotGhost;
            if (loaded) return PrecalcPath.StockLoaded;
            if (!packed) return PrecalcPath.StockUnpacked;
            if (landedOrSplashed) return PrecalcPath.StockLanded;
            if (!hasDriver) return PrecalcPath.StockNoDriver;
            if (!driverReady) return PrecalcPath.StockDriverNotReady;
            if (!driverInUpdateMode || !updateOrbit) return PrecalcPath.StockNotUpdateMode;
            if (rootHasRigidbody) return PrecalcPath.StockRigidbody;
            return PrecalcPath.Fast;
        }

        /// <summary>
        /// PURE: does a fast-path ghost run <c>Vessel.UpdatePosVel</c> this tick? Always while a
        /// vessel targets it; otherwise on one physics tick in <see cref="PosVelRefreshFrames"/>,
        /// staggered by pid so the ghosts do not all refresh on one frame.
        /// </summary>
        internal static bool ShouldRunPosVel(bool targeted, uint persistentId, int frame)
        {
            if (targeted) return true;
            uint phase = unchecked(persistentId + (uint)frame);
            return phase % PosVelRefreshFrames == 0u;
        }

        /// <summary>
        /// PURE: can a ghost orbit renderer's AN / DN or Ap / Pe node skip this frame's
        /// <c>NodeUpdate</c>? True only when stock's own visibility handler must answer hidden
        /// (OrbitRenderer.CanDrawAnyIcons false on the map flag or <c>drawNodes</c>, or the draw
        /// mode below what the node needs: <c>GetCurrentDrawMode</c> is OBJ for a landed vessel,
        /// else <c>drawIcons</c>) and the node already is in the hidden state that
        /// <c>NodeUpdate</c>'s hidden branch leaves (inactive, last visibility false, neither
        /// hovered nor pinned), so the skipped call would change nothing.
        /// </summary>
        internal static bool CanSkipHiddenOrbitNode(
            OrbitNodeKind kind,
            bool mapEnabled,
            bool drawNodes,
            OrbitRendererBase.DrawIcons drawIcons,
            bool landedOrSplashed,
            bool nodeActive,
            bool nodeLastVisible,
            bool hover,
            bool pinned)
        {
            if (nodeActive || nodeLastVisible || hover || pinned)
                return false;
            if (!mapEnabled || !drawNodes)
                return true;
            OrbitRendererBase.DrawIcons mode = landedOrSplashed
                ? OrbitRendererBase.DrawIcons.OBJ
                : drawIcons;
            if (mode < OrbitRendererBase.DrawIcons.NONE)
                return false;
            OrbitRendererBase.DrawIcons needed = kind == OrbitNodeKind.AscDesc
                ? OrbitRendererBase.DrawIcons.ALL
                : OrbitRendererBase.DrawIcons.OBJ_PE_AP;
            return mode < needed;
        }

        /// <summary>
        /// One physics tick of a ghost's precalculation. Returns false (and the caller runs stock)
        /// when the ghost is not on the fast path; otherwise does stock <c>MainPhysics(true)</c>'s
        /// unloaded-packed-airborne branch in stock's order, less the three parts the class
        /// comment names, and returns true.
        /// </summary>
        internal static bool TryRunPrecalcTick(
            VesselPrecalculate precalc,
            Vessel v,
            ref double fDeltaTimeRecip,
            ref bool correctDriftThisFrame,
            ref bool firstStatsRunComplete)
        {
            OrbitDriver od = v.orbitDriver;
            bool hasDriver = (object)od != null;
            Part root = v.rootPart;
            bool rootHasRigidbody = (object)root != null && root != null && root.rb != null;
            PrecalcPath path = DecidePrecalcPath(
                true, v.loaded, v.packed, v.LandedOrSplashed, hasDriver,
                hasDriver && od.Ready,
                hasDriver && od.updateMode == OrbitDriver.UpdateMode.UPDATE,
                precalc.updateOrbit, rootHasRigidbody);
            if (path != PrecalcPath.Fast)
            {
                precalcStockTicks++;
                lastStockPath = path;
                LogSummary();
                return false;
            }

            // MainPhysics, unloaded: packedInFixed is true.
            precalc.packedInFixed = true;
            precalc.fDeltaTime = TimeWarp.fixedDeltaTime;
            fDeltaTimeRecip = 1.0 / precalc.fDeltaTime;
            od.QueueOnce = !od.QueuedUpdate;
            precalc.lastMode = od.lastMode;
            // UPDATE mode with updateOrbit on: the orbit update (Parsek's icon drive runs in it).
            od.UpdateOrbit();
            // Packed: no velocity correction.
            precalc.wasCorrectingDrift = false;
            correctDriftThisFrame = false;
            precalc.postIntegrationVelocityCorrection = Vector3d.zero;
            precalc.preIntegrationVelocityOffset = Vector3d.zero;

            // CalculatePhysicsStats, unloaded (no part mass), packed, not landed, driver ready.
            v.CoMD = v.mainBody.position + od.pos;
            v.CoM = v.CoMD;
            // No root rigidbody: every velocity zero, then MOI and angular momentum zero.
            v.rb_velocity = Vector3.zero;
            v.rb_velocityD = Vector3d.zero;
            v.velocityD = Vector3d.zero;
            v.angularVelocity = Vector3.zero;
            v.angularVelocityD = Vector3d.zero;
            v.MOI = Vector3.zero;
            v.angularMomentum = Vector3.zero;
            firstStatsRunComplete = true;
            // (Parsek's recorder Postfix on CalculatePhysicsStats: not run, see the class comment.)

            // updateMode is UPDATE: stock's second UpdateOrbit does not run.
            float fixedTime = Time.fixedTime;
            if (!(fixedTime == lastPosVelFixedTime))
            {
                lastPosVelFixedTime = fixedTime;
                posVelTickIndex = unchecked(posVelTickIndex + 1);
            }
            if (ShouldRunPosVel(IsTargeted(v), v.persistentId, posVelTickIndex))
            {
                v.UpdatePosVel();
                posVelRuns++;
            }
            else
            {
                posVelSkips++;
            }
            v.UpdateAcceleration(fDeltaTimeRecip, false);
            // Unloaded: no gravity calculation; the cached value is copied as stock does.
            if (precalc.calculateGravity)
                v.graviticAcceleration = precalc.gAccel;
            precalc.ranFixedThisFrame = true;
            // CheckKill: GhostCheckKillPatch skips it for every ghost map vessel.
            precalc.physStatsNotDoneInUpdate = true;

            precalcFastTicks++;
            LogSummary();
            return true;
        }

        /// <summary>
        /// <c>DrawNodes</c> for a ghost map vessel's <see cref="OrbitRenderer"/>: stock's order (the
        /// vessel icon, AN, DN, Ap, Pe), each orbit node skipped when
        /// <see cref="CanSkipHiddenOrbitNode"/> says the update would change nothing.
        /// </summary>
        internal static void DrawGhostNodes(
            OrbitRendererBase renderer,
            bool nodesAttached,
            MapNode objectNode,
            MapNode ascNode,
            MapNode descNode,
            MapNode apNode,
            MapNode peNode)
        {
            if (!nodesAttached)
                return;
            if (objectNode != null)
                objectNode.NodeUpdate();

            bool mapEnabled = MapView.MapIsEnabled;
            bool drawNodes = renderer.drawNodes;
            OrbitRendererBase.DrawIcons drawIcons = renderer.drawIcons;
            Vessel v = renderer.vessel;
            bool landed = (object)v != null && v.LandedOrSplashed;
            UpdateOrSkip(ascNode, OrbitNodeKind.AscDesc, mapEnabled, drawNodes, drawIcons, landed);
            UpdateOrSkip(descNode, OrbitNodeKind.AscDesc, mapEnabled, drawNodes, drawIcons, landed);
            UpdateOrSkip(apNode, OrbitNodeKind.ApPe, mapEnabled, drawNodes, drawIcons, landed);
            UpdateOrSkip(peNode, OrbitNodeKind.ApPe, mapEnabled, drawNodes, drawIcons, landed);
            LogSummary();
        }

        private static void UpdateOrSkip(
            MapNode node, OrbitNodeKind kind, bool mapEnabled, bool drawNodes,
            OrbitRendererBase.DrawIcons drawIcons, bool landed)
        {
            if (node == null)
                return;
            MapNode.IconData data = node.VisualIconData;
            if (CanSkipHiddenOrbitNode(kind, mapEnabled, drawNodes, drawIcons, landed,
                    node.gameObject.activeSelf, data == null || data.visible, node.Hover, node.Pinned))
            {
                orbitNodesSkipped++;
                return;
            }
            orbitNodesRun++;
            node.NodeUpdate();
        }

        /// <summary>
        /// The moment a ghost becomes the flight target, its position-derived fields are brought
        /// up to date before anything reads them this frame (<c>FlightGlobals.UpdateInformation</c>
        /// also runs from <c>Update</c>). Also drops the frame's target cache.
        /// </summary>
        internal static void OnVesselTargetSet(ITargetable target)
        {
            targetsFrame = -1;
            if (target == null)
                return;
            Vessel v = target.GetVessel();
            if ((object)v == null || v == null || !IsGhostMapVesselPid(v.persistentId))
                return;
            if (v.loaded || !v.packed)
                return;
            v.UpdatePosVel();
            targetRefreshes++;
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Ghost target position refresh: pid={0} (UpdatePosVel runs every tick while targeted)",
                v.persistentId));
        }

        /// <summary>Is <paramref name="v"/> the flight target or a loaded vessel's target? Read
        /// once per frame; always false outside the flight scene.</summary>
        private static bool IsTargeted(Vessel v)
        {
            int frame = Time.frameCount;
            if (targetsFrame != frame)
            {
                targetsFrame = frame;
                targetedVessels.Clear();
                if (HighLogic.LoadedSceneIsFlight)
                    CollectTargetedVessels(targetedVessels);
            }
            for (int i = 0; i < targetedVessels.Count; i++)
            {
                if (ReferenceEquals(targetedVessels[i], v))
                    return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CollectTargetedVessels(List<Vessel> into)
        {
            FlightGlobals fg = FlightGlobals.fetch;
            if (fg == null)
                return;
            AddTargetVessel(into, fg.VesselTarget);
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            if (loaded == null)
                return;
            for (int i = 0; i < loaded.Count; i++)
            {
                Vessel lv = loaded[i];
                if ((object)lv != null)
                    AddTargetVessel(into, lv.targetObject);
            }
        }

        private static void AddTargetVessel(List<Vessel> into, ITargetable target)
        {
            if (target == null)
                return;
            Vessel tv = target.GetVessel();
            if ((object)tv != null && !into.Contains(tv))
                into.Add(tv);
        }

        private static void LogSummary()
        {
            if (!ParsekLog.IsVerboseEnabled)
                return;
            ParsekLog.VerboseRateLimitedComposed(Tag, SummaryKey, new SummaryLine
            {
                Fast = precalcFastTicks,
                Stock = precalcStockTicks,
                LastStock = lastStockPath,
                PosVelRuns = posVelRuns,
                PosVelSkips = posVelSkips,
                NodesSkipped = orbitNodesSkipped,
                NodesRun = orbitNodesRun,
                TargetRefreshes = targetRefreshes,
            }, SummaryFormatter, 10.0);
        }

        internal static void ResetForTesting()
        {
            precalcFastTicks = 0L;
            precalcStockTicks = 0L;
            posVelRuns = 0L;
            posVelSkips = 0L;
            orbitNodesSkipped = 0L;
            orbitNodesRun = 0L;
            targetRefreshes = 0L;
            lastStockPath = PrecalcPath.NotGhost;
            targetsFrame = -1;
            targetedVessels.Clear();
        }
    }

    /// <summary>
    /// Prefix on <c>VesselPrecalculate.FixedUpdate</c> (= <c>MainPhysics(true)</c>): a ghost map
    /// vessel on rails takes <see cref="GhostMapStockCost.TryRunPrecalcTick"/> instead of stock.
    /// Every other vessel runs stock; <c>RunFirst</c>'s own <c>MainPhysics(false)</c> call is not
    /// patched.
    /// </summary>
    [HarmonyPatch(typeof(VesselPrecalculate), nameof(VesselPrecalculate.FixedUpdate))]
    internal static class GhostPrecalcFastPathPatch
    {
        static bool Prefix(
            VesselPrecalculate __instance,
            ref double ___fDeltaTimeRecip,
            ref bool ___correctDriftThisFrame,
            ref bool ___firstStatsRunComplete)
        {
            Vessel v = __instance.Vessel;
            if ((object)v == null || !GhostMapStockCost.IsGhostMapVesselPid(v.persistentId))
                return true;
            // A mod's VesselPrecalculate subclass may override MainPhysics / CalculatePhysicsStats:
            // only stock's own type takes the hand-copied fast path.
            if (__instance.GetType() != typeof(VesselPrecalculate))
                return true;
            return !GhostMapStockCost.TryRunPrecalcTick(__instance, v,
                ref ___fDeltaTimeRecip, ref ___correctDriftThisFrame, ref ___firstStatsRunComplete);
        }
    }

    /// <summary>
    /// Prefix on the private <c>OrbitRendererBase.DrawNodes</c> (its only caller is
    /// <c>OrbitRendererBase.LateUpdate</c>): a ghost map vessel's <see cref="OrbitRenderer"/>
    /// takes <see cref="GhostMapStockCost.DrawGhostNodes"/>. A renderer of any other vessel or of
    /// a subclass (the target renderer) runs stock.
    /// </summary>
    [HarmonyPatch(typeof(OrbitRendererBase), "DrawNodes")]
    internal static class GhostOrbitNodeSkipPatch
    {
        static bool Prefix(
            OrbitRendererBase __instance,
            bool ___nodesAttached,
            MapNode ___objectNode,
            MapNode ___ascNode,
            MapNode ___descNode,
            MapNode ___apNode,
            MapNode ___peNode)
        {
            Vessel v = __instance.vessel;
            if ((object)v == null || !GhostMapStockCost.IsGhostMapVesselPid(v.persistentId))
                return true;
            if (__instance.GetType() != typeof(OrbitRenderer))
                return true;
            GhostMapStockCost.DrawGhostNodes(__instance, ___nodesAttached,
                ___objectNode, ___ascNode, ___descNode, ___apNode, ___peNode);
            return false;
        }
    }

    /// <summary>
    /// Postfix on <c>FlightGlobals.SetVesselTarget</c>: a ghost map vessel that just became the
    /// target gets its position-derived fields refreshed at once
    /// (<see cref="GhostMapStockCost.OnVesselTargetSet"/>). Reads the target stock kept, so a
    /// refused or locked-out call refreshes nothing new.
    /// </summary>
    [HarmonyPatch(typeof(FlightGlobals), nameof(FlightGlobals.SetVesselTarget))]
    internal static class GhostTargetPosVelRefreshPatch
    {
        static void Postfix(FlightGlobals __instance)
        {
            if ((object)__instance == null)
                return;
            GhostMapStockCost.OnVesselTargetSet(__instance.VesselTarget);
        }
    }
}
