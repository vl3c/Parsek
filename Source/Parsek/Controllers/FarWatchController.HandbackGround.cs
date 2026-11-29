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

        // The PRELAUNCH guard: the ship whose stock spawn flag the hand-back set, and its value before.
        private Vessel prelaunchGuardShip;
        private bool prelaunchGuardPrior;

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
        /// At the hand-back's start, before the ship loads beside the drone: a PRELAUNCH ship gets
        /// stock's spawn flag, so no packed frame of the reload turns it LANDED (stock's
        /// <c>Vessel.updateSituation</c> leaves PRELAUNCH on a speed over 2.5 m/s only while the flag
        /// is off) and the first <c>GoOffRails</c> runs its ground check. That <c>GoOffRails</c>
        /// clears the flag.
        /// </summary>
        private void ArmPrelaunchGuard()
        {
            Vessel s = ship;
            if (s == null)
                return;
            bool prelaunch = s.situation == Vessel.Situations.PRELAUNCH;
            if (!FarWatchHandbackGround.ShouldArmPrelaunchGuard(prelaunch, s.Landed, s.Splashed, s.loaded, s.packed,
                    prelaunchGuardShip != null))
            {
                ParsekLog.Verbose(Tag, string.Format(ic,
                    "prelaunch guard not armed shipPid={0} sit={1} landed={2} splashed={3} loaded={4} packed={5} armed={6}",
                    s.persistentId, s.situation, s.Landed, s.Splashed, s.loaded, s.packed, prelaunchGuardShip != null));
                return;
            }
            prelaunchGuardShip = s;
            prelaunchGuardPrior = s.vesselSpawning;
            s.vesselSpawning = true;
            ParsekLog.Info(Tag, string.Format(ic,
                "prelaunch guard armed shipPid={0} loaded={1} packed={2} vesselSpawning {3} -> True",
                s.persistentId, s.loaded, s.packed, prelaunchGuardPrior));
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
