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

        // Outside from UT 110; kept against `anchor` until `besideUntil`, by herself after that.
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
                    frames = rec.Points.Where(p => p.ut >= besideUntil).ToList(),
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
            Assert.Equal(202.0, EndAfterTrim(ship, Kerbal("ship", 201.0, 300.0)));
        }

        [Fact]
        public void BesideItOnlyWhileItWasBusy_TheUsualTenSecondsStay()
        {
            Assert.Equal(130.0, EndAfterTrim(Ship(), Kerbal("ship", 125.0, 300.0)));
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
