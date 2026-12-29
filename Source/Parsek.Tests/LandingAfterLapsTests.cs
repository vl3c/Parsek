using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;
using D = Parsek.Tests.StationLadderDirectCoastTests;
using MemberWindow = Parsek.GhostPlaybackLogic.LoopUnit.MemberWindow;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// A landing after laps a launch added or left out (todo LOOP-EXTRA-LAPS-MOVE-A-LATER-LANDING): pad,
    /// parking laps, a dock, a last orbit, a landing. Every distance is this file's own sum from the live
    /// time, the recorded instant and the planet's day, never the product's.
    /// </summary>
    [Collection("Sequential")]
    public partial class LandingAfterLapsTests : IDisposable
    {
        private const double Day = 21549.425, Mu = StationMeetingPointTests.KerbinMu, Radius = 600000.0;
        private const double RunStart = 500.0, DockUT = 13000.0, UndockUT = 13500.0,
            LastEnd = 17000.0, TouchdownUT = 17900.0, End = 18000.0;
        private const double ParkSma = 700000.0, StationSma = 720000.0;
        private static readonly double Lap = D.LapOf(ParkSma);
        private static readonly double RunEnd = RunStart + 4.3 * Lap;

        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();

        public LandingAfterLapsTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class Bodies : IBodyInfo, IBodyOrbitLimitsSource
        {
            private readonly OrbitArrivalTurnFixtureTests.RotatingStockBodies stock =
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true);
            internal double KerbinDay = Day;
            public double RotationPeriod(string b) => b == "Kerbin" ? KerbinDay : stock.RotationPeriod(b);
            public double OrbitPeriod(string b) => stock.OrbitPeriod(b);
            public string ReferenceBodyName(string b) => stock.ReferenceBodyName(b);
            public double SoiRadius(string b) => stock.SoiRadius(b);
            public double OrbitalVelocity(string b) => stock.OrbitalVelocity(b);
            public double GravParameter(string b) => b == "Kerbin" ? Mu : stock.GravParameter(b);
            public double Radius(string b) => stock.Radius(b);
            public bool TryGetVesselOrbit(uint pid, string guid, out double period, out string body)
            {
                period = double.NaN;
                body = null;
                return false;
            }
            public bool TryGetOrbitLimits(string b, out BodyOrbitLimits limits)
            {
                limits = D.Kerbin();
                return b == "Kerbin";
            }
        }

        // ------------------------------------------------------------------ the flight

        private static OrbitSegment Orbit(double start, double end, double sma = ParkSma, double inclination = 0.0)
            => new OrbitSegment
            {
                startUT = start, endUT = end, bodyName = "Kerbin", semiMajorAxis = sma, inclination = inclination,
                longitudeOfAscendingNode = 12.0, argumentOfPeriapsis = 40.0, meanAnomalyAtEpoch = 2.9, epoch = 100.0,
            };

        private static TrajectoryPoint At(double ut, string body = "Kerbin")
            => new TrajectoryPoint { ut = ut, bodyName = body, latitude = 1.0, longitude = 20.0 };

        private static TrackSection Section(SegmentEnvironment kind, double start, double end)
            => new TrackSection
            {
                startUT = start, endUT = end, environment = kind, referenceFrame = ReferenceFrame.Absolute,
                frames = new List<TrajectoryPoint> { At(start), At(end) }, checkpoints = new List<OrbitSegment>(),
            };

        private static Recording Ship(double inclination = 0.0, bool lands = true)
        {
            var ship = new Recording { RecordingId = "ship", VesselName = "ship", VesselPersistentId = 5u };
            ship.TrackSections.Add(Section(SegmentEnvironment.Atmospheric, 0.0, 400.0));
            ship.OrbitSegments.Add(Orbit(RunStart, RunEnd, inclination: inclination));
            ship.OrbitSegments.Add(Orbit(UndockUT + 50.0, LastEnd, inclination: inclination));
            if (lands)
            {
                ship.TrackSections.Add(Section(SegmentEnvironment.Atmospheric, LastEnd + 400.0, TouchdownUT));
                ship.TrackSections.Add(Section(SegmentEnvironment.SurfaceStationary, TouchdownUT, End));
                ship.TerminalStateValue = TerminalState.Landed;
            }
            foreach (TrackSection s in ship.TrackSections)
                ship.Points.AddRange(s.frames);
            ship.ExplicitStartUT = 0.0;
            ship.ExplicitEndUT = End;
            return ship;
        }

        private static PhasingKnobInput Run(params GhostPlaybackLogic.LoopCut[] leftOut) => new PhasingKnobInput
        {
            RunStartUT = RunStart, RunEndUT = RunEnd, PeriodSeconds = Lap, RecordedRevs = 4,
            StaticCuts = leftOut, SpanSeconds = End, BodyName = "Kerbin",
        };

        private static ConstraintExtraction Extraction(double timedTo = DockUT) => new ConstraintExtraction
        {
            Support = Support.Supported, LaunchBodyName = "Kerbin", UT0 = 0.0,
            Constraints = new List<PhaseConstraint>
            {
                new PhaseConstraint
                {
                    Kind = ConstraintKind.Rotation, BodyName = "Kerbin", PeriodSeconds = Day, PhaseOffsetSeconds = 0.0,
                },
                new PhaseConstraint
                {
                    Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin", PeriodSeconds = D.LapOf(StationSma),
                    PhaseOffsetSeconds = timedTo, AnchorVesselPid = 42,
                },
            },
        };

        private static PhasingKnobInput Keep(
            List<Recording> committed, PhasingKnobInput run, ConstraintExtraction extraction,
            Dictionary<int, MemberWindow> windows = null, RecordingTree tree = null, double day = Day, bool knowsLoneStands = true)
            => MissionLoopUnitBuilder.KeepLandingInPlace(
                run, new Mission("m", "t", "laps"), tree ?? new RecordingTree { Id = "t" }, extraction, default(StationLockResult),
                windows ?? Enumerable.Range(0, committed.Count).ToDictionary(
                    i => i, i => new MemberWindow(committed[i].StartUT, committed[i].EndUT)),
                committed, new Bodies { KerbinDay = day }, knowsLoneStands);

        private static MissionRelaunchSchedule Schedule(ConstraintExtraction x, PhasingKnobInput run)
        {
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                x.Constraints, x.Support, x.UT0, 0.0, new Bodies(), out MissionRelaunchSchedule schedule, 0.0,
                x.LaunchBodyName, TransitedBodyRotationMode.Tight, run));
            return schedule;
        }

        private static GhostPlaybackLogic.LoopUnitSet Set(MissionRelaunchSchedule schedule, int members, double first)
        {
            int[] all = Enumerable.Range(0, members).ToArray();
            return new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit>
                {
                    [0] = new GhostPlaybackLogic.LoopUnit(0, all, 0.0, End, End, first, End, null, schedule, null, null),
                },
                all.ToDictionary(i => i, i => 0));
        }

        // What the scenes read at a live time.
        private struct Drawn
        {
            public double LoopUT, Lead, Shift;
        }

        private static Drawn Read(GhostPlaybackLogic.LoopUnitSet units, List<Recording> committed, int member, double live)
        {
            Assert.True(units.TryGetUnitForMember(member, out GhostPlaybackLogic.LoopUnit unit));
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, live, out double loopUT, out _));
            return new Drawn
            {
                LoopUT = loopUT,
                Lead = GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(member, live, loopUT, units, committed[member]),
                Shift = GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(member, live, loopUT, units),
            };
        }

        private static double LaunchUT(MissionRelaunchSchedule s, long k)
        {
            Assert.True(s.TryGetLaunchUT(k, out double ut));
            return ut;
        }

        // The live time of a launch at which its clock reads a recorded instant after every wait.
        private static double LiveAtEnd(MissionRelaunchSchedule s, long k, double ut)
        {
            Assert.True(s.TryGetLaunchTiming(k, out LaunchTimingEntry t));
            return LaunchUT(s, k) + t.EffectiveSpanSeconds - (End - ut);
        }

        private static double GroundMeters(double seconds)
            => Math.Abs(2.0 * Math.PI * Radius * Math.Cos(Math.PI / 180.0) * seconds / Day);

        // ------------------------------------------------------------------ the defect and its fix

        // catches: a landing drawn as far from its place as the planet turned in the changed laps.
        [Fact]
        public void TheLandingIsDrawnWhereItWasRecorded_WhateverLapsTheLaunchChanged()
        {
            var committed = new List<Recording> { Ship() };
            ConstraintExtraction x = Extraction();
            MissionRelaunchSchedule before = Schedule(x, Run()), after = Schedule(x, Keep(committed, Run(), x));
            GhostPlaybackLogic.LoopUnitSet old = Set(before, 1, before.FirstLaunchUT), now = Set(after, 1, after.FirstLaunchUT);
            double worstOld = 0.0;
            var laps = new HashSet<long>();
            for (long k = 0; k < 12; k++)
            {
                Drawn o = Read(old, committed, 0, LiveAtEnd(before, k, TouchdownUT));
                worstOld = Math.Max(worstOld, GroundMeters(o.Shift));

                double live = LiveAtEnd(after, k, TouchdownUT);
                Drawn n = Read(now, committed, 0, live);
                after.TryGetLaunchTiming(k, out LaunchTimingEntry t);
                laps.Add(t.KeptRevs - 4);
                output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "launch {0}: laps {1:+0;-0;0} before: {2:F0} m beside; now laps {3:+0;-0;0} wait {4:F1} s, {5:F3} m",
                    k, Math.Round(o.Shift / Lap), GroundMeters(o.Shift), t.KeptRevs - 4,
                    after.Landing.WaitSeconds(t.KeptRevs - 4), GroundMeters(n.Shift)));
                Assert.Equal(TouchdownUT, n.LoopUT, 3);
                Assert.True(GroundMeters(n.Shift) < 0.01);
                Assert.Equal(0.0, n.Lead);
                Assert.InRange(after.Landing.WaitSeconds(t.KeptRevs - 4), 0.0, 1.2 * Lap);
                if (k > 0)
                    Assert.True(LaunchUT(after, k) >= LaunchUT(after, k - 1)
                        + (after.TryGetLaunchTiming(k - 1, out LaunchTimingEntry p) ? p.EffectiveSpanSeconds : 0.0) - 1e-3);
            }
            Assert.True(laps.Count > 1, "the launches change their laps");
            Assert.True(worstOld > 100000.0, "worst before: " + worstOld.ToString("F0", CultureInfo.InvariantCulture));
            Assert.Contains(logLines, l => l.Contains("[Mission]") && l.Contains("landing after its laps: [landingWait=[at="));
        }

        // catches: a wait that ends with the ship anywhere but over the place its way down begins, the
        // dock's own laps shift lost by it, and orbits after it left where the recording had them.
        [Fact]
        public void TheShipIsOverTheStartOfItsWayDown_WhenTheWaitEnds()
        {
            var committed = new List<Recording> { Ship() };
            ConstraintExtraction x = Extraction();
            MissionRelaunchSchedule s = Schedule(x, Keep(committed, Run(), x));
            GhostPlaybackLogic.LoopUnitSet units = Set(s, 1, s.FirstLaunchUT);
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                committed[0].OrbitSegments[1], Mu, out TwoBodyOrbit orbit));
            int waited = 0;
            for (long k = 0; k < 12; k++)
            {
                s.TryGetLaunchTiming(k, out LaunchTimingEntry t);
                double wait = s.Landing.WaitSeconds(t.KeptRevs - 4), hold = s.Landing.Wait.HoldUT;
                Drawn dock = Read(units, committed, 0, LiveAtEnd(s, k, DockUT) - wait);
                Assert.Equal((t.KeptRevs - 4) * Lap, dock.Shift, 3);
                if (!(wait > 10.0))
                    continue;
                waited++;
                double live = LiveAtEnd(s, k, hold) - 5.0;
                Drawn d = Read(units, committed, 0, live);
                Assert.Equal(hold, d.LoopUT, 3);
                Assert.Equal(wait - 5.0, d.Lead, 3);
                orbit.GetStateAtUT(hold + wait, out Vector3d ship, out _);
                orbit.GetStateAtUT(hold, out Vector3d start, out _);
                double turned = 2.0 * Math.PI * ((live + 5.0 - hold) / Day);
                var place = new Vector3d(
                    Math.Cos(turned) * start.x - Math.Sin(turned) * start.y,
                    Math.Sin(turned) * start.x + Math.Cos(turned) * start.y, start.z);
                Assert.True((ship - place).magnitude < 0.02 * ParkSma,
                    "launch " + k + ": " + (ship - place).magnitude.ToString("F0", CultureInfo.InvariantCulture) + " m");
                Drawn later = Read(units, committed, 0, LiveAtEnd(s, k, LastEnd + 100.0));
                Assert.Equal(0.0, later.Shift, 3);
            }
            Assert.True(waited > 0);
            Assert.True(GhostPlaybackLogic.ResolveLoopTurnBackBodies(
                new LoopTurnBackBodiesCache(), 0, committed.Cast<IPlaybackTrajectory>().ToList(), units)
                .ConicsTurnFromUT > s.Landing.Wait.HoldUT);
        }

        // catches: a ground part held at its first sample drawn beside its place, by what the planet turns
        // until that sample, in every launch that changed its laps (the loop's clock pinned without the live one).
        [Fact]
        public void APlacedPartHeldAtItsFirstSample_StandsOnItsPlace()
        {
            var committed = new List<Recording> { Ship() };
            ConstraintExtraction x = Extraction();
            MissionRelaunchSchedule s = Schedule(x, Keep(committed, Run(), x));
            GhostPlaybackLogic.LoopUnit unit = Assert.Single(Set(s, 1, s.FirstLaunchUT).UnitsByOwner.Values);
            double placedUT = LastEnd + 100.0, firstSampleUT = LastEnd + 250.0;
            var part = new Recording
            {
                RecordingId = "part",
                ExplicitStartUT = placedUT,
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        startUT = firstSampleUT, endUT = firstSampleUT + 10.0,
                        environment = SegmentEnvironment.SurfaceStationary, referenceFrame = ReferenceFrame.Absolute,
                    },
                },
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = firstSampleUT }, new TrajectoryPoint { ut = firstSampleUT + 10.0 },
                },
            };
            var engine = new GhostPlaybackEngine(null) { IsPlacedGroundPart = t => ReferenceEquals(t, part) };
            int changed = 0;
            for (long k = 0; k < 12; k++)
            {
                if (!s.LaunchRetimesCoast(k))
                    continue;
                changed++;
                double loopUT = placedUT + 30.0, liveUT = LiveAtEnd(s, k, loopUT), now = liveUT;
                Assert.Equal(0.0, unit.Launches.PlanetTurnSeconds(liveUT, loopUT, false, 0), 3);
                Assert.True(engine.HoldPlacedPartOfLoop(0, part, k, null, ref loopUT, ref liveUT));
                Assert.Equal(0.0, unit.Launches.PlanetTurnSeconds(liveUT, loopUT, false, 0), 3);
                Assert.Equal(-120.0, unit.Launches.PlanetTurnSeconds(now, loopUT, false, 0), 3);
            }
            Assert.True(changed > 0);
        }

        // catches: the map line of a way down drawn with the shift the ship has before or in its wait, so
        // beside its place until the wait is over (todo LOOP-LANDING-WAIT-MAP-LINE-JUMPS), and the burn
        // that leaves the last orbit hung on where the recording left that orbit.
        [Fact]
        public void TheLineOfAWayDown_StandsStillFromTheLastOrbitOn()
        {
            var committed = new List<Recording> { Ship() };
            ConstraintExtraction x = Extraction();
            MissionRelaunchSchedule s = Schedule(x, Keep(committed, Run(), x));
            GhostPlaybackLogic.LoopUnitSet units = Set(s, 1, s.FirstLaunchUT);
            var cache = new LoopTurnBackBodiesCache();
            double hold = s.Landing.Wait.HoldUT, burnUT = LastEnd;
            OrbitSegment lastOrbit = committed[0].OrbitSegments[1], fall = Orbit(LastEnd + 100.0, LastEnd + 400.0);
            int waited = 0;
            for (long k = 0; k < 12; k++)
            {
                s.TryGetLaunchTiming(k, out LaunchTimingEntry t);
                double wait = s.Landing.WaitSeconds(t.KeptRevs - 4), burnLive = LiveAtEnd(s, k, burnUT);
                if (!(wait > 10.0))
                    continue;
                waited++;
                foreach (double early in new[] { wait + 2000.0, wait + 100.0, wait - 5.0, 0.5 * wait, 1.0 })
                {
                    double live = burnLive - early;
                    Drawn head = Read(units, committed, 0, live);
                    Assert.True(head.LoopUT < burnUT);
                    GhostPlaybackLogic.PieceClock clock = GhostPlaybackLogic.ResolvePieceClock(
                        0, live, head.LoopUT, burnUT, committed, units);
                    Assert.Equal(burnLive, clock.LiveUT, 3);
                    Assert.Equal(burnUT, clock.DrawnUT);
                    // The planet turns as long as the ship still needs, the wait included.
                    Assert.Equal(early, clock.Spin(burnUT - head.LoopUT), 3);
                    LoopTurnBack drawn = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                        0, clock.LiveUT, clock.DrawnUT, committed, units, cache);
                    Assert.Equal(0.0, drawn.KnobShiftSeconds, 3);
                    double fallTurn = GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(
                        committed[0], fall, drawn.ReplayOffsetSeconds, drawn);
                    Assert.Equal(burnUT - burnLive, fallTurn, 3);
                    // The orbit itself stays where it was recorded; as the burn's seam it turns with the burn.
                    Assert.Equal(0.0, GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(
                        committed[0], lastOrbit, drawn.ReplayOffsetSeconds, drawn));
                    Assert.Equal(fallTurn, GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(
                        committed[0], lastOrbit, drawn.ReplayOffsetSeconds, drawn.ForSeamsOf(burnUT, lastOrbit.startUT)));
                    Assert.Equal(0.0, GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(
                        committed[0], lastOrbit, drawn.ReplayOffsetSeconds, drawn.ForSeamsOf(DockUT, lastOrbit.startUT)));
                }
                // On its way down, and for a piece that is not over the ground: the head's own time.
                double after = burnLive + 50.0;
                double afterUT = Read(units, committed, 0, after).LoopUT;
                Assert.Equal(afterUT, GhostPlaybackLogic.ResolvePieceClock(
                    0, after, afterUT, burnUT + 200.0, committed, units).DrawnUT);
                double coast = Read(units, committed, 0, burnLive - wait - 2000.0).LoopUT;
                Assert.Equal(coast, GhostPlaybackLogic.ResolvePieceClock(
                    0, burnLive - wait - 2000.0, coast, hold - 10.0, committed, units).DrawnUT);
            }
            Assert.True(waited > 0);
        }

        // catches: the map's forward pass reading the head's time for a leg, its spin or an orbit again.
        [Fact]
        public void Gate_TheForwardPassReadsEachPieceAtItsOwnTime()
        {
            string map = LoopTurnBackParityTests.Src("Display", "GhostTrajectoryPolylineRenderer.cs");
            foreach (string call in new[]
            {
                "legClock.Spin(ForwardLegSeamSpinSeconds(legSeamUT, headUT))",
                "inSpaceHeadUT = headUT - legClock.ExtraSeconds,",
                "legClock.LiveUT, legClock.DrawnUT, committed, loopUnits, FlownAt(leg)),",
                "member.index, wayDown.LiveUT, wayDown.DrawnUT, committed, loopUnits);",
            })
                Assert.Contains(call, map);
        }

        // catches: a landing the flight makes before its laps, or none at all, given a wait.
        [Fact]
        public void NothingLandsAfterTheLaps_KeepsTheRun()
        {
            PhasingKnobInput run = Run();
            Assert.Same(run, Keep(new List<Recording> { Ship(lands: false) }, run, Extraction()));
            Recording hop = Ship(lands: false);
            hop.TrackSections.Add(Section(SegmentEnvironment.SurfaceStationary, 200.0, 300.0));
            Assert.Same(run, Keep(new List<Recording> { hop }, run, Extraction()));
            Assert.Null(Keep(new List<Recording> { hop }, null, Extraction()));
        }

        // catches: a landing left beside its place where no wait can bring the place back.
        [Theory]
        [InlineData("noOrbit", "no whole orbit between the laps and the way down")]
        [InlineData("timedAfter", "timed to something after the landing")]
        [InlineData("otherShip", "another ship of the mission flies on beside it")]
        [InlineData("synchronous", "keeps its place over the ground")]
        public void NoWaitThere_EveryLaunchFliesItsRecordedLaps(string shape, string why)
        {
            var committed = new List<Recording> { Ship() };
            if (shape == "noOrbit")
                committed[0].OrbitSegments.RemoveAt(1);
            else if (shape == "synchronous")
                committed[0].OrbitSegments[1] = Orbit(UndockUT, LastEnd, Math.Pow(Mu * Day * Day / (4 * Math.PI * Math.PI), 1 / 3.0));
            else if (shape == "otherShip")
            {
                Recording other = Ship(lands: false);
                other.RecordingId = "other";
                other.VesselPersistentId = 9u;
                committed.Add(other);
            }
            Assert.Null(Keep(committed, Run(), Extraction(shape == "timedAfter" ? TouchdownUT : DockUT)));
            Assert.Contains(logLines, l => l.Contains(why) && l.Contains("every launch flies its recorded laps"));
        }

        // catches: an instrument left on the ground, on record with its place alone while nobody was near, taken for a ship that
        // flies on beside the landing; or a ship taken for one that stands because it was left on the ground before.
        [Theory]
        [InlineData("alone", true, true)]
        [InlineData("alone-then-visited", true, true)]
        [InlineData("alone", false, false)]         // the timing of 1.0.6 and a route
        [InlineData("no-place", true, false)]
        [InlineData("flies-off", true, false)]
        [InlineData("orbits-after", true, false)]
        public void AVesselLeftAloneOnTheGround_StandsThere(string shape, bool knows, bool stands)
        {
            var left = new Recording
            {
                RecordingId = "left", VesselName = "Instrument", VesselPersistentId = 9u, ExplicitStartUT = 0.0, ExplicitEndUT = End,
                SurfacePos = shape == "no-place" ? (SurfacePosition?)null : new SurfacePosition { body = "Kerbin" },
            };
            if (shape != "alone" && shape != "orbits-after")
                left.TrackSections.Add(Section(
                    shape == "flies-off" ? SegmentEnvironment.ExoBallistic : SegmentEnvironment.SurfaceStationary, RunStart + 10.0, RunStart + 60.0));
            if (shape == "orbits-after")
            {
                // Two of them, so that it does not go on by itself either.
                left.OrbitSegments.Add(Orbit(RunStart, LastEnd + 100.0));
                left.OrbitSegments.Add(Orbit(LastEnd + 100.0, End, 900000.0));
            }
            PhasingKnobInput kept = Keep(new List<Recording> { Ship(), left }, Run(), Extraction(), knowsLoneStands: knows);
            Assert.Equal(stands, kept != null);
        }

        // catches: laps left out of every launch kept although they put the landing out of reach.
        [Fact]
        public void TiltedOrbit_TakesOnlyTheLapsThatLand_AndDropsTheOnesLeftOutOfEveryLaunch()
        {
            var committed = new List<Recording> { Ship(inclination: 50.0) };
            // At the parking orbit's own height eleven laps are a day, and every number of laps would land.
            committed[0].OrbitSegments[1] = Orbit(UndockUT + 50.0, LastEnd, 745000.0, 50.0);
            var cut = new GhostPlaybackLogic.LoopCut { StartUT = 420.0, LengthSeconds = 60.0 };
            PhasingKnobInput level = Keep(new List<Recording> { Ship() }, Run(cut), Extraction());
            Assert.Single(level.StaticCuts);
            Assert.True(level.Landing.WaitSeconds(0) > 0.0);

            LandingWait last = LandingWait.TryBuild(committed[0].OrbitSegments[1], Mu, Day, out _);
            double share = Enumerable.Range(1, 40).Select(i => 0.02 * i).First(v => !last.TryRead(-v * Day, out _, out _));
            var far = new GhostPlaybackLogic.LoopCut { StartUT = 420.0, LengthSeconds = share * Day };
            PhasingKnobInput tilted = Keep(committed, Run(far), Extraction());
            Assert.Null(tilted.StaticCuts);
            Assert.Equal(0.0, tilted.Landing.WaitSeconds(0));
            for (long d = -3; d <= 10; d++)
                output.WriteLine("tilted laps " + d + " wait " + tilted.Landing.WaitSeconds(d).ToString("F0", CultureInfo.InvariantCulture));
            Assert.Contains(Enumerable.Range(-3, 14), d => !tilted.Landing.LandsWith(d));
            MissionRelaunchSchedule s = Schedule(Extraction(), tilted);
            for (long k = 0; k < 6; k++)
            {
                Assert.True(s.TryGetLaunchTiming(k, out LaunchTimingEntry t));
                Assert.True(s.Landing.LandsWith(t.KeptRevs - 4));
            }
        }

        // ------------------------------------------------------------------ the wait

        // catches: the turn taken the wrong way for a retrograde ship, or for laps left out.
        [Theory]
        [InlineData(0.0, 2.0)]
        [InlineData(0.0, -2.0)]
        [InlineData(180.0, 2.0)]
        [InlineData(180.0, -2.0)]
        public void LevelOrbit_WaitsForTheFirstPass(double inclination, double laps)
        {
            OrbitSegment last = Orbit(UndockUT, LastEnd, inclination: inclination);
            LandingWait w = LandingWait.TryBuild(last, Mu, Day, out string reason);
            Assert.Null(reason);
            Assert.True(w.TryRead(laps * Lap, out double wait, out double gap));
            Assert.True(gap < 5.0);
            Assert.InRange(wait, 1.0, 1.2 * Lap);
            double ship = (inclination > 90.0 ? -1.0 : 1.0) * wait / Lap, ground = (laps * Lap + wait) / Day;
            Assert.Equal(0.0, Math.IEEERemainder(ship - ground, 1.0), 6);
            Assert.True(w.TryRead(0.0, out wait, out _));
            Assert.Equal(0.0, wait);
            Assert.True(w.TryRead(Day, out wait, out _));
            Assert.Equal(0.0, wait);
        }

        [Fact]
        public void TiltedOrbit_WaitsForThePlanetToTurnThePlaceBack()
        {
            LandingWait w = LandingWait.TryBuild(Orbit(UndockUT, LastEnd, inclination: 60.0), Mu, Day, out _);
            Assert.True(w.TryRead(-3.0 * Lap, out double wait, out double gap));
            Assert.InRange(wait, 2.0 * Lap, 4.0 * Day);
            Assert.True(gap <= w.MaxGapMeters);
            Assert.False(LandingWait.TryBuild(Orbit(UndockUT, LastEnd), Mu, double.NaN, out string reason) != null);
            Assert.Equal("the body does not turn", reason);
        }

        // catches: a docked ship sent down on a pass from before its stay is over, or told of no pass when none is near enough.
        [Fact]
        public void AShipThatMayNotLeaveYet_TakesTheNextPassAfterThat_ElseTheNearestOne()
        {
            LandingWait w = LandingWait.TryBuild(Orbit(UndockUT, LastEnd), Mu, Day, out _);
            Assert.True(w.TryRead(-3.0 * Lap, out double first, out _));
            Assert.True(w.TryRead(-3.0 * Lap, first + 1.0, out double next, out double gap));
            Assert.InRange(next - first, 0.5 * Lap, 2.0 * Lap);
            Assert.InRange(gap, 0.0, w.MaxGapMeters);
            Assert.True(w.TryRead(-3.0 * Lap, 0.0, out double same, out _));
            Assert.Equal(first, same);

            LandingWait steep = LandingWait.TryBuild(Orbit(UndockUT, LastEnd, inclination: 60.0), Mu, Day, out _).NoLongerThan(1.5 * Lap);
            Assert.False(steep.TryRead(-3.0 * Lap, out double none, out _));
            Assert.True(double.IsNaN(none));
            Assert.False(steep.TryRead(-3.0 * Lap, 0.0, out double nearest, out gap));
            Assert.InRange(nearest, 0.0, 1.5 * Lap);
            Assert.True(gap > steep.MaxGapMeters);
        }

        // catches: a limit in days, which left no launch with more laps than flown on a slow planet. The body, its lap
        // and day as Moho's: the place has just gone by, so it comes back after nearly a whole turn, 56 days of Kerbin.
        [Theory]
        [InlineData(10.0, 50.0, 56.1)]
        [InlineData(-10.0, 0.2, 2.0)]
        public void OnASlowPlanet_ATiltedOrbitWaitsAsLongAsItTakes(double laps, double fromDays, double toDays)
        {
            const double MohoDay = 1210000.0, MohoMu = 1.6860938e11, KerbinDay = 21600.0;
            OrbitSegment last = Orbit(UndockUT, LastEnd, 300000.0, 60.0);
            LandingWait w = LandingWait.TryBuild(last, MohoMu, MohoDay, out string reason);
            Assert.Null(reason);
            Assert.True(w.TryRead(laps * w.LapSeconds, out double wait, out double gap), "no pass");
            Assert.InRange(wait / KerbinDay, fromDays, toDays);
            Assert.True(gap <= w.MaxGapMeters);
        }

        // ------------------------------------------------------------------ a moon

        // catches: a landing on the Mun drawn turned by the laps round Kerbin, although the launch is timed
        // so that the Mun is back where the recording had it with those laps counted.
        [Fact]
        public void MunLandingAfterKerbinLaps_StandsWhereItWasRecorded()
        {
            Recording ship = Ship(lands: false);
            ship.OrbitSegments.RemoveAt(1);
            const double entry = 14000.0;
            for (int i = 0; i < 2; i++)
            {
                double from = i == 0 ? entry : TouchdownUT, to = i == 0 ? TouchdownUT : End;
                TrackSection s = Section(i == 0 ? SegmentEnvironment.Approach : SegmentEnvironment.SurfaceStationary, from, to);
                s.frames = new List<TrajectoryPoint> { At(from, "Mun"), At(to, "Mun") };
                ship.TrackSections.Add(s);
                ship.Points.AddRange(s.frames);
            }
            ship.TerminalStateValue = TerminalState.Landed;
            var committed = new List<Recording> { ship };
            ConstraintExtraction x = Extraction();
            x.Constraints[1] = new PhaseConstraint
            {
                Kind = ConstraintKind.Orbital, BodyName = "Mun", PeriodSeconds = new Bodies().OrbitPeriod("Mun"),
                PhaseOffsetSeconds = entry,
            };
            PhasingKnobInput run = Keep(committed, Run(), x);
            Assert.Null(run.Landing.Wait);
            MissionRelaunchSchedule before = Schedule(x, Run()), after = Schedule(x, run);
            output.WriteLine(string.Join("\n", logLines));
            Assert.True(after.HasPhasingKnob);
            double worst = 0.0;
            for (long k = 0; k < 8; k++)
            {
                Assert.Equal(LaunchUT(before, k), LaunchUT(after, k));
                double live = LiveAtEnd(after, k, TouchdownUT + 10.0);
                worst = Math.Max(worst, Math.Abs(Read(Set(before, 1, before.FirstLaunchUT), committed, 0, live).Shift));
                Assert.Equal(0.0, Read(Set(after, 1, after.FirstLaunchUT), committed, 0, live).Shift, 3);
                // The clock may read the first instant there a rounding early, which showed one frame turned.
                Assert.True(after.Landing.TryFindStretch(0, entry - 1e-8, out _));
            }
            Assert.True(worst > Lap);
        }

        // catches: the loop builder's schedule built without the ground after the laps.
        [Fact]
        public void TheLoopBuilder_PutsTheMoonStayOnTheUnitsSchedule()
        {
            Recording ship = Ship(lands: false);
            ship.TreeId = "t";
            ship.OrbitSegments.RemoveAt(1);
            OrbitSegment there = Orbit(RunEnd + 100.0, 13900.0, 6000000.0);
            there.eccentricity = 0.88;
            ship.OrbitSegments.Add(there);
            OrbitSegment mun = Orbit(14000.0, 17000.0, 400000.0);
            mun.bodyName = "Mun";
            ship.OrbitSegments.Add(mun);
            ship.TerminalStateValue = TerminalState.Orbiting;
            var tree = new RecordingTree { Id = "t", TreeName = "laps", RootRecordingId = "ship", ActiveRecordingId = "ship" };
            tree.Recordings["ship"] = ship;
            var mission = new Mission("m", "t", "laps") { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto };
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                mission, new List<RecordingTree> { tree }, new List<Recording> { ship }, 30.0, new Bodies(),
                TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit unit));
            output.WriteLine(string.Join("\n", logLines));
            Assert.True(unit.RelaunchSchedule.HasPhasingKnob);
            Assert.True(unit.RelaunchSchedule.Landing.TryFindStretch(0, 15000.0, out GroundStretch stay));
            Assert.Equal(14000.0, stay.FromUT);
            Assert.False(stay.TurnsConics);
        }
    }
}
