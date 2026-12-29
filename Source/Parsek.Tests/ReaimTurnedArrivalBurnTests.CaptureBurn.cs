using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Reaim;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    // The capture burn of a looped landing that parks first and cuts that parking orbit (todo
    // REAIM-LANDING-CAPTURE-BURN-STEP). No recorded flight has the shape, so the flights are synthetic; the
    // distances over windows 0 to 5, in flight and on the map, are the AirPass theories' ParkThenLands rows.
    public partial class ReaimTurnedArrivalBurnTests
    {
        private double CaptureUT => chain.TargetArcs[1].FromUT;

        private double CutAtTheTarget()
        {
            GhostPlaybackLogic.LoopCut cut = Assert.Single(unit.LoiterCuts, c => c.StartUT > chain.ArrivalUT);
            Assert.True(cut.StartUT <= CaptureUT + 2.0 * MoonLaunchFixture.BurnHalfSeconds);
            return cut.LengthSeconds;
        }

        /// <summary>The parking orbit stays cut (the loop is as long as it was), and every reader is handed the
        /// time still to be cut: the drawn ghost, a position read at another time or with no ghost, the map
        /// marker, the Tracking Station and the Space Center. Nothing before the arrival or after the cut is.</summary>
        [Theory]
        [InlineData((int)AirFlight.ParkThenLands, false)]
        [InlineData((int)AirFlight.ParkThenLands, true)]
        [InlineData((int)AirFlight.AirlessParkThenLands, false)]
        [InlineData((int)AirFlight.AirlessParkThenLands, true)]
        [InlineData((int)AirFlight.AirlessBurnOnThenLands, false)]
        public void TheCaptureBurn_IsShiftedByTheTimeStillToBeCut_ForEveryReader(int flight, bool cut)
        {
            Fly((AirFlight)flight, cut);
            string target = chain.Opt.Target;
            Assert.True(ReaimPlaybackResolver.ShouldSolveLandingTurn(u.Plan));
            double length = CutAtTheTarget(), end = unit.LoiterCuts.Max(c => c.EndUT);
            if (target == "Duna") Assert.InRange(length, 50000.0, 55000.0); // 5 of 6 revolutions, 80% of a Duna day
            else Assert.InRange(length, 64000.0, 64500.0); // 2 of 6 revolutions, 1.84 Dres days
            Assert.Contains(logLines, l => l.Contains("target parking orbit cut by " + length.ToString("F1", IC)
                + "s: recorded samples before it shifted to stay on their orbit from arrival="));
            foreach ((double ut, double shift) in new[] { (chain.ArrivalUT - 1.0, 0.0), (chain.ArrivalUT + 1.0, length),
                (CaptureUT, length), (end + 1.0, 0.0), (chain.TargetArcs[2].FromUT, 0.0), (chain.EndUT - 60.0, 0.0) })
                for (long k = 0; k <= 5; k++)
                    foreach (int index in unit.MemberIndices)
                    {
                        double live = LiveAt(k, ut);
                        GhostPlaybackState state = Stamped(k, live);
                        state.bodyFixedShiftSeconds = GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(unit, ut, k);
                        Assert.Equal(shift, GhostPlaybackLogic.BeginLoopTurnBackPlacement(state, ut).BodyFixedShiftFor(target).Seconds);
                        state.bodyFixedShiftSeconds = -1.0; // a read asks its own time, not the frame's
                        Assert.Equal(shift, ParsekFlightGhostPositioner.WorldPositionLoopTurnBack(state, ut).BodyFixedShiftFor(target).Seconds);
                        Assert.Equal(shift, ParsekFlightGhostPositioner.WorldPositionLoopTurnBack(null, ut,
                            unstampedCut: GhostPlaybackLogic.ResolveLaunchCutOf(index, -1, set, () => live)).KnobShiftSeconds);
                        Assert.Equal(shift, GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                            index, live, ut, all, set, new LoopTurnBackBodiesCache()).BodyFixedShiftFor(target).Seconds);
                        Assert.Equal(shift, GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(index, live, ut, set));
                        Assert.Equal(shift, GhostPlaybackLogic.ResolveCopyMarkerShiftSeconds(index, ut, set));
                    }
        }

        /// <summary>A landing whose windows do not turn (here for a stage flown beside a real station) keeps its
        /// recorded orbits, and the map draws its capture burn on them too. (The ghost of such a window has no
        /// samples to fly between two orbits and stands where the first one ended, as it did before.)</summary>
        [Fact]
        public void ALandingThatDoesNotTurn_BrakesOnItsRecordedOrbitOnTheMap()
        {
            Fly(AirFlight.ParkThenLands, false, mutate: c =>
            {
                Recording stage = Beside(c, "stage", true, SegmentEnvironment.ExoBallistic, "Duna", CaptureUT, CaptureUT + 20.0);
                stage.OrbitSegments.Add(c[0].OrbitSegments.Last(s => s.bodyName == "Duna" && s.startUT < CaptureUT + 100.0));
                stage.LoopAnchorVesselId = 42u;
            });
            Assert.Equal("debris-loop-anchor", u.Plan.LandingTurnDecline);
            Assert.False(ReaimPlaybackResolver.ShouldSolveLandingTurn(u.Plan));
            CutAtTheTarget();
            TheMapsLegs_LieOnTheOrbits();
        }

        // How far the planet stands turned at recorded time ut, past what the window's turn asks, degrees.
        private double OffAt(long window, double ut)
            => Math.Abs(OrbitArrivalTurn.Wrap180(360.0 * ((LiveAt(window, ut) - ut) / stock[chain.Opt.Target].rotationPeriod % 1.0)
                - Decision(window).OrbitArrivalTurnDeg));

        /// <summary>A capture burn low over a planet with no air is the first part flown over its ground, but the
        /// planet stands right for the landing after the cut. (At the burn it is off by the cut, 57 degrees,
        /// which <see cref="TheCaptureBurn_IsShiftedByTheTimeStillToBeCut_ForEveryReader"/> takes back.)</summary>
        [Theory]
        [InlineData((int)AirFlight.AirlessParkThenLands, false)]
        [InlineData((int)AirFlight.AirlessParkThenLands, true)]
        [InlineData((int)AirFlight.AirlessBurnOnThenLands, false)]
        public void ALowCaptureBurn_DoesNotSetTheLandingsClock(int flight, bool cut)
        {
            Fly((AirFlight)flight, cut);
            CutAtTheTarget();
            Assert.Contains(logLines, l => l.Contains("destination loiter re-timed for the landing at=")
                && l.Contains(", not the part over the ground of Dres before its cut at="));
            for (long k = 0; k <= 5; k++)
            {
                Assert.Equal(0.0, OffAt(k, chain.AirStartUTs[0]), 3);
                Assert.InRange(OffAt(k, CaptureUT), 56.0, 57.0);
            }
        }

        /// <summary>The same at Moho on a trip whose windows leave no room for a Moho day: no launch waits there,
        /// so none is asked for that room, every window is flown and the planet stands right for the landing.
        /// (Asked for it, the clock stayed on the burn and the landing was 19 degrees off.)</summary>
        [Theory]
        [InlineData(false, 0.85)]
        [InlineData(true, 0.75)]
        public void ALowCaptureBurnAtMoho_DoesNotSetTheLandingsClock(bool cut, double flightTimeOfHohmann)
        {
            Fly(AirFlight.AirlessParkThenLands, cut, flightTimeOfHohmann: flightTimeOfHohmann, to: "Moho");
            CutAtTheTarget();
            Assert.True(u.Plan.LandingHold.EveryWindowTurns);
            Assert.InRange(unit.CadenceSeconds, 2.8e6, 3.0e6);
            Assert.Contains(logLines, l => l.Contains("destination loiter re-timed for the landing at="));
            for (long k = 0; k <= 5; k++)
                Assert.Equal(0.0, OffAt(k, chain.AirStartUTs[0]), 3);
        }

        /// <summary>With a stage that fell to the ground in the burn the clock stays on the burn and nothing is
        /// shifted, the look of before; with no landing after the parking orbit nothing is cut
        /// (REAIM-AIRLESS-LOW-CAPTURE-ORBIT-JUMP).</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ALowCaptureBurn_KeepsItsClock_WhereTheLandingCannotBeServed(bool crash)
        {
            Fly(AirFlight.AirlessParkThenLands, false, mutate: c =>
            {
                if (crash)
                {
                    Beside(c, "crashed", true, SegmentEnvironment.Approach, "Dres", CaptureUT, CaptureUT + 100.0)
                        .TerminalStateValue = TerminalState.Destroyed;
                    return;
                }
                for (int i = 0; i < c[0].TrackSections.Count; i++)
                {
                    TrackSection s = c[0].TrackSections[i];
                    if (s.startUT < chain.AirStartUTs[0]) continue;
                    s.environment = SegmentEnvironment.ExoPropulsive;
                    c[0].TrackSections[i] = s;
                }
                c[0].TerminalStateValue = TerminalState.Orbiting;
            });
            Assert.Null(unit.LaunchCut?.ArrivalCut);
            Assert.Equal(0.0, OffAt(0, CaptureUT), 3);
            if (!crash)
            {
                AssertNothingIsCutAtTheTarget();
                Assert.Contains(logLines, l => l.Contains("landing turn ELIGIBLE") && l.Contains(" airPassUT="));
                return;
            }
            CutAtTheTarget();
            Assert.Contains(logLines, l => l.Contains("destination loiter re-timed for the first part over the ground of Dres")
                && l.Contains(" reason=ground-before-cut rec=crashed env=Approach at=") && l.EndsWith(": today's look"));
        }

        /// <summary>The ship stays in orbit after its low burn, but its lander comes down: the landing turn does not
        /// take the unit, so the parking orbit stays cut for the landing, as before.</summary>
        [Fact]
        public void ALowCaptureInOrbit_KeepsItsCut_WhereALanderComesDown()
        {
            Fly(AirFlight.AirlessPark, false, mutate: c =>
            {
                Recording ship = c[0];
                double down = chain.TargetArcs[2].FromUT;
                Recording lander = Beside(c, "lander", false, SegmentEnvironment.Approach, "Dres", down, down + 600.0);
                lander.TerminalStateValue = TerminalState.Landed;
                RecordingTree tree = RecordingStore.CommittedTrees.FirstOrDefault(t => t.Id == ship.TreeId) ?? builtTree;
                tree.AddOrReplaceRecording(lander);
                var undock = new BranchPoint { Id = "bp-lander", UT = down, Type = BranchPointType.Undock };
                undock.ParentRecordingIds.Add(ship.RecordingId);
                undock.ChildRecordingIds.Add(lander.RecordingId);
                tree.BranchPoints.Add(undock);
                lander.ParentBranchPointId = undock.Id;
            });
            Assert.Contains(unit.MemberIndices, i => u.Committed[i].RecordingId == "lander");
            Assert.Contains(logLines, l => l.Contains("destination loiter stays cut after a low pass over Dres")
                && l.EndsWith("reason=member-at-target"));
            CutAtTheTarget();
            Assert.Equal(0.0, OffAt(0, chain.TargetArcs[2].FromUT), 3);
        }

        /// <summary>
        /// A low capture that stays in orbit still joins at the edge when the ship was flown on later as a second
        /// row (split 600 s before or after the burn that ends the low park), and when its trip took longer than
        /// the cheapest one, where the descent trigger is left to the arrival hold.
        /// </summary>
        [Theory]
        [InlineData((int)AirFlight.AirlessPark, -600.0, double.NaN)]
        [InlineData((int)AirFlight.AirlessPark, 600.0, double.NaN)]
        [InlineData((int)AirFlight.AirlessBurnOnPark, -600.0, double.NaN)]
        [InlineData((int)AirFlight.AirlessPark, 0.0, 1.02)]
        [InlineData((int)AirFlight.AirlessPark, -600.0, 1.02)]
        public void ALowCaptureInOrbit_FlownOnLater_OrOnASlowTrip_JoinsAtTheEdge(int flight, double split, double slow)
        {
            Fly((AirFlight)flight, false, flightTimeOfHohmann: slow, mutate: c =>
            {
                if (split == 0.0) return;
                Recording second = CommittedListOptimizer.SplitLaterFlightOffLiveCopy(
                    builtTree, c[0], chain.TargetArcs[2].FromUT + split);
                Assert.NotNull(second);
                builtTree.AddOrReplaceRecording(second);
                c.Add(second);
                RecordingOptimizer.ReindexChain(c, c[0].ChainId);
            });
            Assert.True(u.Plan.LandingTurnEligible, u.Plan.LandingTurnDecline);
            AssertNothingIsCutAtTheTarget();
            for (int k = 0; k <= 5; k++)
                Assert.InRange(GapAtTheEdge(k), 0.0, 100.0);
        }

        private Recording Beside(List<Recording> committed, string id, bool debris, SegmentEnvironment env, string body,
            double fromUT, double toUT)
        {
            Recording ship = committed[0];
            var r = new Recording { RecordingId = id, VesselName = id, TreeId = ship.TreeId, IsDebris = debris };
            if (debris) Recording.ApplyParentAnchorContract(r, ship);
            List<TrajectoryPoint> frames = Enumerable.Range(0, 5).Select(i =>
            {
                TrajectoryPoint p = MoonLaunchFixture.OverTheGround(chain, fromUT + i * (toUT - fromUT) / 4.0);
                p.bodyName = body;
                return p;
            }).ToList();
            r.Points.AddRange(frames);
            r.TrackSections.Add(new TrackSection { referenceFrame = ReferenceFrame.Absolute, environment = env,
                startUT = fromUT, endUT = toUT, frames = frames });
            r.TerminalStateValue = TerminalState.Orbiting;
            committed.Add(r);
            RecordingStore.CommittedTrees.FirstOrDefault(t => t.Id == ship.TreeId)?.AddOrReplaceRecording(r);
            return r;
        }

        /// <summary>A stage dropped in the capture burn goes with the ship on its own first samples; one that is
        /// at the launch planet then, which the mission lifted off from, is left where it was.</summary>
        [Fact]
        public void AStageDroppedInTheBurn_GoesWithTheShip_AndOneAtKerbinStays()
        {
            Fly(AirFlight.ParkThenLands, false, mutate: c =>
            {
                Beside(c, "stage", true, SegmentEnvironment.ExoBallistic, "Duna", CaptureUT, CaptureUT + 100.0);
                Beside(c, "pad", true, SegmentEnvironment.SurfaceStationary, "Kerbin", CaptureUT, CaptureUT + 100.0);
            });
            double length = CutAtTheTarget();
            int stage = u.Committed.FindIndex(r => r.RecordingId == "stage"), pad = u.Committed.FindIndex(r => r.RecordingId == "pad");
            int parent = u.Committed[stage].LoopSyncParentIdx;
            Assert.Equal(parent, u.Committed[pad].LoopSyncParentIdx);
            double ut = CaptureUT + 50.0, live = LiveAt(1, ut);
            foreach ((int index, double shift) in new[] { (stage, length), (pad, 0.0) })
            {
                Assert.Equal(shift, GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(parent, live, ut, set, index));
                Assert.Equal(shift, GhostPlaybackLogic.ResolveLaunchCutOf(index, parent, set, () => live).ShiftAt(ut));
                Assert.Equal(shift, GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                    index, live, ut, all, set, new LoopTurnBackBodiesCache()).KnobShiftSeconds);
            }
        }

        /// <summary>Something that comes down at the target before the cut stands on its recorded ground, so
        /// nothing is shifted and the log says so.</summary>
        [Fact]
        public void WhatTouchesDownBeforeTheCut_KeepsTodaysLook()
        {
            Fly(AirFlight.ParkThenLands, false, mutate: c =>
                Beside(c, "crashed", true, SegmentEnvironment.Atmospheric, "Duna", CaptureUT, CaptureUT + 100.0));
            CutAtTheTarget();
            Assert.Null(unit.LaunchCut.ArrivalCut);
            Assert.Equal(0.0, GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(unit, CaptureUT, 0));
            Assert.Contains(logLines, l => l.Contains("target parking orbit cut by ")
                && l.Contains("drawn as before (ground-before-cut rec=crashed env=Atmospheric at="));
        }

        /// <summary>Every committed mission: one has the shape, B17P's landing after a long park. The others that
        /// cut a parking orbit at their target time their descent on its own trigger, and keep their clock. No station is live
        /// here, so <c>duna-station-landing-recorded</c> lands from its level orbit within one lap.</summary>
        [Fact]
        public void OnlyTheLongParkLanding_IsShiftedAtItsTarget()
        {
            var cutThere = new List<string>();
            int units = 0;
            using (new StockReaimBodies())
            foreach (string fx in FixtureCorpus.FixturesWithTrees())
            {
                OptimizerRepeatPassSweepTests.Reset();
                OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fx));
                List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
                List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
                CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
                foreach (RecordingTree tree in trees)
                {
                    ParsekLog.TestSinkForTesting = logLines.Add;
                    logLines.Clear();
                    var mission = new Mission("m-" + tree.Id, tree.Id, fx)
                    { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0 };
                    if (!MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, trees, committed, 30.0,
                            new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true), TransitedBodyRotationMode.Loose,
                            false, out GhostPlaybackLogic.LoopUnit built) || !built.IsReaim)
                        continue;
                    units++;
                    
                    // No committed flight brakes low over a planet with no air: none is re-timed for another part.
                    Assert.DoesNotContain(logLines, l => l.Contains("destination loiter re-timed for the "));
                    string line = logLines.FirstOrDefault(l => l.Contains("target parking orbit cut by "));
                    if (line != null)
                        cutThere.Add(fx + " " + (built.LaunchCut?.ArrivalCut != null ? "shifted" : line.Substring(line.IndexOf("(", StringComparison.Ordinal))));
                }
            }
            Assert.True(units >= 25, "units " + units + "\n" + string.Join("\n", cutThere));
            Assert.Equal(new[]
            {
                "duna-depot-undocked (descent-trigger)", "duna-long-park-landing-recorded shifted", "duna-park-recorded shifted",
                "duna-second-station (descent-trigger)", "duna-station-landing-recorded shifted", "duna-two-stations-recorded (no-rotation-hold)", "duna3-landing-stock shifted",
                "interbody-route-recorded (descent-trigger)",
            }, cutThere);
        }
    }
}
