using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The hand-back's ground placement of the saved ship (todo FAR-WATCH-HANDBACK-UNPACK-BOUNCE,
    /// design-far-watch.md 7.2 step 6): the rest height over the ground read at the hand-over out,
    /// the PRELAUNCH guard from the hand-back's start to the unpack, and the placement at the
    /// hold release. Applies only to the far watch's own hand-back of the ship; the end spawn's
    /// vessel, the near watch and every other load are untouched. Pure half in
    /// <see cref="FarWatchHandbackGround"/>.
    /// </summary>
    internal sealed partial class FarWatchController
    {
        // The ship's height over the ground at the hand-over out (from the vessel transform, layer
        // 15; a little under zero when the root part's origin is under the surface it stands on),
        // NaN when no ray hit or the ship has no settle check.
        private double shipRestHeight = double.NaN;

        // The PRELAUNCH guard: the ship whose stock spawn flag the watch set, its value before,
        // whether the ship was PRELAUNCH at the watch start, and the re-arms after an unpack.
        private Vessel prelaunchGuardShip;
        private bool prelaunchGuardPrior;
        private bool shipPrelaunchAtStart;
        private int prelaunchGuardRearms;

        // The hand-back waits for the still loaded ship to unload (7.2 step 1).
        private bool awaitingShipUnload;
        private int shipUnloadedFrames;

        // A vessel whose ground never answered in the teardown: kept on rails while Idle.
        private Vessel groundHoldVessel;
        private bool groundHoldSpawned;
        private double groundHoldRestHeight = double.NaN;
        private int groundHoldReadyTicks;
        private int groundHoldTicks;

        private readonly FarWatchGroundSettle groundSettle = new FarWatchGroundSettle();
        // The wait ended on ground the ship is far from: the placement then has no upper bound.
        private bool groundAsItIs;
        // What the ship stood on when the watch began.
        private bool shipRestOnTerrain;

        // The controls stock itself locks while it waits for a vessel's ground (`physicsHold`,
        // Vessel.AddPhysicsHoldLock): everything but the interface, map, pause, camera and quickload.
        internal const string GroundHoldLockId = "ParsekFarWatchGroundHold";
        internal const ControlTypes GroundHoldLockMask = ~(ControlTypes.UI | ControlTypes.MAP | ControlTypes.PAUSE
            | ControlTypes.CAMERACONTROLS | ControlTypes.QUICKLOAD | ControlTypes.GUI);

        // ------------------------------------------------------------------ unload first

        /// <summary>
        /// A landed ship that is still loaded when the hand-back starts (the watch ended before
        /// stock unloaded it) unloads first: the drone goes past its unload range. False when the
        /// drone goes beside the ship at once. Why: <see cref="FarWatchHandbackGround.ShouldUnloadBeforeHandback"/>.
        /// </summary>
        private bool BeginShipUnloadFirst()
        {
            awaitingShipUnload = false;
            shipUnloadedFrames = 0;
            Vessel s = ship;
            if (s == null || drone == null || s.mainBody == null)
                return false;
            if (!s.loaded || !s.LandedOrSplashed)
                return false;
            double range = ReadUnloadRangeCore(s);
            double offset = FarWatchHandbackGround.UnloadPlacementMeters(range);
            if (!FarWatchHandbackGround.ShouldUnloadBeforeHandback(s.loaded, s.LandedOrSplashed, s.AutoClean,
                    offset, s.mainBody.sphereOfInfluence))
            {
                ParsekLog.Info(Tag, string.Format(ic,
                    "hand-back without an unload of the loaded ship shipPid={0} autoClean={1} unloadRangeM={2} droneOffsetM={3} soiM={4}",
                    s.persistentId, s.AutoClean, range.ToString("F0", ic), offset.ToString("F0", ic),
                    s.mainBody.sphereOfInfluence.ToString("F0", ic)));
                return false;
            }
            awaitingShipUnload = true;
            framesInState = 0;
            ParsekLog.Info(Tag, string.Format(ic,
                "hand-back waits for the loaded ship to unload first shipPid={0} sit={1} packed={2} unloadRangeM={3} droneOffsetM={4}",
                s.persistentId, s.situation, s.packed, range.ToString("F0", ic), offset.ToString("F0", ic)));
            PlaceBesideShip(offset);
            return true;
        }

        /// <summary>One Update of that wait; true while the hand-back must not go on.</summary>
        private bool StepShipUnloadFirst()
        {
            if (!awaitingShipUnload)
                return false;
            shipUnloadedFrames = ship.loaded ? 0 : shipUnloadedFrames + 1;
            FarWatchUnloadStep step = FarWatchHandbackGround.DecideUnloadStep(shipUnloadedFrames, framesInState);
            if (step == FarWatchUnloadStep.Wait)
                return true;
            awaitingShipUnload = false;
            if (step == FarWatchUnloadStep.PlaceBeside)
                ParsekLog.Info(Tag, string.Format(ic,
                    "ship unloaded before the hand-back shipPid={0} frames={1}; placing the drone beside it",
                    ship.persistentId, framesInState));
            else
                ParsekLog.Warn(Tag, string.Format(ic,
                    "ship still loaded {0} frames after the drone left its range shipPid={1}; handing back to it as it stands",
                    framesInState, ship.persistentId));
            framesInState = 0;
            shipLoadedFrames = 0;
            PlaceBesideShip(CameraDrone.HandbackOffsetMeters);
            return true;
        }

        /// <summary>The distance at which stock unloads this vessel in its present situation; NaN when unreadable.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadUnloadRangeCore(Vessel v)
        {
            try
            {
                return v.vesselRanges.GetSituationRanges(v.situation).unload;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "unload range read threw " + ex.GetType().Name);
                return double.NaN;
            }
        }

        // ------------------------------------------------------------------ the ground wait

        /// <summary>Whether the ray down through <paramref name="v"/> hits the ground (layer 15).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool RaycastGroundUnder(Vessel v, double restHeight, out RaycastHit hit)
        {
            Vector3d sp = v.GetWorldPos3D();
            Vector3d up = (sp - v.mainBody.position).normalized;
            return Physics.Raycast((Vector3)(sp + up * FarWatchHandbackGround.GroundRayStartMeters), (Vector3)(-up), out hit,
                (float)FarWatchHandbackGround.GroundRayLengthMeters(restHeight), 1 << 15);
        }

        /// <summary>
        /// One tick of the wait for the ground, in the teardown and in the hold after it: the
        /// ticks in a row the ship could have been released. The reads, the step
        /// (<see cref="FarWatchGroundSettle.Count"/>), and what it asks for.
        /// </summary>
        private int CountReadyTicks(int readyTicks, bool hitGround, Vessel v, double restHeight)
        {
            var pick = new FarWatchGroundPick(restHeight, shipRestOnTerrain);
            var kind = FarWatchGroundPlacement.NoGroundHit;
            if (hitGround)
            {
                bool packed = v.loaded && v.packed;
                if (packed && v.Landed && !v.Splashed && FarWatchHandbackGround.IsRestHeight(restHeight))
                    pick = ReadGround(v, restHeight);
                kind = FarWatchHandbackGround.DecidePlacement(true, v.Landed, v.Splashed, packed, restHeight, pick.Height).Kind;
            }
            readyTicks = groundSettle.Count(readyTicks, HoldTicksAfterTerrain, hitGround, kind, pick.Height, pick.OnTerrain,
                shipRestOnTerrain, terrainAlign.Checked, terrainAlign.Failed, hitGround && v.mainBody.rotates);
            if (groundSettle.LineTicks > 0)
                ParsekLog.Info(Tag, FarWatchHandbackGround.FormatGroundMismatchLine(groundSettle.Fix, kind, v.persistentId,
                    restHeight, pick.Height, groundSettle.LineTicks));
            if (groundSettle.Fix == FarWatchGroundFixStep.Rebuild)
                groundSettle.Rebuilt(RebuildGroundCore(v.mainBody));
            if (groundSettle.Fix == FarWatchGroundFixStep.Realign || groundSettle.Fix == FarWatchGroundFixStep.Rebuild)
                terrainAlign.Clear();
            if (groundSettle.Verdict == FarWatchGroundVerdict.SettleAsItIs)
            {
                groundAsItIs = true;
                ParsekLog.Info(Tag, FarWatchHandbackGround.FormatGroundSettledLine(v.persistentId, restHeight, pick.Height,
                    shipRestOnTerrain, pick.OnTerrain, groundSettle.StillTicks, groundSettle.ThereTicks));
            }
            return readyTicks;
        }

        /// <summary>
        /// The signed height of the vessel transform (the root part) over the ground it stands on;
        /// NaN with none. Stock's ray (<c>GetHeightFromTerrain</c>) starts at the root, so when
        /// the reload sets a low root a few centimetres under the surface it misses that surface
        /// and finds nothing, or what lies below a runway. So every surface from
        /// <see cref="FarWatchHandbackGround.GroundNearAboveMeters"/> over the root down counts
        /// too, and <see cref="FarWatchHandbackGround.PickSurface"/> takes one. Higher up only terrain counts: a
        /// roof is no ground, and nobody stands under terrain. Not
        /// <see cref="RaycastGroundUnder"/>'s hit, which is under the center of mass.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private FarWatchGroundPick ReadGround(Vessel v, double restHeight)
        {
            var pick = new FarWatchGroundPick(restHeight, shipRestOnTerrain);
            float lower = v.GetHeightFromTerrain(true);
            if (lower >= 0f)
                pick.Add(lower, IsTerrain(v.objectUnderVessel));
            AddSurfacesUnder(ref pick, v, restHeight, FarWatchHandbackGround.GroundNearAboveMeters, false);
            if (!FarWatchHandbackGround.IsWithinPlacement(restHeight, pick.Height) || (shipRestOnTerrain && !pick.OnTerrain))
                AddSurfacesUnder(ref pick, v, restHeight, FarWatchHandbackGround.GroundRayStartMeters, true);
            return pick;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AddSurfacesUnder(ref FarWatchGroundPick pick, Vessel v, double restHeight, double above, bool terrainOnly)
        {
            Vector3 root = v.vesselTransform.position;
            Vector3 up = (Vector3)((Vector3d)root - v.mainBody.position).normalized;
            RaycastHit[] hits = Physics.RaycastAll(root + up * (float)above, -up,
                (float)(above + FarWatchHandbackGround.GroundRayLengthMeters(restHeight)), 1 << 15, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                bool terrain = IsTerrain(hits[i].collider.gameObject);
                if (!terrainOnly || terrain)
                    pick.Add(hits[i].distance - above, terrain);
            }
        }

        /// <summary>A tile of the body's own ground (stock's <c>PQ</c>), not a building or a rock on it.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsTerrain(GameObject go)
        {
            return go != null && go.GetComponentInParent<PQ>() != null;
        }

        /// <summary>The altitude of the calculated ground at the ship, the one <c>Vessel.getCorrectedLandedAltitude</c> reads too; NaN when unreadable.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadCalculatedGroundCore(Vessel v)
        {
            try
            {
                return v.mainBody.pqsController != null ? v.PQSAltitude() : double.NaN;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "calculated ground read threw " + ex.GetType().Name);
                return double.NaN;
            }
        }

        /// <summary>
        /// Stock's own full rebuild of the body's ground, the one it runs for a body the active
        /// vessel left and came back to (<c>PQSMod_CelestialBodyTransform.OnPreUpdate</c>). False when
        /// it did not start: no active sphere, one with a parent (<c>PQS.ResetAndWait</c> returns
        /// at once), or it threw.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool RebuildGroundCore(CelestialBody body)
        {
            try
            {
                PQS sphere = body != null ? body.pqsController : null;
                if (sphere != null && sphere.isActiveAndEnabled && sphere.parentSphere == null)
                {
                    sphere.ResetAndWait();
                    return true;
                }
                ParsekLog.Warn(Tag, "ground rebuild not started: no active sphere of its own");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "ground rebuild threw " + ex.GetType().Name + ": " + ex.Message);
            }
            return false;
        }

        /// <summary>
        /// The teardown found no ground under the vessel, or ground that is not where the ship
        /// rests on it: the watch ends and the player has the
        /// camera back, but the vessel stays on rails (<see cref="TickGroundHold"/>) with its
        /// controls locked, because stock stages a packed vessel too.
        /// </summary>
        private void BeginGroundHold(Vessel v, bool spawned)
        {
            groundHoldVessel = v;
            groundHoldSpawned = spawned;
            groundHoldRestHeight = spawned ? double.NaN : shipRestHeight;
            groundHoldReadyTicks = 0;
            groundHoldTicks = 0;
            InputLockManager.SetControlLock(GroundHoldLockMask, GroundHoldLockId);
            ParsekLog.Warn(Tag, string.Format(ic,
                "terrain under the {0} never answered in {1} ticks; it stays on rails until the ground answers pid={2} restHeightM={3} offTicks={4}",
                spawned ? "spawned vessel" : "ship", teardownTicks, v.persistentId,
                double.IsNaN(groundHoldRestHeight) ? "nan" : groundHoldRestHeight.ToString("F3", ic), groundSettle.OffTicks));
        }

        /// <summary>One physics tick while Idle: the vessel kept on rails for want of ground under it.</summary>
        private void TickGroundHold()
        {
            Vessel v = groundHoldVessel;
            if (ReferenceEquals(v, null))
                return;
            groundHoldTicks++;
            bool alive = IsVesselAliveCore(v) && v.mainBody != null;
            bool active = alive && IsActiveVesselCore(v);
            RaycastHit hit;
            if (active && terrainAlign.Tick())
            {
                groundHoldReadyTicks = 0;
                groundSettle.TilesTurned();
            }
            groundHoldReadyTicks = CountReadyTicks(groundHoldReadyTicks,
                active && RaycastGroundUnder(v, groundHoldRestHeight, out hit), v, groundHoldRestHeight);
            switch (FarWatchHandbackGround.DecideGroundHold(alive, active, alive && v.loaded, alive && v.packed,
                groundHoldReadyTicks, HoldTicksAfterTerrain))
            {
                case FarWatchGroundHoldStep.Keep:
                    OrbitPhysicsManager.HoldVesselUnpack(2);
                    // Docking mode picked on the map empties stock's whole lock list.
                    if (WatchModeController.ShouldReassertControlLock(true, InputLockManager.lockStack.ContainsKey(GroundHoldLockId)))
                        InputLockManager.SetControlLock(GroundHoldLockMask, GroundHoldLockId);
                    ParsekLog.WarnRateLimited(Tag, "ground-hold", string.Format(ic,
                        "still no ground under the vessel kept on rails pid={0} ticks={1}", v.persistentId, groundHoldTicks), 30.0);
                    return;
                case FarWatchGroundHoldStep.Release:
                    ParsekLog.Info(Tag, string.Format(ic,
                        "ground answered under the vessel kept on rails pid={0} ticks={1}; released", v.persistentId, groundHoldTicks));
                    bool spawned = groundHoldSpawned;
                    double rest = groundHoldRestHeight;
                    EndGroundHold();
                    if (!spawned)
                    {
                        PlaceShipForRelease(v, rest);
                        ArmShipSettle(v);
                    }
                    return;
                default:
                    DropGroundHold("vessel-left");
                    return;
            }
        }

        /// <summary>
        /// Idle, but the hand-back still has work on the player's ship: it waits on rails for its
        /// ground, its settle check runs, or a switch or a warp rate is still to be given back.
        /// Those steps read the active vessel, so the long range of Physics Range Extender, which
        /// takes the focus for far landed ships, comes back only after them.
        /// </summary>
        internal bool HandbackIsUnfinished => HandbackHasWorkLeft(!ReferenceEquals(groundHoldVessel, null),
            settleWatch.Armed, handbackWarpPending, !ReferenceEquals(postTeardownSwitchTarget, null));

        /// <summary>Pure: see <see cref="HandbackIsUnfinished"/>.</summary>
        internal static bool HandbackHasWorkLeft(bool groundHeld, bool settleArmed, bool warpPending, bool switchPending)
            => groundHeld || settleArmed || warpPending || switchPending;

        private void DropGroundHold(string reason)
        {
            if (ReferenceEquals(groundHoldVessel, null))
                return;
            EndGroundHold();
            ParsekLog.Info(Tag, string.Format(ic, "ground hold dropped reason={0} ticks={1}", reason, groundHoldTicks));
        }

        /// <summary>The one way out of the hold: the vessel is forgotten and its lock goes.</summary>
        private void EndGroundHold()
        {
            groundHoldVessel = null;
            InputLockManager.RemoveControlLock(GroundHoldLockId);
        }

        /// <summary>At the hand-over out, with the ship active and resting: its height over the ground.</summary>
        private void CaptureShipRestHeight()
        {
            shipRestHeight = double.NaN;
            if (ship == null || !ship.loaded)
                return;
            float h = ship.GetHeightFromTerrain(true);
            shipRestHeight = h >= 0f ? h : double.NaN;
            shipRestOnTerrain = h >= 0f && IsTerrain(ship.objectUnderVessel);
            // A root resting a little under the surface: stock's ray misses it or reads what is below.
            bool nearTerrain;
            double near = ReadSurfaceOverRootCore(ship, out nearTerrain);
            if (near < 0.0)
            {
                shipRestHeight = near;
                shipRestOnTerrain = nearTerrain;
            }
            ParsekLog.Verbose(Tag, string.Format(ic,
                "ship rest height captured shipPid={0} heightFromTerrainM={1} packed={2} sit={3} stoodOn={4}",
                ship.persistentId, double.IsNaN(shipRestHeight) ? "nan" : shipRestHeight.ToString("F3", ic),
                ship.packed, ship.situation, shipRestOnTerrain ? "terrain" : "building"));
        }

        /// <summary>The first surface from <see cref="FarWatchHandbackGround.RestBelowSurfaceMaxMeters"/> over the root down, as a signed height; NaN with none.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadSurfaceOverRootCore(Vessel v, out bool terrain)
        {
            terrain = false;
            double above = FarWatchHandbackGround.RestBelowSurfaceMaxMeters;
            Vector3 root = v.vesselTransform.position;
            Vector3 up = (Vector3)((Vector3d)root - v.mainBody.position).normalized;
            RaycastHit hit;
            if (!Physics.Raycast(root + up * (float)above, -up, out hit,
                    (float)(above + FarWatchHandbackGround.GroundRayLengthMeters(double.NaN)), 1 << 15, QueryTriggerInteraction.Ignore))
                return double.NaN;
            terrain = IsTerrain(hit.collider.gameObject);
            return hit.distance - above;
        }

        /// <summary>
        /// At the hand-over out, before the switch to the drone (todo
        /// FAR-WATCH-PAD-SHIP-PRELAUNCH-LOST-AT-SOI-HOP): a PRELAUNCH ship gets stock's spawn flag
        /// for the whole watch. Stock's <c>Vessel.updateSituation</c> runs every LateUpdate for
        /// every vessel and leaves PRELAUNCH on a surface speed over 2.5 m/s only while the flag
        /// is off; an unloaded ship's surface speed is read in the active vessel's primary frame,
        /// so the drone's first hop into another sphere of influence turned the pad ship LANDED.
        /// The flag also keeps the hand-back's reload PRELAUNCH and makes the first
        /// <c>GoOffRails</c> run its ground check, which clears it.
        /// </summary>
        private void ArmPrelaunchGuardAtWatchStart()
        {
            shipPrelaunchAtStart = false;
            Vessel s = ship;
            if (s == null)
                return;
            bool prelaunch = s.situation == Vessel.Situations.PRELAUNCH;
            shipPrelaunchAtStart = prelaunch;
            if (!FarWatchHandbackGround.ShouldArmPrelaunchGuardAtWatchStart(prelaunch, s.Landed, s.Splashed,
                    prelaunchGuardShip != null))
            {
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "prelaunch guard not armed at=watch-start shipPid={0} sit={1} landed={2} splashed={3} armed={4}",
                    s.persistentId, s.situation, s.Landed, s.Splashed, prelaunchGuardShip != null));
                return;
            }
            SetPrelaunchGuard(s, "watch-start");
        }

        /// <summary>
        /// Every tick of the watch: stock's <c>GoOffRails</c> clears the flag when the ship unpacks
        /// during the watch (the drone came within physics range of it); once it is packed or
        /// unloaded again and still PRELAUNCH, the flag goes back on.
        /// </summary>
        private void TickPrelaunchGuard()
        {
            Vessel g = prelaunchGuardShip;
            if (g == null || g != ship || !IsVesselAliveCore(g))
                return;
            if (!FarWatchHandbackGround.ShouldRearmPrelaunchGuard(true,
                    g.situation == Vessel.Situations.PRELAUNCH, g.vesselSpawning, g.loaded, g.packed))
                return;
            g.vesselSpawning = true;
            prelaunchGuardRearms++;
            ParsekLog.Info(Tag, string.Format(ic,
                "prelaunch guard re-armed after an unpack during the far watch shipPid={0} loaded={1} packed={2} rearms={3}",
                g.persistentId, g.loaded, g.packed, prelaunchGuardRearms));
        }

        /// <summary>
        /// At the hand-back's start, before the ship loads beside the drone: the backstop for a
        /// ship that left PRELAUNCH anyway (put back when it has not moved), then the guard,
        /// armed here when the watch start did not arm it, so no packed frame of the reload turns
        /// it LANDED and the first <c>GoOffRails</c> runs its ground check. That
        /// <c>GoOffRails</c> clears the flag.
        /// </summary>
        private void ArmPrelaunchGuard()
        {
            Vessel s = ship;
            if (s == null)
                return;
            RestoreShipPrelaunchIfUnmoved(s);
            bool prelaunch = s.situation == Vessel.Situations.PRELAUNCH;
            if (prelaunchGuardShip == s)
            {
                ParsekLog.Info(Tag, string.Format(ic,
                    "prelaunch guard kept from the watch start shipPid={0} sit={1} loaded={2} packed={3} vesselSpawning={4} rearms={5}",
                    s.persistentId, s.situation, s.loaded, s.packed, s.vesselSpawning, prelaunchGuardRearms));
                return;
            }
            if (!FarWatchHandbackGround.ShouldArmPrelaunchGuard(prelaunch, s.Landed, s.Splashed, s.loaded, s.packed,
                    prelaunchGuardShip != null))
            {
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "prelaunch guard not armed shipPid={0} sit={1} landed={2} splashed={3} loaded={4} packed={5} armed={6}",
                    s.persistentId, s.situation, s.Landed, s.Splashed, s.loaded, s.packed, prelaunchGuardShip != null));
                return;
            }
            SetPrelaunchGuard(s, "hand-back");
        }

        private void SetPrelaunchGuard(Vessel s, string at)
        {
            prelaunchGuardShip = s;
            prelaunchGuardPrior = s.vesselSpawning;
            prelaunchGuardRearms = 0;
            s.vesselSpawning = true;
            ParsekLog.Info(Tag, string.Format(ic,
                "prelaunch guard armed shipPid={0} at={1} loaded={2} packed={3} vesselSpawning {4} -> True",
                s.persistentId, at, s.loaded, s.packed, prelaunchGuardPrior));
        }

        /// <summary>
        /// The hand-back's backstop: a ship that was PRELAUNCH at the watch start and is LANDED on
        /// the same spot now gets PRELAUNCH back (stock's packed-frame flip, not a move); a ship
        /// that moved, flew or splashed is left as it is. One line when it acts or refuses.
        /// </summary>
        private void RestoreShipPrelaunchIfUnmoved(Vessel s)
        {
            bool alive = IsVesselAliveCore(s);
            bool prelaunchNow = alive && s.situation == Vessel.Situations.PRELAUNCH;
            double drift = double.NaN;
            if (alive && shipSpotCaptured && shipSpotBody != null && s.mainBody == shipSpotBody)
                drift = FarWatchReturnChecks.SurfaceDriftMeters(shipSpotLat, shipSpotLon, shipSpotAlt,
                    s.latitude, s.longitude, s.altitude, shipSpotBody.Radius);
            FarWatchPrelaunchRestore d = FarWatchHandbackGround.DecidePrelaunchRestore(shipPrelaunchAtStart, alive,
                prelaunchNow, alive && s.situation == Vessel.Situations.LANDED, alive && s.Landed,
                alive && s.Splashed, drift);
            if (d == FarWatchPrelaunchRestore.NotPrelaunchAtStart || d == FarWatchPrelaunchRestore.StillPrelaunch
                || d == FarWatchPrelaunchRestore.NoShip)
                return;
            string before = s.situation.ToString();
            if (d == FarWatchPrelaunchRestore.Restore)
                s.situation = Vessel.Situations.PRELAUNCH;
            ParsekLog.Info(Tag, string.Format(ic,
                "ship PRELAUNCH at the watch start, {0} at the hand-back decision={1} shipPid={2} driftM={3} sitNow={4}",
                before, d, s.persistentId,
                double.IsNaN(drift) ? "nan" : drift.ToString("F2", ic), s.situation));
        }

        /// <summary>
        /// The guard ends: released to stock with the ship packed, the flag stays for stock's
        /// <c>GoOffRails</c> to clear; on every other end (scene exit, abort, an unpacked ship) the
        /// prior value goes back.
        /// </summary>
        private void EndPrelaunchGuard(bool releasedToStock, string reason)
        {
            Vessel g = prelaunchGuardShip;
            if (g == null)
                return;
            prelaunchGuardShip = null;
            bool alive = IsVesselAliveCore(g);
            bool packed = alive && g.packed;
            bool flagNow = alive && g.vesselSpawning;
            bool restore = FarWatchHandbackGround.ShouldRestoreSpawnFlag(releasedToStock, alive, packed, flagNow,
                prelaunchGuardPrior);
            if (restore)
                g.vesselSpawning = prelaunchGuardPrior;
            ParsekLog.Verbose(Tag, string.Format(ic,
                "prelaunch guard ended reason={0} shipPid={1} alive={2} packed={3} releasedToStock={4} restored={5} vesselSpawning={6}",
                reason, alive ? g.persistentId : 0u, alive, packed, releasedToStock, restore, alive && g.vesselSpawning));
        }

        /// <summary>
        /// At the hold release of the ship's hand-back, before stock unpacks it: put the packed
        /// ship back at its rest height over the ground (the altitude stock's rails placement
        /// reads), so it unpacks with no gap to fall. One decision line.
        /// When the wait ended on ground the ship is far from (<see cref="groundAsItIs"/>), the
        /// placement has no upper bound. Along the local up only: latitude and longitude are the
        /// root's own, and stock's load keeps them (<c>Vessel.Load</c> writes the altitude alone),
        /// so on a slope the ship is still over its place; the line says how far it is from it.
        /// </summary>
        private void PlaceShipForRelease(Vessel s, double restHeight)
        {
            bool alive = IsVesselAliveCore(s);
            bool landed = alive && s.Landed;
            bool splashed = alive && s.Splashed;
            bool packed = alive && s.loaded && s.packed;
            double before = double.NaN;
            if (packed && landed && !splashed)
                before = ReadGround(s, restHeight).Height;
            FarWatchGroundPlacementDecision d = FarWatchHandbackGround.DecidePlacement(alive, landed, splashed, packed,
                restHeight, before);
            if (groundAsItIs && d.Kind == FarWatchGroundPlacement.TooFar)
                d = FarWatchHandbackGround.PlaceOnGroundAsItIs(restHeight, before);
            double altBefore = alive ? s.altitude : double.NaN;
            double side = alive && shipSpotCaptured && shipSpotBody != null && s.mainBody == shipSpotBody
                ? FarWatchReturnChecks.SurfaceDriftMeters(shipSpotLat, shipSpotLon, 0.0, s.latitude, s.longitude, 0.0, shipSpotBody.Radius)
                : double.NaN;
            double after = before;
            if (d.Kind == FarWatchGroundPlacement.Placed)
            {
                try
                {
                    s.altitude += d.DeltaMeters;
                    s.SetPosition(s.mainBody.GetWorldSurfacePosition(s.latitude, s.longitude, s.altitude));
                    after = ReadGround(s, restHeight).Height;
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, "hand-back ground placement threw " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            ParsekLog.Info(Tag, FarWatchHandbackGround.FormatPlacementLine(d.Kind, alive ? s.persistentId : 0u,
                alive ? s.situation.ToString() : null, restHeight, before, after, d.DeltaMeters,
                altBefore, alive ? s.altitude : double.NaN, prelaunchGuardShip != null && prelaunchGuardShip == s,
                alive && s.vesselSpawning, landed ? ReadCalculatedGroundCore(s) : double.NaN, side));
        }
    }
}
