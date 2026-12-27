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
            Assert.Matches(@"if \(terrainAlign\.Tick\(\)\)\s*\{\s*terrainReadyTicks = 0;[\s\S]*TickTeardown\(\);", tick);
            string reset = FarWatchSource.Body(main, "private void ResetPerWatchState()");
            Assert.Contains("terrainAlign.Clear();", reset);
            Assert.Contains("groundRebuilt = false;", reset);
            string hold = FarWatchSource.Body(SourceScanText.ReadCode(Path.Combine(dir, "FarWatchController.HandbackGround.cs")),
                "private void TickGroundHold()");
            Assert.Matches(@"terrainAlign\.Tick\(\)\)\s*\{\s*groundHoldReadyTicks = 0;[\s\S]*RaycastGroundUnder\(", hold);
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

        /// <summary>The height the controller reads: stock's ray from the root, then every other surface in its column.</summary>
        private static double Read(double rest, double lowerRay, params double[] surfaces)
        {
            var pick = new FarWatchGroundPick(rest, true);
            if (lowerRay >= 0.0)
                pick.Add(lowerRay, true);
            foreach (double s in surfaces)
                pick.Add(s, true);
            return pick.Height;
        }

        /// <summary>Ticks on the same ground until the ship is put on it; -1 = never in a minute.</summary>
        private static int TicksToSettle(double rest, Func<int, double> height, bool foundTerrain = true,
            bool stoodOnTerrain = true, bool tiltRuledOut = true)
        {
            var settle = new FarWatchGroundSettle();
            for (int tick = 1; tick <= 3000; tick++)
                if (settle.Step(Kind(rest, height(tick)), height(tick), foundTerrain, stoodOnTerrain, tiltRuledOut)
                    == FarWatchGroundVerdict.SettleAsItIs)
                    return tick;
            return -1;
        }

        // catches: the release that threw the ships (too low), its mirror (too high: it falls),
        // and a root column with no surface at all: none near the root and no terrain above it
        // (NaN; a root just under its surface has a height under zero instead).
        [Theory]
        [InlineData(4.108, 2.415)]
        [InlineData(4.186, 2.463)]
        [InlineData(4.963, 4.420)]
        [InlineData(4.108, 5.801)]
        [InlineData(4.108, -28.0)]
        [InlineData(0.0995, -0.45)]
        [InlineData(4.108, double.NaN)]
        public void OffItsGround_IsNotReleased(double rest, double now)
        {
            Assert.True(FarWatchHandbackGround.IsOffItsGround(Kind(rest, now)));
        }

        // catches: a ship with a low root part (the owner's probe rests at 0.0995 m) held for good
        // because the ordinary reload offset (-0.23 to +0.17 m) put the root under the surface,
        // where stock's ray misses it, or reads what is 3.2 m below a runway.
        [Theory]
        [InlineData(0.10, -1.0, -0.02)]
        [InlineData(0.10, 3.2, -0.02)]
        [InlineData(0.0995, -1.0, -0.13)]
        [InlineData(0.0995, 0.45, -0.02)]
        [InlineData(-0.03, 3.2, -0.20)]
        public void ALowRootUnderItsSurface_IsLiftedAndReleased(double rest, double lowerRay, double surface)
        {
            double now = Read(rest, lowerRay, surface);
            Assert.Equal(surface, now, 9);
            FarWatchGroundPlacementDecision d = FarWatchHandbackGround.DecidePlacement(true, true, false, true, rest, now);
            Assert.Equal(FarWatchGroundPlacement.Placed, d.Kind);
            Assert.Equal(rest - surface, d.DeltaMeters, 9);
            Assert.True(d.DeltaMeters > 0.0);
            Assert.False(FarWatchHandbackGround.IsOffItsGround(d.Kind));
        }

        // catches: something over a low root (a pipe, a ledge) taken for its ground, and a roof
        // in reach of the search near the root.
        [Fact]
        public void WhatIsOverTheRoot_DoesNotReplaceItsGround()
        {
            Assert.Equal(0.12, Read(0.10, 0.12, 0.12, -0.30), 9);
            Assert.Equal(-0.02, Read(0.10, 3.2, -0.30, -0.02, 3.2), 9);
            Assert.Equal(0.12, Read(0.10, 0.12, double.NaN), 9);
            Assert.True(double.IsNaN(Read(4.1, -1.0)));
            // The search starts over any surface the placement could still answer, and under a roof.
            Assert.Equal(FarWatchHandbackGround.RestBelowSurfaceMaxMeters + FarWatchHandbackGround.PlacementMaxMeters,
                FarWatchHandbackGround.GroundNearAboveMeters, 9);
            Assert.True(FarWatchHandbackGround.GroundNearAboveMeters < 2.0);
        }

        // catches: the terrain just under a thin slab taken for the ship's ground because it is
        // closer to the rest height: 0.05 m lifted instead of 0.20 m, released 0.15 m in the slab.
        // Mirror: the ship came back too high over the slab and is lowered onto it, not into it.
        [Theory]
        [InlineData(2.00, 1.80, 1.95, 0.20)]
        [InlineData(2.00, 1.80, 2.00, 0.20)]
        [InlineData(2.00, 2.15, 2.20, -0.15)]
        [InlineData(2.00, 1.98, 2.02, 0.02)]
        [InlineData(0.10, -0.02, 0.10, 0.12)]
        public void AThinSlabOverTheTerrain_IsTheGround(double rest, double slab, double terrain, double delta)
        {
            // Stock's ray from the root stops at the slab, or starts under it.
            double lower = slab >= 0.0 ? slab : terrain;
            Assert.Equal(slab, Read(rest, lower, slab, terrain), 9);
            Assert.Equal(slab, Read(rest, lower, terrain, slab), 9);
            Assert.Equal(delta, FarWatchHandbackGround.DecidePlacement(true, true, false, true, rest,
                Read(rest, lower, terrain, slab)).DeltaMeters, 9);
        }

        // catches: a bound under the offsets flown, or one that lets a pipe 0.4 m off win.
        [Fact]
        public void TheReloadOffsetBound_HoldsEveryOffsetFlown()
        {
            Assert.True(FarWatchHandbackGround.ReloadOffsetMeters > 0.23);
            Assert.True(FarWatchHandbackGround.ReloadOffsetMeters < 0.4);
            Assert.Equal(2.10, Read(2.00, 1.60, 1.60, 2.10), 9);
            // None that near: the closest one.
            Assert.Equal(2.40, Read(2.00, 1.50, 1.50, 2.40), 9);
        }

        // catches: the flown lock (LR-LOCAL-2, a one-part ship on Kerbin): stock's Vessel.Load
        // raised it 0.78 m to the calculated surface, the ground was right from the first tick, and
        // the ship was kept on rails for 90 s. Mirror: a ship far under right ground is lifted.
        [Theory]
        [InlineData(0.013, 0.708, -0.695)]
        [InlineData(0.0995, 1.4, -1.3005)]
        [InlineData(4.108, 2.415, 1.693)]
        [InlineData(4.108, -28.0, 32.108)]
        public void OnRightGround_TheShipGoesToItsRestHeight_InASecondAndAHalf(double rest, double now, double delta)
        {
            Assert.Equal(FarWatchGroundSettle.TerrainTicks, TicksToSettle(rest, t => now));
            Assert.True(FarWatchGroundSettle.TerrainTicks <= 100);
            Assert.Equal(delta, FarWatchHandbackGround.PlaceOnGroundAsItIs(rest, now).DeltaMeters, 9);
        }

        // catches: a release on tilted tiles, over no ground at all, or on ground still moving.
        [Fact]
        public void TiltedOrMissingGround_IsWaitedForWithoutEnd_AndMovingGroundUntilItIsStill()
        {
            Assert.Equal(-1, TicksToSettle(4.108, t => 2.415, tiltRuledOut: false));
            Assert.Equal(-1, TicksToSettle(4.108, t => double.NaN));
            Assert.Equal(FarWatchGroundPlacement.NoGroundHit, FarWatchHandbackGround.PlaceOnGroundAsItIs(4.108, double.NaN).Kind);
            // It moves for 60 ticks (0.05 m each, so tick by tick it looks still), then stands.
            int still = TicksToSettle(0.1, t => 1.0 + 0.05 * Math.Min(t, 60));
            Assert.InRange(still, 60 + FarWatchGroundSettle.TerrainTicks - 2, 60 + FarWatchGroundSettle.TerrainTicks);
            // One gap and it counts from there.
            Assert.Equal(40 + FarWatchGroundSettle.TerrainTicks, TicksToSettle(0.1, t => t == 40 ? double.NaN : 1.0));
        }

        // catches: the controls locked for longer than ten seconds by ground that is there.
        [Fact]
        public void GroundThatIsThere_NeverHoldsAShipLongerThanTenSeconds()
        {
            Assert.Equal(FarWatchGroundSettle.MaxTicks, TicksToSettle(0.1, t => t % 2 == 0 ? 1.0 : 1.3));
            // In and out of the bound from tick to tick: no ten good ticks in a row ever come.
            Assert.InRange(TicksToSettle(0.1, t => t % 2 == 0 ? 0.55 : 0.65), 1, FarWatchGroundSettle.MaxTicks + 1);
            Assert.True(FarWatchGroundSettle.MaxTicks <= 500 && FarWatchGroundSettle.MaxTicks < FarWatchController.TerrainWaitMaxTicks);
        }

        // catches: a ship put on the terrain under a runway or a base that is still loading, also
        // under a slab thinner than the bound, and one held there for good when it never comes.
        [Theory]
        [InlineData(2.0, 5.2)]
        [InlineData(2.0, 2.3)]
        public void ABuildingThatIsNotBackYet_IsWaitedFor_FiveSeconds(double rest, double terrain)
        {
            Assert.Equal(FarWatchGroundSettle.OtherTicks, TicksToSettle(rest, t => terrain, foundTerrain: true, stoodOnTerrain: false));
            Assert.True(FarWatchGroundSettle.OtherTicks <= 250);
            // It comes back in the meantime: the ordinary release.
            var settle = new FarWatchGroundSettle();
            for (int t = 0; t < 200; t++)
                Assert.Equal(FarWatchGroundVerdict.Wait, settle.Step(Kind(rest, terrain), terrain, true, false, true));
            Assert.Equal(FarWatchGroundVerdict.Right, settle.Step(Kind(rest, rest + 0.1), rest + 0.1, false, false, true));
            // Mirror: only a building is found where the ship stood on terrain.
            Assert.Equal(FarWatchGroundSettle.OtherTicks, TicksToSettle(rest, t => terrain, foundTerrain: false, stoodOnTerrain: true));
        }

        // catches: a pipe or a rock that is closer to the rest height taken for the terrain the ship
        // stood on, after stock raised the ship; and the parts of a base under the ground put
        // before the ground, for a ship that stood on its floor.
        [Fact]
        public void TerrainGoesFirst_OnlyForAShipThatStoodOnIt()
        {
            var onTerrain = new FarWatchGroundPick(0.1, true);
            onTerrain.Add(0.3, false);
            onTerrain.Add(0.9, true);
            onTerrain.Add(0.2, false);
            Assert.True(onTerrain.OnTerrain);
            Assert.Equal(0.9, onTerrain.Height, 9);
            var onBase = new FarWatchGroundPick(2.0, false);
            onBase.Add(5.0, false);
            onBase.Add(2.3, true);
            onBase.Add(double.NaN, false);
            Assert.True(onBase.OnTerrain);
            Assert.Equal(2.3, onBase.Height, 9);
            onBase.Add(2.05, false);
            Assert.False(onBase.OnTerrain);
        }

        // catches: a splashed, flying or unpacked ship, or the end spawn's vessel (no rest
        // height), made to wait.
        [Fact]
        public void AShipThatIsNotPlaced_NeverWaits()
        {
            foreach (FarWatchGroundPlacement kind in new[] { FarWatchGroundPlacement.NotLanded, FarWatchGroundPlacement.NotPacked,
                FarWatchGroundPlacement.NoRestHeight })
                Assert.Equal(FarWatchGroundVerdict.Right, new FarWatchGroundSettle().Step(kind, double.NaN, false, true, false));
            // An ordinary reload offset is released as before, whatever the check of the tiles said.
            Assert.Equal(FarWatchGroundVerdict.Right, new FarWatchGroundSettle().Step(Kind(4.963, 4.733), 4.733, true, true, false));
        }

        // catches: the height read under the center of mass (RaycastGroundUnder) instead of the
        // root, a roof high over the ship taken for ground, and the rest height read differently.
        [Fact]
        public void TheHeightRead_IsTheRootsOwnColumn()
        {
            string ground = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.HandbackGround.cs"));
            string read = FarWatchSource.Body(ground, "private FarWatchGroundPick ReadGround(");
            Assert.Matches(@"GetHeightFromTerrain\(true\)[\s\S]*GroundNearAboveMeters, false\)[\s\S]*IsWithinPlacement\([\s\S]*GroundRayStartMeters, true\)", read);
            string column = FarWatchSource.Body(ground, "private static void AddSurfacesUnder(");
            Assert.Contains("v.vesselTransform.position", column);
            Assert.Contains("if (!terrainOnly || terrain)", column);
            Assert.Contains("ReadGround(v, restHeight)", FarWatchSource.Body(ground, "private FarWatchGroundVerdict StepGround("));
            Assert.Matches(@"if \(near < 0\.0\)\s*\{\s*shipRestHeight = near;\s*shipRestOnTerrain = nearTerrain;", FarWatchSource.Body(ground, "private void CaptureShipRestHeight()"));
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

        // catches: a rebuild of ground that was checked and is right, one every tick, or none (or
        // one after a long wait) when the tiles could not be checked.
        [Fact]
        public void TheGround_IsCheckedAgain_AndBuiltAnewOnlyWhenItCouldNotBe()
        {
            Assert.Equal(FarWatchGroundFixStep.None, FarWatchHandbackGround.DecideGroundFix(false, 0, true, false));
            Assert.Equal(FarWatchGroundFixStep.Realign, FarWatchHandbackGround.DecideGroundFix(true, 1, false, false));
            Assert.Equal(FarWatchGroundFixStep.Wait, FarWatchHandbackGround.DecideGroundFix(true, 2, false, false));
            Assert.Equal(FarWatchGroundFixStep.Wait, FarWatchHandbackGround.DecideGroundFix(true, 1000, false, false));
            Assert.Equal(FarWatchGroundFixStep.Rebuild, FarWatchHandbackGround.DecideGroundFix(true, 1, true, false));
            Assert.Equal(FarWatchGroundFixStep.Rebuild, FarWatchHandbackGround.DecideGroundFix(true, 2, true, false));
            Assert.Equal(FarWatchGroundFixStep.Wait, FarWatchHandbackGround.DecideGroundFix(true, 3, true, true));
        }

        // catches: a check that threw or missed a stock member taken for a passed one, or the
        // result of an old pass kept after the frame turned on.
        [Fact]
        public void TheCheck_SaysWhetherItPassed()
        {
            string align = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchTerrainAlign.cs"));
            Assert.Contains("Checked = Failed = false;", FarWatchSource.Body(align, "internal void Clear()"));
            string tick = FarWatchSource.Body(align, "internal bool Tick()");
            Assert.Matches(@"if \(!body\.inverseRotation\)\s*\{\s*Clear\(\);", tick);
            Assert.Matches(@"Failed = false;[\s\S]*PassGuarded\([\s\S]*Checked = !Failed;\s*return turned;", tick);
            Assert.Matches(@"catch[\s\S]*Failed = true;", FarWatchSource.Body(align, "private bool PassGuarded("));
            Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(FarWatchSource.Body(align, "private bool Pass("), "Failed = true;").Count);
            var fresh = new FarWatchTerrainAlign();
            Assert.False(fresh.Checked);
            Assert.False(fresh.Failed);
        }

        [Fact]
        public void TheLine_SaysTheWaitAndTheStep()
        {
            Assert.Equal("ground under the ship is not where it was; the ship is not released step=Realign found=TooFar shipPid=7 restHeightM=4.108 heightNowM=2.415 ticks=1",
                FarWatchHandbackGround.FormatGroundMismatchLine(FarWatchGroundFixStep.Realign, FarWatchGroundPlacement.TooFar, 7, 4.108, 2.415, 1));
            Assert.Equal("ground under the ship is where it was again step=None found=Placed shipPid=7 restHeightM=4.108 heightNowM=4.100 ticks=3",
                FarWatchHandbackGround.FormatGroundMismatchLine(FarWatchGroundFixStep.None, FarWatchGroundPlacement.Placed, 7, 4.108, 4.1, 3));
            Assert.Equal("ground under the ship is right but the ship is not at its rest height; it is put there shipPid=7 restHeightM=0.013 heightNowM=0.708 stoodOn=terrain found=terrain stillTicks=75 thereTicks=80",
                FarWatchHandbackGround.FormatGroundSettledLine(7, 0.013, 0.708, true, true, 75, 80));
        }

        // catches: the wait counting ticks on ground that is off, in the teardown or in the hold
        // (its release puts the ship back in physics just the same); a count that lives on over a gap
        // or over turned tiles; and a settled ship placed under the bound of the ordinary one.
        [Fact]
        public void BothWaits_CountTheSameWay()
        {
            string main = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.cs"));
            Assert.Matches(@"terrainReadyTicks = CountReadyTicks\(terrainReadyTicks, hitTerrain, tv,[^;]*;\s*FarWatchTerrainStep step = FarWatchHandbackGround\.DecideTerrainWait\(",
                FarWatchSource.Body(main, "private void TickTeardown()"));
            const string turned = @"terrainAlign\.Tick\(\)\)\s*\{\s*\w+ = 0;\s*groundSettle\.Restart\(\);";
            Assert.Matches(turned, FarWatchSource.Body(main, "internal void Tick()"));
            Assert.Matches(@"groundSettle\.Restart\(\);\s*groundAsItIs = false;", FarWatchSource.Body(main, "private void ResetPerWatchState()"));
            string ground = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.HandbackGround.cs"));
            string hold = FarWatchSource.Body(ground, "private void TickGroundHold()");
            Assert.Matches(turned, hold);
            Assert.Matches(@"groundHoldReadyTicks = CountReadyTicks\(groundHoldReadyTicks,\s*active && RaycastGroundUnder\(", hold);
            string count = FarWatchSource.Body(ground, "private int CountReadyTicks(");
            Assert.Matches(@"if \(!hitGround\)\s*\{[^}]*groundSettle\.Restart\(\);\s*return 0;", count);
            Assert.Matches(@"SettleAsItIs:\s*groundAsItIs = true;\s*return HoldTicksAfterTerrain;\s*default:\s*return 0;", count);
            Assert.Matches(@"terrainAlign\.Checked \|\| groundRebuilt \|\| !v\.mainBody\.rotates\)", FarWatchSource.Body(ground, "private FarWatchGroundVerdict StepGround("));
            Assert.Matches(@"if \(groundAsItIs && d\.Kind == FarWatchGroundPlacement\.TooFar\)", FarWatchSource.Body(ground, "private void PlaceShipForRelease("));
            Assert.DoesNotContain(".altitude", FarWatchSource.Body(ground, "private FarWatchGroundVerdict StepGround("));
        }
    }
}
