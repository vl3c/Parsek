using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Step P2 of the departure turn (docs/dev/plans/plan-reaim-departure-restitch.md section 6, todo
    /// REAIM-SOI-EDGE-DEPARTURE-JUMP): which looped re-aimed missions may turn their departures. One
    /// cell per row of the plan's table over a synthetic Kerbin to Duna unit (ascent recording, transfer
    /// recording, a dropped stage), each changing one thing of an eligible unit, and a census of every
    /// re-aimed unit the committed fixtures build through the real builder.
    /// </summary>
    [Collection("Sequential")]
    public class OrbitDepartureTurnEligibilityTests : IDisposable
    {
        private const double Exit = 1000.0, Arrival = 5000.0;
        private const double KerbinDay = 21549.425183;

        private readonly List<string> logLines = new List<string>();

        public OrbitDepartureTurnEligibilityTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ the synthetic unit

        private static string Parent(string b)
        {
            switch (b)
            {
                case "Sun": return "Sun";
                case "Mun": case "Minmus": return "Kerbin";
                case "Ike": return "Duna";
                default: return string.IsNullOrEmpty(b) ? null : "Sun";
            }
        }

        private static OrbitSegment Seg(string body, double start, double end, bool predicted = false)
            => new OrbitSegment { bodyName = body, startUT = start, endUT = end, semiMajorAxis = 800000.0, isPredicted = predicted };

        private static TrajectoryPoint Pt(string body, double ut) => new TrajectoryPoint { ut = ut, bodyName = body };

        private static TrackSection Frames(ReferenceFrame frame, string body, double start, double end,
            string anchorId = null, bool shadow = false) => new TrackSection
        {
            referenceFrame = frame, startUT = start, endUT = end, anchorRecordingId = anchorId,
            environment = SegmentEnvironment.Atmospheric,
            frames = new List<TrajectoryPoint> { Pt(body, start), Pt(body, end) },
            bodyFixedFrames = shadow ? new List<TrajectoryPoint> { Pt(body, start), Pt(body, end) } : null,
        };

        private static TrackSection Checkpoint(string body, double start, double end) => new TrackSection
        {
            referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = start, endUT = end,
            environment = SegmentEnvironment.ExoBallistic,
            checkpoints = new List<OrbitSegment> { Seg(body, start, end) },
        };

        private sealed class Case
        {
            internal readonly Recording Ascent, Transfer, Probe, Stage;
            internal OrbitDepartureTurn.EligibilityInputs In;
            internal readonly List<Recording> Members;
            internal readonly List<Recording> Riders;
            internal readonly List<BranchPoint> Branches = new List<BranchPoint>();

            internal Case()
            {
                Ascent = new Recording { RecordingId = "ascent", RecordedVesselGuid = "a", StartBodyName = "Kerbin" };
                Ascent.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Kerbin", 0.0, 100.0));
                Transfer = new Recording { RecordingId = "tm", RecordedVesselGuid = "a", StartBodyName = "Kerbin" };
                Transfer.TrackSections.Add(Checkpoint("Kerbin", 100.0, 400.0));
                Transfer.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Kerbin", 400.0, 420.0)); // the escape burn
                Transfer.TrackSections.Add(Checkpoint("Kerbin", 420.0, Exit));
                Transfer.TrackSections.Add(Checkpoint("Sun", Exit, Arrival));
                Transfer.OrbitSegments.AddRange(new[]
                {
                    Seg("Kerbin", 100.0, 400.0), Seg("Kerbin", 420.0, Exit), Seg("Sun", Exit, Arrival), Seg("Duna", Arrival, 6000.0),
                });
                // Another controlled vessel left in Kerbin orbit, orbits only (the duna-one shape).
                Probe = new Recording { RecordingId = "probe", RecordedVesselGuid = "b" };
                Probe.TrackSections.Add(Checkpoint("Kerbin", 450.0, 6000.0));
                Probe.OrbitSegments.Add(Seg("Kerbin", 450.0, 6000.0));
                // A stage dropped on the way up: Relative beside the ship with its body-fixed shadow,
                // then a short coast and a predicted fall.
                Stage = new Recording { RecordingId = "stage", IsDebris = true, LoopSyncParentIdx = 0, ParentAnchorRecordingId = "ascent" };
                Stage.TrackSections.Add(Frames(ReferenceFrame.Relative, "Kerbin", 60.0, 70.0, "ascent", shadow: true));
                Stage.OrbitSegments.Add(Seg("Kerbin", 70.0, 80.0));
                Stage.OrbitSegments.Add(Seg("Kerbin", 80.0, 300.0, predicted: true));
                Stage.TerminalStateValue = TerminalState.Destroyed;
                Members = new List<Recording> { Ascent, Transfer, Probe };
                Riders = new List<Recording> { Stage };
                In = new OrbitDepartureTurn.EligibilityInputs
                {
                    LaunchBody = "Kerbin", MissionLaunchBody = "Kerbin", CommonAncestor = "Sun",
                    RecordedSoiExitUT = Exit, RecordedArrivalUT = Arrival, SpanStartUT = 0.0,
                    LaunchDaySeconds = KerbinDay, TransferMember = Transfer, Members = Members, LoopRiders = Riders,
                    MemberIndices = new[] { 0, 1, 2 }, BranchPoints = Branches, LeavesAFallBehind = true, ReferenceBodyOf = Parent,
                };
            }

            internal string Decide() => OrbitDepartureTurn.DecideEligibility(In, out Detail);
            internal string Detail;
        }

        private static void Row(string expected, Action<Case> change, string detail = null)
        {
            var c = new Case();
            Assert.Null(c.Decide()); // the base turns, so the change alone decides
            change(c);
            Assert.Equal(expected, c.Decide());
            if (detail != null)
                Assert.Equal(detail, c.Detail);
        }

        private static BranchPoint Bp(BranchPointType type, double ut, params string[] parents)
            => new BranchPoint { Id = "bp", Type = type, UT = ut, ParentRecordingIds = parents.ToList() };

        // ------------------------------------------------------------------ one cell per row

        [Fact]
        public void ParkedDeparture_WithAscentRecording_ProbeLeftInOrbit_AndDroppedStage_Turns()
        {
            Assert.Null(new Case().Decide());
        }

        [Fact]
        public void DirectAscent_NoParkingOrbit_TurnsWhenAnOrbitReachesTheExit_ElseExitState()
        {
            Row(null, c => { c.Transfer.OrbitSegments.RemoveAt(0); c.Transfer.TrackSections.RemoveAt(0); });
            // No Kerbin orbit within 1 s of the exit; a predicted one does not count; no valid exit.
            Row("exit-state", c => c.Transfer.OrbitSegments[1] = Seg("Kerbin", 420.0, Exit - 2.0));
            Row("exit-state", c => c.Transfer.OrbitSegments[1] = Seg("Kerbin", 420.0, Exit, predicted: true));
            Row("exit-state", c => c.In.RecordedSoiExitUT = double.NaN);
            Row("exit-state", c => c.In.RecordedSoiExitUT = Arrival);
        }

        [Fact]
        public void EarlierRecordingOfTheShip_ThatCannotTurn_DeclinesPieceNotTurnable()
        {
            // Recorded against the probe, whose data over it is an orbit the turn moves.
            Row("piece-not-turnable", c => c.Transfer.TrackSections.Add(
                Frames(ReferenceFrame.Relative, "Kerbin", 460.0, 500.0, "probe")), "tm");
            // Against the ship's own body-fixed ascent: carried by the planet.
            Row(null, c => c.Probe.TrackSections.Add(Frames(ReferenceFrame.Relative, "Kerbin", 20.0, 30.0, "ascent")));
            // An unrecorded coast is bridged by a conic the turn does not reach.
            Row("piece-not-turnable", c =>
            {
                c.Ascent.TrackSections.Clear();
                TrackSection a = Frames(ReferenceFrame.Absolute, "Kerbin", 0.0, 10.0), b = Frames(ReferenceFrame.Absolute, "Kerbin", 90.0, 100.0);
                a.environment = b.environment = SegmentEnvironment.ExoBallistic;
                c.Ascent.TrackSections.Add(a);
                c.Ascent.TrackSections.Add(b);
                Assert.True(OrbitArrivalTurn.HasUnrecordedCoastAfter(c.Ascent, "Kerbin", 0.0, Parent), "fixture has no coast hole");
            }, "ascent");
        }

        [Fact]
        public void DroppedStage_NotOnTheUnitClock_LoopAnchored_OrLiveAnchored_DeclinesDebrisNotTurnable()
        {
            Row("debris-not-turnable", c => c.Stage.LoopSyncParentIdx = -1, "stage");
            Row("debris-not-turnable", c => c.Stage.LoopSyncParentIdx = 7);
            Row("debris-not-turnable", c => c.Stage.LoopAnchorVesselId = 42u);
            Row("debris-not-turnable", c =>
            {
                TrackSection sec = c.Stage.TrackSections[0];
                sec.bodyFixedFrames = null;
                sec.anchorRecordingId = "tm";
                c.Stage.TrackSections[0] = sec;
            });
            // Body-fixed only, or dropped at the target: nothing for the turn to carry.
            Row(null, c => { c.Stage.OrbitSegments.Clear(); c.Stage.LoopSyncParentIdx = -1; });
            Row(null, c =>
            {
                c.Stage.LoopSyncParentIdx = -1;
                c.Stage.TrackSections[0] = Frames(ReferenceFrame.Relative, "Duna", 5100.0, 5110.0, "tm");
                c.Stage.OrbitSegments.Clear();
                c.Stage.OrbitSegments.Add(Seg("Duna", 5110.0, 5200.0));
            });
        }

        [Fact]
        public void OtherVesselWithGroundOrAirDataAfterTheExit_DeclinesLaunchDataAfterExit()
        {
            Row("launch-data-after-exit", c => c.Probe.TrackSections.Add(
                Frames(ReferenceFrame.Absolute, "Kerbin", 2000.0, 2100.0)), "probe");
            // A stage still falling when the ship has left.
            Row("launch-data-after-exit", c => c.Stage.OrbitSegments[1] = Seg("Kerbin", 80.0, 1400.0, predicted: true), "stage");
            // The ship itself back at Kerbin, even in orbit.
            Row("launch-data-after-exit", c => c.Transfer.OrbitSegments.Add(Seg("Kerbin", 9000.0, 9100.0)), "tm");
            // Recorded before the exit: the planet carries it.
            Row(null, c => c.Probe.TrackSections.Insert(0, Frames(ReferenceFrame.Absolute, "Kerbin", 440.0, 450.0)));
        }

        // catches: a wait with something the planet carries still to play after it, and a unit admitted with
        // no orbit left to wait on. Times are before the exit.
        [Fact]
        public void DataInTheLastMinute_MovesTheWaitAfterIt_OrDeclines()
        {
            void Waits(double before, Action<Case> change)
            {
                var c = new Case();
                change(c);
                Assert.Null(c.Decide());
                Assert.Equal(Exit - before, OrbitDepartureTurn.LaunchHoldUT(c.In, out _), 6);
            }
            void Burn(Case c, double from, double to)
            {
                OrbitSegment after = Seg("Kerbin", Exit - to, Exit);
                after.semiMajorAxis += 50000.0; // another orbit, so the samples between are drawn
                c.Transfer.OrbitSegments[1] = Seg("Kerbin", 420.0, Exit - from);
                c.Transfer.OrbitSegments.Insert(2, after);
                c.Transfer.TrackSections[2] = Checkpoint("Kerbin", 420.0, Exit - from);
                c.Transfer.TrackSections.Insert(3, Frames(ReferenceFrame.Absolute, "Kerbin", Exit - from, Exit - to));
                c.Transfer.TrackSections.Insert(4, Checkpoint("Kerbin", Exit - to, Exit));
            }
            Waits(60.0, c => { });
            Waits(60.0, c => Burn(c, 200.0, 61.0));
            Waits(34.0, c => Burn(c, 50.0, 35.0));
            Waits(19.0, c => Burn(c, 31.8, 20.0));
            Waits(1.0, c => Burn(c, 31.8, 2.0));
            Row("no-coast-before-exit", c => Burn(c, 31.8, 1.9), "tm");
            // The same samples between two pieces of ONE orbit are never drawn: the orbit covers them.
            Waits(60.0, c =>
            {
                Burn(c, 31.8, 30.0);
                c.Transfer.OrbitSegments[2] = Seg("Kerbin", Exit - 30.0, Exit);
            });
            // Two touching orbits leave no hole.
            Waits(60.0, c => Burn(c, 20.0, 20.0));
            // Any vessel's data counts: a probe down on the ground, a stage hitting it, points alone.
            Waits(9.0, c => c.Probe.TrackSections.Insert(0, Frames(ReferenceFrame.Absolute, "Kerbin", 440.0, Exit - 10.0)));
            Waits(4.0, c => c.Stage.OrbitSegments[1] = Seg("Kerbin", 80.0, Exit - 5.0, predicted: true));
            Waits(7.0, c =>
            {
                c.Probe.TrackSections.Clear();
                c.Probe.OrbitSegments.Clear();
                c.Probe.Points.Add(Pt("Kerbin", Exit - 8.0));
            });
            Row("no-coast-before-exit", c => c.Probe.TrackSections.Insert(0,
                Frames(ReferenceFrame.Absolute, "Kerbin", 440.0, Exit)), "probe");
            // Not at the launch planet.
            Waits(60.0, c => c.Probe.TrackSections.Insert(0, Frames(ReferenceFrame.Absolute, "Duna", 440.0, Exit - 10.0)));
        }

        [Fact]
        public void DockUndockOrStationAtTheLaunchPlanet_DeclinesLaunchStation()
        {
            Row("launch-station", c => c.Branches.Add(Bp(BranchPointType.Dock, 300.0, "tm")), "Dock@bp");
            // The partner recorded in the mission's own tree is still a station that stays put.
            Row("launch-station", c => c.Branches.Add(Bp(BranchPointType.Dock, 460.0, "tm", "probe")));
            Row("launch-station", c => c.Branches.Add(Bp(BranchPointType.Undock, 0.0, "ascent")));
            Row("launch-station", c => c.Branches.Add(Bp(BranchPointType.InventoryTransfer, 300.0, "tm")));
            Row("launch-station", c => c.Branches.Add(Bp(BranchPointType.Board, 300.0, "tm")));
            // The probe docks at Kerbin after the ship has left.
            Row("launch-station", c => c.Branches.Add(Bp(BranchPointType.Dock, 3000.0, "probe")));
            // The extraction or a route's origin names it; a section recorded against a foreign vessel.
            Row("launch-station", c => c.In.HasLaunchStation = true);
            Row("launch-station", c =>
            {
                TrackSection sec = Frames(ReferenceFrame.Relative, "Kerbin", 300.0, 340.0);
                sec.anchorVesselId = 99u;
                c.Transfer.TrackSections.Add(sec);
            }, "tm");
            // The base that built the ship is where its flight starts.
            Row(null, c =>
            {
                BranchPoint build = Bp(BranchPointType.InventoryTransfer, 300.0, "tm");
                build.SplitCause = BranchPoint.ShipyardSplitCause;
                c.Branches.Add(build);
            });
            // Not stations: a dock at the target, a stage separation, a kerbal back aboard, a dock of
            // another vessel or before the replayed span.
            Row(null, c => c.Branches.Add(Bp(BranchPointType.Dock, 5500.0, "tm")));
            Row(null, c => c.Branches.Add(Bp(BranchPointType.JointBreak, 60.0, "ascent")));
            Row(null, c => c.Branches.Add(Bp(BranchPointType.Board, 300.0, "tm", "kerbal")));
            Row(null, c => c.Branches.Add(Bp(BranchPointType.Dock, 300.0, "someone-else")));
            Row(null, c => c.Branches.Add(Bp(BranchPointType.Dock, -50.0, "ascent")));
        }

        // catches: the flight's own probe taken for a station when it undocks (todo LOOP-PROBE-LEFT-AT-KERBIN-STOPS-THE-TURNS); one
        // own joint clearing a station's; an own ship docked at after the way out, when the ship is back.
        [Fact]
        public void AJointOfTheFlightsOwnShips_OnTheWayOut_IsNoStation()
        {
            void Own(string expected, params BranchPoint[] joints) => Row(expected, c =>
            {
                c.Branches.AddRange(joints);
                c.In.IsBetweenOwnShips = bp => ReferenceEquals(bp, joints[0]);
            });
            Own(null, Bp(BranchPointType.Undock, 300.0, "tm"));
            Own(null, Bp(BranchPointType.Dock, 300.0, "tm", "probe"));
            Own("launch-station", Bp(BranchPointType.Undock, 300.0, "tm"), Bp(BranchPointType.Dock, 350.0, "tm"));
            Own("launch-station", Bp(BranchPointType.Dock, 3000.0, "tm", "probe"));
        }

        // catches: a base on the ground taken for a station in space (a start from Moho's base kept whole days of Moho); a
        // station in space let through because the ship also met a base.
        [Fact]
        public void ABaseOnTheGround_TurnsWithItsPlanet_AndAStationInSpaceDoesNot()
        {
            void Meets(string expected, bool onTheGround, bool aBase, bool dockIsAStation = false)
            {
                Row(expected, c =>
                {
                    BranchPoint undock = Bp(BranchPointType.Undock, 0.0, "ascent");
                    c.Branches.Add(undock);
                    if (dockIsAStation)
                        c.Branches.Add(Bp(BranchPointType.Dock, 300.0, "tm"));
                    c.In.HappensOnTheGround = bp => onTheGround && ReferenceEquals(bp, undock);
                    // Pushed off at the undock, the ship is written against the base for its first second.
                    TrackSection sec = Frames(ReferenceFrame.Relative, "Kerbin", 0.0, 1.0, "base row", shadow: true);
                    c.Ascent.TrackSections.Insert(0, sec);
                    c.In.MeetsABase = (r, s) => aBase && ReferenceEquals(r, c.Ascent) && s.anchorVesselId == sec.anchorVesselId;
                });
            }
            Meets(null, onTheGround: true, aBase: true);
            Meets("launch-station", onTheGround: false, aBase: true);
            Meets("launch-station", onTheGround: true, aBase: false);
            Meets("launch-station", onTheGround: true, aBase: true, dockIsAStation: true);
        }

        [Fact]
        public void MoonAtTheLaunchEnd_DeclinesLaunchMoon()
        {
            // The mission starts at the Mun; its transfer row still says Kerbin.
            Row("launch-moon", c => c.In.MissionLaunchBody = "Mun", "start=Mun");
            Row("launch-moon", c => c.In.LaunchBody = c.In.MissionLaunchBody = "Mun");
            // A pass by the Mun on the way out, and the probe's.
            Row("launch-moon", c => c.Transfer.OrbitSegments.Insert(1, Seg("Mun", 430.0, 600.0)), "tm");
            Row("launch-moon", c => c.Probe.OrbitSegments.Add(Seg("Minmus", 3000.0, 3500.0)), "probe");
            // The target's moon is no launch moon.
            Row(null, c => c.Transfer.OrbitSegments.Add(Seg("Ike", 5500.0, 5600.0)));
        }

        [Fact]
        public void SolarPark_MoonToMoon_LaunchDay_LoopAnchor_NoTransferMember_FallPastSpan_Decline()
        {
            Row("solar-park", c => c.In.DepartedFromHeliocentricPark = true);
            Row("not-heliocentric", c => c.In.CommonAncestor = "Jool");
            Row("no-transfer-member", c => c.In.TransferMember = null);
            Row("loop-anchor", c => c.Probe.LoopAnchorVesselId = 42u, "probe");
            // A fall past the mission's end stands in the way of a launch that waits before the exit, and of no other.
            Row("fall-past-span", c => c.In.FallsPastSpan = true);
            Row(null, c => { c.In.FallsPastSpan = true; c.In.LaunchTimeTurns = true; });
            Row("fall-past-span", c => { c.In.FallsPastSpan = true; c.In.LaunchTimeTurns = true; c.In.LeavesAFallBehind = false; });
            foreach (double day in new[] { 0.0, double.NaN, double.PositiveInfinity, 1210000.0, 100000.5 })
                Row("launch-day", c => c.In.LaunchDaySeconds = day);
            // A longer day passes for a ship that coasts out to the exit for as long (Plock: a day of 106,310 s, four days
            // out), also when that coast is in the row before the transfer's, cut at the edge.
            foreach (bool cut in new[] { false, true })
            {
                void CoastsFor(Case c, double seconds, double day)
                {
                    c.In.LaunchDaySeconds = day;
                    c.Transfer.OrbitSegments.RemoveRange(0, 2);
                    if (cut)
                        c.Ascent.OrbitSegments.Add(Seg("Kerbin", Exit - seconds, Exit));
                    else
                        c.Transfer.OrbitSegments.Insert(0, Seg("Kerbin", Exit - seconds, Exit));
                }
                Row(null, c => CoastsFor(c, 120000.0, 106310.0));
                Row("launch-day", c => CoastsFor(c, 120000.0, 130000.0));
            }
            // Where the launch time is the turn nothing waits: neither the day nor a coast to wait on is asked for, and the
            // rest of the rules stand.
            void Turns(Case c)
            {
                c.In.LaunchTimeTurns = true;
                c.In.LaunchDaySeconds = 1210000.0;
                c.Ascent.OrbitSegments.Clear();
                c.Transfer.OrbitSegments.RemoveRange(0, 2);
                c.Transfer.OrbitSegments.Insert(0, Seg("Kerbin", Exit - 0.5, Exit));
            }
            Row("launch-day", c => { Turns(c); c.In.LaunchTimeTurns = false; });
            Row("no-coast-before-exit", c => { Turns(c); c.In.LaunchTimeTurns = false; c.In.LaunchDaySeconds = KerbinDay; });
            Row(null, Turns);
            Row("loop-anchor", c => { Turns(c); c.Probe.LoopAnchorVesselId = 42u; }, "probe");
            // Duna, Eve and a retrograde planet pass.
            foreach (double day in new[] { 65517.859, 80500.0, -KerbinDay })
                Row(null, c => c.In.LaunchDaySeconds = day);
        }

        // catches: a stage escaping the target that refuses the loop; one that crosses beside the kept leg, or the
        // way home, let through; the falling copies per launch of an ordinary aimed loop dropped.
        [Fact]
        public void AKeptFirstLeg_AllowsAStageLeavingTheTarget_AndAFallPastTheSpan()
        {
            void Kept(string expected, Action<Case> change, string detail = null)
                => Row(expected, c => { c.In.KeepsFirstLeg = true; change(c); }, detail);
            Kept(null, c => { });
            Kept(null, c => c.Riders.Add(AtSun("late", true, Arrival + 10.0)));
            Kept(KeptFirstLeg.ReasonOtherAtSun, c => c.Riders.Add(AtSun("early", true, Arrival - 10.0)), "early");
            Kept(KeptFirstLeg.ReasonOtherAtSun, c => c.Members.Add(AtSun("home", false, Arrival + 10.0)), "home");
            Kept(null, c => c.In.FallsPastSpan = true);
            Kept(null, c => { c.In.LaunchOrbitOnly = true; c.In.FallsPastSpan = true; });
            Kept("fall-past-span", c => { c.In.LaunchOrbitOnly = true; c.In.FallsPastSpan = true; c.In.LeavesAFallBehind = false; });
            Kept(null, c => { c.In.LaunchTimeTurns = true; c.In.FallsPastSpan = true; });
        }

        // catches: a launch that turns where it stands refused for a wait it does not have.
        [Fact]
        public void AFlightThatStartsInOrbit_MayTurn_AndNeedsNoCoastBeforeTheExit()
        {
            Row(null, c => c.In.LaunchOrbitOnly = true);
            Action<Case> samplesUpToTheExit =
                c => c.Probe.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Kerbin", 990.0, Exit));
            Row("no-coast-before-exit", samplesUpToTheExit, "probe");
            Row(null, c => { c.In.LaunchOrbitOnly = true; samplesUpToTheExit(c); });
            Row(null, c => { c.In.LaunchOrbitOnly = true; c.In.FallsPastSpan = true; });
        }

        private static Recording AtSun(string id, bool debris, double startUT)
        {
            var r = new Recording { RecordingId = id, IsDebris = debris, LoopSyncParentIdx = 1, ExplicitStartUT = startUT };
            r.OrbitSegments.Add(Seg("Duna", startUT, startUT + 50.0));
            r.OrbitSegments.Add(Seg("Sun", startUT + 50.0, startUT + 110.0));
            return r;
        }

        [Fact]
        public void TheFirstFailingReason_InTheFixedOrder_IsTheOneNamed()
        {
            // Every row broken at once, then healed from the front: the reasons come out in order.
            var c = new Case();
            c.In.TransferMember = null;
            c.In.CommonAncestor = "Jool";
            c.In.DepartedFromHeliocentricPark = true;
            c.In.MissionLaunchBody = "Mun";
            c.In.HasLaunchStation = true;
            c.Probe.LoopAnchorVesselId = 42u;
            c.In.LaunchDaySeconds = 0.0;
            c.In.RecordedSoiExitUT = double.NaN;
            c.Probe.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Kerbin", 990.0, Exit));
            c.Probe.TrackSections.Add(Frames(ReferenceFrame.Absolute, "Kerbin", 2000.0, 2100.0));
            c.Transfer.TrackSections.Add(Frames(ReferenceFrame.Relative, "Kerbin", 460.0, 500.0, "probe"));
            c.Stage.LoopSyncParentIdx = -1;
            c.In.FallsPastSpan = true;
            var heals = new (string reason, Action heal)[]
            {
                ("no-transfer-member", () => c.In.TransferMember = c.Transfer),
                ("not-heliocentric", () => c.In.CommonAncestor = "Sun"),
                ("solar-park", () => c.In.DepartedFromHeliocentricPark = false),
                ("launch-moon", () => c.In.MissionLaunchBody = "Kerbin"),
                ("launch-station", () => c.In.HasLaunchStation = false),
                ("loop-anchor", () => c.Probe.LoopAnchorVesselId = 0u),
                ("launch-day", () => c.In.LaunchDaySeconds = KerbinDay),
                ("exit-state", () => c.In.RecordedSoiExitUT = Exit),
                ("launch-data-after-exit", () => c.Probe.TrackSections.RemoveAt(2)),
                ("no-coast-before-exit", () => c.Probe.TrackSections.RemoveAt(1)),
                ("piece-not-turnable", () => c.Transfer.TrackSections.RemoveAt(4)),
                ("debris-not-turnable", () => c.Stage.LoopSyncParentIdx = 0),
                ("fall-past-span", () => c.In.FallsPastSpan = false),
            };
            foreach (var (reason, heal) in heals)
            {
                Assert.Equal(reason, c.Decide());
                heal();
            }
            Assert.Null(c.Decide());
        }

        // ------------------------------------------------------------------ digest and builder

        // catches: two units differing only in the stamp sharing a cached window.
        [Fact]
        public void TheStamp_IsInTheWindowDigest()
        {
            var plan = new ReaimMissionPlan { Supported = true, LaunchBody = "Kerbin", TargetBody = "Duna" };
            var sched = default(ReaimWindowPlanner.ReaimWindowSchedule);
            ulong none = ReaimWindowDigest.Compute(null, plan, sched);
            plan.DepartureTurnDecline = "launch-station";
            ulong declined = ReaimWindowDigest.Compute(null, plan, sched);
            plan.DepartureTurnDecline = null;
            plan.DepartureTurnEligible = true;
            ulong eligible = ReaimWindowDigest.Compute(null, plan, sched);
            plan.DepartureTurnInPlace = true;
            Assert.NotEqual(eligible, ReaimWindowDigest.Compute(null, plan, sched));
            plan.DepartureTurnInPlace = false;
            plan.DepartureTurnHoldUT = 940.0;
            ulong waits = ReaimWindowDigest.Compute(null, plan, sched);
            Assert.Equal(4, new HashSet<ulong> { none, declined, eligible, waits }.Count);
        }

        private static readonly string[] Census =
        {
            "dres-orbit-recorded f0c17a69 launch-time-turns",
            "duna-aerocapture-recorded 70723b19 launch-time-turns",
            "duna-depot-undocked 3daf0cff launch-time-turns", // the interbody flight below, alone in its save
            "duna-direct-landing-recorded d7c1c298 launch-time-turns",
            "duna-direct-recorded ccb5e4af launch-time-turns",
            "duna-ike-recorded ccb5e4af launch-time-turns",
            "duna-ike-recorded-career ccb5e4af launch-time-turns",
            "duna-ike-recorded-replay-scope ccb5e4af launch-time-turns",
            "duna-long-park-landing-recorded 5d738093 launch-time-turns",
            "duna-one-recorded 1ccdb192 launch-time-turns",
            "duna-park-recorded ced78481 launch-time-turns",
            "duna-second-station 3daf0cff launch-time-turns", // duna-depot-undocked's flight again
            "duna-slow-trip-recorded bdb939d1 ELIGIBLE",
            "duna-station-ike-recorded 3daf0cff launch-time-turns", // the same flight, on to Ike
            "duna-station-landing-recorded 3daf0cff launch-time-turns", // the same flight, landed at Duna
            "duna-two-stations-recorded 3daf0cff launch-time-turns", // the same flight, on to a second station
            "duna3-landing-stock 3b58b100 launch-time-turns",
            "eeloo-orbit-recorded d4ce5c45 launch-time-turns",
            "eve-gilly-recorded 16af6b5e launch-moon", // 54 minutes inside the Mun's SOI on the way out
            "eve-orbit-recorded 16af6b5e launch-moon", // the same flight
            "eve3-landing-stock 2361705a launch-time-turns",
            "ike-first-station 3daf0cff launch-time-turns", // duna-station-ike-recorded's flight again
            "ike-station-recorded 3daf0cff launch-time-turns", // that flight, docked at the station round Ike
            "interbody-route-recorded 54c5efe5 launch-time-turns",
            "interbody-route-recorded 3daf0cff launch-time-turns", // docks at its depot at Duna, not at Kerbin
            "jool-bop-recorded 6ec68e87 launch-time-turns",
            "jool-fast-trip-recorded 2187e593 ELIGIBLE", // starts in orbit: turns where it stands
            "jool-laythe-bop-recorded 6ec68e87 launch-time-turns",
            "jool-laythe-recorded 6ec68e87 launch-time-turns",
            "jool-orbit-recorded 6ec68e87 launch-time-turns",
            "jool-pol-recorded 6ec68e87 launch-time-turns",
            "jool-tour-recorded 6ec68e87 launch-time-turns",
            "jool-tylo-recorded 6ec68e87 launch-time-turns",
            "jool-vall-recorded 6ec68e87 launch-time-turns",
            "kerbin-return-recorded 6c0002fe ELIGIBLE", // leaves Jool
            "minmus-duna-recorded d06940fe launch-moon", // straight from Minmus
            "minmus-ground-duna-recorded 6a3e28e5 launch-moon", // from the ground of Minmus
            "minmus-kpark-duna-recorded 3f264913 launch-moon", // started at Minmus, went by a Kerbin park
            "moho-orbit-recorded da917056 launch-time-turns",
            "moho2-landing-stock c173a690 launch-time-turns", // a stage falls on past the mission's end
            "mun-duna-recorded 8ce4f418 launch-moon", // straight from the Mun
        };

        /// <summary>The committed fixtures with a mission that leaves Kerbin and whose departures may turn: by the wait at the edge,
        /// which their readers test with <c>GroundLaunch.OffForTesting</c>, or by the launch hour.</summary>
        internal static IEnumerable<string> EligibleFixtures()
            => Census.Where(r => (r.EndsWith(" ELIGIBLE", StringComparison.Ordinal) || r.EndsWith(" launch-time-turns", StringComparison.Ordinal))
                && !r.StartsWith("kerbin-return-recorded ", StringComparison.Ordinal)).Select(r => r.Split(' ')[0]).Distinct();

        /// <summary>
        /// Every re-aimed unit the committed fixtures build, with its departure turn decision and the
        /// one Info line that says it. The dropped stages are linked to the ship's clock first, as the
        /// game's optimizer pass links them on every load.
        /// </summary>
        [Fact]
        public void EveryCommittedReaimUnit_DepartureTurnDecision_IsPinned_AndLoggedOnce()
        {
            var rows = new List<string>();
            using (new StockReaimBodies())
            foreach (string fx in FixtureCorpus.FixturesWithTrees())
            {
                OptimizerRepeatPassSweepTests.Reset();
                OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fx));
                CommittedListOptimizer.PopulateLoopSyncParentIndices(RecordingStore.CommittedRecordings);
                var trees = RecordingStore.CommittedTrees.ToList();
                var committed = RecordingStore.CommittedRecordings.ToList();
                foreach (RecordingTree tree in trees)
                {
                    logLines.Clear();
                    ParsekLog.TestSinkForTesting = line => logLines.Add(line);
                    MissionLoopUnitBuilder.SuppressLogging = false;
                    var mission = new Mission("m-" + tree.Id, tree.Id, fx)
                    {
                        LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0
                    };
                    bool built = MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, trees, committed, 30.0,
                        new OrbitArrivalTurnFixtureTests.RotatingStockBodies(), TransitedBodyRotationMode.Loose,
                        false, out GhostPlaybackLogic.LoopUnit unit);
                    MissionLoopUnitBuilder.SuppressLogging = true;
                    string[] lines = logLines.Where(l => l.Contains("departure turn ")).ToArray();
                    if (!built || !unit.IsReaim)
                    {
                        Assert.Empty(lines);
                        continue;
                    }
                    ReaimMissionPlan plan = unit.ReaimPlan.Value;
                    Assert.Equal(plan.DepartureTurnEligible, plan.DepartureTurnDecline == null);
                    string line = Assert.Single(lines);
                    Assert.Contains("[INFO][Reaim]", line);
                    Assert.Contains(plan.DepartureTurnEligible
                        ? "departure turn ELIGIBLE (" + plan.LaunchBody + "->"
                        : "departure turn not eligible reason=" + plan.DepartureTurnDecline + " ", line);
                    rows.Add(fx + " " + tree.Id.Substring(0, 8) + " " + (plan.DepartureTurnDecline ?? "ELIGIBLE"));
                }
            }
            Assert.True(Census.SequenceEqual(rows), "census changed:\n" + string.Join("\n", rows));
        }
    }
}
