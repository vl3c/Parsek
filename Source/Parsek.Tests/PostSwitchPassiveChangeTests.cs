using System;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo POST-SWITCH-PASSIVE-MOTION-TRIGGERS (design 5.4 rule 5): after a switch to an outsider
    /// the watcher counted a passive tumble (or the co-rotating world frame of a low orbit) past
    /// 3 degrees, and an SOI crossing while coasting, as the player changing the vessel, and
    /// started a recording for it. An outsider's attitude now counts only from the first rotation
    /// the player commands, and its orbit baseline moves with an SOI change. A tracked background
    /// member keeps promoting on any change.
    /// </summary>
    public class PostSwitchPassiveChangeTests
    {
        private const ParsekFlightPostSwitchAutoRecord.PostSwitchAttitudeBaselineStep Measure =
            ParsekFlightPostSwitchAutoRecord.PostSwitchAttitudeBaselineStep.Measure;
        private const ParsekFlightPostSwitchAutoRecord.PostSwitchAttitudeBaselineStep FollowPassive =
            ParsekFlightPostSwitchAutoRecord.PostSwitchAttitudeBaselineStep.FollowPassive;
        private const ParsekFlightPostSwitchAutoRecord.PostSwitchAttitudeBaselineStep LatchCommand =
            ParsekFlightPostSwitchAutoRecord.PostSwitchAttitudeBaselineStep.LatchCommand;

        // catches: a passively tumbling outsider measured against a fixed baseline (the bug):
        // with no rotation command its baseline follows it.
        [Fact]
        public void Outsider_NoCommand_FollowsPassiveMotion()
        {
            Assert.Equal(FollowPassive, ParsekFlightPostSwitchAutoRecord.DecidePostSwitchAttitudeBaselineStep(
                trackedInActiveTree: false, rotationCommandSeen: false, rotationCommandNow: false));
        }

        // catches: real player input no longer triggering: the first command latches, and from
        // then on the attitude is measured.
        [Fact]
        public void Outsider_FirstCommand_Latches_ThenMeasures()
        {
            Assert.Equal(LatchCommand, ParsekFlightPostSwitchAutoRecord.DecidePostSwitchAttitudeBaselineStep(
                false, false, true));
            Assert.Equal(Measure, ParsekFlightPostSwitchAutoRecord.DecidePostSwitchAttitudeBaselineStep(
                false, true, false));
        }

        // catches: the fix reaching tracked background members (GS-11's tumbling booster is
        // promoted on its attitude; it is already part of the recording).
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TrackedMember_AlwaysMeasures(bool commandNow)
        {
            Assert.Equal(Measure, ParsekFlightPostSwitchAutoRecord.DecidePostSwitchAttitudeBaselineStep(
                true, false, commandNow));
        }

        // sasAtBaseline, modeAtBaseline, sasNow, modeNow, input pyr, ctrl pyr, expected
        [Theory]
        // nothing commanded, SAS off, a tumble shows no control input
        [InlineData(false, 0, false, 0, 0f, 0f, 0f, 0f, 0f, 0f, false)]
        // SAS on and holding: its own corrections on the control state are not a command
        [InlineData(true, 0, true, 0, 0f, 0f, 0f, 0.4f, -0.2f, 0.1f, false)]
        // the player's keys
        [InlineData(false, 0, false, 0, 1f, 0f, 0f, 1f, 0f, 0f, true)]
        [InlineData(true, 0, true, 0, 0f, 0f, -1f, 0f, 0f, -1f, true)]
        // SAS switched on (it damps the tumble) or off
        [InlineData(false, 0, true, 0, 0f, 0f, 0f, 0f, 0f, 0f, true)]
        [InlineData(true, 0, false, 0, 0f, 0f, 0f, 0f, 0f, 0f, true)]
        // another SAS mode selected (prograde, ...)
        [InlineData(true, 0, true, 1, 0f, 0f, 0f, 0f, 0f, 0f, true)]
        // a mode index change with SAS off is no command
        [InlineData(false, 0, false, 3, 0f, 0f, 0f, 0f, 0f, 0f, false)]
        // SAS off and an autopilot (kRPC, a mod) rotating through the control state
        [InlineData(false, 0, false, 0, 0f, 0f, 0f, 0f, 0.3f, 0f, true)]
        // stick noise below the epsilon
        [InlineData(false, 0, false, 0, 0.005f, 0f, 0f, 0f, 0f, 0.005f, false)]
        public void IsPlayerRotationCommand_Matrix(
            bool sasAtBaseline, int modeAtBaseline, bool sasNow, int modeNow,
            float inPitch, float inYaw, float inRoll,
            float ctrlPitch, float ctrlYaw, float ctrlRoll,
            bool expected)
        {
            Assert.Equal(expected, ParsekFlightPostSwitchAutoRecord.IsPlayerRotationCommand(
                sasAtBaseline, modeAtBaseline, sasNow, modeNow,
                inPitch, inYaw, inRoll, ctrlPitch, ctrlYaw, ctrlRoll));
        }

        private static ParsekFlight.PostSwitchOrbitSnapshot Orbit(string body, double sma)
            => new ParsekFlight.PostSwitchOrbitSnapshot
            {
                IsValid = true, BodyName = body, SemiMajorAxis = sma, Eccentricity = 0.1,
                Inclination = 1, LongitudeOfAscendingNode = 2, ArgumentOfPeriapsis = 3,
            };

        // catches: an SOI crossing while coasting read as the player's orbit change.
        [Fact]
        public void SoiChange_IsPassiveTransition_SameBodyIsNot()
        {
            Assert.True(ParsekFlightPostSwitchAutoRecord.IsPassiveSoiTransition(
                Orbit("Kerbin", 700000), Orbit("Mun", 300000)));
            Assert.False(ParsekFlightPostSwitchAutoRecord.IsPassiveSoiTransition(
                Orbit("Kerbin", 700000), Orbit("Kerbin", 800000)));
            Assert.False(ParsekFlightPostSwitchAutoRecord.IsPassiveSoiTransition(
                default(ParsekFlight.PostSwitchOrbitSnapshot), Orbit("Mun", 300000)));
            // after the baseline moves, a burn on the new body is still an orbit change
            Assert.True(ParsekFlightPostSwitchAutoRecord.HasMeaningfulOrbitChange(
                Orbit("Mun", 300000), Orbit("Mun", 300100)));
        }

        private static ParsekFlight.PostSwitchOrbitSnapshot SunOrbit(
            double sma, double ecc = 0, double inc = 0, double lan = 0, double arg = 0)
            => new ParsekFlight.PostSwitchOrbitSnapshot
            {
                IsValid = true, BodyName = "Sun", SemiMajorAxis = sma, Eccentricity = ecc,
                Inclination = inc, LongitudeOfAscendingNode = lan, ArgumentOfPeriapsis = arg,
                GravParameter = 1.1723328e18, Speed = 6848, PhysicsStepSeconds = 0.02,
            };

        // catches: a ship coasting round the Sun read as changed (lane SUN-1, 2026-12-24_0811). There
        // 440 m of semi-major axis is 0.06 mm/s, one step of the velocity the orbit is read from.
        [Theory]
        [InlineData(440.0, false)]
        [InlineData(5000.0, false)]
        [InlineData(20000.0, true)]
        [InlineData(-20000.0, true)]
        public void OrbitChange_NeedsAChangeOfSpeed(double smaChange, bool expected)
        {
            Assert.Equal(expected, ParsekFlightPostSwitchAutoRecord.HasMeaningfulOrbitChange(
                SunOrbit(2.5e10), SunOrbit(2.5e10 + smaChange)));
        }

        // catches: the node of a level orbit, or the periapsis of a round one, read as a change.
        [Theory]
        [InlineData(0.0, 1e-9, 0.0, 0.0, 170.0, false)]   // round: the periapsis points anywhere
        [InlineData(0.1, 1e-6, 90.0, 60.0, -60.0, false)] // level: the node moves, the periapsis stays
        [InlineData(0.1, 1e-6, 90.0, 60.0, -59.0, true)]  // the periapsis turned by 1 degree
        [InlineData(0.1, 5.0, 90.0, 0.02, -0.02, false)]    // node moved, the plane by under 0.002 degree
        [InlineData(0.1, 5.0, 90.0, 1.0, -1.0, true)]     // the plane tilted by 0.09 degree
        public void OrbitChange_ReadsDirections_NotAnglesNothingFixes(
            double ecc, double inc, double lan, double lanChange, double argChange, bool expected)
        {
            Assert.Equal(expected, ParsekFlightPostSwitchAutoRecord.HasMeaningfulOrbitChange(
                SunOrbit(2.5e10, ecc, inc, lan, 30.0),
                SunOrbit(2.5e10, ecc, inc, lan + lanChange, 30.0 + argChange)));
        }

        // catches: a ship nobody touched read as changed right after a switch. Every loaded ship's
        // orbit steps by half a physics step of gravity then (first row: DKN Station in lane DKN-4,
        // 2026-12-23_0633). A push of 0.5 m/s, along the motion or up, still counts.
        [Theory]
        [InlineData(699745.828, 0.010354032, 177.85, 699745.358, 0.010322902, 177.85, false)]
        [InlineData(700000.0, 0.0, 0.0, 700000.0, 3.2e-5, 90.0, false)]
        [InlineData(700000.0, 0.01, 0.0, 700000.0, 0.01, 0.18, false)]
        [InlineData(700000.0, 0.0, 0.0, 700312.0, 4.46e-4, 0.0, true)]
        [InlineData(700000.0, 0.0, 0.0, 700000.0, 4.46e-4, 90.0, true)]
        public void OrbitChange_InLowOrbit_IgnoresTheStepOfASwitch_SeesAPush(
            double smaBefore, double eccBefore, double argBefore,
            double smaNow, double eccNow, double argNow, bool expected)
        {
            ParsekFlight.PostSwitchOrbitSnapshot Low(double sma, double ecc, double arg)
                => new ParsekFlight.PostSwitchOrbitSnapshot
                {
                    IsValid = true, BodyName = "Kerbin", SemiMajorAxis = sma, Eccentricity = ecc,
                    Inclination = 0.0895244, LongitudeOfAscendingNode = 136.749, ArgumentOfPeriapsis = arg,
                    GravParameter = 3.5316e12, Speed = 2246.1, PhysicsStepSeconds = 0.02,
                };
            Assert.Equal(expected, ParsekFlightPostSwitchAutoRecord.HasMeaningfulOrbitChange(
                Low(smaBefore, eccBefore, argBefore), Low(smaNow, eccNow, argNow)));
        }

        // catches: the step of a switch made low counted after the ship climbed, where the same change
        // of the elements is worth more than the weaker gravity (and the reverse); or a push of 1 m/s
        // at the far end no longer counted.
        [Theory]
        [InlineData(700e3, 0.072, true, 11988e3, false)]
        [InlineData(700e3, 0.072, true, 2000e3, false)]
        [InlineData(11988e3, 0.0005, false, 700e3, false)]
        [InlineData(11988e3, 1.0, false, 700e3, true)]
        [InlineData(11988e3, 1.0, false, 11988e3, true)]
        public void OrbitChange_IsJudgedWhereItHappened_NotOnlyWhereTheShipIsNow(
            double pushRadius, double push, bool radialPush, double radiusNow, bool expected)
        {
            const double mu = 3.5316e12, rp = 700e3, ra = 12000e3;
            double sma = (rp + ra) / 2, e = (ra - rp) / (ra + rp), h = Math.Sqrt(mu * sma * (1 - e * e));
            double SpeedAt(double a, double r) => Math.Sqrt(mu * (2 / r - 1 / a));
            // In the orbital plane, periapsis along x: position and velocity at the push.
            double cosNu = Math.Max(-1.0, Math.Min(1.0, (h * h / (mu * pushRadius) - 1) / e));
            double nu = Math.Acos(cosNu), vr = mu / h * e * Math.Sin(nu), vt = h / pushRadius;
            if (radialPush) vr += push; else vt += push;
            double h2 = pushRadius * vt, sma2 = 1 / (2 / pushRadius - (vr * vr + vt * vt) / mu);
            double er = h2 * vt / mu - 1, et = -h2 * vr / mu;
            double ex = er * Math.Cos(nu) - et * Math.Sin(nu), ey = er * Math.Sin(nu) + et * Math.Cos(nu);
            ParsekFlight.PostSwitchOrbitSnapshot At(double a, double ecc, double arg, double r)
                => new ParsekFlight.PostSwitchOrbitSnapshot
                {
                    IsValid = true, BodyName = "Kerbin", SemiMajorAxis = a, Eccentricity = ecc,
                    ArgumentOfPeriapsis = arg, GravParameter = mu, Speed = SpeedAt(a, r),
                    PhysicsStepSeconds = 0.02,
                };
            Assert.Equal(expected, ParsekFlightPostSwitchAutoRecord.HasMeaningfulOrbitChange(
                At(sma, e, 0, pushRadius),
                At(sma2, Math.Sqrt(ex * ex + ey * ey), Math.Atan2(ey, ex) * 180 / Math.PI, radiusNow)));
        }

        // catches: a plane change or a periapsis turn no longer noticed.
        [Fact]
        public void OrbitChange_StillSeesAPlaneChangeAndAPeriapsisTurn()
        {
            Assert.True(ParsekFlightPostSwitchAutoRecord.HasMeaningfulOrbitChange(
                SunOrbit(2.5e10), SunOrbit(2.5e10, inc: 0.02)));
            Assert.True(ParsekFlightPostSwitchAutoRecord.HasMeaningfulOrbitChange(
                SunOrbit(2.5e10, ecc: 0.01, inc: 3), SunOrbit(2.5e10, ecc: 0.01, inc: 3, arg: 0.02)));
        }

        // catches: the passive rules not wired, or wired after the measurement they guard, or
        // reaching tracked members.
        [Fact]
        public void TheWatcherAppliesThePassiveRulesBeforeMeasuring()
        {
            string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, "Source", "Parsek", "Controllers",
                "ParsekFlightPostSwitchAutoRecord.cs")));

            string att = Body(src, "private static bool EvaluatePostSwitchAttitudeChange(",
                "private static bool FollowPassiveOutsiderAttitude(");
            int follow = att.IndexOf("FollowPassiveOutsiderAttitude(", StringComparison.Ordinal);
            int measure = att.IndexOf("HasMeaningfulAttitudeChange(", StringComparison.Ordinal);
            Assert.True(follow > 0 && measure > follow);

            string fol = Body(src, "private static bool FollowPassiveOutsiderAttitude(",
                "internal enum PostSwitchAttitudeBaselineStep");
            Assert.Contains("DecidePostSwitchAttitudeBaselineStep(", fol);
            Assert.Contains("state.TrackedInActiveTree", fol);

            string orb = Body(src, "private static bool EvaluatePostSwitchOrbitChange(",
                "private void PrepareActiveTreeForFreshPostSwitchRecording(");
            int tracked = orb.IndexOf("if (!state.TrackedInActiveTree)", StringComparison.Ordinal);
            int soi = orb.IndexOf("IsPassiveSoiTransition(", StringComparison.Ordinal);
            int rebase = orb.IndexOf("state.BaselineOrbit = current;", StringComparison.Ordinal);
            int change = orb.IndexOf("HasMeaningfulOrbitChange(", StringComparison.Ordinal);
            Assert.True(tracked > 0 && soi > tracked && rebase > soi && change > rebase);

            string baseline = Body(src, "private bool CapturePostSwitchAutoRecordBaseline(",
                "private static HashSet<string> CapturePostSwitchPartStateTokens(");
            Assert.Contains("state.RotationCommandSeen = false;", baseline);
            Assert.Contains("state.BaselineSasEnabled = ReadSasEnabled(v);", baseline);
        }

        private static string Body(string src, string startMarker, string endMarker)
        {
            int start = src.IndexOf(startMarker, StringComparison.Ordinal);
            Assert.True(start >= 0, startMarker);
            int end = src.IndexOf(endMarker, start, StringComparison.Ordinal);
            Assert.True(end > start, endMarker);
            return src.Substring(start, end - start);
        }
    }
}
