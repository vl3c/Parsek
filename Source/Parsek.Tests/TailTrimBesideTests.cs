using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo QUIET-SHIP-LEAVES-KERBAL: the quiet end of a ship's recording stays while a kerbal or
    /// another ship of the flight is recorded beside it (<see cref="RecordingOptimizer.RecordedBeside"/>).
    /// </summary>
    [Collection("Sequential")]
    public class TailTrimBesideTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public TailTrimBesideTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekScenario.ResetInstanceForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // Burns to UT 120, then coasts in orbit to endUT, a sample every 2 s: alone it is cut to 130.
        private static Recording Ship(string id = "ship", double endUT = 300.0, string tree = "tree")
        {
            var orbit = new OrbitSegment
            {
                startUT = 120.0, endUT = endUT, bodyName = "Kerbin", semiMajorAxis = 700000.0, eccentricity = 0.001,
            };
            var rec = new Recording
            {
                RecordingId = id, VesselName = id, TreeId = tree, ExplicitStartUT = 100.0, ExplicitEndUT = endUT,
                TerminalStateValue = TerminalState.Orbiting, TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000.0, TerminalOrbitEccentricity = 0.001,
            };
            for (double ut = 100.0; ut <= endUT; ut += 2.0)
                rec.Points.Add(new TrajectoryPoint { ut = ut, bodyName = "Kerbin" });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoPropulsive, referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.0, endUT = 120.0,
                frames = rec.Points.Where(p => p.ut <= 120.0).ToList(),
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Absolute,
                startUT = 120.0, endUT = endUT,
                frames = rec.Points.Where(p => p.ut >= 120.0).ToList(),
            });
            rec.OrbitSegments.Add(orbit);
            return rec;
        }

        // Outside from UT 110; kept against `anchor` until `besideUntil`, by herself and 5 km off after that.
        private static Recording Kerbal(string anchor, double besideUntil, double endUT, string tree = "tree")
        {
            var rec = new Recording
            {
                RecordingId = "kerbal", VesselName = "Valentina Kerman", EvaCrewName = "Valentina Kerman", TreeId = tree,
                ExplicitStartUT = 110.0, ExplicitEndUT = endUT, TerminalStateValue = TerminalState.Orbiting,
            };
            for (double ut = 110.0; ut <= endUT; ut += 1.0)
                rec.Points.Add(new TrajectoryPoint { ut = ut, bodyName = "Kerbin" });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Relative,
                anchorRecordingId = anchor, startUT = 110.0, endUT = besideUntil,
                frames = rec.Points.Where(p => p.ut <= besideUntil).ToList(),
            });
            if (besideUntil < endUT)
                rec.TrackSections.Add(new TrackSection
                {
                    environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Absolute,
                    startUT = besideUntil, endUT = endUT,
                    frames = rec.Points.Where(p => p.ut >= besideUntil)
                        .Select(p => { p.altitude = 5000.0; return p; }).ToList(),
                });
            return rec;
        }

        private static double EndAfterTrim(Recording ship, params Recording[] others)
        {
            var all = new List<Recording> { ship };
            all.AddRange(others);
            CommittedListOptimizer.TrimBoringTailsForOptimization(all);
            return ship.EndUT;
        }

        [Fact]
        public void Alone_TheQuietEndIsCut()
        {
            Assert.Equal(130.0, EndAfterTrim(Ship()));
        }

        [Fact]
        public void AKerbalOutsideToTheEnd_KeepsTheShip()
        {
            Recording ship = Ship();
            Assert.Equal(300.0, EndAfterTrim(ship, Kerbal("ship", 300.0, 300.0)));
            Assert.Contains(logLines, l => l.Contains("[INFO][RecordingStore]")
                && l.Contains("quiet end of 'ship' (ship) kept: 'Valentina Kerman' (kerbal) is recorded beside it until ut=300.0"));
            // A later load leaves it alone too.
            Assert.Equal(300.0, EndAfterTrim(ship, Kerbal("ship", 300.0, 300.0)));
        }

        [Fact]
        public void TheShipGoesWithWhoeverWasBesideIt_NoSampleSooner_AndASecondPassChangesNothing()
        {
            Recording ship = Ship();
            // Beside it until 201, between the ship's samples at 200 and 202.
            Assert.Equal(202.0, EndAfterTrim(ship, Kerbal("ship", 201.0, 300.0)));
            Assert.Contains(logLines, l => l.Contains("quiet end of 'ship' (ship) cut later: 'Valentina Kerman' (kerbal)"
                + " is recorded beside it until ut=201.0, its end is ut=202.0 instead of 130.0"));
            Assert.Equal(202.0, EndAfterTrim(ship, Kerbal("ship", 201.0, 300.0)));
        }

        [Fact]
        public void BesideItOnlyWhileItWasBusy_TheUsualTenSecondsStay()
        {
            Assert.Equal(130.0, EndAfterTrim(Ship(), Kerbal("ship", 125.0, 300.0)));
            Assert.DoesNotContain(logLines, l => l.Contains("quiet end of"));
        }

        [Fact]
        public void ASectionNamingTheFirstHalfOfASplitShip_KeepsItsLastHalf()
        {
            var head = Ship("head", 112.0);
            head.ChainId = "c"; head.ChainIndex = 0;
            var tip = Ship("tip");
            tip.ChainId = "c"; tip.ChainIndex = 1;
            Assert.Equal(300.0, EndAfterTrim(tip, head, Kerbal("head", 300.0, 300.0)));
        }

        // The ship got a younger recording when another kerbal went out and in: no section of the kerbal still outside
        // can name it. Both places over the ground are recorded, `metersOff` apart until `nearUntil`, then 5 km.
        private static Recording KerbalByPlace(double metersOff, double nearUntil)
        {
            Recording rec = Kerbal(null, 300.0, 300.0);
            for (int i = 0; i < rec.Points.Count; i++)
            {
                TrajectoryPoint p = rec.Points[i];
                p.longitude = OrbitLongitude(p.ut);
                p.altitude = 100000.0 + (p.ut <= nearUntil ? metersOff : 5000.0);
                rec.Points[i] = p;
            }
            TrackSection only = rec.TrackSections[0];
            only.referenceFrame = ReferenceFrame.Absolute;
            only.frames = rec.Points.ToList();
            rec.TrackSections[0] = only;
            return rec;
        }

        // Across the date line at 200.
        private static double OrbitLongitude(double ut)
        {
            double lon = 180.0 + (ut - 200.0) * 0.18;
            return lon > 180.0 ? lon - 360.0 : lon;
        }

        private static Recording ShipByPlace()
        {
            Recording ship = Ship();
            for (int s = 0; s < ship.TrackSections.Count; s++)
            {
                TrackSection section = ship.TrackSections[s];
                for (int i = 0; i < section.frames.Count; i++)
                {
                    TrajectoryPoint p = section.frames[i];
                    p.longitude = OrbitLongitude(p.ut);
                    p.altitude = 100000.0;
                    section.frames[i] = p;
                }
            }
            return ship;
        }

        [Fact]
        public void AKerbalOutsideWhoseRecordingCannotNameTheShip_KeepsItByPlace()
        {
            Assert.Equal(300.0, EndAfterTrim(ShipByPlace(), KerbalByPlace(3.0, 300.0)));
            // Out of range after 220: her next sample is at 221, the ship's at 222.
            Assert.Equal(222.0, EndAfterTrim(ShipByPlace(), KerbalByPlace(3.0, 220.0)));
            Assert.Equal(130.0, EndAfterTrim(ShipByPlace(), KerbalByPlace(3000.0, 300.0)));
        }

        // The flight ends in time warp: both are on rails from about 200 on and have no more samples.
        [Theory]
        [InlineData(200.0)]
        [InlineData(201.0)]
        public void TimeWarpToTheEnd_TheKerbalStillCountsAsBesideIt(double kerbalLastUT)
        {
            Recording ship = ShipByPlace();
            TrackSection coast = ship.TrackSections[1];
            coast.frames = coast.frames.Where(p => p.ut <= 200.0).ToList();
            ship.TrackSections[1] = coast;
            Recording kerbal = KerbalByPlace(3.0, 300.0);
            TrackSection only = kerbal.TrackSections[0];
            only.frames = only.frames.Where(p => p.ut <= kerbalLastUT).ToList();
            kerbal.TrackSections[0] = only;
            Assert.Equal(300.0, EndAfterTrim(ship, kerbal));
        }

        // A probe let go in orbit: on rails from 200 on, with or without one more sample at the far end.
        // It is real once the ship has left it, not at the end of the mission.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OnRailsWhenTheOtherLeaves_ItsOrbitIsCutThere(bool sampleAtTheEnd)
        {
            Recording probe = Ship();
            probe.Points.RemoveAll(p => p.ut > 200.0 && !(sampleAtTheEnd && p.ut == 300.0));
            TrackSection coast = probe.TrackSections[1];
            coast.frames = coast.frames.Where(p => p.ut <= 200.0).ToList();
            coast.endUT = 200.0;
            probe.TrackSections[1] = coast;
            OrbitSegment rails = probe.OrbitSegments[0];
            rails.startUT = 200.0;
            probe.OrbitSegments[0] = rails;
            probe.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                source = TrackSectionSource.Checkpoint, startUT = 200.0, endUT = 300.0,
                frames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment> { rails },
            });
            Assert.Equal(220.0, EndAfterTrim(probe, Kerbal("ship", 220.0, 300.0)));
            Assert.Equal(220.0, EndAfterTrim(probe, Kerbal("ship", 220.0, 300.0)));
        }

        [Fact]
        public void OnTheGround_AKerbalNearbyKeepsNothing()
        {
            Recording ship = ShipByPlace();
            TrackSection coast = ship.TrackSections[1];
            coast.environment = SegmentEnvironment.SurfaceStationary;
            ship.TrackSections[1] = coast;
            Assert.Equal(130.0, EndAfterTrim(ship, KerbalByPlace(3.0, 300.0)));
        }

        // Review finding: the later cut must not hide from the terminal check what refused the ordinary one.
        [Fact]
        public void ATailTheOrdinaryCutRefuses_StaysWhole()
        {
            Recording ship = Ship();
            OrbitSegment late = ship.OrbitSegments[0];
            OrbitSegment early = late;
            early.endUT = 200.0;
            early.eccentricity = 0.06;
            late.startUT = 200.0;
            ship.OrbitSegments.Clear();
            ship.OrbitSegments.Add(early);
            ship.OrbitSegments.Add(late);
            Assert.Equal(300.0, EndAfterTrim(ship, Kerbal("ship", 250.0, 300.0)));
        }

        [Fact]
        public void DebrisAnotherFlightOrASupersededAttempt_DoNotKeepIt()
        {
            Recording debris = Kerbal("ship", 300.0, 300.0);
            debris.IsDebris = true;
            Assert.Equal(130.0, EndAfterTrim(Ship(), debris));
            Assert.Equal(130.0, EndAfterTrim(Ship(), Kerbal("ship", 300.0, 300.0, tree: "another")));

            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>
                {
                    new RecordingSupersedeRelation { RelationId = "r", OldRecordingId = "kerbal", NewRecordingId = "fork" },
                },
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>(),
            });
            Assert.Equal(130.0, EndAfterTrim(Ship(), Kerbal("ship", 300.0, 300.0)));
        }

        [Fact]
        public void AnIdleShipBesideAnIdleStation_IsCutFirst_SoBothGoTogether()
        {
            // The tug is quiet too, so its own end is cut to 130 and holds the station no longer.
            Recording station = Ship("station");
            Recording tug = Ship("tug");
            TrackSection coast = tug.TrackSections[1];
            coast.referenceFrame = ReferenceFrame.Relative;
            coast.anchorRecordingId = "station";
            coast.bodyFixedFrames = new List<TrajectoryPoint>(coast.frames);
            tug.TrackSections[1] = coast;
            Assert.Equal(130.0, EndAfterTrim(station, tug));
            Assert.Equal(130.0, tug.EndUT);
        }

        [Fact]
        public void TwoRecordingsThatNameEachOther_StillEnd()
        {
            Recording kerbal = Kerbal("ship", 300.0, 300.0);
            Recording ship = Ship();
            TrackSection coast = ship.TrackSections[1];
            coast.referenceFrame = ReferenceFrame.Relative;
            coast.anchorRecordingId = "kerbal";
            ship.TrackSections[1] = coast;
            Assert.Equal(300.0, EndAfterTrim(ship, kerbal));
        }
    }
}
