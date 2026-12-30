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
    // the body's rotation over the jump. The fix packs the bubble before the shift when every
    // loaded vessel is on an orbit clear of its body, and otherwise keeps it on the ground.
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
        // The bubble rule

        private const double MunRadius = 200000.0;
        private const double MunRotationPeriod = 138984.38;

        private static EpochShiftVesselFacts Kerbin(double pe, bool packed = false, bool onSurface = false)
        {
            return new EpochShiftVesselFacts
            {
                Packed = packed,
                OnSurface = onSurface,
                PeriapsisAltitude = pe,
                BodyHasAtmosphere = true,
                AtmosphereDepth = KerbinAtmosphere,
            };
        }

        private static EpochShiftVesselFacts Mun(double pe, bool packed = false, bool onSurface = false)
        {
            return new EpochShiftVesselFacts
            {
                Packed = packed,
                OnSurface = onSurface,
                PeriapsisAltitude = pe,
                BodyHasAtmosphere = false,
                AtmosphereDepth = 0.0,
            };
        }

        // The station-pair-lko orbit: periapsis 92.5 km.
        private static readonly double StationPe = StationSma * (1.0 - StationEcc) - KerbinRadius;

        [Theory]
        // Kerbin: the periapsis must clear the atmosphere (stock's ORBITING floor).
        [InlineData(true, 92500.0, false, true)]
        [InlineData(true, 70000.1, false, true)]
        [InlineData(true, 70000.0, false, false)]
        [InlineData(true, 69000.0, false, false)]
        [InlineData(true, -500000.0, false, false)]
        [InlineData(true, 92500.0, true, false)]
        // Airless: the periapsis must clear the surface.
        [InlineData(false, 5000.0, false, true)]
        [InlineData(false, 0.0, false, false)]
        [InlineData(false, -180000.0, false, false)]
        [InlineData(false, 5000.0, true, false)]
        public void IsOnAnOrbitClearOfBody_TruthTable(bool atmosphere, double pe, bool onSurface, bool expected)
        {
            EpochShiftVesselFacts f = atmosphere ? Kerbin(pe, onSurface: onSurface) : Mun(pe, onSurface: onSurface);
            Assert.Equal(expected, TimeJumpManager.IsOnAnOrbitClearOfBody(f));
        }

        [Fact]
        public void IsOnAnOrbitClearOfBody_NonFinite_FailsClosed()
        {
            Assert.False(TimeJumpManager.IsOnAnOrbitClearOfBody(Kerbin(double.NaN)));
            Assert.False(TimeJumpManager.IsOnAnOrbitClearOfBody(Mun(double.PositiveInfinity)));
            EpochShiftVesselFacts badDepth = Kerbin(92500.0);
            badDepth.AtmosphereDepth = double.NaN;
            Assert.False(TimeJumpManager.IsOnAnOrbitClearOfBody(badDepth));
            badDepth.AtmosphereDepth = -1.0;
            Assert.False(TimeJumpManager.IsOnAnOrbitClearOfBody(badDepth));
        }

        [Theory]
        [InlineData(false, false, false, 92500.0, "NoRotatingFrame")]
        [InlineData(false, true, true, 92500.0, "NoRotatingFrame")]
        [InlineData(true, true, false, 92500.0, "PackForRotatingFrame")]
        [InlineData(true, true, true, 92500.0, "AlreadyPacked")]
        [InlineData(true, false, false, 92500.0, "KeptWithTheGround")]
        [InlineData(true, false, true, 92500.0, "KeptWithTheGround")]
        [InlineData(true, false, false, 69000.0, "NotOnAnOrbit")]
        [InlineData(true, true, false, 69000.0, "NotOnAnOrbit")]
        public void DecideEpochShiftFrame_TruthTable(
            bool rotating, bool bubbleKeepsOrbits, bool packed, double pe, string expected)
        {
            Assert.Equal((EpochShiftFrameVerdict)Enum.Parse(typeof(EpochShiftFrameVerdict), expected),
                TimeJumpManager.DecideEpochShiftFrame(rotating, bubbleKeepsOrbits, Kerbin(pe, packed)));
        }

        [Fact]
        public void DecideEpochShiftFrame_OnSurface_IsOnSurface_PackedOrNot()
        {
            Assert.Equal(EpochShiftFrameVerdict.OnSurface,
                TimeJumpManager.DecideEpochShiftFrame(true, false, Mun(-200000.0, onSurface: true)));
            Assert.Equal(EpochShiftFrameVerdict.OnSurface,
                TimeJumpManager.DecideEpochShiftFrame(true, true, Mun(-200000.0, packed: true, onSurface: true)));
        }

        // LSD-5: the tug and Station B side by side in a 92.5 km Kerbin orbit, the active tug under
        // Kerbin's 100 km rotating-frame threshold. The whole bubble is on orbits: both are packed.
        [Fact]
        public void Lsd5Bubble_TugAndStationInLowOrbit_KeepTheirOrbits_BothPacked()
        {
            var bubble = new[] { Kerbin(StationPe), Kerbin(StationPe) };
            Assert.InRange(StationPe, 92000.0, 93000.0);
            Assert.True(TimeJumpManager.DecideBubbleKeepsOrbits(true, bubble, out int groundTied));
            Assert.Equal(0, groundTied);
            foreach (EpochShiftVesselFacts f in bubble)
                Assert.Equal(EpochShiftFrameVerdict.PackForRotatingFrame,
                    TimeJumpManager.DecideEpochShiftFrame(true, true, f));
        }

        // The review's regression: Real Spawn Control's epoch-shift Warp runs with a LANDED active
        // vessel (an orbital one takes the placement path), so on the Mun a hovering lander or a
        // jetpacking EVA kerbal beside it reads SUB_ORBITAL (no static pressure, no FLYING). It
        // must keep its place over the ground beside the landed vessel, not stay inertial while
        // the ground turns (Mun equator: R x omega about 9 m/s of jump, 32 km per hour).
        [Fact]
        public void AirlessBubble_LandedActiveWithHoveringLanderAndEvaKerbal_KeepsItsPlaceOverTheGround()
        {
            var landedActive = Mun(-199000.0, onSurface: true);
            var hoveringLander = Mun(-199500.0);
            var jetpackKerbal = Mun(-199900.0);
            var bubble = new[] { landedActive, hoveringLander, jetpackKerbal };

            Assert.False(TimeJumpManager.DecideBubbleKeepsOrbits(true, bubble, out int groundTied));
            Assert.Equal(3, groundTied);
            Assert.Equal(EpochShiftFrameVerdict.OnSurface, TimeJumpManager.DecideEpochShiftFrame(true, false, landedActive));
            Assert.Equal(EpochShiftFrameVerdict.NotOnAnOrbit, TimeJumpManager.DecideEpochShiftFrame(true, false, hoveringLander));
            Assert.Equal(EpochShiftFrameVerdict.NotOnAnOrbit, TimeJumpManager.DecideEpochShiftFrame(true, false, jetpackKerbal));
            Assert.False(TimeJumpManager.ShouldHoldUnpackAfterEpochShift(false, 0));

            // What packing the lander would have cost: the Mun's surface speed at the equator.
            double surfaceSpeed = 2.0 * Math.PI * MunRadius / MunRotationPeriod;
            Assert.InRange(surfaceSpeed, 9.0, 9.1);
        }

        // Even with no surface vessel loaded, one vessel not on an orbit holds the whole bubble on
        // the ground: the active at 69 km (in the air) beside a station at 71 km stay together.
        [Fact]
        public void BubbleStraddlingThePackLine_StaysTogetherOnTheGround()
        {
            var active = Kerbin(-300000.0);
            var station = Kerbin(71000.0);
            Assert.False(TimeJumpManager.DecideBubbleKeepsOrbits(true, new[] { active, station }, out int groundTied));
            Assert.Equal(1, groundTied);
            Assert.Equal(EpochShiftFrameVerdict.KeptWithTheGround,
                TimeJumpManager.DecideEpochShiftFrame(true, false, station));
        }

        // An orbiting vessel beside a landed one on an airless body: the landed one holds the
        // bubble on the ground.
        [Fact]
        public void AirlessBubble_OrbiterBesideLandedVessel_KeptWithTheGround()
        {
            var landed = Mun(-199000.0, onSurface: true);
            var orbiter = Mun(6000.0);
            Assert.False(TimeJumpManager.DecideBubbleKeepsOrbits(true, new[] { landed, orbiter }, out _));
            Assert.Equal(EpochShiftFrameVerdict.KeptWithTheGround,
                TimeJumpManager.DecideEpochShiftFrame(true, false, orbiter));
        }

        [Fact]
        public void DecideBubbleKeepsOrbits_NoRotatingFrameOrEmptyBubble_IsFalse()
        {
            Assert.False(TimeJumpManager.DecideBubbleKeepsOrbits(false, new[] { Kerbin(StationPe) }, out int g1));
            Assert.Equal(0, g1);
            Assert.False(TimeJumpManager.DecideBubbleKeepsOrbits(true, new EpochShiftVesselFacts[0], out int g2));
            Assert.Equal(0, g2);
            Assert.False(TimeJumpManager.DecideBubbleKeepsOrbits(true, null, out int g3));
            Assert.Equal(0, g3);
        }

        // ---------------------------------------------------------------------------------
        // The unpack hold

        // The review's second finding: a jump made during rails warp. TimeWarp.SetRate(0, true)
        // leaves every vessel packed, so the jump packs none itself; without a hold stock's
        // LateUpdate unpacks them in this frame at their pre-jump world positions.
        [Fact]
        public void RailsWarpLsd5_EveryVesselAlreadyPacked_StillHoldsTheUnpack()
        {
            var bubble = new[] { Kerbin(StationPe, packed: true), Kerbin(StationPe, packed: true) };
            Assert.True(TimeJumpManager.DecideBubbleKeepsOrbits(true, bubble, out _));
            foreach (EpochShiftVesselFacts f in bubble)
                Assert.Equal(EpochShiftFrameVerdict.AlreadyPacked, TimeJumpManager.DecideEpochShiftFrame(true, true, f));
            Assert.True(TimeJumpManager.ShouldHoldUnpackAfterEpochShift(bubbleKeepsOrbits: true, packedCaptured: 2));
        }

        [Theory]
        [InlineData(true, 1, true)]
        [InlineData(true, 0, false)]
        [InlineData(false, 3, false)]
        [InlineData(false, 0, false)]
        public void ShouldHoldUnpackAfterEpochShift_TruthTable(bool keepsOrbits, int packedCaptured, bool expected)
        {
            Assert.Equal(expected, TimeJumpManager.ShouldHoldUnpackAfterEpochShift(keepsOrbits, packedCaptured));
        }

        // ---------------------------------------------------------------------------------
        // The recorder re-capture after the shift

        [Theory]
        [InlineData(true, true, true, 7u, 7u, "ActiveRecorder")]
        [InlineData(true, true, true, 8u, 7u, "BackgroundRecorder")]
        [InlineData(true, true, false, 7u, 7u, "BackgroundRecorder")]
        [InlineData(true, false, true, 7u, 7u, "None")]
        [InlineData(false, true, true, 7u, 7u, "None")]
        [InlineData(false, false, false, 7u, 7u, "None")]
        public void DecideEpochShiftRecapture_TruthTable(
            bool held, bool packed, bool recorderLive, uint pid, uint recordingPid, string expected)
        {
            Assert.Equal((EpochShiftRecaptureTarget)Enum.Parse(typeof(EpochShiftRecaptureTarget), expected),
                TimeJumpManager.DecideEpochShiftRecapture(held, packed, recorderLive, pid, recordingPid));
        }

        [Fact]
        public void FrameDecisionLine_NamesTheBubbleRule()
        {
            Assert.Equal(
                "Epoch shift frame: rotating body=Kerbin loaded=2 groundTied=0 bubble=keeps its orbits "
                + "(every loaded vessel is on rails across the jump; the body turns under them)",
                TimeJumpManager.FormatEpochShiftFrameDecision("Kerbin", 2, 0, true));
            Assert.Equal(
                "Epoch shift frame: rotating body=Mun loaded=3 groundTied=3 bubble=keeps its place over the ground "
                + "(as before; orbits in the bubble turn with the body)",
                TimeJumpManager.FormatEpochShiftFrameDecision("Mun", 3, 3, false));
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

        // The limit of that flight: an impulse of 0.4 m/s.
        private static double LimitThen(OrbitSegment e, StationMeetingPoint meeting)
            => StationOrbitMatch.ComputeMoveLimitMeters(e.semiMajorAxis, e.eccentricity, KerbinMu, meeting.Inertial.magnitude, 0.4);

        /// <summary>
        /// The station's orbit turned about Kerbin's axis by Kerbin's rotation over the 4000 s
        /// jump (a LAN shift: the axis is the stored frame's pole) reproduces the three numbers
        /// LSD-5 logged, with the meeting point 19 deg short of the station's apoapsis (fitted,
        /// not read from the flight): before, Match with limit 511 m; after, Moved with a miss of
        /// 6.4 km (logged 6399 m), 13 times that limit. (Since 2026-12-29 the limit is the 6.4 km that a push of 5 m/s makes.) No smaller cause fits: a path miss of 6.4 km on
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
            Assert.InRange(LimitThen(before, meeting), 509.0, 513.0);

            double turn = TimeJumpManager.ComputeRotatingFrameTurnDegrees(4000.0, KerbinRotationPeriod);
            OrbitSegment turned = before;
            turned.longitudeOfAscendingNode = before.longitudeOfAscendingNode + turn;

            StationOrbitMatchResult post = StationOrbitMatch.Classify(
                meeting, "aaaa1111bbbb2222cccc3333dddd4444", Live(turned));
            Assert.InRange(post.MissDistanceMeters, 6300.0, 6500.0);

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
            string body = MethodBody(ReadTimeJumpManagerSource(), "internal static void ExecuteJump(");
            int frame = body.IndexOf("ReadRotatingFrameBody()", StringComparison.Ordinal);
            int capture = body.IndexOf("CaptureOrbitalStates(rotatingBody, out EpochShiftFrameOutcome frame)", StringComparison.Ordinal);
            int decide = body.IndexOf("ShouldHoldUnpackAfterEpochShift(frame.BubbleKeepsOrbits, frame.PackedCaptured)", StringComparison.Ordinal);
            int hold = body.IndexOf("OrbitPhysicsManager.HoldVesselUnpack(EpochShiftRotatingFrameUnpackHoldFixedUpdates)", StringComparison.Ordinal);
            int clock = body.IndexOf("Planetarium.SetUniversalTime(targetUT)", StringComparison.Ordinal);
            int shift = body.IndexOf("ApplyEpochShifts(capturedStates, targetUT)", StringComparison.Ordinal);
            int recapture = body.IndexOf("RecaptureRecordersAfterEpochShift(capturedStates, unpackHeld, recorder, background, targetUT)", StringComparison.Ordinal);
            Assert.True(frame >= 0 && capture > frame, "frame read before the capture");
            Assert.True(decide > capture && hold > decide && clock > hold, "hold decided after the capture and held before the clock move");
            Assert.True(shift > clock, "epoch shift after the clock move");
            Assert.True(recapture > shift, "recorders re-capture after the epoch shift");
        }

        [Fact]
        public void CaptureOrbitalStates_DecidesTheBubbleThenPacksBeforeItReadsTheState()
        {
            string body = MethodBody(ReadTimeJumpManagerSource(), "double oldMeanAnomaly)> CaptureOrbitalStates(");
            int bubble = body.IndexOf("DecideBubbleKeepsOrbits(", StringComparison.Ordinal);
            int decide = body.IndexOf("DecideEpochShiftFrame(", StringComparison.Ordinal);
            int pack = body.IndexOf("PackForRotatingFrame(v, ref outcome)", StringComparison.Ordinal);
            int add = body.IndexOf("capturedStates.Add(", StringComparison.Ordinal);
            int count = body.IndexOf("outcome.PackedCaptured++", StringComparison.Ordinal);
            Assert.True(bubble >= 0 && decide > bubble, "bubble decided over every loaded vessel first");
            Assert.True(pack > decide && add > pack && count > add, "decide, pack, capture, then count the packed");
        }

        [Fact]
        public void EveryEpochShiftCaller_PassesTheRecorders()
        {
            string path = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Controllers", "ParsekFlightSpawnHost.cs"));
            string text = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
            int calls = 0;
            int idx = 0;
            while ((idx = text.IndexOf("TimeJumpManager.ExecuteJump(", idx, StringComparison.Ordinal)) >= 0)
            {
                calls++;
                int close = text.IndexOf(')', idx);
                Assert.Matches(@"^TimeJumpManager\.ExecuteJump\((targetUT|end\.UT), host\.recorder, host\.backgroundRecorder\)$",
                    text.Substring(idx, close - idx + 1));
                idx = close;
            }
            Assert.Equal(4, calls);
        }
    }
}
