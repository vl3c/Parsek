using System;
using System.IO;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    // The epoch-shift jump in a rotating reference frame (todo
    // ROUTE-STATION-READS-MOVED-AFTER-TIMEJUMP, lane LSD-5). A loaded vessel in physics keeps its
    // world state across ExecuteJump; while the world co-rotates with the body that state is
    // fixed to the ground, so stock rebuilds the vessel's orbit turned about the body's axis by
    // the body's rotation over the jump. The fix packs such a vessel before the shift.
    public class TimeJumpRotatingFrameTests
    {
        private const double KerbinRadius = 600000.0;
        private const double KerbinMu = 3.5316e12;
        private const double KerbinAtmosphere = 70000.0;
        private const double KerbinRotationPeriod = 21549.425;

        // The fixture station-pair-lko orbit (todo entry): SMA, ECC, INC from the save.
        private const double StationSma = 699745.83;
        private const double StationEcc = 0.01035;
        private const double StationInc = 0.0895;
        private const double MeetingUT = 2000.0;

        // ---------------------------------------------------------------------------------
        // DecideEpochShiftFrame

        [Theory]
        [InlineData(false, false, false, 90000.0, true, "NoRotatingFrame")]
        [InlineData(false, true, false, 90000.0, true, "NoRotatingFrame")]
        [InlineData(true, true, false, 90000.0, true, "AlreadyPacked")]
        [InlineData(true, false, true, 90000.0, true, "OnSurface")]
        [InlineData(true, false, false, 69999.0, true, "InAtmosphere")]
        [InlineData(true, false, false, 10000.0, true, "InAtmosphere")]
        [InlineData(true, false, false, 70000.0, true, "PackForRotatingFrame")]
        [InlineData(true, false, false, 92500.0, true, "PackForRotatingFrame")]
        [InlineData(true, false, false, 9000.0, false, "PackForRotatingFrame")]
        public void DecideEpochShiftFrame_TruthTable(
            bool rotating, bool packed, bool onSurface, double altitude, bool hasAtmosphere,
            string expected)
        {
            Assert.Equal((EpochShiftFrameVerdict)Enum.Parse(typeof(EpochShiftFrameVerdict), expected), TimeJumpManager.DecideEpochShiftFrame(
                rotating, packed, onSurface, altitude, hasAtmosphere, KerbinAtmosphere));
        }

        [Fact]
        public void DecideEpochShiftFrame_NonFiniteAltitude_KeepsTodaysBehaviour()
        {
            Assert.Equal(EpochShiftFrameVerdict.InAtmosphere,
                TimeJumpManager.DecideEpochShiftFrame(true, false, false, double.NaN, true, KerbinAtmosphere));
        }

        // ---------------------------------------------------------------------------------
        // ComputeRotatingFrameTurnDegrees

        [Fact]
        public void TurnDegrees_Lsd5Jump_IsKerbinsRotationOverTheJump()
        {
            // LSD-5: the seam TimeJump from UT 2000 to UT 6000.
            double turn = TimeJumpManager.ComputeRotatingFrameTurnDegrees(4000.0, KerbinRotationPeriod);
            Assert.Equal(66.82, turn, 2);
        }

        [Theory]
        [InlineData(0.0, 21549.425, 0.0)]
        [InlineData(21549.425, 21549.425, 0.0)]
        [InlineData(32324.1375, 21549.425, 180.0)]
        public void TurnDegrees_WrapsIntoOneTurn(double jump, double period, double expected)
        {
            Assert.Equal(expected, TimeJumpManager.ComputeRotatingFrameTurnDegrees(jump, period), 6);
        }

        [Theory]
        [InlineData(-1.0, 21549.425)]
        [InlineData(double.NaN, 21549.425)]
        [InlineData(4000.0, 0.0)]
        [InlineData(4000.0, -5.0)]
        [InlineData(4000.0, double.PositiveInfinity)]
        public void TurnDegrees_UnusableInputs_AreNaN(double jump, double period)
        {
            Assert.True(double.IsNaN(TimeJumpManager.ComputeRotatingFrameTurnDegrees(jump, period)));
        }

        // ---------------------------------------------------------------------------------
        // Characterization: the LSD-5 readings come out of exactly this turn.

        private static OrbitSegment StationAtTrueAnomaly(double lanDeg, double trueAnomalyDeg, double ut)
        {
            double nu = trueAnomalyDeg * Math.PI / 180.0;
            double e = StationEcc;
            double ea = 2.0 * Math.Atan(Math.Sqrt((1.0 - e) / (1.0 + e)) * Math.Tan(nu / 2.0));
            double m = ea - e * Math.Sin(ea);
            return new OrbitSegment
            {
                bodyName = "Kerbin",
                semiMajorAxis = StationSma,
                eccentricity = e,
                inclination = StationInc,
                longitudeOfAscendingNode = lanDeg,
                argumentOfPeriapsis = 0.0,
                meanAnomalyAtEpoch = m,
                epoch = ut,
            };
        }

        private static StationMeetingPoint MeetingOn(OrbitSegment e, double ut)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(e, KerbinMu, out TwoBodyOrbit o));
            o.GetStateAtUT(ut, out Vector3d p, out Vector3d v);
            return new StationMeetingPoint
            {
                Source = StationMeetingSource.DockBranchPoint,
                BodyName = e.bodyName,
                UT = ut,
                Inertial = p,
                HasVelocity = true,
                InertialVelocity = v,
            };
        }

        private static StationLiveOrbit Live(OrbitSegment elements)
        {
            return new StationLiveOrbit
            {
                Found = true,
                LaunchGuid = "aaaa1111bbbb2222cccc3333dddd4444",
                Elements = elements,
                BodyGravParameter = KerbinMu,
                BodyRadius = KerbinRadius,
                BodyHasAtmosphere = true,
                BodyAtmosphereDepth = KerbinAtmosphere,
            };
        }

        /// <summary>
        /// The station's orbit turned about Kerbin's axis by Kerbin's rotation over the 4000 s
        /// jump (a LAN shift: the axis is the stored frame's pole) reproduces the three numbers
        /// LSD-5 logged, with the meeting point 19 deg short of the station's apoapsis (fitted,
        /// not read from the flight): before, Match with limit 511 m; after, Moved with a miss of
        /// 6.4 km (logged 6399 m) and limit 504 m. No smaller cause fits: a path miss of 6.4 km on
        /// this orbit needs the apsis line turned by at least 52 deg (2 a e sin(turn / 2)).
        /// </summary>
        [Fact]
        public void Lsd5Readings_AreTheOrbitTurnedByKerbinsRotationOverTheJump()
        {
            OrbitSegment before = StationAtTrueAnomaly(lanDeg: 0.0, trueAnomalyDeg: 161.0, ut: MeetingUT);
            StationMeetingPoint meeting = MeetingOn(before, MeetingUT);

            StationOrbitMatchResult pre = StationOrbitMatch.Classify(
                meeting, "aaaa1111bbbb2222cccc3333dddd4444", Live(before));
            Assert.Equal(StationOrbitClass.Match, pre.Class);
            Assert.True(pre.MissDistanceMeters < 1.0, "pre miss " + pre.MissDistanceMeters);
            Assert.InRange(pre.MoveLimitMeters, 509.0, 513.0);

            double turn = TimeJumpManager.ComputeRotatingFrameTurnDegrees(4000.0, KerbinRotationPeriod);
            OrbitSegment turned = before;
            turned.longitudeOfAscendingNode = before.longitudeOfAscendingNode + turn;

            StationOrbitMatchResult post = StationOrbitMatch.Classify(
                meeting, "aaaa1111bbbb2222cccc3333dddd4444", Live(turned));
            Assert.Equal(StationOrbitClass.Moved, post.Class);
            Assert.False(post.MovedBySpeed);
            Assert.InRange(post.MissDistanceMeters, 6300.0, 6500.0);
            Assert.InRange(post.MoveLimitMeters, 502.0, 506.0);

            double minTurnForMiss = 2.0 * Math.Asin(6399.0 / (2.0 * StationSma * StationEcc)) * 180.0 / Math.PI;
            Assert.InRange(minTurnForMiss, 52.0, 53.0);
        }

        /// <summary>
        /// What the fix keeps: a packed vessel's epoch shift only moves its phase (same elements,
        /// new epoch and mean anomaly), and a phase shift alone is a Match.
        /// </summary>
        [Fact]
        public void EpochShiftOfAPackedStation_IsAPhaseShift_AndStillMatches()
        {
            OrbitSegment before = StationAtTrueAnomaly(lanDeg: 0.0, trueAnomalyDeg: 161.0, ut: MeetingUT);
            StationMeetingPoint meeting = MeetingOn(before, MeetingUT);

            // The station is where it was at UT 2000, now at UT 6000.
            OrbitSegment shifted = before;
            shifted.epoch = MeetingUT + 4000.0;

            StationOrbitMatchResult r = StationOrbitMatch.Classify(
                meeting, "aaaa1111bbbb2222cccc3333dddd4444", Live(shifted));
            Assert.Equal(StationOrbitClass.Match, r.Class);
            Assert.True(r.MissDistanceMeters < 1.0, "miss " + r.MissDistanceMeters);
        }

        // ---------------------------------------------------------------------------------
        // Wiring: the pack happens before the capture and the clock move, under an unpack hold.

        private static string ReadTimeJumpManagerSource()
        {
            string path = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", "TimeJumpManager.cs"));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
        }

        private static string MethodBody(string source, string signatureStart)
        {
            int start = source.IndexOf(signatureStart, StringComparison.Ordinal);
            Assert.True(start >= 0, "missing " + signatureStart);
            int brace = source.IndexOf('{', start);
            int depth = 0;
            for (int i = brace; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}' && --depth == 0)
                    return source.Substring(brace, i - brace + 1);
            }
            throw new InvalidOperationException("unbalanced " + signatureStart);
        }

        [Fact]
        public void ExecuteJump_PacksForTheRotatingFrame_BeforeTheClockMoves()
        {
            string body = MethodBody(ReadTimeJumpManagerSource(), "internal static void ExecuteJump(double targetUT)");
            int frame = body.IndexOf("ReadRotatingFrameBody()", StringComparison.Ordinal);
            int capture = body.IndexOf("CaptureOrbitalStates(rotatingBody != null, out int packedForFrame)", StringComparison.Ordinal);
            int hold = body.IndexOf("OrbitPhysicsManager.HoldVesselUnpack(EpochShiftRotatingFrameUnpackHoldFixedUpdates)", StringComparison.Ordinal);
            int clock = body.IndexOf("Planetarium.SetUniversalTime(targetUT)", StringComparison.Ordinal);
            int shift = body.IndexOf("ApplyEpochShifts(capturedStates, targetUT)", StringComparison.Ordinal);
            Assert.True(frame >= 0 && capture > frame, "frame read before the capture");
            Assert.True(hold > capture && clock > hold, "hold after the capture and before the clock move");
            Assert.True(shift > clock, "epoch shift after the clock move");
        }

        [Fact]
        public void CaptureOrbitalStates_PacksBeforeItReadsTheState()
        {
            string body = MethodBody(ReadTimeJumpManagerSource(), "double oldMeanAnomaly)> CaptureOrbitalStates(");
            int decide = body.IndexOf("DecideEpochShiftFrame(", StringComparison.Ordinal);
            int pack = body.IndexOf("v.GoOnRails()", StringComparison.Ordinal);
            int add = body.IndexOf("capturedStates.Add(", StringComparison.Ordinal);
            Assert.True(decide >= 0 && pack > decide && add > pack, "decide, pack, then capture");
        }
    }
}
