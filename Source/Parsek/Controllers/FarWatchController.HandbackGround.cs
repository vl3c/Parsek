using System;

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
        // The ship's height over the ground at the hand-over out (stock's ray from the vessel
        // transform, layer 15), NaN when no ray hit or the ship has no settle check.
        private double shipRestHeight = double.NaN;

        // The PRELAUNCH guard: the ship whose stock spawn flag the watch set, its value before,
        // whether the ship was PRELAUNCH at the watch start, and the re-arms after an unpack.
        private Vessel prelaunchGuardShip;
        private bool prelaunchGuardPrior;
        private bool shipPrelaunchAtStart;
        private int prelaunchGuardRearms;

        /// <summary>At the hand-over out, with the ship active and resting: its height over the ground.</summary>
        private void CaptureShipRestHeight()
        {
            shipRestHeight = double.NaN;
            if (ship == null || !ship.loaded)
                return;
            float h = ship.GetHeightFromTerrain(true);
            shipRestHeight = h >= 0f ? h : double.NaN;
            ParsekLog.Verbose(Tag, string.Format(ic,
                "ship rest height captured shipPid={0} heightFromTerrainM={1} packed={2} sit={3}",
                ship.persistentId, double.IsNaN(shipRestHeight) ? "nan" : shipRestHeight.ToString("F3", ic),
                ship.packed, ship.situation));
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
        /// </summary>
        private void PlaceShipForRelease()
        {
            Vessel s = ship;
            bool alive = IsVesselAliveCore(s);
            bool landed = alive && s.Landed;
            bool splashed = alive && s.Splashed;
            bool packed = alive && s.loaded && s.packed;
            double before = double.NaN;
            if (packed && landed && !splashed)
            {
                float h = s.GetHeightFromTerrain(true);
                before = h >= 0f ? h : double.NaN;
            }
            FarWatchGroundPlacementDecision d = FarWatchHandbackGround.DecidePlacement(alive, landed, splashed, packed,
                shipRestHeight, before);
            double altBefore = alive ? s.altitude : double.NaN;
            double after = before;
            if (d.Kind == FarWatchGroundPlacement.Placed)
            {
                try
                {
                    s.altitude += d.DeltaMeters;
                    s.SetPosition(s.mainBody.GetWorldSurfacePosition(s.latitude, s.longitude, s.altitude));
                    float h = s.GetHeightFromTerrain(true);
                    after = h >= 0f ? h : double.NaN;
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, "hand-back ground placement threw " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            ParsekLog.Info(Tag, FarWatchHandbackGround.FormatPlacementLine(d.Kind, alive ? s.persistentId : 0u,
                alive ? s.situation.ToString() : null, shipRestHeight, before, after, d.DeltaMeters,
                altBefore, alive ? s.altitude : double.NaN, prelaunchGuardShip != null && prelaunchGuardShip == s,
                alive && s.vesselSpawning));
        }
    }
}
