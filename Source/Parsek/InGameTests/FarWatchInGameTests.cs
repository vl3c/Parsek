using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using CommNet;
using HarmonyLib;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The <c>FarWatch</c> in-game category (docs/dev/design-far-watch.md 17.3): the camera
    /// drone's live contract in a real FLIGHT scene. Every test starts its own far watch through
    /// <see cref="FarWatchController.TryStart"/> on a ghost the scene offers and ends it again
    /// through <see cref="FarWatchController.RequestEnd"/> (the finally block ends a watch a
    /// failed assert left, and the runner's between-run reset is the last net). A hold watch
    /// (the drone beside the ship) needs any live ghost; a follow watch needs a ghost past the
    /// 150 km hand-back distance or at another body, or it hands straight back.
    /// </summary>
    public class FarWatchInGameTests
    {
        private const string Category = "FarWatch";
        private const int HoldTicks = 600;

        // ------------------------------------------------------------------ focus

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A hold far watch builds the drone beside the ship, gives it focus (ship and drone packed, camera on the drone) and gives focus back (drone gone, ship active, camera on the ship)")]
        public IEnumerator DroneTakesFocusAndGivesItBack()
        {
            FarWatchInGameFixture fx = FarWatchInGameFixture.RequireScene();
            int idx = fx.FindAnyGhost();
            if (idx < 0)
                InGameAssert.Skip("needs a live ghost (any committed recording with a ghost slot)");
            try
            {
                yield return fx.Start(idx, follow: false);
                yield return fx.WaitFollowing();
                Vessel drone = FarWatchInGameFixture.FindDrone();
                AssertDroneHasFocus(fx, drone);
                uint dronePid = drone.persistentId;
                yield return fx.Stop();
                AssertShipHasFocusBack(fx, dronePid);
                ParsekLog.Info(FarWatchInGameFixture.Tag,
                    "DroneTakesFocusAndGivesItBack ok shipPid=" + fx.Ship.persistentId + " dronePid=" + dronePid);
            }
            finally
            {
                fx.EndNow("focus");
            }
        }

        private static void AssertDroneHasFocus(FarWatchInGameFixture fx, Vessel drone)
        {
            InGameAssert.IsNotNull(drone, "no drone vessel in FlightGlobals.Vessels while Following");
            InGameAssert.IsTrue(FlightGlobals.ActiveVessel == drone,
                "the drone must be the active vessel while Following; active=" + FarWatchInGameFixture.Describe(FlightGlobals.ActiveVessel));
            InGameAssert.AreEqual(fx.Ship.persistentId, CameraDroneIdentity.ShipPid, "the identity must name the ship");
            InGameAssert.IsTrue(drone.packed, "the drone must be packed: " + FarWatchInGameFixture.Describe(drone));
            InGameAssert.IsTrue(fx.Ship.packed, "the ship must be packed: " + FarWatchInGameFixture.Describe(fx.Ship));
            InGameAssert.IsNotNull(FlightCamera.fetch, "FlightCamera.fetch is null while Following");
            Vessel camVessel = FarWatchInGameFixture.CameraVessel();
            InGameAssert.IsTrue(camVessel == drone,
                "a hold watch's camera targets the drone; it targets " + FarWatchInGameFixture.Describe(camVessel));
        }

        private static void AssertShipHasFocusBack(FarWatchInGameFixture fx, uint dronePid)
        {
            InGameAssert.IsTrue(FlightGlobals.ActiveVessel == fx.Ship,
                "the ship must be active after the hand-back; active=" + FarWatchInGameFixture.Describe(FlightGlobals.ActiveVessel));
            InGameAssert.IsFalse(CameraDroneIdentity.Exists, "the drone identity must be cleared at Idle");
            InGameAssert.AreEqual(0, FarWatchInGameFixture.CountVesselsWithPid(dronePid),
                "the destroyed drone must leave no vessel in FlightGlobals.Vessels");
            InGameAssert.IsNotNull(FlightCamera.fetch, "FlightCamera.fetch is null after the hand-back");
            Vessel camVessel = FarWatchInGameFixture.CameraVessel();
            InGameAssert.IsTrue(camVessel == fx.Ship,
                "the camera must be back on the ship; it targets " + FarWatchInGameFixture.Describe(camVessel));
        }

        // ------------------------------------------------------------------ hold

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "For 600 physics ticks of a hold far watch the drone, the ship and every other loaded vessel stay packed")]
        public IEnumerator DroneHoldStaysOn()
        {
            FarWatchInGameFixture fx = FarWatchInGameFixture.RequireScene();
            int idx = fx.FindAnyGhost();
            if (idx < 0)
                InGameAssert.Skip("needs a live ghost (any committed recording with a ghost slot)");
            try
            {
                yield return fx.Start(idx, follow: false);
                yield return fx.WaitFollowing();
                Vessel drone = FarWatchInGameFixture.FindDrone();
                InGameAssert.IsNotNull(drone, "no drone vessel while Following");
                int othersSeen = 0;
                for (int tick = 0; tick < HoldTicks; tick++)
                {
                    yield return new WaitForFixedUpdate();
                    InGameAssert.AreEqual(FarWatchState.Following, fx.Watch.State, "the hold watch left Following at tick " + tick);
                    othersSeen = Math.Max(othersSeen, AssertEveryLoadedVesselPacked(tick));
                }
                ParsekLog.Info(FarWatchInGameFixture.Tag, string.Format(FarWatchInGameFixture.ic,
                    "DroneHoldStaysOn ok ticks={0} otherLoadedVessels={1}", HoldTicks, othersSeen));
                yield return fx.Stop();
            }
            finally
            {
                fx.EndNow("hold");
            }
        }

        /// <summary>Fails on any loaded vessel that is not packed; returns how many loaded vessels are neither ship nor drone.</summary>
        private static int AssertEveryLoadedVesselPacked(int tick)
        {
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            int others = 0;
            uint shipPid = CameraDroneIdentity.ShipPid;
            for (int i = 0; loaded != null && i < loaded.Count; i++)
            {
                Vessel v = loaded[i];
                if (v == null)
                    continue;
                if (!v.packed)
                    InGameAssert.Fail("tick " + tick + ": a loaded vessel is unpacked during the hold: " + FarWatchInGameFixture.Describe(v));
                if (!CameraDrone.Is(v) && v.persistentId != shipPid)
                    others++;
            }
            return others;
        }

        // ------------------------------------------------------------------ presence

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "The drone has no presence: refused as a target, Debris with no CommNet node, discovery None, no map ghost pid, no enabled collider or renderer, no raycast hit, and no orbit line in map view")]
        public IEnumerator DroneHasNoPresence()
        {
            FarWatchInGameFixture fx = FarWatchInGameFixture.RequireScene();
            int idx = fx.FindAnyGhost();
            if (idx < 0)
                InGameAssert.Skip("needs a live ghost (any committed recording with a ghost slot)");
            bool mapWasOn = MapView.MapIsEnabled;
            try
            {
                yield return fx.Start(idx, follow: false);
                // Same frame as the build: the ship is still active, so a target set here is the
                // ship's target, which is what a player's click would set.
                AssertTargetRefused(FarWatchInGameFixture.FindDrone());
                yield return fx.WaitFollowing();
                Vessel drone = FarWatchInGameFixture.FindDrone();
                InGameAssert.IsNotNull(drone, "no drone vessel while Following");
                AssertNoPresenceFlags(drone);
                AssertNoColliderOrRaycastHit(drone);
                if (!mapWasOn)
                    MapView.EnterMapView();
                for (int f = 0; f < 30; f++)
                    yield return null;
                AssertNoOrbitLine(drone);
                AssertNotCountedOnTheFilterButtons();
                if (!mapWasOn)
                    MapView.ExitMapView();
                yield return fx.Stop();
            }
            finally
            {
                if (!mapWasOn && MapView.MapIsEnabled)
                    MapView.ExitMapView();
                fx.EndNow("presence");
            }
        }

        private static void AssertTargetRefused(Vessel drone)
        {
            InGameAssert.IsNotNull(drone, "no drone vessel right after TryStart");
            FlightGlobals fg = FlightGlobals.fetch;
            InGameAssert.IsNotNull(fg, "FlightGlobals.fetch is null");
            ITargetable before = fg.VesselTarget;
            fg.SetVesselTarget(drone, true);
            bool targeted = fg.VesselTarget is Vessel tv && tv == drone;
            if (targeted)
                fg.SetVesselTarget(before, true);
            InGameAssert.IsFalse(targeted, "SetVesselTarget(drone) must be refused (6.2)");
        }

        private static void AssertNoPresenceFlags(Vessel drone)
        {
            InGameAssert.AreEqual(VesselType.Debris, drone.vesselType, "the drone must stay Debris");
            InGameAssert.IsTrue(drone.connection == null, "the drone must carry no CommNet node (connection)");
            InGameAssert.IsNotNull(drone.DiscoveryInfo, "the drone has no DiscoveryInfo");
            InGameAssert.AreEqual(DiscoveryLevels.None, drone.DiscoveryInfo.Level,
                "discovery None hides the icon, label and Tracking Station row");
            InGameAssert.IsFalse(GhostMapPresence.ghostMapVesselPids.Contains(drone.persistentId),
                "the drone must never be a map ghost (6.6)");
            InGameAssert.IsTrue(drone.patchedConicSolver == null, "the drone's patched-conic solver must be detached (6.3)");
        }

        private static void AssertNoColliderOrRaycastHit(Vessel drone)
        {
            int colliders = 0, renderers = 0;
            for (int i = 0; drone.parts != null && i < drone.parts.Count; i++)
            {
                Part p = drone.parts[i];
                if (p == null) continue;
                foreach (Collider c in p.GetComponentsInChildren<Collider>(true))
                    if (c != null && c.enabled) colliders++;
                foreach (Renderer r in p.GetComponentsInChildren<Renderer>(true))
                    if (r != null && r.enabled) renderers++;
            }
            InGameAssert.AreEqual(0, colliders, "the drone must have no enabled collider");
            InGameAssert.AreEqual(0, renderers, "the drone must have no enabled renderer");
            Vector3 at = drone.transform.position;
            Vector3 up = (drone.transform.position - drone.mainBody.transform.position).normalized;
            RaycastHit[] hits = Physics.RaycastAll(at + up * 50f, -up, 100f, ~0, QueryTriggerInteraction.Collide);
            for (int h = 0; h < hits.Length; h++)
            {
                Part hitPart = hits[h].collider != null ? hits[h].collider.GetComponentInParent<Part>() : null;
                InGameAssert.IsFalse(hitPart != null && hitPart.vessel == drone,
                    "a raycast through the drone hit its part " + (hitPart != null ? hitPart.partInfo?.name : "?"));
            }
            ParsekLog.Info(FarWatchInGameFixture.Tag, string.Format(FarWatchInGameFixture.ic,
                "DroneHasNoPresence colliders={0} renderers={1} raycastHits={2} pid={3}",
                colliders, renderers, hits.Length, drone.persistentId));
        }

        private static void AssertNoOrbitLine(Vessel drone)
        {
            InGameAssert.IsTrue(MapView.MapIsEnabled, "map view did not open");
            OrbitRenderer or = drone.orbitRenderer;
            bool drawn = or != null && or.enabled && or.drawMode != OrbitRendererBase.DrawMode.OFF && or.isActive;
            ParsekLog.Info(FarWatchInGameFixture.Tag, string.Format(FarWatchInGameFixture.ic,
                "DroneHasNoPresence map orbitRenderer={0} enabled={1} drawMode={2} drawIcons={3} lineActive={4}",
                or != null, or != null && or.enabled, or != null ? or.drawMode.ToString() : "-",
                or != null ? or.drawIcons.ToString() : "-", or != null && or.isActive));
            InGameAssert.IsFalse(drawn, "the map draws an orbit line for the drone (12.1)");
        }

        // Stock counts every vessel it knows nothing about as an unknown object, the drone too.
        private static void AssertNotCountedOnTheFilterButtons()
        {
            MapViewFiltering filtering = MapViewFiltering.Instance;
            InGameAssert.IsTrue(filtering != null && filtering.showObjectCounts, "the map's filter buttons show no counts");
            int shown = -1, unknown = 0;
            for (int i = 0; i < filtering.FilterButtons.Length; i++)
                if (filtering.FilterButtons[i].filterValue == MapViewFiltering.VesselTypeFilter.Unknown)
                    shown = filtering.FilterButtons[i].typeCount;
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (!CameraDroneIdentity.IsDrone(v.persistentId, v.id)
                    && (!v.DiscoveryInfo.HaveKnowledgeAbout(DiscoveryLevels.Appearance) || v.vesselType == VesselType.Unknown))
                    unknown++;
            }
            ParsekLog.Info(FarWatchInGameFixture.Tag, string.Format(FarWatchInGameFixture.ic,
                "DroneHasNoPresence filter buttons unknownShown={0} unknownShips={1}", shown, unknown));
            InGameAssert.AreEqual(unknown, shown, "the unknown objects' filter button counts the drone");
        }

        // ------------------------------------------------------------------ saves

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Game.Updated() while the drone holds focus, in the frame of the hand-over out and in the first frame after the hand-back: the flight state carries no drone and its active index names the ship")]
        public IEnumerator SaveDuringDroneStripsIt()
        {
            FarWatchInGameFixture fx = FarWatchInGameFixture.RequireScene();
            int idx = fx.FindAnyGhost();
            if (idx < 0)
                InGameAssert.Skip("needs a live ghost (any committed recording with a ghost slot)");
            if (HighLogic.CurrentGame == null)
                InGameAssert.Skip("needs HighLogic.CurrentGame");
            try
            {
                yield return fx.Start(idx, follow: false);
                uint dronePid = CameraDroneIdentity.DronePid;
                Guid droneGuid = CameraDroneIdentity.DroneGuid;
                yield return WaitForState(fx, FarWatchState.HandoverOut);
                AssertFlightStateStripped("hand-over-out-frame", dronePid, droneGuid, fx.Ship.persistentId);
                yield return fx.WaitFollowing();
                AssertFlightStateStripped("following", dronePid, droneGuid, fx.Ship.persistentId);
                fx.Watch.RequestEnd(FarWatchEndReason.TestRunnerReset);
                yield return WaitForState(fx, FarWatchState.Teardown);
                AssertFlightStateStripped("hand-back-frame", dronePid, droneGuid, fx.Ship.persistentId);
                yield return fx.WaitIdle();
            }
            finally
            {
                fx.EndNow("save");
            }
        }

        private static IEnumerator WaitForState(FarWatchInGameFixture fx, FarWatchState want)
        {
            float deadline = Time.realtimeSinceStartup + FarWatchInGameFixture.StopTimeoutSeconds;
            while (fx.Watch.State != want)
            {
                if (!fx.Watch.IsRunning)
                    InGameAssert.Fail("the far watch ended before " + want + " reason=" + fx.Watch.LastEndReason);
                if (Time.realtimeSinceStartup > deadline)
                    InGameAssert.Fail("the far watch never reached " + want + " state=" + fx.Watch.State);
                yield return null;
            }
        }

        private static void AssertFlightStateStripped(string moment, uint dronePid, Guid droneGuid, uint shipPid)
        {
            bool ready = FlightGlobals.ready;
            Game g = HighLogic.CurrentGame.Updated();
            FlightState fs = g != null ? g.flightState : null;
            InGameAssert.IsNotNull(fs, moment + ": Game.Updated() returned no flight state");
            int drones = 0;
            for (int i = 0; i < fs.protoVessels.Count; i++)
            {
                ProtoVessel pv = fs.protoVessels[i];
                if (pv != null && (pv.persistentId == dronePid || pv.vesselID == droneGuid))
                    drones++;
            }
            int idx = fs.activeVesselIdx;
            uint activePid = idx >= 0 && idx < fs.protoVessels.Count && fs.protoVessels[idx] != null
                ? fs.protoVessels[idx].persistentId : 0u;
            ParsekLog.Info(FarWatchInGameFixture.Tag, string.Format(FarWatchInGameFixture.ic,
                "SaveDuringDroneStripsIt moment={0} flightGlobalsReady={1} vessels={2} drones={3} activeVesselIdx={4} activePid={5} shipPid={6}",
                moment, ready, fs.protoVessels.Count, drones, idx, activePid, shipPid));
            InGameAssert.AreEqual(0, drones, moment + ": the saved flight state still carries the drone");
            InGameAssert.AreEqual(shipPid, activePid, moment + ": the saved active vessel index must name the ship");
        }

        // ------------------------------------------------------------------ fences

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Every one of the 24 contract patch points and the 2 milestone fences resolves and carries Parsek's prefix")]
        public void ContractFencesResolve()
        {
            var missing = new List<string>();
            int patched = 0;
            foreach (string typeName in FarWatchFencePolicy.PolledParameterTypeNames)
            {
                Type t = AccessTools.TypeByName(typeName);
                MethodBase m = t != null ? AccessTools.DeclaredMethod(t, "OnUpdate", Type.EmptyTypes) : null;
                CheckFence(m, typeName + ".OnUpdate", "FarWatchPolledParameterFencePatch", missing, ref patched);
            }
            int contractPoints = patched;
            foreach (FenceTarget f in OtherFenceTargets())
                CheckFence(AccessTools.DeclaredMethod(f.Type, f.Method, f.Args), f.Type.Name + "." + f.Method, f.PatchClass,
                    missing, ref patched);
            ParsekLog.Info(FarWatchInGameFixture.Tag, string.Format(FarWatchInGameFixture.ic,
                "ContractFencesResolve patched={0}/{1} polls={2} resolvedPollCount={3} resolvedOtherCount={4} missing=[{5}]",
                patched, FarWatchFencePolicy.ContractPatchPointCount + FarWatchFencePolicy.MilestonePatchPointCount,
                contractPoints, FarWatchFencePolicy.ResolvedPollCount, FarWatchFencePolicy.ResolvedOtherCount,
                string.Join(",", missing.ToArray())));
            InGameAssert.AreEqual(0, missing.Count, "fence points not resolved or not patched: " + string.Join(", ", missing.ToArray()));
            InGameAssert.AreEqual(FarWatchFencePolicy.ContractPatchPointCount + FarWatchFencePolicy.MilestonePatchPointCount,
                patched, "patched fence point count");
            InGameAssert.AreEqual(FarWatchFencePolicy.PolledParameterTypeNames.Length, FarWatchFencePolicy.ResolvedPollCount,
                "the polled-class patch resolved fewer targets at load than the policy lists");
        }

        private struct FenceTarget
        {
            internal Type Type;
            internal string Method;
            internal Type[] Args;
            internal string PatchClass;
        }

        // Read independently of the patch classes' TargetMethod, so a renamed stock member reds here.
        private static List<FenceTarget> OtherFenceTargets()
        {
            Type soi = typeof(GameEvents.HostedFromToAction<Vessel, CelestialBody>);
            Type sit = typeof(GameEvents.HostedFromToAction<Vessel, Vessel.Situations>);
            return new List<FenceTarget>
            {
                new FenceTarget { Type = typeof(Contracts.Parameters.ReachDestination), Method = "OnVesselSOIChange", Args = new[] { soi }, PatchClass = "FarWatchReachDestinationFencePatch" },
                new FenceTarget { Type = typeof(Contracts.Parameters.ReachSituation), Method = "OnVesselSituationChange", Args = new[] { sit }, PatchClass = "FarWatchReachSituationFencePatch" },
                new FenceTarget { Type = typeof(Contracts.Parameters.ReachFlightEnvelope), Method = "OnVesselChange", Args = new[] { typeof(Vessel) }, PatchClass = "FarWatchReachFlightEnvelopeFencePatch" },
                new FenceTarget { Type = typeof(FinePrint.Contracts.Parameters.VesselDestinationParameter), Method = "CheckFlightLog", Args = new[] { typeof(Vessel) }, PatchClass = "FarWatchVesselDestinationFencePatch" },
                new FenceTarget { Type = typeof(FinePrint.Contracts.Parameters.SurveyWaypointParameter), Method = "CheckExperimentResults", Args = new[] { typeof(ScienceData) }, PatchClass = "FarWatchSurveyExperimentFencePatch" },
                new FenceTarget { Type = typeof(Contracts.ContractSystem), Method = "ResetContracts", Args = Type.EmptyTypes, PatchClass = "FarWatchResetContractsFencePatch" },
                new FenceTarget { Type = typeof(KSPAchievements.Rendezvous), Method = "OnVesselLoaded", Args = new[] { typeof(Vessel) }, PatchClass = "FarWatchRendezvousFencePatch" },
                new FenceTarget { Type = typeof(KSPAchievements.CelestialBodyReturn), Method = "OnVesselSituationChange", Args = new[] { sit }, PatchClass = "FarWatchCelestialBodyReturnFencePatch" },
            };
        }

        private static void CheckFence(MethodBase m, string site, string patchClass, List<string> missing, ref int patched)
        {
            if (m == null)
            {
                missing.Add(site + "(unresolved)");
                return;
            }
            HarmonyLib.Patches info = Harmony.GetPatchInfo(m);
            bool found = false;
            if (info != null)
                foreach (HarmonyLib.Patch p in info.Prefixes)
                    if (p.owner == "com.parsek.mod" && p.PatchMethod != null && p.PatchMethod.DeclaringType != null
                        && p.PatchMethod.DeclaringType.Name == patchClass)
                        found = true;
            if (found)
                patched++;
            else
                missing.Add(site + "(no " + patchClass + " prefix)");
        }

        /// <summary>A parameter class no list names, as a mod's would be.</summary>
        private sealed class ModLikeBeltProbeParameter : Contracts.ContractParameter
        {
            internal void TryComplete() { SetComplete(); }
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "While the drone holds focus a parameter of a class off the stock allowlist (a mod's) cannot complete: SetComplete is refused, the state stays Incomplete and the belt logs the class")]
        public IEnumerator ModParameterCannotCompleteOnTheDrone()
        {
            FarWatchInGameFixture fx = FarWatchInGameFixture.RequireScene();
            int idx = fx.FindAnyGhost();
            if (idx < 0)
                InGameAssert.Skip("needs a live ghost (any committed recording with a ghost slot)");
            MethodBase target = AccessTools.DeclaredMethod(typeof(Contracts.ContractParameter), "SetComplete", Type.EmptyTypes);
            var missing = new List<string>();
            int patched = 0;
            CheckFence(target, "ContractParameter.SetComplete", "FarWatchParameterCompletionBeltPatch", missing, ref patched);
            InGameAssert.AreEqual(0, missing.Count, "the completion belt is not on SetComplete: " + string.Join(", ", missing.ToArray()));
            InGameAssert.IsTrue(FarWatchFencePolicy.CompletionBeltResolved, "the completion belt did not resolve at load");
            try
            {
                yield return fx.Start(idx, follow: false);
                yield return fx.WaitFollowing();
                InGameAssert.IsTrue(CameraDrone.IsActive(), "the drone must be the active vessel while Following");
                var probe = new ModLikeBeltProbeParameter();
                InGameAssert.AreEqual(Contracts.ParameterState.Incomplete, probe.State, "a new parameter starts Incomplete");
                probe.TryComplete();
                ParsekLog.Info(FarWatchInGameFixture.Tag,
                    "ModParameterCannotCompleteOnTheDrone class=" + probe.GetType().FullName + " stateAfter=" + probe.State
                    + " dronePid=" + CameraDroneIdentity.DronePid);
                InGameAssert.AreEqual(Contracts.ParameterState.Incomplete, probe.State,
                    "a mod-like parameter completed while the drone holds focus");
                yield return fx.Stop();
            }
            finally
            {
                fx.EndNow("completion-belt");
            }
        }

        // ------------------------------------------------------------------ camera

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "With the drone active and the camera on a far ghost, a skip-restore watch exit plus that ghost destroyed in the same frame and again later leaves FlightCamera alive on the active vessel, never under a ghost")]
        public IEnumerator CameraSurvivesGhostRetire()
        {
            FarWatchInGameFixture fx = FarWatchInGameFixture.RequireScene();
            int idx = fx.FindFarGhost(null);
            if (idx < 0)
                InGameAssert.Skip("needs a non-debris ghost past 200 km from the ship or at another body (a follow watch on a nearer one hands straight back)");
            var exceptions = new List<string>();
            Application.LogCallback onLog = (msg, stack, type) =>
            {
                if (type == LogType.Exception && ((msg ?? "") + (stack ?? "")).Contains("Camera"))
                    exceptions.Add(msg);
            };
            Application.logMessageReceived += onLog;
            try
            {
                yield return fx.Start(idx, follow: true);
                yield return fx.WaitFollowing();
                // A ghost not drawn yet keeps the camera on the bridge anchor beside it
                // (WatchModeController.HiddenGhostCamera): wait until the ghost is shown.
                int under;
                float shownBy = Time.realtimeSinceStartup + 10f;
                while (!(fx.CameraUnderAnyGhost(out under) && under == idx) && Time.realtimeSinceStartup < shownBy)
                    yield return null;
                InGameAssert.IsTrue(fx.CameraUnderAnyGhost(out under) && under == idx,
                    "the follow watch's camera must sit on the watched ghost #" + idx + " (under=" + under + ")");
                Vessel drone = FarWatchInGameFixture.FindDrone();
                InGameAssert.IsTrue(drone != null && FlightGlobals.ActiveVessel == drone, "the drone must be active");
                // One frame: the skip-restore exit and the ghost's retire.
                fx.Flight.ExitWatchMode(skipCameraRestore: true);
                fx.Flight.Engine.DestroyGhost(idx, reason: "far-watch in-game test retire");
                AssertCameraOnActiveVessel(fx, "same-frame");
                InGameAssert.IsTrue(FarWatchInGameFixture.CameraVessel() == drone, "same frame: the camera must be on the drone");
                for (int f = 0; f < 10; f++)
                {
                    yield return null;
                    if (f == 3)
                        fx.Flight.Engine.DestroyGhost(idx, reason: "far-watch in-game test retire later");
                    AssertCameraOnActiveVessel(fx, "frame+" + (f + 1));
                }
                yield return fx.WaitIdle();
                AssertCameraOnActiveVessel(fx, "idle");
                InGameAssert.AreEqual(0, exceptions.Count, "camera exceptions during the retire: " + string.Join(" | ", exceptions.ToArray()));
                ParsekLog.Info(FarWatchInGameFixture.Tag, "CameraSurvivesGhostRetire ok rec=#" + idx + " endReason=" + fx.Watch.LastEndReason);
            }
            finally
            {
                Application.logMessageReceived -= onLog;
                fx.EndNow("camera-retire");
            }
        }

        private static void AssertCameraOnActiveVessel(FarWatchInGameFixture fx, string moment)
        {
            FlightCamera cam = FlightCamera.fetch;
            InGameAssert.IsNotNull(cam, moment + ": FlightCamera.fetch is null (the NRE-storm class, 7.5)");
            InGameAssert.IsNotNull(cam.Target, moment + ": the flight camera has no target");
            int under;
            InGameAssert.IsFalse(fx.CameraUnderAnyGhost(out under), moment + ": the camera sits under ghost #" + under);
            Vessel camVessel = FarWatchInGameFixture.CameraVessel();
            InGameAssert.IsTrue(camVessel != null && camVessel == FlightGlobals.ActiveVessel,
                moment + ": the camera must target the active vessel; it targets " + FarWatchInGameFixture.Describe(camVessel)
                + " active=" + FarWatchInGameFixture.Describe(FlightGlobals.ActiveVessel));
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "During a hold far watch the camera parented under an unowned ghost is moved back onto the drone by the per-frame camera net")]
        public IEnumerator CameraNetMovesOffUnownedGhost()
        {
            FarWatchInGameFixture fx = FarWatchInGameFixture.RequireScene();
            int idx = FindGhostWithObject(fx);
            if (idx < 0)
                InGameAssert.Skip("needs a live ghost with a built ghost object");
            try
            {
                yield return fx.Start(idx, follow: false);
                yield return fx.WaitFollowing();
                GhostPlaybackState gs;
                if (!fx.Flight.Engine.ghostStates.TryGetValue(idx, out gs) || gs == null || gs.ghost == null)
                    InGameAssert.Skip("the ghost object went away before the camera could be parented under it");
                FlightCamera.fetch.SetTargetTransform(gs.ghost.transform);
                int under;
                InGameAssert.IsTrue(fx.CameraUnderAnyGhost(out under), "the camera did not take the ghost as its target");
                for (int f = 0; f < 3; f++)
                    yield return null;
                AssertCameraOnActiveVessel(fx, "after-net");
                InGameAssert.IsTrue(CameraDrone.Is(FarWatchInGameFixture.CameraVessel()), "the net must re-target the drone");
                ParsekLog.Info(FarWatchInGameFixture.Tag, "CameraNetMovesOffUnownedGhost ok rec=#" + idx);
                yield return fx.Stop();
            }
            finally
            {
                fx.EndNow("camera-net");
            }
        }

        private static int FindGhostWithObject(FarWatchInGameFixture fx)
        {
            foreach (KeyValuePair<int, GhostPlaybackState> kv in fx.Flight.Engine.ghostStates)
                if (kv.Value != null && kv.Value.ghost != null && kv.Key < RecordingStore.CommittedRecordings.Count)
                    return kv.Key;
            return -1;
        }

        // ------------------------------------------------------------------ warp

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Following a far ghost, the rate the player asks for is granted wherever the ghost is (owner ruling 2026-11-29), the mode stays HIGH and every loaded vessel stays packed")]
        public IEnumerator WarpFollowsGhost()
        {
            FarWatchInGameFixture fx = FarWatchInGameFixture.RequireScene();
            int idx = fx.FindFarGhost(null);
            if (idx < 0)
                InGameAssert.Skip("needs a non-debris ghost past 200 km from the ship or at another body");
            var lines = new List<string>();
            Action<string> prior = ParsekLog.TestObserverForTesting;
            ParsekLog.TestObserverForTesting = line => { lines.Add(line); prior?.Invoke(line); };
            try
            {
                yield return fx.Start(idx, follow: true);
                yield return fx.WaitFollowing();
                for (int t = 0; t < 10; t++)
                    yield return new WaitForFixedUpdate();
                fx.SkipIfFollowEndedByTheScene();
                if (!double.IsNaN(fx.Watch.ReturnUT))
                    InGameAssert.Skip("the ship has a return point, so the ceiling may hold the rate; needs a ship with none");
                yield return WarpOnRails(fx);
                InGameAssert.IsTrue(lines.Exists(l => l.Contains("[FarWatchWarp]")
                        && l.Contains("warp limit source=") && l.Contains("rule=" + FarWatchWarpLimits.AnyRateRule)),
                    "no any-rate warp-limit line (the patch did not answer for the drone)");
                ParsekLog.Info(FarWatchInGameFixture.Tag, string.Format(FarWatchInGameFixture.ic,
                    "WarpFollowsGhost ok rec=#{0} ghostBody={1} warpLimitCause={2}",
                    idx, fx.Watch.WatchedGhostBodyName ?? "(none)", fx.Watch.WarpLimitCause));
                TimeWarp.SetRate(0, true, false);
                yield return fx.Stop();
            }
            finally
            {
                ParsekLog.TestObserverForTesting = prior;
                fx.EndNow("warp");
            }
        }

        private static IEnumerator WarpOnRails(FarWatchInGameFixture fx)
        {
            TimeWarp tw = TimeWarp.fetch;
            InGameAssert.IsNotNull(tw, "TimeWarp.fetch is null");
            InGameAssert.AreEqual(TimeWarp.Modes.HIGH, tw.Mode, "the far watch must leave the player's HIGH mode");
            TimeWarp.SetRate(2, true, false);
            float maxRate = 1f;
            for (int t = 0; t < 50; t++)
            {
                yield return new WaitForFixedUpdate();
                fx.SkipIfFollowEndedByTheScene();
                AssertEveryLoadedVesselPacked(t);
                maxRate = Math.Max(maxRate, TimeWarp.CurrentRate);
            }
            ParsekLog.Info(FarWatchInGameFixture.Tag, string.Format(FarWatchInGameFixture.ic,
                "WarpFollowsGhost on-rails requested={0} maxRate={1} mode={2}", tw.warpRates[2], maxRate, tw.Mode));
            InGameAssert.IsGreaterThan(maxRate, tw.warpRates[2] - 0.5f, "the asked rail rate was not granted at the ghost");
            InGameAssert.AreEqual(TimeWarp.Modes.HIGH, tw.Mode, "stock's automatic LOW switch must be refused during the follow");
        }

        // ------------------------------------------------------------------ navball

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Following a far ghost, the drone sits within 500 m of the ghost and its orbital speed (the navball's) matches the ghost's own motion")]
        public IEnumerator NavballReadsGhost()
        {
            FarWatchInGameFixture fx = FarWatchInGameFixture.RequireScene();
            int idx = fx.FindFarGhost(null);
            if (idx < 0)
                InGameAssert.Skip("needs a non-debris ghost past 200 km from the ship or at another body");
            try
            {
                yield return fx.Start(idx, follow: true);
                yield return fx.WaitFollowing();
                var probe = new NavballProbe();
                for (int t = 0; t < 60; t++)
                {
                    yield return new WaitForFixedUpdate();
                    fx.SkipIfFollowEndedByTheScene();
                    NavballSample s;
                    if (!probe.TrySample(fx, out s) || t < 10)
                        continue;
                    InGameAssert.IsLessThan(s.DistanceM, 500.0,
                        "tick " + t + ": the drone is " + s.DistanceM.ToString("F0", FarWatchInGameFixture.ic) + " m from the ghost");
                    InGameAssert.IsLessThan(s.SpeedErrorMps, Math.Max(5.0, 0.02 * s.GhostSpeedMps),
                        "tick " + t + ": navball speed " + s.DroneSpeedMps.ToString("F1", FarWatchInGameFixture.ic)
                        + " m/s vs ghost " + s.GhostSpeedMps.ToString("F1", FarWatchInGameFixture.ic) + " m/s");
                }
                // Report-only: the drone's attitude is not written from the ghost (design 6.3 step 5
                // plans SetRotation; the mover writes position and velocity only).
                ParsekLog.Info(FarWatchInGameFixture.Tag, string.Format(FarWatchInGameFixture.ic,
                    "NavballReadsGhost ok rec=#{0} samples={1} maxDistM={2:F1} maxSpeedErrMps={3:F2} attitudeDiffDegMax={4:F1} (attitude report-only)",
                    idx, probe.Samples, probe.MaxDistM, probe.MaxSpeedErrMps, probe.MaxAttitudeDeg));
                InGameAssert.IsGreaterThan(probe.Samples, 20, "too few ticks resolved the ghost's motion");
                yield return fx.Stop();
            }
            finally
            {
                fx.EndNow("navball");
            }
        }

        private struct NavballSample
        {
            internal double DistanceM, DroneSpeedMps, GhostSpeedMps, SpeedErrorMps;
        }

        /// <summary>
        /// The ghost's motion as the camera sees it: its body-relative position on consecutive
        /// physics ticks (the floating origin cancels in the body-relative vector), differenced
        /// over the game time between them, plus the frame's own rotation while the frame
        /// rotates (the dominant body's), which is the orbital velocity the navball reads in
        /// Orbit mode relative to the drone's body.
        /// </summary>
        private sealed class NavballProbe
        {
            private Vector3d prevR;
            private double prevUT = double.NaN;
            private CelestialBody prevBody;
            internal int Samples;
            internal double MaxDistM, MaxSpeedErrMps, MaxAttitudeDeg;

            internal bool TrySample(FarWatchInGameFixture fx, out NavballSample s)
            {
                s = default(NavballSample);
                Vessel drone = FarWatchInGameFixture.FindDrone();
                Vector3d world;
                if (drone == null || !fx.TryGhostWorld(fx.Watch.GhostIndex, out world))
                    return false;
                // The navball reads the drone's own body, which is the ghost's recording body
                // and not always getMainBody at the ghost (a loop-shifted ghost can lie inside
                // another body's SOI sphere).
                CelestialBody body = drone.mainBody ?? FlightGlobals.getMainBody(world);
                if (body == null)
                    return false;
                double ut = Planetarium.GetUniversalTime();
                Vector3d r = world - body.position;
                bool have = prevBody == body && !double.IsNaN(prevUT) && ut > prevUT;
                Vector3d v = have ? (r - prevR) / (ut - prevUT) : Vector3d.zero;
                prevR = r;
                prevUT = ut;
                prevBody = body;
                if (!have)
                    return false;
                CelestialBody frameBody = FlightGlobals.currentMainBody ?? body;
                v += FarWatchDecisions.FrameRotationVelocity(FlightGlobals.RefFrameIsRotating, frameBody.angularVelocity, r);
                s.DistanceM = (drone.GetWorldPos3D() - world).magnitude;
                s.DroneSpeedMps = drone.obt_speed;
                s.GhostSpeedMps = v.magnitude;
                s.SpeedErrorMps = Math.Abs(s.DroneSpeedMps - s.GhostSpeedMps);
                Samples++;
                MaxDistM = Math.Max(MaxDistM, s.DistanceM);
                MaxSpeedErrMps = Math.Max(MaxSpeedErrMps, s.SpeedErrorMps);
                GhostPlaybackState gs;
                if (fx.Flight.Engine.ghostStates.TryGetValue(fx.Watch.GhostIndex, out gs) && gs != null && gs.ghost != null)
                    MaxAttitudeDeg = Math.Max(MaxAttitudeDeg, Quaternion.Angle(drone.transform.rotation, gs.ghost.transform.rotation));
                return true;
            }
        }

        // ------------------------------------------------------------------ terrain

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "Following a far landed ghost, the drone stays at least 20 m above the terrain under it and the terrain collider under the ghost is loaded")]
        public IEnumerator TerrainUnderGhost()
        {
            FarWatchInGameFixture fx = FarWatchInGameFixture.RequireScene();
            int idx = fx.FindFarGhost(i => IsGhostNearGround(fx, i));
            if (idx < 0)
                InGameAssert.Skip("needs a non-debris landed ghost past 200 km from the ship or at another body");
            try
            {
                yield return fx.Start(idx, follow: true);
                yield return fx.WaitFollowing();
                double minClearance = double.PositiveInfinity;
                for (int t = 0; t < 100; t++)
                {
                    yield return new WaitForFixedUpdate();
                    fx.SkipIfFollowEndedByTheScene();
                    Vessel drone = FarWatchInGameFixture.FindDrone();
                    if (drone == null || drone.mainBody == null || t < 10)
                        continue;
                    double clearance = drone.altitude - SurfaceHeight(drone.mainBody, drone.latitude, drone.longitude);
                    minClearance = Math.Min(minClearance, clearance);
                    InGameAssert.IsGreaterThan(clearance, CameraDrone.FloorBaseMeters - 1.0,
                        "tick " + t + ": the drone is " + clearance.ToString("F1") + " m above the terrain");
                }
                Vector3d ghost;
                InGameAssert.IsTrue(fx.TryGhostWorld(fx.Watch.GhostIndex, out ghost), "the ghost's position did not resolve");
                CelestialBody body = FlightGlobals.getMainBody(ghost);
                Vector3d up = (ghost - body.position).normalized;
                RaycastHit hit;
                bool terrain = Physics.Raycast((Vector3)(ghost + up * 200.0), (Vector3)(-up), out hit, 600f, 1 << 15);
                ParsekLog.Info(FarWatchInGameFixture.Tag, string.Format(FarWatchInGameFixture.ic,
                    "TerrainUnderGhost rec=#{0} body={1} minClearanceM={2:F1} terrainHit={3}", idx, body.bodyName, minClearance, terrain));
                InGameAssert.IsTrue(terrain, "no terrain collider under the landed ghost");
                yield return fx.Stop();
            }
            finally
            {
                fx.EndNow("terrain");
            }
        }

        // ------------------------------------------------------------------ the map

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "While following, the map shows the watched ship with its type filtered off and hides it again after the watch; the map's CommNet view stays as it was set, and the Tracking Station's own too")]
        public IEnumerator MapKeepsTheWatchedShipAndTheCommNetView()
        {
            FarWatchInGameFixture fx = FarWatchInGameFixture.RequireScene();
            int idx = fx.FindFarGhost(null);
            if (idx < 0)
                InGameAssert.Skip("needs a non-debris ghost past 200 km from the ship or at another body");
            bool mapWasOn = MapView.MapIsEnabled;
            MapViewFiltering.VesselTypeFilter filterBefore = MapViewFiltering.vesselTypeFilter;
            CommNetUI.DisplayMode flightBefore = CommNetUI.ModeFlightMap, stationBefore = CommNetUI.ModeTrackingStation;
            try
            {
                yield return fx.Start(idx, follow: true);
                yield return fx.WaitFollowing();
                if (!mapWasOn)
                    MapView.EnterMapView();
                CommNetUI.ModeFlightMap = CommNetUI.DisplayMode.Path;
                CommNetUI.ModeTrackingStation = CommNetUI.DisplayMode.FirstHop;
                for (int f = 0; f < 10; f++)
                    yield return null;
                fx.SkipIfFollowEndedByTheScene();
                Vessel watched = GhostMapPresence.FindGhostMapVesselByPid(
                    GhostMapPresence.GetGhostVesselPidForRecording(fx.Flight.WatchedRecordingIndex));
                InGameAssert.IsTrue(watched != null, "the watched ship has no map vessel");
                MapViewFiltering.SetFilter((MapViewFiltering.VesselTypeFilter)((int)MapViewFiltering.VesselTypeFilter.All
                    & ~GhostIconCarrier.ResolveFilterBucket((int)watched.vesselType, true)));
                for (int f = 0; f < 10; f++)
                    yield return null;
                fx.SkipIfFollowEndedByTheScene();
                bool shownWhileWatched = MapViewFiltering.CheckAgainstFilter(watched);
                // Without CommNet in this game stock draws no view and touches no setting.
                bool commNet = CommNetUI.Instance != null && CommNetNetwork.Instance != null;
                CommNetUI.DisplayMode drawn = CommNetUI.Mode, station = CommNetUI.ModeTrackingStation, pressed = CommNetUI.ModeFlightMap;
                if (commNet)
                {
                    CommNetUI.Instance.NextMode();
                    pressed = CommNetUI.ModeFlightMap;
                }
                yield return fx.Stop();
                for (int f = 0; f < 5; f++)
                    yield return null;
                bool shownAfter = watched != null && MapViewFiltering.CheckAgainstFilter(watched);
                ParsekLog.Info(FarWatchInGameFixture.Tag, string.Format(FarWatchInGameFixture.ic,
                    "MapKeepsTheWatchedShip rec=#{0} type={1} filteredOffShown={2} afterTheWatchShown={3} commNet={4} view={5} next={6} trackingStationView={7}",
                    idx, watched != null ? watched.vesselType.ToString() : "gone", shownWhileWatched, shownAfter, commNet, drawn, pressed, station));
                InGameAssert.IsTrue(shownWhileWatched, "the filter hides the ship being watched");
                InGameAssert.IsFalse(shownAfter, "the ship is still let through after the watch");
                if (commNet)
                {
                    InGameAssert.AreEqual(CommNetUI.DisplayMode.Path, drawn, "the flight map's CommNet view");
                    InGameAssert.AreEqual(CommNetUI.DisplayMode.VesselLinks, pressed, "the next view after Path");
                    InGameAssert.AreEqual(CommNetUI.DisplayMode.FirstHop, station, "the Tracking Station's own CommNet view");
                }
            }
            finally
            {
                MapViewFiltering.SetFilter(filterBefore);
                CommNetUI.ModeFlightMap = flightBefore;
                CommNetUI.ModeTrackingStation = stationBefore;
                if (!mapWasOn && MapView.MapIsEnabled)
                    MapView.ExitMapView();
                fx.EndNow("map");
            }
        }

        private static bool IsGhostNearGround(FarWatchInGameFixture fx, int index)
        {
            Vector3d world;
            if (!fx.TryGhostWorld(index, out world))
                return false;
            CelestialBody body = FlightGlobals.getMainBody(world);
            if (body == null || body.pqsController == null)
                return false;
            double alt = body.GetAltitude(world);
            return alt - SurfaceHeight(body, body.GetLatitude(world), body.GetLongitude(world)) < 50.0;
        }

        private static double SurfaceHeight(CelestialBody body, double lat, double lon)
        {
            double terrain = body.pqsController != null ? body.TerrainAltitude(lat, lon, true) : 0.0;
            return body.ocean && terrain < 0.0 ? 0.0 : terrain;
        }
    }
}
