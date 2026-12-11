using Xunit;
using UnityEngine;

namespace Parsek.Tests
{
    public class CatmullRomFitTests
    {
        [Fact]
        public void Evaluate_UniformKnots_MatchesLinearMidpointForLinearControls()
        {
            var samples = new[]
            {
                Point(0.0, 0.0, 0.0, 0.0),
                Point(1.0, 0.0, 0.0, 10.0),
                Point(2.0, 0.0, 0.0, 20.0),
                Point(3.0, 0.0, 0.0, 30.0),
            };

            var spline = TrajectoryMath.CatmullRomFit.Fit(samples, 0.5, out string failureReason);

            Assert.True(spline.IsValid, failureReason);
            Vector3d evaluated = TrajectoryMath.CatmullRomFit.Evaluate(spline, 1.5);
            Assert.Equal(15.0, evaluated.z, 6);
        }

        [Fact]
        public void Evaluate_NonUniformShortSegment_ScalesTangentsBySegmentDuration()
        {
            var samples = new[]
            {
                Point(0.0, 0.0, 0.0, 0.0),
                Point(1.0, 0.0, 0.0, 100.0),
                Point(1.1, 0.0, 0.0, 110.0),
                Point(10.0, 0.0, 0.0, 1000.0),
            };

            var spline = TrajectoryMath.CatmullRomFit.Fit(samples, 0.5, out string failureReason);

            Assert.True(spline.IsValid, failureReason);
            Vector3d evaluated = TrajectoryMath.CatmullRomFit.Evaluate(spline, 1.05);
            Assert.Equal(105.0, evaluated.z, 6);
        }

        [Fact]
        public void Evaluate_Pr708AtmosphericShortSegment_StaysWithinAdjacentControls()
        {
            var samples = new[]
            {
                Point(124.89846534728612, -0.0721130071451271, -68.0374375190895, 52024.924057189724),
                Point(125.71846534728596, -0.071937277156953972, -67.917931275748558, 52705.751685657306),
                Point(125.9784653472859, -0.071881883407706529, -67.880096707885329, 52921.17572358402),
                Point(128.978465347286, -0.071237061980443314, -67.44556363354171, 55392.082665248076),
            };

            var spline = TrajectoryMath.CatmullRomFit.Fit(samples, 0.5, out string failureReason);

            Assert.True(spline.IsValid, failureReason);
            Vector3d evaluated = TrajectoryMath.CatmullRomFit.Evaluate(spline, 125.758465347286);
            Assert.InRange(evaluated.x, samples[1].latitude, samples[2].latitude);
            Assert.InRange(evaluated.y, samples[1].longitude, samples[2].longitude);
            Assert.InRange(evaluated.z, samples[1].altitude, samples[2].altitude);
        }

        // Todo SPLINE-FIT-DUPLICATE-SAMPLE (Steam play test 2026-12-09): a debris seed repeated
        // at a section start and a background structural Dock snapshot at the UT of the last
        // sample each put two byte-equal samples at one UT; the fit refused the section
        // ("non-monotonic UT at sample N: X <= X") and playback fell back to straight lines.
        // catches: an exact duplicate failing the whole section's spline
        [Fact]
        public void Fit_ExactDuplicateAtSectionStart_IsSkipped_SplineValid()
        {
            var samples = new[]
            {
                Point(0.0, 1.0, 2.0, 100.0),
                Point(0.0, 1.0, 2.0, 100.0),
                Point(1.0, 1.1, 2.1, 110.0),
                Point(2.0, 1.2, 2.2, 120.0),
                Point(3.0, 1.3, 2.3, 130.0),
            };

            var spline = TrajectoryMath.CatmullRomFit.Fit(
                samples, 0.5, out string failureReason, null, out int duplicates);

            Assert.True(spline.IsValid, failureReason);
            Assert.Equal(1, duplicates);
            Assert.Equal(new[] { 0.0, 1.0, 2.0, 3.0 }, spline.KnotsUT);
            Assert.Equal(115.0, TrajectoryMath.CatmullRomFit.Evaluate(spline, 1.5).z, 6);
        }

        [Fact]
        public void Fit_ExactDuplicateAtSectionEnd_IsSkipped_EndpointKept()
        {
            var samples = new[]
            {
                Point(0.0, 0.0, 0.0, 0.0),
                Point(1.0, 0.0, 0.0, 10.0),
                Point(2.0, 0.0, 0.0, 20.0),
                Point(3.0, 0.0, 0.0, 30.0),
                Point(3.0, 0.0, 0.0, 30.0),
            };

            var spline = TrajectoryMath.CatmullRomFit.Fit(
                samples, 0.5, out string failureReason, null, out int duplicates);

            Assert.True(spline.IsValid, failureReason);
            Assert.Equal(1, duplicates);
            Assert.Equal(4, spline.KnotsUT.Length);
            Assert.Equal(30.0, TrajectoryMath.CatmullRomFit.Evaluate(spline, 3.0).z, 6);
        }

        // catches: the dedup widened to hide a real same-UT disagreement or a UT going back
        [Fact]
        public void Fit_SameUtDifferentPosition_OrUtGoingBack_StillFails()
        {
            var samePlaceDiffers = new[]
            {
                Point(0.0, 0.0, 0.0, 0.0),
                Point(1.0, 0.0, 0.0, 10.0),
                Point(1.0, 0.0, 0.0, 10.5),
                Point(2.0, 0.0, 0.0, 20.0),
                Point(3.0, 0.0, 0.0, 30.0),
            };
            var differs = TrajectoryMath.CatmullRomFit.Fit(samePlaceDiffers, 0.5, out string reason1);
            Assert.False(differs.IsValid);
            Assert.Contains("non-monotonic UT at sample 2", reason1);

            var goesBack = new[]
            {
                Point(0.0, 0.0, 0.0, 0.0),
                Point(1.0, 0.0, 0.0, 10.0),
                Point(0.5, 0.0, 0.0, 10.0),
                Point(2.0, 0.0, 0.0, 20.0),
                Point(3.0, 0.0, 0.0, 30.0),
            };
            var back = TrajectoryMath.CatmullRomFit.Fit(goesBack, 0.5, out string reason2);
            Assert.False(back.IsValid);
            Assert.Contains("non-monotonic UT at sample 2", reason2);
        }

        // catches: duplicates counted toward the four-sample minimum
        [Fact]
        public void Fit_DuplicatesDoNotCountTowardTheMinimum()
        {
            var samples = new[]
            {
                Point(0.0, 0.0, 0.0, 0.0),
                Point(0.0, 0.0, 0.0, 0.0),
                Point(1.0, 0.0, 0.0, 10.0),
                Point(2.0, 0.0, 0.0, 20.0),
            };
            var spline = TrajectoryMath.CatmullRomFit.Fit(samples, 0.5, out string reason);
            Assert.False(spline.IsValid);
            Assert.Contains("exact duplicates 1", reason);
        }

        private static TrajectoryPoint Point(double ut, double latitude, double longitude, double altitude)
        {
            return new TrajectoryPoint
            {
                ut = ut,
                latitude = latitude,
                longitude = longitude,
                altitude = altitude,
                bodyName = "Kerbin",
            };
        }
    }
}
