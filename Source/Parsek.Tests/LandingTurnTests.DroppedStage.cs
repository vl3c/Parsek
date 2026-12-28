using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Reaim;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Stages dropped on the way down follow the landing turn (todo REAIM-LANDING-DROPPED-STAGE-TURN,
    /// owner ruling 2026-12-20 "Turn the stages with the ship"; design
    /// W1-dropped-stage-turn-proposal.md, review C1 to C8). A loop rider (a dropped stage or debris
    /// on the unit's clock) that holds inertial data at the target after the arrival no longer
    /// declines the landing turn when the turn can carry it: its orbit pieces on the target take
    /// owner ruling R4b's planet turn by the replay offset, which after the arrival hold is a
    /// constant psi_N past whole target days, so the stage stays with the turned ship.
    /// </summary>
    public partial class LandingTurnTests
    {
        // ================================================================== the rider gate (C4)

        private static readonly int[] MemberIdx = { 0, 1, 2 };

        private static OrbitArrivalTurn.LandingEligibilityInputs RiderInputs(params Recording[] riders)
        {
            var i = Inputs(EligibleLine(), riders: riders.ToList());
            i.MemberIndices = MemberIdx;
            return i;
        }

        /// <summary>A stage dropped from the transfer member (committed index 0) at UT 1200 in a
        /// Duna orbit: the shape the turn carries.</summary>
        private static Recording OrbitStage(string id = "stage")
        {
            var stage = new Recording
            {
                RecordingId = id, IsDebris = true, LoopSyncParentIdx = 0, ParentAnchorRecordingId = "tm",
            };
            stage.OrbitSegments.Add(Seg("Duna", 1200.0, 1900.0));
            stage.TerminalStateValue = TerminalState.Orbiting;
            stage.TerminalOrbitBody = "Duna";
            return stage;
        }

        private static TrackSection RelativeWithShadow(double start, double end, string anchorId, bool shadow)
        {
            TrackSection sec = Frames(ReferenceFrame.Relative, "Duna", start, end);
            sec.anchorRecordingId = anchorId;
            if (shadow)
                sec.bodyFixedFrames = new List<TrajectoryPoint> { Pt("Duna", start), Pt("Duna", end) };
            return sec;
        }

        private static (OrbitArrivalTurn.LandingRiderKind kind, string reason) Classify(
            Recording rider, OrbitArrivalTurn.LandingEligibilityInputs i)
        {
            var kind = OrbitArrivalTurn.ClassifyLandingRider(rider, i, out string reason);
            return (kind, reason);
        }

        [Fact]
        public void Rider_TheShapesTheTurnCarries_AreTurnedAndListed()
        {
            // A stage left in orbit while the ship lands (decision D2), a stage on a frameless
            // checkpoint, a stage that crashes on a predicted tail, a stage whose Relative release
            // section is covered by its body-fixed frames (the Eve 3 shape), and a fragment of a
            // stage that broke up, anchored on that stage's body-fixed piece.
            Recording orbit = OrbitStage("orbit");
            var checkpoint = new Recording { RecordingId = "checkpoint", IsDebris = true, LoopSyncParentIdx = 0 };
            checkpoint.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, environment = SegmentEnvironment.ExoBallistic,
                startUT = 1200.0, endUT = 1600.0, checkpoints = new List<OrbitSegment> { Seg("Duna", 1200.0, 1600.0) },
            });
            var crash = new Recording { RecordingId = "crash", IsDebris = true, LoopSyncParentIdx = 1 };
            crash.TrackSections.Add(RelativeWithShadow(1210.0, 1230.0, "tm", shadow: true));
            crash.OrbitSegments.Add(Seg("Duna", 1230.0, 1260.0));
            crash.OrbitSegments.Add(Seg("Duna", 1260.0, 1500.0, predicted: true));
            crash.TerminalStateValue = TerminalState.Destroyed;
            var stageBodyFixed = new Recording { RecordingId = "parent-stage", IsDebris = true, LoopSyncParentIdx = 0 };
            stageBodyFixed.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 1300.0, 1400.0));
            var fragment = new Recording
            {
                RecordingId = "fragment", IsDebris = true, LoopSyncParentIdx = 2, ParentAnchorRecordingId = "parent-stage",
            };
            fragment.TrackSections.Add(RelativeWithShadow(1310.0, 1390.0, "parent-stage", shadow: false));

            var i = RiderInputs(orbit, checkpoint, crash, stageBodyFixed, fragment);
            foreach (Recording r in new[] { orbit, checkpoint, crash, fragment })
                Assert.Equal((OrbitArrivalTurn.LandingRiderKind.Turned, (string)null), Classify(r, i));
            // Body-fixed only: rides the clock unchanged, not listed.
            Assert.Equal((OrbitArrivalTurn.LandingRiderKind.Untouched, (string)null), Classify(stageBodyFixed, i));

            var outcome = new OrbitArrivalTurn.LandingRiderOutcome();
            Assert.Null(OrbitArrivalTurn.DecideLandingEligibility(i, outcome));
            Assert.Equal(new[] { "orbit", "checkpoint", "crash", "fragment" }, outcome.TurnedRiderIds.ToArray());
            Assert.Null(outcome.DeclinedRiderId);
        }

        // catches: a turned stage that jumps from the turned way out of Duna to its recorded orbit round the Sun.
        [Fact]
        public void ATurnedStageThatLeaves_EndsAtTheEdge()
        {
            var space = new TurnedBodies("Duna", "Ike");
            var way = new List<OrbitSegment>
            {
                Seg("Duna", 1.0, 2.0, predicted: true), Seg("Ike", 2.0, 3.0, predicted: true), Seg("Sun", 3.0, 4.0, predicted: true),
            };
            Assert.Equal(new[] { "Duna", "Ike" }, OrbitArrivalTurn.EndsWhereItLeaves(way, space).ConvertAll(o => o.bodyName));
            // What was recorded stays, and so does a way that comes back.
            way[2] = Seg("Sun", 3.0, 4.0);
            Assert.Same(way, OrbitArrivalTurn.EndsWhereItLeaves(way, space));
            way[2] = Seg("Sun", 3.0, 4.0, predicted: true);
            way.Add(Seg("Duna", 4.0, 5.0, predicted: true));
            Assert.Same(way, OrbitArrivalTurn.EndsWhereItLeaves(way, space));
            Assert.Null(OrbitArrivalTurn.EndsWhereItLeaves(null, space));
        }

        // catches: a probe or stage let go in the last seconds of a landing that keeps the ship from being turned, because it names
        // the ship by its first recording, which ended long before; and one let go in orbit that is carried although the ship's
        // own orbit is the thing it is drawn against.
        [Theory]
        [InlineData(ReferenceFrame.Absolute, true)]
        [InlineData(ReferenceFrame.OrbitalCheckpoint, false)]
        public void AReleaseRecordedAgainstTheShip_IsAskedAboutWhatTheShipFlewThen(ReferenceFrame shipThen, bool carried)
        {
            var climb = new Recording { RecordingId = "climb", ChainId = "ship", ChainIndex = 0 };
            climb.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Kerbin", 10.0, 20.0));
            var way = new Recording { RecordingId = "way", ChainId = "ship", ChainIndex = 1 };
            way.OrbitSegments.Add(Seg("Duna", 1010.0, 1300.0));
            var down = new Recording { RecordingId = "down", ChainId = "ship", ChainIndex = 2 };
            down.TrackSections.Add(Frames(shipThen, "Duna", 1300.0, 1400.0));
            var otherBranch = new Recording { RecordingId = "other", ChainId = "ship", ChainIndex = 2, ChainBranch = 1 };
            otherBranch.OrbitSegments.Add(Seg("Duna", 1300.0, 1400.0));
            var probe = new Recording { RecordingId = "probe", ParentAnchorRecordingId = "climb" };
            probe.TrackSections.Add(RelativeWithShadow(1310.0, 1310.5, "climb", shadow: false));
            probe.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 1310.5, 1390.0));

            var i = Inputs(EligibleLine());
            i.Members = new List<Recording> { climb, way, down, otherBranch, probe };
            Assert.Equal(OrbitArrivalTurn.CompanionRelativeAnchor, OrbitArrivalTurn.ClassifyLandingCompanion(probe, i, out _));
            i.FollowsAnchorsThroughSplits = true;
            Assert.Equal(carried ? null : OrbitArrivalTurn.CompanionRelativeAnchor,
                OrbitArrivalTurn.ClassifyLandingCompanion(probe, i, out bool turned));
            Assert.Equal(carried, turned);
        }

        /// <summary>
        /// Review C4: a new decline applies only to a rider main's own predicate
        /// (<see cref="OrbitArrivalTurn.HoldsInertialDataAfter"/>) already caught, so no landing main
        /// turns is declined here. Each reason in its fixed order, each on a rider that main
        /// declined as <c>debris-in-orbit-at-target</c>.
        /// </summary>
        [Fact]
        public void Rider_EachDeclineReason_InItsOrder_OnlyForARiderMainAlreadyDeclined()
        {
            var cases = new List<(string reason, Func<Recording> make)>
            {
                (OrbitArrivalTurn.ReasonDebrisUnlinked, () => { var r = OrbitStage(); r.LoopSyncParentIdx = 7; return r; }),
                (OrbitArrivalTurn.ReasonDebrisUnlinked, () => { var r = OrbitStage(); r.LoopSyncParentIdx = -1; return r; }),
                (OrbitArrivalTurn.ReasonDebrisLoopAnchor, () => { var r = OrbitStage(); r.LoopAnchorVesselId = 42u; return r; }),
                (OrbitArrivalTurn.ReasonDebrisReleasedBeforeArrival, () =>
                {
                    var r = OrbitStage();
                    r.OrbitSegments.Insert(0, Seg("Sun", 500.0, Arr));
                    return r;
                }),
                (OrbitArrivalTurn.ReasonDebrisReleasedBeforeArrival, () =>
                {
                    var r = OrbitStage();
                    r.OrbitSegments[0] = Seg("Duna", Arr + 0.5, 1900.0);
                    return r;
                }),
                (OrbitArrivalTurn.ReasonDebrisMoon, () => { var r = OrbitStage(); r.OrbitSegments.Add(Seg("Ike", 1900.0, 2500.0)); return r; }),
                (OrbitArrivalTurn.ReasonDebrisRelativeAnchor, () =>
                {
                    // Anchored on the transfer member over its Duna conic: the anchor-local
                    // fallback would resolve the raw recorded anchor.
                    var r = OrbitStage();
                    r.TrackSections.Add(RelativeWithShadow(1100.0, 1200.0, "tm", shadow: false));
                    return r;
                }),
                (OrbitArrivalTurn.ReasonDebrisRelativeAnchor, () =>
                {
                    var r = OrbitStage();
                    r.TrackSections.Add(RelativeWithShadow(1210.0, 1220.0, "nobody", shadow: false));
                    return r;
                }),
                (OrbitArrivalTurn.ReasonDebrisNotTurnable, () =>
                {
                    // A Relative section with no datum at all.
                    var r = new Recording { RecordingId = "empty", IsDebris = true, LoopSyncParentIdx = 0 };
                    r.TrackSections.Add(new TrackSection
                        { referenceFrame = ReferenceFrame.Relative, startUT = 1200.0, endUT = 1300.0 });
                    return r;
                }),
            };
            foreach (var c in cases)
            {
                Recording rider = c.make();
                var i = RiderInputs(rider);
                Assert.True(OrbitArrivalTurn.HoldsInertialDataAfter(rider, "Duna", Arr, RefOf),
                    c.reason + ": main would not have declined this rider");
                Assert.Equal((OrbitArrivalTurn.LandingRiderKind.Declined, c.reason), Classify(rider, i));
                var outcome = new OrbitArrivalTurn.LandingRiderOutcome();
                Assert.Equal(c.reason, OrbitArrivalTurn.DecideLandingEligibility(i, outcome));
                Assert.Equal(rider.RecordingId, outcome.DeclinedRiderId);
                Assert.Empty(outcome.TurnedRiderIds);
            }

            // A stage that went to Ike too turns like another ship, now that a landing past Ike turns.
            Recording atIke = OrbitStage("ike");
            atIke.OrbitSegments.Add(Seg("Ike", 1900.0, 2500.0));
            OrbitArrivalTurn.LandingEligibilityInputs pastIke = RiderInputs(atIke);
            pastIke.TurnsPastMoons = pastIke.TurnsCompanions = true;
            Assert.Null(OrbitArrivalTurn.DecideLandingEligibility(pastIke, new OrbitArrivalTurn.LandingRiderOutcome()));

            // One whose predicted path leaves Duna only when the flight is over turns too, and ends at the edge.
            atIke.OrbitSegments.Add(Seg("Sun", 2500.0, 2600.0, predicted: true));
            atIke.ParentAnchorRecordingId = "ship";
            Assert.Equal(OrbitArrivalTurn.ReasonDebrisMoon, OrbitArrivalTurn.DecideLandingEligibility(pastIke));
            pastIke.StagesMayLeaveFromUT = 2500.0;
            Assert.Null(OrbitArrivalTurn.DecideLandingEligibility(pastIke));
            // Not while the flight goes on, not one the playback would hold at its last point, and no ship.
            pastIke.StagesMayLeaveFromUT = 2501.0;
            Assert.Equal(OrbitArrivalTurn.ReasonDebrisMoon, OrbitArrivalTurn.DecideLandingEligibility(pastIke));
            pastIke.StagesMayLeaveFromUT = 2500.0;
            atIke.ParentAnchorRecordingId = null;
            Assert.Equal(OrbitArrivalTurn.ReasonDebrisMoon, OrbitArrivalTurn.DecideLandingEligibility(pastIke));
            atIke.ParentAnchorRecordingId = "ship";
            atIke.IsDebris = false;
            Assert.Equal(OrbitArrivalTurn.ReasonDebrisMoon, OrbitArrivalTurn.DecideLandingEligibility(pastIke));

            // A loiter cut that ends after the arrival and after the release (a destination parking
            // stretch the clock excises, the P4 re-timer's shape): before its end the planet stands
            // short of psi by the cut's rotation, so the stage would miss the ship. Checked after
            // the release rule and before the moon rule. A launch-side cut, or a destination cut
            // that ends before the release, leaves the stage turned.
            var cutAfterRelease = new List<double>
                { new GhostPlaybackLogic.LoopCut { StartUT = 1100.0, LengthSeconds = 200.0 }.EndUT };
            Recording cutStage = OrbitStage("cut");
            cutStage.OrbitSegments.Add(Seg("Ike", 1900.0, 2500.0));
            var cutInputs = RiderInputs(cutStage);
            cutInputs.LoiterCutEndUTs = cutAfterRelease;
            Assert.Equal((OrbitArrivalTurn.LandingRiderKind.Declined, OrbitArrivalTurn.ReasonDebrisBeforeLoiterCut),
                Classify(cutStage, cutInputs));
            var cutOutcome = new OrbitArrivalTurn.LandingRiderOutcome();
            Assert.Equal(OrbitArrivalTurn.ReasonDebrisBeforeLoiterCut,
                OrbitArrivalTurn.DecideLandingEligibility(cutInputs, cutOutcome));
            Assert.Equal("cut", cutOutcome.DeclinedRiderId);
            Recording released = OrbitStage("released");
            released.OrbitSegments.Insert(0, Seg("Sun", 500.0, Arr));
            var releasedInputs = RiderInputs(released);
            releasedInputs.LoiterCutEndUTs = cutAfterRelease;
            Assert.Equal(OrbitArrivalTurn.ReasonDebrisReleasedBeforeArrival, Classify(released, releasedInputs).reason);
            foreach (var harmless in new[]
            {
                new GhostPlaybackLogic.LoopCut { StartUT = 100.0, LengthSeconds = 300.0 },
                new GhostPlaybackLogic.LoopCut { StartUT = Arr + 20.0, LengthSeconds = 1200.0 - Arr - 20.0 },
            })
            {
                var hi = RiderInputs(OrbitStage("after"));
                hi.LoiterCutEndUTs = new[] { harmless.EndUT };
                Assert.Equal((OrbitArrivalTurn.LandingRiderKind.Turned, (string)null), Classify(OrbitStage("after"), hi));
            }

            // A turned rider before the declining one is not reported turned on the decline.
            Recording bad = OrbitStage("bad");
            bad.LoopAnchorVesselId = 9u;
            var mixed = new OrbitArrivalTurn.LandingRiderOutcome();
            Assert.Equal(OrbitArrivalTurn.ReasonDebrisLoopAnchor,
                OrbitArrivalTurn.DecideLandingEligibility(RiderInputs(OrbitStage("good"), bad), mixed));
            Assert.Empty(mixed.TurnedRiderIds);
            Assert.Equal("bad", mixed.DeclinedRiderId);
        }

        /// <summary>
        /// Review C4's added cell: every rider main lets through is still let through and is not
        /// listed as turned (an unlinked, a loop-anchored and a moon-only body-fixed stage, and
        /// stages with no data at the target), and over every committed fixture rider the turn is
        /// asked of exactly the riders main's predicate caught.
        /// </summary>
        [Fact]
        public void Rider_EveryRiderMainLetsThrough_IsStillLetThrough()
        {
            var bodyFixedUnlinked = new Recording { RecordingId = "bf", IsDebris = true, LoopSyncParentIdx = -1 };
            bodyFixedUnlinked.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 1200.0, 1300.0));
            var bodyFixedAnchored = new Recording { RecordingId = "bfa", IsDebris = true, LoopAnchorVesselId = 5u };
            bodyFixedAnchored.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Duna", 1200.0, 1300.0));
            var moonBodyFixed = new Recording { RecordingId = "ike", IsDebris = true };
            moonBodyFixed.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Ike", 1200.0, 1300.0));
            var kerbinStage = new Recording { RecordingId = "kerbin", IsDebris = true };
            kerbinStage.OrbitSegments.Add(Seg("Kerbin", 10.0, 200.0));
            var beforeArrival = new Recording { RecordingId = "early", IsDebris = true };
            beforeArrival.OrbitSegments.Add(Seg("Duna", 100.0, Arr));
            foreach (Recording r in new[] { bodyFixedUnlinked, bodyFixedAnchored, moonBodyFixed, kerbinStage, beforeArrival })
            {
                var i = Inputs(EligibleLine(), riders: new List<Recording> { r });
                Assert.Null(OrbitArrivalTurn.DecideLandingEligibility(i)); // main's own answer
                var outcome = new OrbitArrivalTurn.LandingRiderOutcome();
                i.MemberIndices = MemberIdx;
                Assert.Null(OrbitArrivalTurn.DecideLandingEligibility(i, outcome));
                Assert.Empty(outcome.TurnedRiderIds);
                Assert.Equal(OrbitArrivalTurn.LandingRiderKind.Untouched, OrbitArrivalTurn.ClassifyLandingRider(r, i, out _));
            }

            // Every committed fixture's riders, against every target their unit could name.
            int riders = 0, caught = 0;
            foreach (string fx in FixtureCorpus.FixturesWithTrees())
            {
                OptimizerRepeatPassSweepTests.Reset();
                OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fx));
                var committed = RecordingStore.CommittedRecordings.ToList();
                CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
                var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies();
                foreach (Recording r in committed.Where(c => c.IsDebris))
                {
                    foreach (string target in new[] { "Duna", "Eve", "Moho", "Dres", "Eeloo", "Kerbin", "Mun" })
                    {
                        var i = new OrbitArrivalTurn.LandingEligibilityInputs
                        {
                            TargetBody = target, RecordedArrivalUT = r.StartUT - 10.0,
                            MemberIndices = Enumerable.Range(0, committed.Count).ToArray(),
                            Members = committed, LoopRiders = committed,
                            ReferenceBodyOf = b => bodies.ReferenceBodyName(b),
                        };
                        bool main = OrbitArrivalTurn.HoldsInertialDataAfter(r, target, i.RecordedArrivalUT, i.ReferenceBodyOf);
                        var kind = OrbitArrivalTurn.ClassifyLandingRider(r, i, out _);
                        riders++;
                        if (main) caught++;
                        Assert.True(main == (kind != OrbitArrivalTurn.LandingRiderKind.Untouched),
                            fx + " " + r.RecordingId + " on " + target + ": main=" + main + " kind=" + kind);
                    }
                }
            }
            output.WriteLine("fixture riders x targets: " + riders + ", caught by main: " + caught);
            Assert.True(caught > 0);
        }

        [Fact]
        public void Rider_TheDecisionIsReadOnlyAndRepeatable()
        {
            Recording stage = OrbitStage();
            var i = RiderInputs(stage);
            var a = new OrbitArrivalTurn.LandingRiderOutcome();
            var b = new OrbitArrivalTurn.LandingRiderOutcome();
            Assert.Null(OrbitArrivalTurn.DecideLandingEligibility(i, a));
            Assert.Null(OrbitArrivalTurn.DecideLandingEligibility(i, b));
            Assert.Equal(a.TurnedRiderIds, b.TurnedRiderIds);
            Assert.Equal(0, stage.LoopSyncParentIdx);
            Assert.Single(stage.OrbitSegments);
            // The one-argument form answers the same.
            Assert.Null(OrbitArrivalTurn.DecideLandingEligibility(i));
        }

        // ================================================================== the source and the turn

        [Fact]
        public void Source_NamesTheTurnedRiders_AndOnlyATurnedWindowTurnsThem()
        {
            var source = new GhostPlaybackLogic.ArrivalTurnSource("tm", null, default(ReaimMemberKey),
                w => w == 2 ? 0.0 : 37.5, targetBody: "Duna", turnedRiderIds: new[] { "s1", "s2" });
            var plain = new GhostPlaybackLogic.ArrivalTurnSource("tm", null, default(ReaimMemberKey), w => 37.5);
            Assert.Equal(plain.Token, source.Token); // a rider moves no clock: the change key is the member's
            Assert.Equal(2, source.TurnedRiderCount);
            Assert.True(source.IsTurnedRider("s1"));
            Assert.False(source.IsTurnedRider("s3"));
            Assert.False(source.IsTurnedRider(null));
            Assert.Equal("Duna", GhostPlaybackLogic.ResolveLandingTurnRiderBody(source, "s2", 0));
            Assert.Null(GhostPlaybackLogic.ResolveLandingTurnRiderBody(source, "s2", 2)); // declined window
            Assert.Null(GhostPlaybackLogic.ResolveLandingTurnRiderBody(source, "s2", -1));
            Assert.Null(GhostPlaybackLogic.ResolveLandingTurnRiderBody(source, "s3", 0));
            Assert.Null(GhostPlaybackLogic.ResolveLandingTurnRiderBody(plain, "s1", 0));
            Assert.Null(GhostPlaybackLogic.ResolveLandingTurnRiderBody(null, "s1", 0));
        }

        /// <summary>The rider's planet turn is owner ruling R4b's value: on a ground-ending
        /// predicted tail the two are equal, so a rider tail is never turned twice; on every other
        /// orbit piece of the rider body the same replay offset applies; another body, an unstamped
        /// ghost and float dust get none.</summary>
        [Fact]
        public void RiderTurn_IsTheR4bValue_NeverAddedToIt()
        {
            var tail = new MockTrajectory { RecordingId = "s", TerminalStateValue = TerminalState.Destroyed };
            OrbitSegment fall = Seg("Duna", 1260.0, 1500.0, predicted: true);
            tail.OrbitSegments.Add(Seg("Duna", 1200.0, 1260.0));
            tail.OrbitSegments.Add(fall);
            foreach (double knob in new[] { 0.0, -812.25, 1234.5 })
            {
                double r4b = GhostPlaybackLogic.ResolveTailPlanetTurnSeconds(
                    tail, fall, isReplay: true, playbackUT: 1300.0, currentUT: 9.0e6, bodyFixedShiftSeconds: knob);
                Assert.NotEqual(0.0, r4b);
                Assert.Equal(r4b, GhostPlaybackLogic.ResolveLandingRiderTurnSeconds("Duna", "Duna", 1300.0, 9.0e6, knob));
            }
            // R4b leaves a recorded segment alone; the rider turn reaches it.
            Assert.Equal(0.0, GhostPlaybackLogic.ResolveTailPlanetTurnSeconds(
                tail, tail.OrbitSegments[0], true, 1210.0, 9.0e6));
            Assert.Equal(1210.0 - 9.0e6, GhostPlaybackLogic.ResolveLandingRiderTurnSeconds("Duna", "Duna", 1210.0, 9.0e6));
            Assert.Equal(0.0, GhostPlaybackLogic.ResolveLandingRiderTurnSeconds("Duna", "Ike", 1210.0, 9.0e6));
            Assert.Equal(0.0, GhostPlaybackLogic.ResolveLandingRiderTurnSeconds(null, "Duna", 1210.0, 9.0e6));
            Assert.Equal(0.0, GhostPlaybackLogic.ResolveLandingRiderTurnSeconds("Duna", "Duna", 1210.0, 1210.0 + 1e-4));
            Assert.Equal(0.0, GhostPlaybackLogic.ResolveLandingRiderTurnSeconds("Duna", "Duna", 1210.0, double.NaN));
            Assert.Equal(1210.0 - 9.0e6,
                GhostPlaybackLogic.ResolveLandingRiderTurnSeconds("Duna", "Duna", 1210.0, 9.0e6, double.NaN));

            var state = new GhostPlaybackState();
            GhostPlaybackLogic.StampLandingTurnRider(state, "Duna", 5.0e6);
            Assert.Equal("Duna", state.landingTurnRiderBody);
            Assert.Equal(5.0e6, state.landingTurnRiderLiveUT);
            GhostPlaybackLogic.StampLandingTurnRider(state, null, 6.0e6);
            Assert.Null(state.landingTurnRiderBody);
            Assert.True(double.IsNaN(state.landingTurnRiderLiveUT));
            GhostPlaybackLogic.StampLandingTurnRider(null, "Duna", 1.0); // no throw
        }

        // ================================================================== the fixture shapes

        private const string StageId = "w1-dropped-stage";

        /// <summary>Drops a stage from the transfer member in its destination parking orbit (37 %
        /// of the way through it): the same conic from the release, left in orbit (decision D2), on
        /// the unit's clock through the transfer member.</summary>
        private static void DropStageInPark(List<Recording> committed, int tmIndex,
            DescentTriggerDirectPathHazardTests.Shape shape)
            => DropStageInPark(committed, tmIndex, shape, double.NegativeInfinity);

        // The stage leaves on the first target conic of the transfer member that runs past
        // notBeforeUT + 60 s, at 37% of what is left of that conic after notBeforeUT.
        private static void DropStageInPark(List<Recording> committed, int tmIndex,
            DescentTriggerDirectPathHazardTests.Shape shape, double notBeforeUT)
        {
            Recording tm = committed[tmIndex];
            OrbitSegment park = tm.OrbitSegments.Where(s => s.bodyName == shape.Target && s.endUT > notBeforeUT + 60.0)
                .OrderBy(s => s.startUT).First();
            double from = Math.Max(park.startUT, notBeforeUT);
            double release = from + 0.37 * (park.endUT - from);
            OrbitSegment piece = park;
            piece.startUT = release;
            piece.endUT = release + 0.5 * (park.endUT - release);
            var stage = new Recording
            {
                RecordingId = StageId, TreeId = tm.TreeId, VesselName = tm.VesselName + " Debris",
                IsDebris = true, LoopSyncParentIdx = tmIndex, ParentAnchorRecordingId = tm.RecordingId,
                TerminalStateValue = TerminalState.Orbiting, TerminalOrbitBody = shape.Target,
            };
            stage.OrbitSegments.Add(piece);
            RecordingStore.CommittedTrees.First(t => t.Id == tm.TreeId).Recordings[stage.RecordingId] = stage;
            committed.Add(stage);
        }

        // The production turn about the pole, in the stored element frame (z = the spin axis), built
        // by TryBuildTailPlanetTurn from the same three offsets TryResolveTailPlanetTurn reads off a
        // body: the pole, the equator point at body-fixed longitude 0 at the live UT, and that point
        // after ShiftLongitudeDegrees (lon - 360 * shift / T_rot).
        private static GhostPlaybackLogic.TailPlanetTurn StoredFrameTurn(
            in TrajectoryMath.BoundaryFrame.BodyRotation rot, double shiftSeconds, double liveUT)
        {
            double spin = TrajectoryMath.BoundaryFrame.RotationAngleDegAt(rot, liveUT);
            Vector3d pole = new Vector3d(0.0, 0.0, rot.Radius);
            Vector3d equator = TrajectoryMath.BoundaryFrame.BodyFixedCartesian(0.0, spin, 0.0, rot.Radius);
            Vector3d turned = TrajectoryMath.BoundaryFrame.BodyFixedCartesian(
                0.0, spin - 360.0 * shiftSeconds / rot.RotationPeriod, 0.0, rot.Radius);
            Assert.True(GhostPlaybackLogic.TryBuildTailPlanetTurn(pole, equator, turned, out var turn));
            return turn;
        }

        /// <summary>
        /// The hand-off a dropped stage needs, on windows 0 to 20 of each direct landing with a
        /// stage dropped in the destination parking orbit and left there (decision D2): the builder
        /// lists the stage, and at the live UT the stage's clock (the parent's span clock) draws its
        /// release instant,
        /// <list type="bullet">
        /// <item>the body-fixed oracle (review C5): the stage placed with the rider turn lowers, at
        /// the live UT, to the latitude, longitude and altitude its recorded conic had at the
        /// recorded UT (catches a sign flip, a double turn and a hold mismatch);</item>
        /// <item>the stage meets the ship: the turned stage is within 1 m of the ship's drawn
        /// (LAN-turned) conic, read from the resolver's cached window;</item>
        /// <item>a declined window draws the stage as today (no rider body, the drawn conic is the
        /// recorded one).</item>
        /// </list>
        /// The cell runs on windows whose psi lies between 20 and 160 degrees (mod 180), at least
        /// two of them with different psi, where a sign flip or a double turn misses by up to a
        /// planet diameter.
        /// </summary>
        [Theory]
        [InlineData("duna-direct-recorded", 3)]
        [InlineData("eve-orbit-recorded", 3)]
        [InlineData("dres-orbit-recorded", 3)]
        [InlineData("eeloo-orbit-recorded", 3)]
        [InlineData("moho-orbit-recorded", 3)]
        public void DroppedStage_TurnedWindows_FollowTheShip_AndLandOnTheRecordedGround(string fixture, int parkRevs)
        {
            // A destination loiter cut (the P4 re-timer keeps whole parking revolutions out of the
            // clock) leaves the planet short of psi until it ends: a stage released before it follows
            // the ship, and what is recorded over the ground is shifted back by the clock.
            Fixture plain = Load(fixture, parkRevs);
            double notBefore = double.NegativeInfinity;
            if (plain.Unit.LoiterCuts != null)
                foreach (GhostPlaybackLogic.LoopCut cut in plain.Unit.LoiterCuts)
                    if (cut.EndUT > plain.Shape.U.Plan.RecordedArrivalUT)
                        notBefore = Math.Max(notBefore, cut.EndUT);
            if (!double.IsNegativeInfinity(notBefore))
            {
                Fixture early = Load(fixture, parkRevs, assemble: true, afterArrival: DropStageInPark);
                TheStageFollowsTheShip(fixture, early, overItsGround: false);
            }
            TheStageFollowsTheShip(fixture, Load(fixture, parkRevs, assemble: true,
                afterArrival: (c, i, sh) => DropStageInPark(c, i, sh, notBefore)), overItsGround: true);
        }

        private void TheStageFollowsTheShip(string fixture, Fixture f, bool overItsGround)
        {
            DescentTriggerDirectPathHazardTests.Shape s = f.Shape;
            ReaimMissionPlan plan = s.U.Plan;
            Assert.True(plan.LandingTurnEligible, fixture + ": " + plan.LandingTurnDecline);
            Assert.Equal(new[] { StageId }, plan.LandingTurnRiderIds);
            GhostPlaybackLogic.ArrivalTurnSource source = f.Unit.ArrivalTurnSource;
            Assert.NotNull(source);
            Assert.Equal(s.Target, source.TargetBody);
            Assert.True(source.IsTurnedRider(StageId));
            // Review C5 / C8: the stage is drawn on the single span-clock instance, never on the
            // overlap path.
            Assert.False(GhostPlaybackLogic.UnitMemberOverlaps(f.Unit));
            Assert.False(GhostPlaybackLogic.UnitHasUniformCycles(f.Unit));

            Recording stage = s.U.Committed.Single(r => r.RecordingId == StageId);
            Assert.Contains(stage.LoopSyncParentIdx, f.Unit.MemberIndices);
            Assert.DoesNotContain(s.U.Committed.IndexOf(stage), f.Unit.MemberIndices);
            OrbitSegment piece = stage.OrbitSegments[0];
            string target = s.Target;
            var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies();
            var rot = new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = target, Radius = bodies.Radius(target), GravParameter = bodies.GravParameter(target),
                RotationPeriod = f.T, InitialRotationDeg = 37.0, Rotates = true,
            };
            double mu = rot.GravParameter;
            ReaimMemberKey key = f.Unit.ResolveReaimMemberKey(f.Tm.RecordingId, f.Tm.OrbitSegments);

            var units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [f.Unit.OwnerIndex] = f.Unit },
                f.Unit.MemberIndices.ToDictionary(i => i, i => f.Unit.OwnerIndex));

            var rows = new List<string>();
            var probedPsi = new List<double>();
            int turned = 0;
            foreach (double frac in new[] { 0.0, 0.41, 0.93 })
            {
                double t = piece.startUT + frac * (piece.endUT - piece.startUT);
                for (long n = 0; n <= LastWindow; n++)
                {
                    string at = fixture + " w" + n + " f" + frac.ToString("R", IC);
                    double live = DescentTriggerDirectPathHazardTests.ClockLiveAt(f.Unit, n, t, at);
                    Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(f.Unit, live, out double drawnUT, out long c), at);
                    Assert.Equal(n, c);
                    Assert.True(Math.Abs(drawnUT - t) < 1e-3, at + ": drawn " + drawnUT.ToString("R", IC));
                    double psi = f.Psi(n);
                    string riderBody = GhostPlaybackLogic.ResolveLandingTurnRiderBody(source, StageId, n);

                    Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                        key, f.Tm.OrbitSegments, plan, s.U.Schedule,
                        f.Unit.PhaseAnchorUT, f.Unit.SpanStartUT, f.Unit.SpanEndUT, f.Unit.CadenceSeconds, live,
                        out List<OrbitSegment> drawn, out long window), at + ": drawn window");
                    Assert.Equal(n, window);
                    OrbitSegment shipConic = drawn.Single(x => x.bodyName == target && x.startUT <= t && t < x.endUT);
                    Vector3d ship = StoredPosition(shipConic, mu, drawnUT);
                    Vector3d stageAt = StoredPosition(piece, mu, drawnUT);
                    // The recorded ground under the stage at the drawn instant (the clock lands the
                    // drawn UT within a millisecond of t, which is metres at orbital speed).
                    Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                        stageAt, rot, drawnUT, out double lat0, out double lon0, out double alt0));

                    if (psi == 0.0)
                    {
                        Assert.Null(riderBody);
                        Assert.True((ship - stageAt).magnitude < 1e-3, at + ": a declined window draws both as recorded");
                        continue;
                    }
                    turned++;
                    Assert.Equal(target, riderBody);
                    double cutShift = GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(
                        stage.LoopSyncParentIdx, live, drawnUT, units, s.U.Committed.IndexOf(stage));
                    Assert.Equal(overItsGround, cutShift == 0.0);
                    double shift = GhostPlaybackLogic.ResolveLandingRiderTurnSeconds(riderBody, target, drawnUT, live, cutShift);
                    Assert.NotEqual(0.0, shift);
                    Vector3d placed = StoredFrameTurn(rot, shift, live).Apply(Vector3d.zero, stageAt);

                    // The body-fixed oracle: the drawn stage stands over its recorded ground.
                    Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                        placed, rot, live, out double lat, out double lon, out double alt));
                    double groundMiss = (TrajectoryMath.BoundaryFrame.BodyFixedCartesian(lat, lon, alt, rot.Radius)
                        - TrajectoryMath.BoundaryFrame.BodyFixedCartesian(lat0, lon0, alt0, rot.Radius)).magnitude;
                    // The stage follows the ship: the turned stage on the drawn ship conic.
                    double shipMiss = (placed - ship).magnitude;
                    double unturnedMiss = (stageAt - ship).magnitude;
                    rows.Add(string.Format(IC, "w{0} f{1:F2} psi={2:F3} ground={3:G3}m ship={4:G3}m unturned={5:G3}m",
                        n, frac, psi, groundMiss, shipMiss, unturnedMiss));
                    Assert.True(!overItsGround || groundMiss < 1.0, at + ": the stage stands " + groundMiss.ToString("R", IC)
                        + " m off its recorded ground (psi " + psi.ToString("R", IC) + ")");
                    Assert.True(shipMiss < 1.0, at + ": the stage is " + shipMiss.ToString("R", IC)
                        + " m from the ship (psi " + psi.ToString("R", IC) + ")");
                    double m = DescentTriggerDirectPathHazardTests.Mod(psi, 180.0);
                    if (m >= 20.0 && m <= 160.0)
                    {
                        // Not vacuous: unturned, the stage would be far from the ship.
                        Assert.True(unturnedMiss > 1000.0, at + ": unturned only " + unturnedMiss.ToString("R", IC) + " m off");
                        if (!probedPsi.Any(p => Math.Abs(p - psi) < 1e-9))
                            probedPsi.Add(psi);
                    }
                }
            }
            output.WriteLine(string.Join("\n", rows));
            Assert.True(turned > 0, fixture + ": no turned window");
            Assert.True(probedPsi.Count >= 2, fixture + ": windows with psi in [20, 160] mod 180: "
                + string.Join(",", probedPsi.Select(p => p.ToString("F3", IC))));
        }

        /// <summary>Without the source (today's unit) the same stage is not stamped on any window.</summary>
        [Fact]
        public void DroppedStage_OnAUnitWithoutTheTurn_IsDrawnAsToday()
        {
            Fixture f = Load("dres-orbit-recorded", 3, afterArrival: DropStageInPark);
            GhostPlaybackLogic.LoopUnit today = WithoutSource(f.Unit);
            for (long n = 0; n <= LastWindow; n++)
                Assert.Null(GhostPlaybackLogic.ResolveLandingTurnRiderBody(today.ArrivalTurnSource, StageId, n));
        }

        // ================================================================== eve3-landing-stock

        /// <summary>
        /// The committed stock copy of the owner's Eve 3 landing (W1 F1). Its two stages dropped in
        /// Eve's SOI (a Relative release covered by body-fixed frames, an OrbitalCheckpoint, a
        /// recorded and a predicted Eve conic, each ending Destroyed) declined the landing turn on
        /// main (debris-in-orbit-at-target). With the loop-sync links the optimizer pass writes on
        /// every cold load (both stages ride the transfer member's clock through the
        /// parent-anchor chain), the unit is now landing-turn eligible and lists both stages;
        /// without the links (the census load) it declines debris-unlinked and names the stage.
        /// </summary>
        [Fact]
        public void Eve3LandingStock_IsNowEligible_WithBothDroppedStagesTurned()
        {
            const string Fx = "eve3-landing-stock";
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionLoopUnitBuilder.SuppressLogging = false;
            string[] expectedRiders = { "56492f04e4b641cb94b08d480e8ae802", "339541bd066047c0955593b9ebf6dca3" };

            // As the game builds it: the optimizer pass linked the stages.
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(Fx,
                committed => CommittedListOptimizer.PopulateLoopSyncParentIndices(committed));
            ReaimMissionPlan plan = u.Plan;
            Assert.Equal("Eve", plan.TargetBody);
            Assert.False(plan.OrbitArrivalTurnEligible);
            Assert.True(plan.LandingTurnEligible, plan.LandingTurnDecline);
            Assert.Equal(expectedRiders, plan.LandingTurnRiderIds);
            GhostPlaybackLogic.ArrivalTurnSource source = u.Unit.ArrivalTurnSource;
            Assert.NotNull(source);
            Assert.Equal("Eve", source.TargetBody);
            foreach (string id in expectedRiders)
            {
                Assert.True(source.IsTurnedRider(id));
                Recording r = u.Committed.Single(c => c.RecordingId == id);
                Assert.True(r.IsDebris);
                Assert.Equal(u.TransferMemberIndex, r.LoopSyncParentIdx);
            }
            // Its one loiter cut is launch-side (before the SOI entry): the stages are drawn where
            // live minus recorded is already the window's turn.
            Assert.All(u.Unit.LoiterCuts ?? new GhostPlaybackLogic.LoopCut[0],
                cut => Assert.True(cut.EndUT <= plan.RecordedArrivalUT));
            // The Kerbin-side stages ride the clock unchanged and are not listed.
            Assert.Equal(2, source.TurnedRiderCount);
            Assert.False(GhostPlaybackLogic.UnitMemberOverlaps(u.Unit));
            Assert.False(GhostPlaybackLogic.UnitHasUniformCycles(u.Unit));
            Assert.Contains(logLines, l => l.Contains("[Reaim]") && l.Contains("landing turn ELIGIBLE (Kerbin->Eve)")
                && l.Contains("turnedRiders=2 [" + string.Join(",", expectedRiders) + "]"));

            // The census load (no optimizer pass): the stages ride no clock, today's look, named.
            OrbitDepartureTurn.SwitchOffForTesting = true; // the unit's launch end turns
            logLines.Clear();
            OrbitArrivalTurnFixtureTests.LoadedUnit raw = OrbitArrivalTurnFixtureTests.BuildUnit(Fx);
            Assert.False(raw.Plan.LandingTurnEligible);
            Assert.Equal(OrbitArrivalTurn.ReasonDebrisUnlinked, raw.Plan.LandingTurnDecline);
            Assert.Null(raw.Plan.LandingTurnRiderIds);
            Assert.Null(raw.Unit.ArrivalTurnSource);
            Assert.Contains(logLines, l => l.Contains("[Reaim]")
                && l.Contains("landing turn not eligible reason=debris-unlinked rider=" + expectedRiders[0]
                    + " (Kerbin->Eve): today's landing look"));
        }
    }
}
