using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using Parsek.MapRender;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    // Map icons step 8: a ghost keeps one map vessel for its whole life. Inside ONE synchronous
    // body, over the real resolver, the real Placed create, the real placement pass, the real line
    // Postfix, the real approach-marks Prefix and the real (patched) Vessel.updateSituation:
    //  1. air: a launch recording sampled at 20 km, with no orbit source covering that instant,
    //     resolves Placed and builds a map vessel on a carrier orbit; the pass shows its stock icon
    //     at the recorded pose (Placed), its stock line stays off, and a targeter aimed at it has
    //     its closest-approach marks dropped;
    //  2. pad to orbit: the same recording sampled on the pad builds a Placed map vessel (stock icon
    //     on the pad); the flight Placed mode pass at an instant its orbit segment covers puts the
    //     SAME vessel on its conic (no remove, no re-create), the pass shows it Conic, and its owned
    //     situation reads ORBITING;
    //  at every step the ghost never holds a surface situation and onVesselSituationChange never
    //  fires for it.
    public class WholeLifeGhostVesselInGameTest
    {
        private const string KerbinBodyName = "Kerbin";
        private const double OrbitSma = 700000.0;

        [InGameTest(Category = "MapRender", Scene = GameScenes.FLIGHT,
            Description = "A ghost keeps one map vessel for its whole life: in the air it rides a carrier orbit with no stock line and no closest-approach marks, and a pad-born ghost moves onto its conic in orbit as the same vessel, reading ORBITING with no situation event")]
        public void WholeLifeGhost_AirAndPadToOrbit_OneVesselNoSituationEvent()
        {
            CelestialBody kerbin = FlightGlobals.Bodies?.Find(b => b.bodyName == KerbinBodyName);
            if (kerbin == null)
            {
                InGameAssert.Skip("Kerbin not found in FlightGlobals.Bodies (non-stock pack)");
                return;
            }

            double liveUT = Planetarium.GetUniversalTime();
            var lastSituation = AccessTools.FieldRefAccess<Vessel, Vessel.Situations>("lastSituation");
            var updateSituation = AccessTools.Method(typeof(Vessel), "updateSituation");
            var approachPrefix = AccessTools.Method(typeof(GhostTargetApproachMarksPatch), "Prefix");
            var approachFinalizer = AccessTools.Method(typeof(GhostTargetApproachMarksPatch), "Finalizer");
            if (lastSituation == null || updateSituation == null || approachPrefix == null
                || approachFinalizer == null)
            {
                InGameAssert.Skip("a stock or patch member this cell drives was not found");
                return;
            }

            System.Func<double> prevUTNow = GhostMapPresence.CurrentUTNow;
            List<Recording> prevRecordings = RecordingStore.CommittedRecordings != null
                ? new List<Recording>(RecordingStore.CommittedRecordings)
                : new List<Recording>();
            List<RecordingTree> prevTrees = RecordingStore.CommittedTrees != null
                ? new List<RecordingTree>(RecordingStore.CommittedTrees)
                : new List<RecordingTree>();

            uint ghostPid = 0u;
            int situationEvents = 0;
            string lastEvent = "(none)";
            EventData<GameEvents.HostedFromToAction<Vessel, Vessel.Situations>>.OnEvent handler = ev =>
            {
                if (ev.host != null && ghostPid != 0u && ev.host.persistentId == ghostPid)
                {
                    situationEvents++;
                    lastEvent = ev.from + "->" + ev.to;
                }
            };

            RecordingStore.ClearCommittedInternal();
            RecordingStore.ClearCommittedTreesInternal();
            GhostMapPresence.RemoveAllGhostVessels("whole-life-test-start");
            ShadowRenderDriver.Reset();
            GameEvents.onVesselSituationChange.Add(handler);
            try
            {
                Recording rec = BuildLaunchRecording(liveUT);
                RecordingStore.AddCommittedInternal(rec);
                int idx = RecordingStore.CommittedRecordings.Count - 1;

                // 1. Air: 20 km up, between the pad and the orbit segment.
                double airUT = liveUT - 500.0;
                Vessel air = CreatePlaced(idx, rec, airUT, "air");
                if (air == null)
                    return;
                ghostPid = air.persistentId;
                GhostIconMode airMode = Place(air, airUT, "air", out GhostIconPlacement airRecord);
                InGameAssert.IsTrue(airMode == GhostIconMode.Placed,
                    "a ghost in the air shows the stock icon at its recorded pose (Placed), was " + airMode);
                InGameAssert.IsFalse(air.orbitRenderer.OrbitLine != null && air.orbitRenderer.OrbitLine.active,
                    "the carrier orbit's stock line must not show");
                // The targeter's real Prefix: the target is hidden from UpdateNodesAndVectors for
                // the call (no closest-approach or intersect marks), then put back.
                object[] args = { air.orbitDriver, null };
                approachPrefix.Invoke(null, args);
                bool marksDropped = args[0] == null && ReferenceEquals(args[1], air.orbitDriver);
                approachFinalizer.Invoke(null, new object[] { null, args[0], args[1] });
                InGameAssert.IsTrue(marksDropped,
                    "a targeted ghost in the air must have its closest-approach marks dropped");
                Vessel.Situations airSituation = OwnSituation(air, updateSituation, lastSituation, "air");
                ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                    "WholeLifeGhost: step=air pid={0} mode={1} lineRule={2} carrier={3} marksDropped={4} situation={5}",
                    ghostPid, airMode, GhostIconPlacement.LineRuleToken(airRecord.LineRule),
                    GhostMapPresence.IsPlacedCarrierGhostPid(ghostPid), marksDropped, airSituation));

                // 2. Pad to orbit: born on the pad, moved onto its conic by the mode pass.
                GhostIconPlacement.Forget(ghostPid);
                GhostMapPresence.RemoveAllGhostVessels("whole-life-test-pad");
                ghostPid = 0u;
                double padUT = liveUT - 590.0;
                Vessel pad = CreatePlaced(idx, rec, padUT, "pad");
                InGameAssert.IsNotNull(pad, "the pad ghost must build where the air ghost did");
                ghostPid = pad.persistentId;
                GhostIconMode padMode = Place(pad, padUT, "pad", out GhostIconPlacement _);
                InGameAssert.IsTrue(padMode == GhostIconMode.Placed,
                    "a ghost on the pad shows the stock icon at its recorded pose (Placed), was " + padMode);
                Vessel.Situations padSituation = OwnSituation(pad, updateSituation, lastSituation, "pad");

                GhostMapPresence.CurrentUTNow = () => liveUT;
                GhostMapPresence.RunFlightMapPlacedModePass(liveUT, GhostPlaybackLogic.LoopUnitSet.Empty);
                Vessel orbiting = FlightGlobals.FindVessel(pad.id);
                InGameAssert.IsTrue(ReferenceEquals(orbiting, pad),
                    "the mode switch must keep the same map vessel (no remove, no re-create)");
                InGameAssert.IsFalse(GhostMapPresence.IsPlacedCarrierGhostPid(ghostPid),
                    "in orbit the ghost leaves the carrier set");
                InGameAssert.IsFalse(GhostMapPresence.flightPlacedMapVessels.ContainsKey(idx),
                    "in orbit the ghost leaves the Placed mode pass");
                Orbit conic = pad.orbitDriver != null ? pad.orbitDriver.orbit : null;
                InGameAssert.IsTrue(conic != null && System.Math.Abs(conic.semiMajorAxis - OrbitSma) < 1000.0,
                    "the vessel must hold the recorded orbit, sma was "
                    + (conic != null ? conic.semiMajorAxis.ToString("R", CultureInfo.InvariantCulture) : "(none)"));
                GhostIconMode orbitMode = Place(pad, liveUT, "orbit", out GhostIconPlacement _);
                InGameAssert.IsTrue(orbitMode == GhostIconMode.Conic,
                    "in orbit the same vessel shows its stock icon on its conic, was " + orbitMode);
                Vessel.Situations orbitSituation = OwnSituation(pad, updateSituation, lastSituation, "orbit");
                InGameAssert.IsTrue(orbitSituation == Vessel.Situations.ORBITING,
                    "a pad-born ghost in orbit reads ORBITING, was " + orbitSituation);
                InGameAssert.AreEqual(0, situationEvents,
                    "onVesselSituationChange fired for a ghost map vessel (last " + lastEvent + ")");
                ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                    "WholeLifeGhost: step=pad-to-orbit pid={0} padMode={1} padSituation={2} orbitMode={3} orbitSituation={4} sameVessel=True situationEvents={5}",
                    ghostPid, padMode, padSituation, orbitMode, orbitSituation, situationEvents));
            }
            finally
            {
                GameEvents.onVesselSituationChange.Remove(handler);
                ShadowRenderDriver.Reset();
                if (ghostPid != 0u)
                    GhostIconPlacement.Forget(ghostPid);
                GhostMapPresence.RemoveAllGhostVessels("whole-life-test-cleanup");
                RecordingStore.ClearCommittedInternal();
                RecordingStore.ClearCommittedTreesInternal();
                for (int i = 0; i < prevRecordings.Count; i++)
                    RecordingStore.AddCommittedInternal(prevRecordings[i]);
                for (int i = 0; i < prevTrees.Count; i++)
                    RecordingStore.AddCommittedTreeInternal(prevTrees[i]);
                GhostMapPresence.CurrentUTNow = prevUTNow;
            }
        }

        // The real resolver with the Placed opt-in, then the real Placed create; registered in the
        // flight Placed mode pass as Pass 1 does.
        private static Vessel CreatePlaced(int idx, Recording rec, double ut, string label)
        {
            GhostMapPresence.CurrentUTNow = () => ut;
            int cached = -1;
            GhostMapPresence.TrackingStationGhostSource source = GhostMapPresence.ResolveMapPresenceGhostSource(
                rec, false, false, ut, true, "whole-life-ingame", ref cached,
                out OrbitSegment _, out TrajectoryPoint point, out string skipReason,
                recordingIndex: idx, allowPlacedSource: true);
            InGameAssert.IsTrue(source == GhostMapPresence.TrackingStationGhostSource.Placed,
                "step " + label + " must resolve Placed, was " + source + " (" + (skipReason ?? "-") + ")");
            Vessel v = GhostMapPresence.CreateGhostVesselFromSource(
                idx, rec, GhostMapPresence.TrackingStationGhostSource.Placed,
                default(OrbitSegment), point, ut, loopEpochShiftSeconds: 0.0);
            if (v == null || v.orbitDriver == null || v.orbitDriver.orbit == null || v.orbitRenderer == null)
            {
                InGameAssert.Skip("Placed ghost / orbit renderer did not resolve in this context (no proto)");
                return null;
            }
            InGameAssert.IsTrue(GhostMapPresence.IsPlacedCarrierGhostPid(v.persistentId),
                "step " + label + ": a Placed ghost rides a carrier orbit");
            GhostMapPresence.flightPlacedMapVessels[idx] = new GhostMapPresence.PendingMapVessel(rec, false, null);
            return v;
        }

        // One placement pass + line Postfix frame; the stock icon and the plain marker never both.
        private static GhostIconMode Place(Vessel ghost, double ut, string label, out GhostIconPlacement record)
        {
            uint pid = ghost.persistentId;
            InGameAssert.IsTrue(GhostIconPlacementPass.TryPlaceOneForTesting(ghost, ut, out GhostIconMode mode),
                "the placement pass addon must be running");
            InGameAssert.IsTrue(GhostIconPlacement.TryGetThisFrame(pid, Time.frameCount, out record),
                "the pass must record the placement");
            GhostOrbitLinePatch.Postfix(ghost.orbitRenderer);
            bool stockIcon = ghost.orbitRenderer.drawIcons != OrbitRendererBase.DrawIcons.NONE;
            bool marker = GhostMapPresence.ShouldDrawNonProtoMarkerForGhost(pid);
            InGameAssert.IsFalse(stockIcon && marker, "step " + label + " drew the stock icon and the plain marker");
            if (GhostMapPresence.IsPlacedCarrierGhostPid(pid))
                InGameAssert.IsFalse(ghost.orbitRenderer.OrbitLine != null && ghost.orbitRenderer.OrbitLine.active,
                    "step " + label + ": a carrier orbit's stock line never shows");
            return mode;
        }

        // The real Vessel.updateSituation (Harmony-patched for a ghost map vessel).
        private static Vessel.Situations OwnSituation(Vessel v, System.Reflection.MethodInfo updateSituation,
            AccessTools.FieldRef<Vessel, Vessel.Situations> lastSituation, string label)
        {
            updateSituation.Invoke(v, null);
            InGameAssert.IsFalse(GhostMapSituationPolicy.IsSurfaceSituation(v.situation),
                "step " + label + ": a ghost never holds a surface situation, was " + v.situation);
            InGameAssert.AreEqual(v.situation, lastSituation(v),
                "step " + label + ": situation and lastSituation must stay equal");
            return v.situation;
        }

        // Pad (two samples) -> 20 km -> 75 km, then a circular 100 km orbit segment over liveUT.
        private static Recording BuildLaunchRecording(double liveUT)
        {
            var seg = new OrbitSegment
            {
                startUT = liveUT - 300.0,
                endUT = liveUT + 3000.0,
                inclination = 0.0,
                eccentricity = 0.0,
                semiMajorAxis = OrbitSma,
                longitudeOfAscendingNode = 0.0,
                argumentOfPeriapsis = 0.0,
                meanAnomalyAtEpoch = 0.0,
                epoch = liveUT,
                bodyName = KerbinBodyName,
                isPredicted = false,
                orbitalFrameRotation = Quaternion.identity,
                angularVelocity = Vector3.zero,
            };
            var rec = new Recording
            {
                RecordingId = "whole-life-" + System.Guid.NewGuid().ToString("N"),
                VesselName = "Parsek Whole Life Ghost Test",
                TerminalStateValue = TerminalState.Orbiting,
                EndpointPhase = RecordingEndpointPhase.OrbitSegment,
                EndpointBodyName = KerbinBodyName,
                TerminalOrbitBody = KerbinBodyName,
                TerminalOrbitSemiMajorAxis = seg.semiMajorAxis,
                TerminalOrbitEccentricity = seg.eccentricity,
                TerminalOrbitInclination = seg.inclination,
                TerminalOrbitLAN = seg.longitudeOfAscendingNode,
                TerminalOrbitArgumentOfPeriapsis = seg.argumentOfPeriapsis,
                TerminalOrbitMeanAnomalyAtEpoch = seg.meanAnomalyAtEpoch,
                TerminalOrbitEpoch = seg.epoch,
                ExplicitStartUT = liveUT - 600.0,
                ExplicitEndUT = seg.endUT,
                PlaybackEnabled = true,
            };
            rec.Points.Add(BuildPoint(liveUT - 600.0, 70.0, 0f));
            rec.Points.Add(BuildPoint(liveUT - 580.0, 70.0, 0f));
            rec.Points.Add(BuildPoint(liveUT - 500.0, 20000.0, 600f));
            rec.Points.Add(BuildPoint(liveUT - 400.0, 75000.0, 2200f));
            rec.OrbitSegments.Add(seg);
            rec.MarkFilesDirty();
            return rec;
        }

        private static TrajectoryPoint BuildPoint(double ut, double altitude, float speed)
        {
            return new TrajectoryPoint
            {
                ut = ut,
                latitude = -0.0972,
                longitude = -74.5577,
                altitude = altitude,
                rotation = Quaternion.identity,
                velocity = new Vector3(0f, speed, 0f),
                bodyName = KerbinBodyName,
            };
        }
    }
}
