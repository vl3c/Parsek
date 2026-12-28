using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The gun of Impact! (todo IMPACT-GUN-SHOTS), fired twice by a recorded ship: the first shot takes
    /// the focus, so the ship is a background member when it fires the second. Each shot gets a
    /// recording of its own, and neither offers a Re-Fly. Skips without the mod.
    /// </summary>
    public sealed partial class RouteDockCaptureInGameTest
    {
        private const string ImpactCategory = "ImpactParts";
        private const string GunPart = "ImpactExperiment";
        private const string GunModule = "KineticImpactorExperiment";
        private const string BulletPart = "ImpactProbe";
        private const string GunShotLine = "Gun shot: shotPid=";
        // The mod's default is 5 m/s. Faster, its recoil might tear the gun off the small rig.
        private const string GunSpeed = "20";
        private const float GunTimeoutSeconds = 15f;

        [InGameTest(Category = ImpactCategory, Scene = GameScenes.FLIGHT,
            RestoreBatchFlightBaselineAfterExecution = true,
            Description = "Two shots of Impact!'s gun, the second after the focus came back, each get their own recording and no Re-Fly")]
        public IEnumerator EachShotOfTheGunIsRecorded()
        {
            Part bullet = PrefabPart(BulletPart);
            if (PrefabPart(GunPart) == null || bullet == null) InGameAssert.Skip("Impact! is not installed");
            var ctx = new CellContext("impact-gun");
            IEnumerator pre = ctx.Begin(needsCargo: false);
            while (pre.MoveNext()) yield return pre.Current;
            // The lane switches it off, a player cannot: without it nothing samples a shot in focus.
            ParsekSettings settings = ParsekSettings.Current;
            InGameAssert.IsNotNull(settings, "the Parsek settings are there");
            bool watchAfterSwitch = settings.autoRecordOnFirstModificationAfterSwitch;
            try
            {
                Vessel rig = null;
                // The gun reads its projectile by title, which the editor writes on the part.
                IEnumerator spawn = ctx.SpawnTwoPartRig(GunPart, "guns", VesselType.Probe, 40.0, v => rig = v,
                    (module, name) =>
                    {
                        if (name != GunModule) return;
                        module.SetValue("selectedImpactor", bullet.partInfo.title, true);
                        module.SetValue("impactorVelocity", GunSpeed, true);
                    });
                while (spawn.MoveNext()) yield return spawn.Current;
                Part core = rig.rootPart;
                List<Part> guns = HeadsOf(rig, GunPart);
                InGameAssert.AreEqual(2, guns.Count, "the rig has its two guns");
                AimAway(rig, guns[0], ctx.ActiveVessel);
                ctx.CoupleToTransport(core);

                IEnumerator rec = ctx.StartRecordingAndWait();
                while (rec.MoveNext()) yield return rec.Current;
                IEnumerator pause = Wait(1f);
                while (pause.MoveNext()) yield return pause.Current;
                string shipRecording = ctx.Tree.ActiveRecordingId;
                int rewindPoints = RewindPointCount();

                for (int i = 0; i < guns.Count; i++)
                {
                    settings.autoRecordOnFirstModificationAfterSwitch = true;
                    ParsekFlightSplitBrancher.FiredShotRoute route = i == 0
                        ? ParsekFlightSplitBrancher.FiredShotRoute.Live
                        : ParsekFlightSplitBrancher.FiredShotRoute.Background;
                    string what = "shot " + (i + 1).ToString(IC);
                    int mark = ctx.CapturedCount;
                    guns[i].Modules.GetModule(GunModule).Events["GUILaunchImpactor"].Invoke();
                    IEnumerator focus = WaitUntil(() => FlightGlobals.ActiveVessel != null
                        && FlightGlobals.ActiveVessel != ctx.ActiveVessel, GunTimeoutSeconds, what + " takes the focus");
                    while (focus.MoveNext()) yield return focus.Current;
                    Vessel shot = FlightGlobals.ActiveVessel;
                    InGameAssert.IsTrue(shot != ctx.ActiveVessel && ParsekFlightSplitBrancher.IsShotPart(shot.rootPart),
                        what + " was not fired");
                    ctx.Adopt(shot);
                    uint shotPid = shot.persistentId;
                    InGameAssert.IsTrue(ctx.FindFrom(mark, l => l.Contains(GunShotLine + shotPid.ToString(IC))
                        && l.Contains(" route=" + route + " ")), what + " goes the way of " + route);

                    Recording own = null;
                    IEnumerator recorded = WaitUntil(() =>
                    {
                        own = ctx.Tree.Recordings.Values.FirstOrDefault(r => r.VesselPersistentId == shotPid);
                        return own != null;
                    }, GunTimeoutSeconds, what + " is recorded");
                    while (recorded.MoveNext()) yield return recorded.Current;
                    InGameAssert.IsNotNull(own, what + " has a recording of its own");
                    AssertShotRecording(ctx.Tree, own, shipRecording, what);

                    IEnumerator sampled = WaitUntil(() => own.Points.Count >= 2, GunTimeoutSeconds, what + " is sampled");
                    while (sampled.MoveNext()) yield return sampled.Current;
                    InGameAssert.IsTrue(own.Points.Count >= 2, what + " is sampled on its way, points="
                        + own.Points.Count.ToString(IC));
                    InGameAssert.AreEqual(rewindPoints, RewindPointCount(), what + " offers no Re-Fly");
                    ParsekLog.Info("TestRunner", "ImpactParts " + what + ": route=" + route + " name='" + own.VesselName
                        + "' points=" + own.Points.Count.ToString(IC) + " gunShipStillWhole=" + (core.vessel == ctx.ActiveVessel));

                    // The rig ship flies with RCS and SAS on, and thrusters that steady it are a first change,
                    // which would take the ship up live again before the second shot. Unwatched, it stays
                    // in the background.
                    settings.autoRecordOnFirstModificationAfterSwitch = false;
                    // The mod brings the focus back itself, but only after the shot has hit something.
                    FlightGlobals.ForceSetActiveVessel(ctx.ActiveVessel);
                    pause = Wait(1f);
                    while (pause.MoveNext()) yield return pause.Current;
                    InGameAssert.IsTrue(FlightGlobals.ActiveVessel == ctx.ActiveVessel, "the focus is back on the ship");
                    InGameAssert.IsTrue(guns.All(g => g != null && g.vessel == ctx.ActiveVessel), "the ship keeps its guns");
                    InGameAssert.IsTrue(!ctx.Flight.IsRecording
                        && ctx.Tree.BackgroundMap.ContainsKey(ctx.ActiveVessel.persistentId),
                        "the ship is recorded in the background after " + what);
                }
            }
            finally
            {
                if (ctx.ActiveVessel != null && FlightGlobals.ActiveVessel != ctx.ActiveVessel)
                    FlightGlobals.ForceSetActiveVessel(ctx.ActiveVessel);
                settings.autoRecordOnFirstModificationAfterSwitch = watchAfterSwitch;
                ctx.Flight?.PostSwitchAutoRecorder.DisarmPostSwitchAutoRecord("ImpactParts cleanup");
                ctx.Teardown();
            }
        }

        private static int RewindPointCount() => ParsekScenario.Instance?.RewindPoints?.Count ?? 0;

        private static void AssertShotRecording(RecordingTree tree, Recording own, string shipRecording, string what)
        {
            InGameAssert.IsFalse(own.IsDebris, what + " is no debris");
            ConfigNode snapshot = own.GhostVisualSnapshot ?? own.VesselSnapshot;
            InGameAssert.IsTrue(snapshot != null && snapshot.GetNodes("PART").Length == 1
                && snapshot.GetNode("PART").GetValue("name") == BulletPart, what + " has a picture of its one part");
            BranchPoint split = tree.BranchPoints.FirstOrDefault(b => b.Id == own.ParentBranchPointId);
            InGameAssert.IsNotNull(split, what + " hangs on a split");
            InGameAssert.IsTrue(split.ParentRecordingIds.Contains(shipRecording), what + " came off the ship that fired");
        }

        /// <summary>Turns the rig so that its guns shoot away from the ship.</summary>
        private static void AimAway(Vessel rig, Part gun, Vessel ship)
        {
            Transform muzzle = gun.FindModelTransform("launchTransform") ?? gun.transform;
            Transform core = rig.rootPart.transform;
            Vector3 away = core.position - ship.rootPart.transform.position;
            rig.SetRotation(Quaternion.FromToRotation(muzzle.forward, away) * core.rotation);
            Physics.SyncTransforms();
        }

        private sealed partial class CellContext
        {
            /// <summary>A vessel the cell made some other way, for the teardown to remove.</summary>
            internal void Adopt(Vessel vessel) => spawnedVessels.Add(vessel);
        }
    }
}
