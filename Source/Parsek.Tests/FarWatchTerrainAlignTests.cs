using System;
using System.Globalization;
using System.IO;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo FAR-WATCH-HANDBACK-GROUND-TILTED: the ground kept under a landed ship while the far
    /// watch was in orbit of the same body stays turned by the body's spin (stock
    /// <c>PQ.PreciseUpdateSubQuadsPosition</c> corrects its position only), so the ship came back
    /// 1.7 m in the ground of the Mun and was thrown up. The numbers are the flights of
    /// 2026-12-27 (CLG-2, CLG-3).
    /// </summary>
    public class FarWatchTerrainAlignTests
    {
        private const double MunPeriod = 138984.38;
        private const double DunaPeriod = 65517.859;

        /// <summary>The tilt between two rotations about one axis, as stored in single precision.</summary>
        private static double TiltAfter(double seconds, double period, double startDeg)
        {
            double a = startDeg * Math.PI / 360.0, b = (startDeg + 360.0 * seconds / period) * Math.PI / 360.0;
            return FarWatchTerrainAlign.TiltDegrees(0f, (float)Math.Sin(a), 0f, (float)Math.Cos(a),
                0f, (float)Math.Sin(b), 0f, (float)Math.Cos(b));
        }

        // catches: a wrong angle, and with it the proof: the tilt after the time away, times the
        // ship's distance from its quad's centre, is the height the ship was off by.
        [Theory]
        [InlineData(220.3, MunPeriod, 170.0, 4.108 - 2.415, 0.03)]
        [InlineData(223.0, MunPeriod, 171.0, 4.186 - 2.463, 0.03)]
        [InlineData(15.3, DunaPeriod, 370.0, 4.963 - 4.420, 0.03)]
        [InlineData(6.5, DunaPeriod, 369.0, 4.963 - 4.733, 0.03)]
        public void TheTilt_ExplainsTheFlownErrors(double awaySeconds, double period, double armMeters,
            double flownErrorMeters, double within)
        {
            double tilt = TiltAfter(awaySeconds, period, 73.0);
            Assert.InRange(tilt * Math.PI / 180.0 * armMeters, flownErrorMeters - within, flownErrorMeters + within);
            Assert.True(FarWatchTerrainAlign.ShouldTurnQuad(tilt));
        }

        // catches: the angle read from the dot product (zero under about 0.03 deg in single
        // precision), or a rotation and its negated twin read as a full turn apart.
        [Fact]
        public void SmallTilts_AreSeen_AndTheSignOfTheQuaternionDoesNotCount()
        {
            Assert.InRange(TiltAfter(1.0, MunPeriod, 200.0), 0.0025, 0.0027);
            Assert.Equal(0.0, FarWatchTerrainAlign.TiltDegrees(0.5, 0.5, 0.5, 0.5, -0.5, -0.5, -0.5, -0.5), 9);
            Assert.Equal(180.0, FarWatchTerrainAlign.TiltDegrees(0, 1, 0, 0, 0, 0, 0, 1), 6);
        }

        // catches: a tolerance that writes float noise every time, or leaves an error the
        // placement would write into the ship's altitude (5 mm at 1 km from the quad's centre).
        [Fact]
        public void TheTolerance_IsUnderThePlacementTolerance_AndOverFloatNoise()
        {
            Assert.True(FarWatchTerrainAlign.TiltToleranceDegrees * Math.PI / 180.0 * 1000.0
                < FarWatchHandbackGround.PlacementToleranceMeters);
            Assert.False(FarWatchTerrainAlign.ShouldTurnQuad(FarWatchTerrainAlign.TiltDegrees(0f, 0.6f, 0f, 0.8f,
                0f, 0.6f + 6e-8f, 0f, 0.8f)));
        }

        // catches: a pass in the inertial frame (stale the next tick), one every tick, or none
        // after the body turned.
        [Fact]
        public void OnePass_AfterEachReturnToTheRotatingFrame()
        {
            Assert.True(FarWatchTerrainAlign.ShouldPass(true, true, false, 0.0));
            Assert.True(FarWatchTerrainAlign.ShouldPass(true, true, true, 0.57));
            Assert.True(FarWatchTerrainAlign.ShouldPass(true, true, true, double.NaN));
            Assert.False(FarWatchTerrainAlign.ShouldPass(true, true, true, 0.0));
            Assert.False(FarWatchTerrainAlign.ShouldPass(false, true, false, 0.57));
            Assert.False(FarWatchTerrainAlign.ShouldPass(true, false, false, 0.57));
        }

        [Fact]
        public void PassLine_IsInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("kept ground turned back to the body sphere=Mun quads=312 turned=300 maxTiltDeg=0.5706 positioned=True",
                    FarWatchTerrainAlign.FormatPass("Mun", 312, 300, 0.57062, true));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // catches: a pass that runs only while the watch runs or only in the teardown, one whose
        // turned colliders are trusted at once, and a rotation written without stock's position.
        [Fact]
        public void Controller_TicksItInTheWatchAndInTheGroundHold()
        {
            string dir = Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek", "Controllers");
            string main = SourceScanText.ReadCode(Path.Combine(dir, "FarWatchController.cs"));
            string tick = FarWatchSource.Body(main, "internal void Tick()");
            Assert.Matches(@"if \(terrainAlign\.Tick\(\)\)\s*terrainReadyTicks = 0;[\s\S]*TickTeardown\(\);", tick);
            string reset = FarWatchSource.Body(main, "private void ResetPerWatchState()");
            Assert.Contains("terrainAlign.Clear();", reset);
            Assert.Contains("groundRebuilt = false;", reset);
            string hold = FarWatchSource.Body(SourceScanText.ReadCode(Path.Combine(dir, "FarWatchController.HandbackGround.cs")),
                "private void TickGroundHold()");
            Assert.Matches(@"terrainAlign\.Tick\(\)\)\s*groundHoldReadyTicks = 0;[\s\S]*RaycastGroundUnder\(", hold);
            string align = SourceScanText.ReadCode(Path.Combine(dir, "FarWatchTerrainAlign.cs"));
            Assert.Matches(@"q\.quadTransform\.rotation = rotation;[\s\S]*preciseUpdate\.Invoke\(sphere, null\);", align);
        }

        // catches: a renamed stock member (both are private to stock and read by name).
        [Fact]
        public void StockStillHasTheQuadListAndThePositionCorrection()
        {
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            Assert.Equal(typeof(System.Collections.Generic.List<PQ>), typeof(PQS).GetField("LocalSpacePQList", any)?.FieldType);
            Assert.NotNull(typeof(PQS).GetMethod("PreciseUpdateQuadsPosition", any, null, Type.EmptyTypes, null));
        }
    }

    /// <summary>The second layer: a ship is never released on ground that is not where it rests on it.</summary>
    public class FarWatchGroundMismatchTests
    {
        private static FarWatchGroundPlacement Kind(double rest, double now, bool landed = true, bool splashed = false,
            bool packed = true)
            => FarWatchHandbackGround.DecidePlacement(true, landed, splashed, packed, rest, now).Kind;

        // catches: the release that threw the ships (too low), its mirror (too high: it falls),
        // and a ship wholly under the ground, below which stock's ray finds nothing.
        [Theory]
        [InlineData(4.108, 2.415)]
        [InlineData(4.186, 2.463)]
        [InlineData(4.963, 4.420)]
        [InlineData(4.108, 5.801)]
        [InlineData(4.108, double.NaN)]
        public void OffItsGround_IsNotReleased(double rest, double now)
        {
            Assert.True(FarWatchHandbackGround.IsOffItsGround(Kind(rest, now)));
        }

        // catches: a hold for a ship the placement handles, one afloat, flying or in physics, or
        // one whose rest height was never read.
        [Fact]
        public void EveryOtherShip_IsReleasedAsBefore()
        {
            Assert.False(FarWatchHandbackGround.IsOffItsGround(Kind(4.963, 4.733)));
            Assert.False(FarWatchHandbackGround.IsOffItsGround(Kind(2.126, 2.126)));
            Assert.False(FarWatchHandbackGround.IsOffItsGround(Kind(4.108, 2.415, splashed: true)));
            Assert.False(FarWatchHandbackGround.IsOffItsGround(Kind(4.108, 2.415, landed: false)));
            Assert.False(FarWatchHandbackGround.IsOffItsGround(Kind(4.108, 2.415, packed: false)));
            Assert.False(FarWatchHandbackGround.IsOffItsGround(Kind(double.NaN, 2.415)));
        }

        // catches: a rebuild before the realign had its chance, one every tick, or none.
        [Fact]
        public void TheGround_IsRealignedFirst_ThenBuiltAnewOnce()
        {
            int n = FarWatchHandbackGround.GroundRebuildAfterTicks;
            Assert.Equal(FarWatchGroundFixStep.None, FarWatchHandbackGround.DecideGroundFix(false, 0, false));
            Assert.Equal(FarWatchGroundFixStep.Realign, FarWatchHandbackGround.DecideGroundFix(true, 1, false));
            Assert.Equal(FarWatchGroundFixStep.Wait, FarWatchHandbackGround.DecideGroundFix(true, n - 1, false));
            Assert.Equal(FarWatchGroundFixStep.Rebuild, FarWatchHandbackGround.DecideGroundFix(true, n, false));
            Assert.Equal(FarWatchGroundFixStep.Wait, FarWatchHandbackGround.DecideGroundFix(true, n + 1, true));
            // The rebuild (about 2 s) and ten good ticks after it fit in the wait well before its limit.
            Assert.True(n + 500 < FarWatchController.TerrainWaitMaxTicks);
        }

        [Fact]
        public void TheLine_SaysTheWaitAndTheStep()
        {
            Assert.Equal("ground under the ship is not where it was; the ship is not released step=Realign found=TooFar shipPid=7 restHeightM=4.108 heightNowM=2.415 ticks=1",
                FarWatchHandbackGround.FormatGroundMismatchLine(FarWatchGroundFixStep.Realign, FarWatchGroundPlacement.TooFar, 7, 4.108, 2.415, 1));
            Assert.Equal("ground under the ship is where it was again step=None found=Placed shipPid=7 restHeightM=4.108 heightNowM=4.100 ticks=3",
                FarWatchHandbackGround.FormatGroundMismatchLine(FarWatchGroundFixStep.None, FarWatchGroundPlacement.Placed, 7, 4.108, 4.1, 3));
        }

        // catches: the wait counting ticks on ground that is off, in the teardown or in the hold
        // (its release puts the ship back in physics just the same).
        [Fact]
        public void BothWaits_StartOverOnSuchGround()
        {
            string main = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.cs"));
            string teardown = FarWatchSource.Body(main, "private void TickTeardown()");
            Assert.Matches(@"terrainReadyTicks = hitTerrain \?[^;]*;\s*if \(hitTerrain && StepGroundMismatch\([^;]*\)\)\s*terrainReadyTicks = 0;[\s\S]*DecideTerrainWait\(",
                teardown);
            string ground = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.HandbackGround.cs"));
            string hold = FarWatchSource.Body(ground, "private void TickGroundHold()");
            Assert.Matches(@"if \(ground && StepGroundMismatch\([^;]*\)\)\s*ground = false;\s*groundHoldReadyTicks = ground \?", hold);
            Assert.DoesNotContain(".altitude", FarWatchSource.Body(ground, "private bool StepGroundMismatch("));
        }
    }
}
