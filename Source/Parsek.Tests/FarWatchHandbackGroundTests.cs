using System;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo FAR-WATCH-HANDBACK-UNPACK-BOUNCE, the fix: a landed ship the far watch kept unloaded
    /// reloads 0.06 to 0.12 m above its rest height. Stock's one ground snap
    /// (<c>Vessel.CheckGroundCollision</c> in the first <c>GoOffRails</c>, decompiled 1.12.5)
    /// leaves an error under 0.1 m in place and is skipped for a LANDED vessel whose PQS levels
    /// match, and a packed frame's spurious speed turns PRELAUNCH into LANDED when stock's spawn
    /// flag is off. The hand-back puts the packed ship back at its rest height before the release
    /// and keeps PRELAUNCH with the spawn flag until the unpack.
    /// </summary>
    public class FarWatchHandbackGroundTests
    {
        // ---- the placement ----

        // catches: the batch 7 bounces (FW-9 2.218, FW-14 2.223, FW-15 2.184 over a rest of
        // 2.126) left unplaced, or placed by the wrong sign.
        [Theory]
        [InlineData(2.126, 2.218, -0.092)]
        [InlineData(2.126, 2.223, -0.097)]
        [InlineData(2.126, 2.184, -0.058)]
        [InlineData(2.126, 2.250, -0.124)]
        [InlineData(2.126, 2.026, 0.100)]
        public void Placement_RestoresTheRestHeight_InEitherDirection(double rest, double now, double delta)
        {
            FarWatchGroundPlacementDecision d = FarWatchHandbackGround.DecidePlacement(true, true, false, true, rest, now);
            Assert.Equal(FarWatchGroundPlacement.Placed, d.Kind);
            Assert.Equal(delta, d.DeltaMeters, 9);
        }

        // catches: a tolerance so wide it lets the 0.058 m case through, or zero (writes noise).
        [Fact]
        public void Placement_WithinTolerance_WritesNothing()
        {
            Assert.Equal(FarWatchGroundPlacement.WithinTolerance,
                FarWatchHandbackGround.DecidePlacement(true, true, false, true, 2.126, 2.126).Kind);
            Assert.Equal(FarWatchGroundPlacement.WithinTolerance,
                FarWatchHandbackGround.DecidePlacement(true, true, false, true, 2.126, 2.130).Kind);
            Assert.Equal(FarWatchGroundPlacement.Placed,
                FarWatchHandbackGround.DecidePlacement(true, true, false, true, 2.126, 2.140).Kind);
            Assert.Equal(0.0, FarWatchHandbackGround.DecidePlacement(true, true, false, true, 2.126, 2.126).DeltaMeters);
            Assert.True(FarWatchHandbackGround.PlacementToleranceMeters < 0.05);
        }

        // catches: a placement over a gap that is not the reload offset (a different surface).
        [Fact]
        public void Placement_TooFar_WritesNothing()
        {
            Assert.Equal(FarWatchGroundPlacement.TooFar,
                FarWatchHandbackGround.DecidePlacement(true, true, false, true, 2.126, 2.700).Kind);
            Assert.Equal(FarWatchGroundPlacement.TooFar,
                FarWatchHandbackGround.DecidePlacement(true, true, false, true, 2.126, 1.500).Kind);
            Assert.Equal(0.0, FarWatchHandbackGround.DecidePlacement(true, true, false, true, 2.126, 2.700).DeltaMeters);
        }

        [Fact]
        public void Placement_RefusesWhatStockDoesNotGroundPosition_OrWhatPhysicsOwns()
        {
            Assert.Equal(FarWatchGroundPlacement.NotLanded,
                FarWatchHandbackGround.DecidePlacement(false, true, false, true, 2.126, 2.2).Kind);
            Assert.Equal(FarWatchGroundPlacement.NotLanded,
                FarWatchHandbackGround.DecidePlacement(true, false, false, true, 2.126, 2.2).Kind);
            Assert.Equal(FarWatchGroundPlacement.NotLanded,
                FarWatchHandbackGround.DecidePlacement(true, true, true, true, 2.126, 2.2).Kind);
            Assert.Equal(FarWatchGroundPlacement.NotPacked,
                FarWatchHandbackGround.DecidePlacement(true, true, false, false, 2.126, 2.2).Kind);
            Assert.Equal(FarWatchGroundPlacement.NoRestHeight,
                FarWatchHandbackGround.DecidePlacement(true, true, false, true, double.NaN, 2.2).Kind);
            Assert.Equal(FarWatchGroundPlacement.NoRestHeight,
                FarWatchHandbackGround.DecidePlacement(true, true, false, true, -1.0, 2.2).Kind);
            Assert.Equal(FarWatchGroundPlacement.NoGroundHit,
                FarWatchHandbackGround.DecidePlacement(true, true, false, true, 2.126, double.NaN).Kind);
            // A height under zero is a root under the surface, not a miss.
            Assert.Equal(FarWatchGroundPlacement.TooFar,
                FarWatchHandbackGround.DecidePlacement(true, true, false, true, 2.126, -1.0).Kind);
            Assert.Equal(FarWatchGroundPlacement.NoGroundHit,
                FarWatchHandbackGround.DecidePlacement(true, true, false, true, 2.126, double.PositiveInfinity).Kind);
        }

        // ---- the PRELAUNCH guard ----

        [Theory]
        [InlineData(true, true, false, false, false, false, true)]   // unloaded PRELAUNCH ship: armed
        [InlineData(true, true, false, true, true, false, true)]     // loaded and packed: armed
        [InlineData(true, true, false, true, false, false, false)]   // loaded and unpacked: stock's unpack would not clear it
        [InlineData(false, true, false, false, false, false, false)] // LANDED: the flag changes nothing there
        [InlineData(true, false, false, false, false, false, false)] // not landed
        [InlineData(true, true, true, false, false, false, false)]   // splashed
        [InlineData(true, true, false, false, false, true, false)]   // already armed
        public void PrelaunchGuard_ArmsOnlyForAPackedOrUnloadedPrelaunchShip(bool prelaunch, bool landed, bool splashed,
            bool loaded, bool packed, bool armed, bool expected)
        {
            Assert.Equal(expected, FarWatchHandbackGround.ShouldArmPrelaunchGuard(prelaunch, landed, splashed, loaded, packed, armed));
        }

        // catches: a flag left set on a ship stock will not unpack (a later load would run as a
        // spawn), or restored under a release, which brings the flip back.
        [Theory]
        [InlineData(true, true, true, true, false, false)]   // released packed: stock's GoOffRails clears it
        [InlineData(true, true, false, true, false, true)]   // released but already unpacked: restore
        [InlineData(false, true, true, true, false, true)]   // scene exit / abort: restore
        [InlineData(false, true, true, false, false, false)] // already cleared
        [InlineData(false, false, true, true, false, false)] // ship gone
        [InlineData(false, true, true, true, true, false)]   // the flag was already on before the guard
        public void PrelaunchGuard_RestoresUnlessStockWillClearIt(bool released, bool alive, bool packed, bool flagNow,
            bool prior, bool expected)
        {
            Assert.Equal(expected, FarWatchHandbackGround.ShouldRestoreSpawnFlag(released, alive, packed, flagNow, prior));
        }

        // ---- the guard for the whole watch (todo FAR-WATCH-PAD-SHIP-PRELAUNCH-LOST-AT-SOI-HOP) ----

        // catches: the watch-start arm refused for the loaded, unpacked ship it always meets
        // (the hand-back rule), which left the Steam pad ship unguarded at the drone's SOI hop.
        [Theory]
        [InlineData(true, true, false, false, true)]   // PRELAUNCH on the pad, loaded and unpacked: armed
        [InlineData(false, true, false, false, false)] // LANDED: nothing to keep
        [InlineData(true, false, false, false, false)] // not landed
        [InlineData(true, true, true, false, false)]   // splashed
        [InlineData(true, true, false, true, false)]   // already armed
        public void PrelaunchGuard_WatchStart_ArmsAnyLandedPrelaunchShip(bool prelaunch, bool landed, bool splashed,
            bool armed, bool expected)
        {
            Assert.Equal(expected, FarWatchHandbackGround.ShouldArmPrelaunchGuardAtWatchStart(prelaunch, landed, splashed, armed));
        }

        // catches: a guard lost for the rest of the watch after the ship unpacked once (stock's
        // GoOffRails clears the flag), or re-armed on an unpacked ship physics now owns.
        [Theory]
        [InlineData(true, true, false, false, false, true)]   // unloaded again, flag cleared: re-arm
        [InlineData(true, true, false, true, true, true)]     // packed again: re-arm
        [InlineData(true, true, false, true, false, false)]   // still unpacked: physics owns it
        [InlineData(true, true, true, false, false, false)]   // flag still on
        [InlineData(true, false, false, false, false, false)] // no longer PRELAUNCH: a real change
        [InlineData(false, true, false, false, false, false)] // no guard
        public void PrelaunchGuard_RearmsAfterAnUnpack_OnlyOnceRepacked(bool armed, bool prelaunch, bool flagNow,
            bool loaded, bool packed, bool expected)
        {
            Assert.Equal(expected, FarWatchHandbackGround.ShouldRearmPrelaunchGuard(armed, prelaunch, flagNow, loaded, packed));
        }

        // catches: PRELAUNCH put back on a ship that moved, flew or splashed (or never was
        // PRELAUNCH), or a Steam-shaped flip (LANDED on its spot) left as LANDED.
        [Theory]
        [InlineData(true, true, false, true, true, false, 0.02, "Restore")]
        [InlineData(true, true, false, true, true, false, 1.99, "Restore")]
        [InlineData(true, true, false, true, true, false, 2.01, "Moved")]
        [InlineData(true, true, false, true, true, false, double.NaN, "NoSpot")]
        [InlineData(true, true, true, false, true, false, 0.0, "StillPrelaunch")]
        [InlineData(true, true, false, false, false, false, 0.0, "NotLanded")]
        [InlineData(true, true, false, true, true, true, 0.0, "NotLanded")]
        [InlineData(true, true, false, true, false, false, 0.0, "NotLanded")]
        [InlineData(false, true, false, true, true, false, 0.0, "NotPrelaunchAtStart")]
        [InlineData(true, false, false, true, true, false, 0.0, "NoShip")]
        public void PrelaunchRestore_PutsBackOnlyAnUnmovedLandedShip(bool atStart, bool alive, bool prelaunchNow,
            bool landedSituation, bool landed, bool splashed, double drift, string expectedName)
        {
            var expected = (FarWatchPrelaunchRestore)Enum.Parse(typeof(FarWatchPrelaunchRestore), expectedName);
            Assert.Equal(expected, FarWatchHandbackGround.DecidePrelaunchRestore(atStart, alive, prelaunchNow,
                landedSituation, landed, splashed, drift));
        }

        [Fact]
        public void PlacementLine_IsInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("hand-back ground placement decision=Placed shipPid=2905720181 sit=PRELAUNCH restHeightM=2.126 "
                    + "heightBeforeM=2.218 heightAfterM=2.126 deltaM=-0.092 altBeforeM=74.602 altAfterM=74.510 "
                    + "prelaunchGuard=armed vesselSpawning=True calculatedGroundAltM=72.100 sideM=0.012",
                    FarWatchHandbackGround.FormatPlacementLine(FarWatchGroundPlacement.Placed, 2905720181u, "PRELAUNCH",
                        2.126, 2.218, 2.126, -0.092, 74.602, 74.510, true, true, 72.1, 0.012));
                Assert.Equal("hand-back ground placement decision=NoRestHeight shipPid=0 sit=none restHeightM=nan "
                    + "heightBeforeM=nan heightAfterM=nan deltaM=0.000 altBeforeM=nan altAfterM=nan "
                    + "prelaunchGuard=off vesselSpawning=False calculatedGroundAltM=nan sideM=nan",
                    FarWatchHandbackGround.FormatPlacementLine(FarWatchGroundPlacement.NoRestHeight, 0u, null,
                        double.NaN, double.NaN, double.NaN, 0.0, double.NaN, double.NaN, false, false, double.NaN, double.NaN));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }
    }

    /// <summary>
    /// Source gates for the placement and the guard: the ship's own hand-back only, in the
    /// order the stock mechanism needs (the rest height read at the hand-over out, the guard
    /// armed before the ship can reload, the placement after the release measurement and
    /// before the settle check, the guard ended on every watch end).
    /// </summary>
    public class FarWatchHandbackGroundGateTests
    {
        private static string Main() => FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.cs"));
        private static string Ground() => FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.HandbackGround.cs"));

        private static int At(string body, string text)
        {
            int i = body.IndexOf(text, StringComparison.Ordinal);
            Assert.True(i >= 0, "not found: " + text);
            return i;
        }

        // catches: the placement moved before the release line (the measurement would read the
        // placed ship), after the refs clear (no ship), or onto the end spawn's vessel.
        [Fact]
        public void Placement_RunsAtTheRelease_ForTheShipOnly()
        {
            string finish = FarWatchSource.Body(Main(), "private void FinishTeardown()");
            int released = At(finish, "hold released after {0} ticks");
            int line = At(finish, "LogHoldReleaseGround();");
            int place = At(finish, "PlaceShipForRelease(ship, shipRestHeight);");
            int guard = At(finish, "EndPrelaunchGuard(!endSpawnSwitched, \"hold-released\");");
            int arm = At(finish, "ArmShipSettle(ship);");
            int refs = At(finish, "ClearRefs();");
            Assert.True(released < line && line < place && place < guard && guard < arm && arm < refs, finish);
            int gate = finish.LastIndexOf("if (!endSpawnSwitched && !held)", place, StringComparison.Ordinal);
            Assert.True(gate > line, "the placement sits behind the end-spawn gate");
        }

        // catches: the guard armed after the ship's reload (too late for Load()'s own
        // updateSituation) or on the end spawn's path; or left set on a watch that ends without
        // the release.
        [Fact]
        public void Guard_ArmedAtTheHandbackStart_AndEndedOnEveryEnd()
        {
            string main = Main();
            string back = FarWatchSource.Body(main, "private void BeginHandoverBack()");
            int spawn = At(back, "if (endSpawnTarget != null)");
            int arm = At(back, "ArmPrelaunchGuard();");
            int place = At(back, "PlaceBesideShip(CameraDrone.HandbackOffsetMeters);");
            Assert.True(spawn < arm && arm < place, back);
            // Todo FAR-WATCH-PULLS-A-CLAMPED-SHIP: a still loaded landed ship unloads first, whatever
            // sends the drone back to it (the watch's end or a refused end spawn).
            Assert.True(At(back, "if (!BeginShipUnloadFirst())") < place, back);
            string spawnBack = FarWatchSource.Body(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.Gaps.cs")),
                "private void UpdateEndSpawnSwitch()");
            Assert.True(At(spawnBack, "if (!BeginShipUnloadFirst())")
                < At(spawnBack, "PlaceBesideShip(CameraDrone.HandbackOffsetMeters);"), spawnBack);
            Assert.Contains("EndPrelaunchGuard(false, \"watch-ended\");", FarWatchSource.Body(main, "private void ClearRefs()"));
            Assert.Contains("CaptureShipRestHeight();", FarWatchSource.Body(main, "private void CaptureShipSpot()"));
        }

        // catches (todo FAR-WATCH-PAD-SHIP-PRELAUNCH-LOST-AT-SOI-HOP): the guard armed only at the
        // hand-back, after the drone's first SOI hop already flipped the ship; armed after the
        // switch (one unguarded frame in the drone's frame); not kept up after an unpack.
        [Fact]
        public void Guard_ArmedAtTheWatchStart_BeforeTheSwitch_AndKeptEveryTick()
        {
            string main = Main();
            string outBody = FarWatchSource.Body(main, "private void BeginHandoverOut()");
            int spot = At(outBody, "CaptureShipSpot();");
            int arm = At(outBody, "ArmPrelaunchGuardAtWatchStart();");
            int sw = At(outBody, "ForceSwitch(drone, \"drone\")");
            Assert.True(spot < arm && arm < sw, outBody);
            string tick = FarWatchSource.Body(main, "internal void Tick()");
            Assert.True(At(tick, "TickPrelaunchGuard();") < At(tick, "if (state == FarWatchState.Teardown)"), tick);
            Assert.Contains("shipPrelaunchAtStart = false;", FarWatchSource.Body(main, "private void ClearRefs()"));
            string ground = Ground();
            string start = FarWatchSource.Body(ground, "private void ArmPrelaunchGuardAtWatchStart()");
            Assert.True(At(start, "FarWatchHandbackGround.ShouldArmPrelaunchGuardAtWatchStart(") < At(start, "SetPrelaunchGuard(s, \"watch-start\");"), start);
            string rearm = FarWatchSource.Body(ground, "private void TickPrelaunchGuard()");
            Assert.True(At(rearm, "FarWatchHandbackGround.ShouldRearmPrelaunchGuard(") < At(rearm, "g.vesselSpawning = true;"), rearm);
            string back = FarWatchSource.Body(ground, "private void ArmPrelaunchGuard()");
            Assert.True(At(back, "RestoreShipPrelaunchIfUnmoved(s);") < At(back, "if (prelaunchGuardShip == s)"), back);
        }

        // catches: the placement writing a position stock's rails placement overwrites (the
        // transform instead of the altitude), or the guard writing the situation itself.
        [Fact]
        public void Placement_WritesTheAltitudeStocksRailsPlacementReads_AndTheGuardOnlyTheSpawnFlag()
        {
            string ground = Ground();
            string place = FarWatchSource.Body(ground, "private void PlaceShipForRelease(");
            Assert.Contains("FarWatchHandbackGround.DecidePlacement(", place);
            int decide = At(place, "FarWatchHandbackGround.DecidePlacement(");
            int write = At(place, "s.altitude += d.DeltaMeters;");
            Assert.True(decide < write, place);
            Assert.Contains("before = ReadGround(s, restHeight).Height;", place);
            Assert.Contains("ParsekLog.Info(Tag, FarWatchHandbackGround.FormatPlacementLine(", place);
            // The one situation write is the hand-back's backstop, behind its pure decision.
            Assert.Single(Regex.Matches(ground, @"\.situation\s*=(?!=)"));
            string restore = FarWatchSource.Body(ground, "private void RestoreShipPrelaunchIfUnmoved(");
            Assert.Matches(@"\.situation\s*=(?!=)", restore);
            Assert.True(At(restore, "FarWatchHandbackGround.DecidePrelaunchRestore(")
                < At(restore, "if (d == FarWatchPrelaunchRestore.Restore)"), restore);
            Assert.True(At(restore, "if (d == FarWatchPrelaunchRestore.Restore)")
                < At(restore, "s.situation = Vessel.Situations.PRELAUNCH;"), restore);
            Assert.DoesNotMatch(@"skipGroundPositioning\s*=(?!=)", ground);
            string arm = FarWatchSource.Body(ground, "private void ArmPrelaunchGuard()");
            Assert.Contains("FarWatchHandbackGround.ShouldArmPrelaunchGuard(", arm);
            Assert.True(At(arm, "ShouldArmPrelaunchGuard(") < At(arm, "SetPrelaunchGuard(s, \"hand-back\");"), arm);
            Assert.Contains("s.vesselSpawning = true;", FarWatchSource.Body(ground, "private void SetPrelaunchGuard("));
            string end = FarWatchSource.Body(ground, "private void EndPrelaunchGuard(");
            Assert.True(At(end, "FarWatchHandbackGround.ShouldRestoreSpawnFlag(") < At(end, "g.vesselSpawning = prelaunchGuardPrior;"), end);
        }
    }

    /// <summary>
    /// Todo FAR-WATCH-PULLS-A-CLAMPED-SHIP: a landed ship that is still loaded when the hand-back
    /// starts unloads first (launch clamps stay pinned to the old world point otherwise), and a
    /// ship whose ground never answers is kept on rails instead of being released.
    /// </summary>
    public class FarWatchClampedShipTests
    {
        private const int Needed = FarWatchController.HoldTicksAfterTerrain;
        private const int Max = FarWatchController.TerrainWaitMaxTicks;

        // catches: a rocket on its clamps handed back while it is still loaded (FW-30: 299 m up).
        [Theory]
        [InlineData(true, true, false, 3000.0, 84159286.0, true)]
        [InlineData(false, true, false, 3000.0, 84159286.0, false)] // unloaded during the watch: rebuilt anyway
        [InlineData(true, false, false, 3000.0, 84159286.0, false)] // in flight or orbit: nothing pins it
        [InlineData(false, false, false, 3000.0, 84159286.0, false)]
        [InlineData(true, true, true, 3000.0, 84159286.0, false)] // stock removes it as soon as it is unloaded
        [InlineData(true, true, false, 63000.0, 126123.27, true)] // Gilly, just inside half its sphere
        [InlineData(true, true, false, 100500.0, 126123.27, false)] // a mod's range: the drone would leave Gilly
        [InlineData(true, true, false, 3000.0, double.PositiveInfinity, true)]
        public void OnlyALoadedShipOnTheGround_UnloadsFirst(bool loaded, bool landedOrSplashed, bool autoClean,
            double placementMeters, double soiMeters, bool expected)
        {
            Assert.Equal(expected, FarWatchHandbackGround.ShouldUnloadBeforeHandback(loaded, landedOrSplashed, autoClean,
                placementMeters, soiMeters));
        }

        // catches: the drone parked inside a range a mod widened, where stock never unloads the ship.
        [Theory]
        [InlineData(2500.0, 3000.0)]
        [InlineData(100000.0, 100500.0)]
        [InlineData(200.0, 3000.0)]
        [InlineData(0.0, 3000.0)]
        [InlineData(double.NaN, 3000.0)]
        [InlineData(double.PositiveInfinity, 3000.0)]
        public void TheDroneGoesPastTheShipsOwnUnloadRange(double range, double expected)
        {
            Assert.Equal(expected, FarWatchHandbackGround.UnloadPlacementMeters(range), 3);
        }

        [Fact]
        public void TheUnloadWait_NeedsTwoUpdates_AndGivesUp()
        {
            int max = FarWatchHandbackGround.UnloadMaxFrames;
            Assert.Equal(FarWatchUnloadStep.Wait, FarWatchHandbackGround.DecideUnloadStep(0, 1));
            // One Update is the ship's own; a kerbal or a base beside it may still be loaded.
            Assert.Equal(FarWatchUnloadStep.Wait, FarWatchHandbackGround.DecideUnloadStep(1, 2));
            Assert.Equal(FarWatchUnloadStep.PlaceBeside, FarWatchHandbackGround.DecideUnloadStep(2, 3));
            Assert.Equal(FarWatchUnloadStep.Wait, FarWatchHandbackGround.DecideUnloadStep(0, max));
            Assert.Equal(FarWatchUnloadStep.GiveUp, FarWatchHandbackGround.DecideUnloadStep(0, max + 1));
        }

        // catches: the release of a ship whose ground was never found (FW-30: moved 29.6 km).
        [Fact]
        public void NoGround_KeepsTheShipOnRails_NeverReleasesIt()
        {
            Assert.Equal(FarWatchTerrainStep.Wait, FarWatchHandbackGround.DecideTerrainWait(0, Needed, 1, Max));
            Assert.Equal(FarWatchTerrainStep.Wait, FarWatchHandbackGround.DecideTerrainWait(Needed - 1, Needed, Max - 1, Max));
            Assert.Equal(FarWatchTerrainStep.Release, FarWatchHandbackGround.DecideTerrainWait(Needed, Needed, Needed, Max));
            Assert.Equal(FarWatchTerrainStep.Release, FarWatchHandbackGround.DecideTerrainWait(Needed, Needed, Max, Max));
            Assert.Equal(FarWatchTerrainStep.KeepOnRails, FarWatchHandbackGround.DecideTerrainWait(0, Needed, Max, Max));
            Assert.Equal(FarWatchTerrainStep.KeepOnRails, FarWatchHandbackGround.DecideTerrainWait(Needed - 1, Needed, Max, Max));
        }

        // catches: a ray shorter than the height the ship rested at (FW-30: 299.5 m, ray 180 m).
        [Theory]
        [InlineData(1.5, 681.5)]
        [InlineData(299.531, 979.531)]
        [InlineData(double.NaN, 680.0)]
        [InlineData(-1.0, 680.0)]
        public void TheGroundRay_ReachesPastTheRestHeight(double rest, double expected)
        {
            // Stock's own ground check casts from at least 500 m up: a sunken ship is found too.
            Assert.Equal(500.0, FarWatchHandbackGround.GroundRayStartMeters);
            Assert.Equal(expected, FarWatchHandbackGround.GroundRayLengthMeters(rest), 3);
        }

        [Fact]
        public void TheGroundHold_LastsOnlyForTheActiveShipOnRails()
        {
            Assert.Equal(FarWatchGroundHoldStep.Keep, FarWatchHandbackGround.DecideGroundHold(true, true, true, true, 0, Needed));
            Assert.Equal(FarWatchGroundHoldStep.Release, FarWatchHandbackGround.DecideGroundHold(true, true, true, true, Needed, Needed));
            Assert.Equal(FarWatchGroundHoldStep.Drop, FarWatchHandbackGround.DecideGroundHold(false, true, true, true, 0, Needed));
            Assert.Equal(FarWatchGroundHoldStep.Drop, FarWatchHandbackGround.DecideGroundHold(true, false, true, true, 0, Needed));
            Assert.Equal(FarWatchGroundHoldStep.Drop, FarWatchHandbackGround.DecideGroundHold(true, true, false, true, 0, Needed));
            Assert.Equal(FarWatchGroundHoldStep.Drop, FarWatchHandbackGround.DecideGroundHold(true, true, true, false, Needed, Needed));
        }

        // catches: a ship on the ground hold that can still be staged (stock stages a packed vessel).
        [Fact]
        public void TheGroundHoldLock_IsStocksOwnPhysicsHold()
        {
            const ControlTypes free = ControlTypes.UI | ControlTypes.MAP | ControlTypes.PAUSE
                | ControlTypes.CAMERACONTROLS | ControlTypes.QUICKLOAD | ControlTypes.GUI;
            Assert.Equal(ControlTypes.None, FarWatchController.GroundHoldLockMask & free);
            foreach (ControlTypes t in new[] { ControlTypes.STAGING, ControlTypes.THROTTLE, ControlTypes.GROUPS_ALL,
                ControlTypes.TIMEWARP, ControlTypes.QUICKSAVE, ControlTypes.EVA_INPUT })
                Assert.Equal(t, FarWatchController.GroundHoldLockMask & t);
            Assert.NotEqual(FarWatchController.InputLockId, FarWatchController.GroundHoldLockId);
        }

        // catches: the hold armed but never ticked, ticked only while a watch runs, or left on
        // across a new watch or a scene change.
        [Fact]
        public void TheWaits_AreWired()
        {
            string main = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.cs"));
            string tick = FarWatchSource.Body(main, "internal void Tick()");
            Assert.True(tick.IndexOf("TickGroundHold();", StringComparison.Ordinal) > tick.IndexOf("if (!IsRunning)", StringComparison.Ordinal)
                && tick.IndexOf("TickGroundHold();", StringComparison.Ordinal) < tick.IndexOf("winTicks++;", StringComparison.Ordinal)
                && tick.Contains("TickGroundHold();"), tick);
            string teardown = FarWatchSource.Body(main, "private void TickTeardown()");
            Assert.Contains("FarWatchHandbackGround.DecideTerrainWait(", teardown);
            Assert.Contains("BeginGroundHold(tv, endSpawnSwitched);", teardown);
            string back = FarWatchSource.Body(main, "private void UpdateHandoverBack()");
            int unload = back.IndexOf("if (StepShipUnloadFirst())", StringComparison.Ordinal);
            Assert.True(unload > 0 && unload < back.IndexOf("if (!ship.loaded)", StringComparison.Ordinal), back);
            Assert.Contains("DropGroundHold(", FarWatchSource.Body(main, "private void ResetPerWatchState()"));
            Assert.Contains("DropGroundHold(", FarWatchSource.Body(main, "internal void OnSceneExit()"));
            Assert.Contains("DropGroundHold(", FarWatchSource.Body(main, "internal void Dispose()"));

            string ground = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.HandbackGround.cs"));
            string begin = FarWatchSource.Body(ground, "private bool BeginShipUnloadFirst()");
            Assert.Matches(@"awaitingShipUnload = true;[\s\S]*PlaceBesideShip\(offset\);\s*return true;", begin);
            string hold = FarWatchSource.Body(ground, "private void TickGroundHold()");
            Assert.Matches(@"case FarWatchGroundHoldStep\.Keep:\s*OrbitPhysicsManager\.HoldVesselUnpack\(2\);"
                + @"[\s\S]*SetControlLock\(GroundHoldLockMask, GroundHoldLockId\);[\s\S]*case FarWatchGroundHoldStep\.Release:"
                + @"[\s\S]*EndGroundHold\(\);[\s\S]*default:\s*DropGroundHold\(", hold);
            Assert.Contains("InputLockManager.SetControlLock(GroundHoldLockMask, GroundHoldLockId);",
                FarWatchSource.Body(ground, "private void BeginGroundHold("));
            Assert.Contains("EndGroundHold();", FarWatchSource.Body(ground, "private void DropGroundHold("));
            string end = FarWatchSource.Body(ground, "private void EndGroundHold()");
            Assert.Contains("groundHoldVessel = null;", end);
            Assert.Contains("InputLockManager.RemoveControlLock(GroundHoldLockId);", end);
        }
    }

    /// <summary>
    /// Review of 052805c0b: the rails restore under a held MODIFIER_KEY, and the lookup of
    /// stock's private <c>TimeWarp.setMode</c>.
    /// </summary>
    public class FarWatchWarpModifierTests
    {
        // catches: the restore under the held key, which flipped LOW / HIGH every frame and
        // fired onTimeWarpRateChanged each time.
        [Fact]
        public void HeldModifier_AtOneX_WaitsInsteadOfRestoring()
        {
            Assert.Equal(FarWatchWarpModeStep.ModifierHeld, FarWatchWarpLimits.DecideWarpMode(true, true, 0, true, false, true));
            Assert.Equal(FarWatchWarpModeStep.RestoreRails, FarWatchWarpLimits.DecideWarpMode(true, true, 0, true, false, false));
            // Above 1x the physics rung is the player's either way; in HIGH there is nothing to restore.
            Assert.Equal(FarWatchWarpModeStep.PlayerPhysics, FarWatchWarpLimits.DecideWarpMode(true, true, 2, true, false, true));
            Assert.Equal(FarWatchWarpModeStep.Rails, FarWatchWarpLimits.DecideWarpMode(true, false, 0, true, false, true));
            Assert.Equal(FarWatchWarpModeStep.NotOwned, FarWatchWarpLimits.DecideWarpMode(false, true, 0, true, false, true));
            Assert.Equal("modifier-held", FarWatchWarpLimits.DescribeRails(FarWatchWarpModeStep.ModifierHeld, false));
        }

        [Fact]
        public void TheRailsStep_ReadsTheModifierKey()
        {
            string warp = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.Warp.cs"));
            string body = FarWatchSource.Body(warp, "internal void ApplyRailsWarpMode(");
            Assert.Contains("ReadModifierKeyHeldCore());", body);
            string core = FarWatchSource.Body(warp, "private static bool ReadModifierKeyHeldCore(");
            Assert.Contains("GameSettings.MODIFIER_KEY.GetKey(false)", core);
            Assert.Contains("[MethodImpl(MethodImplOptions.NoInlining)]\n        private static bool ReadModifierKeyHeldCore(",
                warp.Replace("\r\n", "\n"));
        }

        // catches: a lookup that runs again on every call after a miss.
        [Fact]
        public void StockSetModeLookup_RunsOnce_EvenWhenNotFound()
        {
            string warp = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.Warp.cs"));
            string body = FarWatchSource.Body(warp, "private bool InvokeStockSetMode(");
            int gate = body.IndexOf("if (!stockSetModeLookedUp)", StringComparison.Ordinal);
            int mark = body.IndexOf("stockSetModeLookedUp = true;", StringComparison.Ordinal);
            int lookup = body.IndexOf("GetMethod(\"setMode\"", StringComparison.Ordinal);
            Assert.True(gate >= 0 && mark > gate && lookup > mark, body);
            Assert.DoesNotContain("if (stockSetMode == null)\n", body.Substring(0, gate).Replace("\r\n", "\n"));
            Assert.Equal(1, body.Split(new[] { "GetMethod(" }, StringSplitOptions.None).Length - 1);
        }
    }
}
