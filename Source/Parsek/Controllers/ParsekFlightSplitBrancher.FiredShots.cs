using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Shots of a mod's gun (Impact! by linuxgurugamer, KineticImpactorExperiment). The gun builds its
    // projectile from the part prefab and calls AddComponent<Vessel>() + Vessel.Initialize() on it, so
    // no decouple, undock or joint break is ever raised: onVesselCreate is the only signal. The shot is
    // recorded as a separation of the ship that fired it, in the shape a decoupled probe gets.
    internal sealed partial class ParsekFlightSplitBrancher
    {
        /// <summary>The module on Impact!'s projectiles, and on nothing else of the mod.</summary>
        internal const string ShotModuleName = "KineticImpactor";

        /// <summary>Which recorder takes a shot, by who records the ship that fired it.</summary>
        internal enum FiredShotRoute
        {
            /// <summary>Nothing records or watches the ship.</summary>
            None,
            /// <summary>The live recording: the crash coalescer.</summary>
            Live,
            /// <summary>A background member of the active tree: its separation window.</summary>
            Background,
            /// <summary>The post-switch watch, whose recording the shot starts.</summary>
            Watch,
        }

        private struct FiredShot
        {
            internal Vessel shot;
            internal Vessel ship;
        }

        private readonly List<FiredShot> firedShots = new List<FiredShot>();

        internal static bool IsShotPart(Part part)
        {
            if (part == null || part.Modules == null) return false;
            for (int i = 0; i < part.Modules.Count; i++)
                if (part.Modules[i] != null && part.Modules[i].moduleName == ShotModuleName) return true;
            return false;
        }

        /// <summary>
        /// Pure: the live recorder first, because a ship it has just handed over is in the background
        /// map only after the flush that follows.
        /// </summary>
        internal static FiredShotRoute RouteFiredShot(
            uint shipPid, uint liveRecordedPid, IReadOnlyDictionary<uint, string> backgroundMap, uint watchedPid)
        {
            if (shipPid == 0u) return FiredShotRoute.None;
            if (shipPid == liveRecordedPid) return FiredShotRoute.Live;
            if (backgroundMap != null && backgroundMap.ContainsKey(shipPid)) return FiredShotRoute.Background;
            return shipPid == watchedPid ? FiredShotRoute.Watch : FiredShotRoute.None;
        }

        /// <summary>
        /// onVesselCreate. The gun names and turns its shot only after this event, and the shot's part
        /// has not started, so the shot is only noted here. Its part still hangs on the ship's root
        /// part (stock ProtoPartSnapshot.Load sets that parent; the gun clears it after Initialize).
        /// </summary>
        internal void OnVesselCreate(Vessel created)
        {
            Part root = created != null ? created.rootPart : null;
            if (root == null || !IsShotPart(root)) return;
            Vessel ship = root.parent != null ? root.parent.vessel : null;
            if (ship == null || ship == created)
            {
                ParsekLog.Warn("Flight",
                    $"Gun shot not recorded: the ship that fired it is unknown (shotPid={created.persistentId})");
                return;
            }
            firedShots.Add(new FiredShot { shot = created, ship = ship });
            ParsekLog.Verbose("Flight",
                $"Gun shot noted: shotPid={created.persistentId} shipPid={ship.persistentId} part='{root.partInfo?.name}'");
        }

        /// <summary>
        /// Records the noted shots: each frame, and before the focus or the recording changes, because
        /// the gun moves the focus to its shot as soon as the shot's part has started.
        /// <paramref name="parentRecorderHint"/>: the stopped recorder a dock took off the host.
        /// </summary>
        internal void RecordFiredShots(string reason, FlightRecorder parentRecorderHint = null)
        {
            if (firedShots.Count == 0) return;
            if (ParsekFlight.restoringActiveTree)
            {
                ParsekLog.VerboseRateLimited("Flight", "fired-shots-wait-restore",
                    $"Gun shots wait for the tree restore: count={firedShots.Count}");
                return;
            }
            var shots = new List<FiredShot>(firedShots);
            firedShots.Clear();
            for (int i = 0; i < shots.Count; i++)
                RecordFiredShot(shots[i].ship, shots[i].shot, reason, parentRecorderHint);
        }

        private void RecordFiredShot(Vessel ship, Vessel shot, string reason, FlightRecorder parentRecorderHint)
        {
            if (ship == null || shot == null)
            {
                ParsekLog.Info("Flight",
                    $"Gun shot not recorded: {(shot == null ? "the shot" : "the ship")} is gone ({reason})");
                return;
            }

            FlightRecorder live = host.recorder ?? host.pendingSplitRecorder ?? parentRecorderHint;
            FiredShotRoute route = RouteFiredShot(
                ship.persistentId,
                live != null && host.activeTree != null && host.crashCoalescer != null ? live.RecordingVesselId : 0u,
                host.backgroundRecorder != null ? host.activeTree?.BackgroundMap : null,
                host.postSwitchAutoRecord != null ? host.postSwitchAutoRecord.VesselPid : 0u);
            double ut = Planetarium.GetUniversalTime();
            ParsekLog.Info("Flight",
                $"Gun shot: shotPid={shot.persistentId} name='{shot.vesselName}' shipPid={ship.persistentId} " +
                $"route={route} ut={ut.ToString("F2", CultureInfo.InvariantCulture)} ({reason})");
            if (route == FiredShotRoute.None) return;

            host.decoupleOriginByNewPid[shot.persistentId] = ship.persistentId;
            bool ownBranch = ParsekFlight.ShouldRecordAsOwnBranch(shot);
            switch (route)
            {
                case FiredShotRoute.Live:
                    // The deferred scan of a joint break still in flight would take the shot for a
                    // piece of ITS break and feed it a second time.
                    host.preBreakVesselPids?.Add(shot.persistentId);
                    live.AppendStructuralEventSnapshot(ut, new List<Vessel>(1) { ship }, "GunShot");
                    host.FeedSplitChildToCoalescer(shot.persistentId, ownBranch, ut, ut, live,
                        ParsekFlight.DeferredSplitCheckTrigger.DecoupleCreatedVessel);
                    break;
                case FiredShotRoute.Background:
                    host.backgroundRecorder.OnMemberFiredShot(ship, shot, ownBranch, ut);
                    break;
                case FiredShotRoute.Watch:
                    host.PostSwitchAutoRecorder.TryCapturePostSwitchStructuralSplit(
                        ship, shot, "DECOUPLE", "gun shot");
                    break;
            }
        }
    }
}
