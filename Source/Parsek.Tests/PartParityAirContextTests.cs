using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The air context of the part parity sweep (design-part-ghost-parity.md Appendix D.4,
    /// owner ruling R1): the pure rules of <see cref="PartParityAirPlan"/> (the showcase-band
    /// slots, the pad distance, the canopy window, the full raise, the floor), the canopy tag
    /// the state flags carry, the proof's canopy keys, and source gates on the live wiring
    /// (both admissions read the args-aware rule, every air wave dispatches to the air
    /// context, the full raise sits in the state wait).
    /// </summary>
    public class PartParityAirContextTests
    {
        private const double KerbinRadius = 600000.0;

        private static string Source(string file)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string path = Path.Combine(root, "Source", "Parsek", "TestCommands", file);
            Assert.True(File.Exists(path), path);
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
        }

        // ----- slots on the showcase band -----

        [Fact]
        public void SlotNorthOffset_IsCentredFortyMetresApart()
        {
            double[] five = Enumerable.Range(0, 5).Select(i => PartParityAirPlan.SlotNorthOffsetM(i, 5)).ToArray();
            Assert.Equal(new[] { -80.0, -40.0, 0.0, 40.0, 80.0 }, five);
            Assert.Equal(0.0, PartParityAirPlan.SlotNorthOffsetM(0, 1));
            Assert.Equal(new[] { -20.0, 20.0 }, new[] { PartParityAirPlan.SlotNorthOffsetM(0, 2), PartParityAirPlan.SlotNorthOffsetM(1, 2) });
            // A degenerate count reads as one slot.
            Assert.Equal(0.0, PartParityAirPlan.SlotNorthOffsetM(0, 0));
        }

        [Fact]
        public void SlotLatLon_SitsOnTheBand200MetresEastOfThePad()
        {
            PartParityAirPlan.SlotLatLon(2, 5, KerbinRadius, out double lat, out double lon);
            Assert.Equal(PartParityAirPlan.PadLatitudeDeg, lat, 9);
            double east = PartParityAirPlan.SurfaceDistanceM(PartParityAirPlan.PadLatitudeDeg, PartParityAirPlan.PadLongitudeDeg,
                PartParityAirPlan.PadLatitudeDeg, lon, KerbinRadius);
            Assert.InRange(east, 199.9, 200.1);
            PartParityAirPlan.SlotLatLon(4, 5, KerbinRadius, out double lat4, out double lon4);
            Assert.Equal(lon, lon4, 12);
            double north = PartParityAirPlan.SurfaceDistanceM(lat, lon, lat4, lon4, KerbinRadius);
            Assert.InRange(north, 79.9, 80.1);
        }

        [Fact]
        public void TheSpawnStaysInsideStockFlyingUnpackRange()
        {
            // Stock flying ranges: unpack 2000 m (decompiled VesselRanges). The outermost slot
            // of a five-chute wave at the spawn altitude must sit inside it from the pad.
            PartParityAirPlan.SlotLatLon(0, PartParitySweepPlan.MaxAirWaveCases, KerbinRadius, out double lat, out double lon);
            double ground = PartParityAirPlan.SurfaceDistanceM(lat, lon, PartParityAirPlan.PadLatitudeDeg,
                PartParityAirPlan.PadLongitudeDeg, KerbinRadius);
            double slant = Math.Sqrt(ground * ground + PartParityStateRules.AirSpawnAltitudeM * PartParityStateRules.AirSpawnAltitudeM);
            Assert.True(slant < 2000.0, "slant=" + slant);
        }

        // ----- the sea slots -----

        [Fact]
        public void SeaSlotLatLon_KeepsTheBandsSpacing_ThatFarEastOfThePad()
        {
            PartParityAirPlan.SeaSlotLatLon(0, 2, KerbinRadius, 4000.0, out double lat0, out double lon0);
            PartParityAirPlan.SeaSlotLatLon(1, 2, KerbinRadius, 4000.0, out double lat1, out double lon1);
            Assert.Equal(lon0, lon1, 12);
            Assert.InRange(PartParityAirPlan.SurfaceDistanceM(lat0, lon0, lat1, lon1, KerbinRadius), 39.9, 40.1);
            Assert.InRange(PartParityAirPlan.SurfaceDistanceM(lat0, PartParityAirPlan.PadLongitudeDeg, lat0, lon0, KerbinRadius), 3999.0, 4001.0);
            Assert.True(lon0 > PartParityAirPlan.PadLongitudeDeg);
        }

        [Fact]
        public void TheSeaHold_IsUnderWaterAndAboveTheSeaFloor_TheSpawnAboveTheWater()
        {
            // The slot search takes only a sea floor deeper than WaterDepthBelowM.
            Assert.InRange(PartParityAirPlan.SeaHoldAltitudeM, PartParityBurstPlan.WaterDepthBelowM + 4.0, -4.0);
            Assert.True(PartParityAirPlan.SeaSpawnAltitudeM > 0.0);
        }

        // ----- the pad distance (admission) -----

        [Fact]
        public void DistanceToPad_IsTheSurfaceDistanceOnTheHomeBodyOnly()
        {
            Assert.Equal(0.0, PartParityAirPlan.DistanceToPadM(true, PartParityAirPlan.PadLatitudeDeg,
                PartParityAirPlan.PadLongitudeDeg, KerbinRadius), 6);
            double metersPerDegree = 2.0 * Math.PI * KerbinRadius / 360.0;
            double d = PartParityAirPlan.DistanceToPadM(true, PartParityAirPlan.PadLatitudeDeg + 300.0 / metersPerDegree,
                PartParityAirPlan.PadLongitudeDeg, KerbinRadius);
            Assert.InRange(d, 299.9, 300.1);
            Assert.True(double.IsPositiveInfinity(PartParityAirPlan.DistanceToPadM(false, 0, 0, KerbinRadius)));
            Assert.True(double.IsNaN(PartParityAirPlan.SurfaceDistanceM(double.NaN, 0, 0, 0, KerbinRadius)));
            Assert.True(double.IsNaN(PartParityAirPlan.SurfaceDistanceM(0, 0, 0, 0, 0)));
        }

        [Fact]
        public void TheAdmissionDetail_NamesSituationAndDistance()
        {
            Assert.Equal("situation=PRELAUNCH distanceToPad=12m", PartParityAirPlan.AdmissionDetail("PRELAUNCH", 12.4));
            Assert.Equal("situation=ORBITING distanceToPad=inf", PartParityAirPlan.AdmissionDetail("ORBITING", double.PositiveInfinity));
            Assert.Equal("situation=(none) distanceToPad=inf", PartParityAirPlan.AdmissionDetail(null, double.NaN));
        }

        // ----- angles -----

        [Fact]
        public void AngleDeg_IsTheVectorAngle()
        {
            Assert.Equal(0.0, PartParityAirPlan.AngleDeg(0, 1, 0, 0, 2, 0), 9);
            Assert.Equal(90.0, PartParityAirPlan.AngleDeg(0, 1, 0, 1, 0, 0), 9);
            Assert.Equal(180.0, PartParityAirPlan.AngleDeg(0, 1, 0, 0, -3, 0), 9);
            Assert.Equal(45.0, PartParityAirPlan.AngleDeg(0, 1, 0, 1, 1, 0), 9);
            Assert.True(double.IsNaN(PartParityAirPlan.AngleDeg(0, 0, 0, 0, 1, 0)));
            Assert.True(double.IsNaN(PartParityAirPlan.AngleDeg(double.NaN, 1, 0, 0, 1, 0)));
        }

        // ----- the canopy window -----

        [Fact]
        public void DecideCanopy_CapturesInTheWindow_ElseAtTheCap()
        {
            Assert.Equal(PartParityCanopyStep.Capture, PartParityAirPlan.DecideCanopy(1.0, 1.5, 0.0));
            Assert.Equal(PartParityCanopyStep.Wait, PartParityAirPlan.DecideCanopy(1.0, 2.0, 0.5));
            Assert.Equal(PartParityCanopyStep.Wait, PartParityAirPlan.DecideCanopy(double.NaN, 0.0, 3.99));
            Assert.Equal(PartParityCanopyStep.CaptureTimedOut, PartParityAirPlan.DecideCanopy(2.0, 2.0, 4.0));
            Assert.Equal(PartParityCanopyStep.CaptureTimedOut, PartParityAirPlan.DecideCanopy(double.NaN, double.NaN, 4.5));
            // A capture in the window wins over the cap.
            Assert.Equal(PartParityCanopyStep.Capture, PartParityAirPlan.DecideCanopy(0.5, 0.5, 10.0));
        }

        [Fact]
        public void CanopyWobbleTag_IsTheSumWithOneDecimal()
        {
            Assert.Equal("canopy-wobble:4.3", PartParityAirPlan.CanopyWobbleTag(1.25, 3.05));
            Assert.Equal("canopy-wobble:5.0", PartParityAirPlan.CanopyWobbleTag(-2.0, 3.0));
            Assert.Equal("canopy-wobble:nan", PartParityAirPlan.CanopyWobbleTag(double.NaN, 1.0));
            Assert.StartsWith(PartParityStateRules.TagCanopyWobblePrefix, PartParityAirPlan.CanopyWobbleTag(0, 0));
        }

        [Fact]
        public void TheCanopyTag_IsAStateFlag()
        {
            List<string> f = PartParityStateWave.StateFlags(new PartParityStateWave.FlagInputs
            {
                Pressed = true, Reached = true, EventsRecorded = 1, GhostEvent = "applied", GhostStart = "applied",
                CanopyWobbleTag = "canopy-wobble:4.2",
            });
            Assert.Equal(new[] { "canopy-wobble:4.2" }, f.ToArray());
            // Anything but the tag's own shape writes nothing.
            Assert.Empty(PartParityStateWave.StateFlags(new PartParityStateWave.FlagInputs
            {
                Pressed = true, Reached = true, EventsRecorded = 1, GhostEvent = "applied", GhostStart = "applied",
                CanopyWobbleTag = "wobble",
            }));
        }

        // ----- the chute sequence -----

        [Fact]
        public void ShouldRaiseForFull_OnlyAFullCaseAtAStillSemi_Once()
        {
            Assert.True(PartParityAirPlan.ShouldRaiseForFull("full", "SEMIDEPLOYED", false, false));
            Assert.False(PartParityAirPlan.ShouldRaiseForFull("full", "SEMIDEPLOYED", true, false));
            Assert.False(PartParityAirPlan.ShouldRaiseForFull("full", "SEMIDEPLOYED", false, true));
            Assert.False(PartParityAirPlan.ShouldRaiseForFull("full", "ACTIVE", false, false));
            Assert.False(PartParityAirPlan.ShouldRaiseForFull("semi", "SEMIDEPLOYED", false, false));
            Assert.False(PartParityAirPlan.ShouldRaiseForFull("full", null, false, false));
        }

        [Fact]
        public void TheTimeouts_SemiFirstThenTheFullWaitFromTheSemiDone()
        {
            Assert.Equal(PartParityStateRules.ChuteSemiTimeoutSeconds, PartParityAirPlan.InitialTimeoutSeconds());
            Assert.Equal(3.5 + PartParityStateRules.ChuteFullTimeoutSeconds, PartParityAirPlan.FullTimeoutAfterRaise(3.5));
            Assert.Equal(PartParityStateRules.ChuteFullTimeoutSeconds, PartParityAirPlan.FullTimeoutAfterRaise(-1.0));
        }

        [Fact]
        public void TheSemiDeployAltitude_LeavesMarginUnderTheSpawn()
        {
            // Stock opens fully once a raycast of deployAltitude metres down meets the terrain:
            // the semi value must sit well under the spawn height above the KSC terrain.
            Assert.True(PartParityStateRules.ChuteDeployAltitudeSemi + 500.0 < PartParityStateRules.AirSpawnAltitudeM - 100.0);
            Assert.True(PartParityStateRules.ChuteDeployAltitudeSemi > PartParityAirPlan.AirFloorAglM);
            Assert.True(PartParityStateRules.ChuteDeployAltitudeFull > PartParityStateRules.AirSpawnAltitudeM);
        }

        [Fact]
        public void BelowFloor_ReadsAFiniteHeightOnly()
        {
            Assert.True(PartParityAirPlan.BelowFloor(299.0));
            Assert.False(PartParityAirPlan.BelowFloor(300.0));
            Assert.False(PartParityAirPlan.BelowFloor(double.NaN));
            Assert.False(PartParityAirPlan.BelowFloor(double.NegativeInfinity));
            Assert.Equal("fell under the air floor (250 m above the terrain, floor 300 m) before its capture",
                PartParityAirPlan.FloorDetail(250.2));
        }

        // ----- the proof key S4's judge reads -----

        [Fact]
        public void TheCanopyBlock_CarriesTheCanopyTransform()
        {
            Assert.Equal(new[] { "tiltDeg", "wobbleDeg", "transform" }, PartParityJson.CanopyKeys);
        }

        // ----- live wiring (source gates) -----

        [Fact]
        public void BothAdmissions_ReadTheArgsAwareRule()
        {
            string runner = Source("PartParitySweepRunner.cs");
            string applier = Source("ParsekTestCommandAddon.PartParitySweep.cs");
            string air = Source("PartParityAirContext.cs");
            Assert.Contains("PartParityAirContext.DecideAdmission(ctx.Args, active, out string detail)", runner);
            Assert.Contains("PartParityAirContext.DecideAdmission(args, active, out string admissionDetail)", applier);
            Assert.DoesNotContain("TestCommandPartParitySweep.DecideHostAdmission(active != null, orbiting)", runner);
            Assert.DoesNotContain("TestCommandPartParitySweep.DecideHostAdmission(active != null, orbiting)", applier);
            Assert.Contains("TestCommandPartParitySweep.DecideHostAdmission(args, has, orbiting, landed, distance)", air);
            // The baseline records the run's mode (host.txt mode=air for a pad-host run: air or ground).
            Assert.Contains("CaptureHostBaseline(ctx.Host, TestCommandPartParitySweep.IsPadHostRun(a))", runner);
            Assert.Contains("Air = air,", runner);
        }

        [Fact]
        public void EveryAirWave_DispatchesToTheAirContext()
        {
            string runner = Source("PartParitySweepRunner.cs");
            Assert.Contains("string flow = WaveFlow(kind, air);", runner);
            Assert.Contains("case FlowAir: w = PartParityAirContext.RunWave(ctx, wave); break;", runner);
            Assert.Contains("case FlowFx: w = PartParityFxDriver.RunWave(ctx, wave); break;", runner);
            Assert.Contains("case FlowMotion: w = PartParityMotionDriver.RunWave(ctx, wave); break;", runner);
            Assert.Contains("default: w = RunWave(ctx, wave); break;", runner);
            Assert.Equal(PartParitySweepRunner.FlowAir, PartParitySweepRunner.WaveFlow(PartParityStateWave.KindStowed, true));
            Assert.Equal(PartParitySweepRunner.FlowAir, PartParitySweepRunner.WaveFlow("state:quick", true));
            // An FX wave (design E.2) has its own flow, the air one included (its spawn is the
            // held one, TheAirFxWave_IsHeldFromItsFirstUnpackedFrame).
            Assert.Equal(PartParitySweepRunner.FlowFx, PartParitySweepRunner.WaveFlow(PartParityStateWave.KindFxPrefix + "plume", true));
            Assert.Contains("air ? PartParitySweepPlan.MaxAirWaveCases : PartParitySweepPlan.MaxStateWaveCases", runner);
        }

        [Fact]
        public void TheAirWave_ChecksTheHost_WritesThenChecks_AndTearsDownAfterAStop()
        {
            string air = Source("PartParityAirContext.cs");
            int run = air.IndexOf("internal static IEnumerator RunWave(", StringComparison.Ordinal);
            int end = air.IndexOf("private static bool Healthy(", run, StringComparison.Ordinal);
            string wave = air.Substring(run, end - run);
            Assert.Contains("PartParitySweepRunner.CheckHost(ctx, \"air wave\")", wave);
            // The wave waits, settles and tears down over its spawn set: the wave itself, plus each
            // motion real-vs-real control's copy B (SpawnSet returns the wave unchanged otherwise).
            Assert.Contains("List<WaveCase> spawned = PartParityMotionDriver.SpawnSet(wave);", wave);
            Assert.Contains("PartParitySweepRunner.WaitReady(ctx, spawned)", wave);
            Assert.Contains("PartParitySweepRunner.WaitSettled(ctx, spawned)", wave);
            int stop = wave.IndexOf("if (ctx.HostDamage != null)\n", StringComparison.Ordinal);
            if (stop < 0) stop = wave.IndexOf("if (ctx.HostDamage != null)\r\n", StringComparison.Ordinal);
            int delete = wave.IndexOf("PartParitySweepRunner.DeleteInflight(ctx);", StringComparison.Ordinal);
            int down = wave.IndexOf("PartParitySweepRunner.TearDownWave(ctx, spawned)", StringComparison.Ordinal);
            Assert.True(stop >= 0 && delete > stop && down > delete, $"stop={stop} delete={delete} down={down}");
            int fin = air.IndexOf("private static void Finish(", StringComparison.Ordinal);
            string finish = air.Substring(fin, air.IndexOf("private static void WriteRemainingInflight(", fin, StringComparison.Ordinal) - fin);
            int write = finish.IndexOf("PartParitySweepRunner.FinishCase(ctx, wc)", StringComparison.Ordinal);
            int destroy = finish.IndexOf("PartParitySweepRunner.DestroyCase(wc);", StringComparison.Ordinal);
            int check = finish.IndexOf("PartParitySweepRunner.CheckHost(ctx, \"after case \"", StringComparison.Ordinal);
            Assert.True(write >= 0 && destroy > write && check > destroy, $"write={write} destroy={destroy} check={check}");
        }

        [Fact]
        public void TheAirFxWave_IsHeldFromItsFirstUnpackedFrame()
        {
            string driver = Source("PartParityFxDriver.cs");
            int spawn = driver.IndexOf("internal static void SpawnCase(", StringComparison.Ordinal);
            string body = driver.Substring(spawn, driver.IndexOf("private static ConfigNode AuthorVesselNode(", spawn, StringComparison.Ordinal) - spawn);
            int air = body.IndexOf("if (TestCommandPartParitySweep.IsAirRun(ctx.Args))", StringComparison.Ordinal);
            int held = body.IndexOf("PartParityAirContext.SpawnHeld(ctx, wc, node, ExhaustAxis(wc), slot, count);", StringComparison.Ordinal);
            int orbit = body.IndexOf("GhostCoOrbitalRig.SpawnCoOrbital(", StringComparison.Ordinal);
            Assert.True(air >= 0 && held > air && orbit > held, $"air={air} held={held} orbit={orbit}");
            // The hold takes each case in the spawn wait, every frame and once after it, before
            // the settle; the press phase keeps it instead of re-arming on the host frame.
            string capture = Source("PartParityFxDriver.Capture.cs");
            int run = capture.IndexOf("internal static IEnumerator RunWave(", StringComparison.Ordinal);
            string wave = capture.Substring(run, capture.IndexOf("private static bool Ready(", run, StringComparison.Ordinal) - run);
            int wait = wave.IndexOf("PartParitySweepRunner.WaitReady(ctx, wave)", StringComparison.Ordinal);
            int first = wave.IndexOf("PartParityAirContext.HoldReadyCases(ctx, wave);", StringComparison.Ordinal);
            int last = wave.LastIndexOf("PartParityAirContext.HoldReadyCases(ctx, wave);", StringComparison.Ordinal);
            int settle = wave.IndexOf("PartParitySweepRunner.WaitSettled(ctx, wave)", StringComparison.Ordinal);
            Assert.True(wait >= 0 && first > wait && last > first && settle > last, $"wait={wait} first={first} last={last} settle={settle}");
            Assert.Contains("if (fx.Hold == null) fx.Hold = PartParityFxHold.Attach(wc.Real, ctx.Host);", driver);
            // The held slot: the showcase band's, at the chutes' altitude, at rest.
            string ctxSource = Source("PartParityAirContext.cs");
            int sh = ctxSource.IndexOf("internal static void SpawnHeld(", StringComparison.Ordinal);
            string spawnHeld = ctxSource.Substring(sh, ctxSource.IndexOf("internal static void HoldReadyCases(", sh, StringComparison.Ordinal) - sh);
            Assert.Contains("PartParityAirPlan.SlotLatLon(slot, count, body.Radius, out double lat, out double lon);", spawnHeld);
            Assert.Contains("double alt = PartParityStateRules.AirSpawnAltitudeM;", spawnHeld);
            Assert.Contains("GhostCoOrbitalRig.SpawnInAir(node, body, lat, lon, spawnAlt, PartParityAirPlan.HeldDescentMps,", spawnHeld);
            Assert.Contains("double spawnAlt = alt;", spawnHeld);
            Assert.Equal(0.0, PartParityAirPlan.HeldDescentMps);
            // The hold reads the surface frame in doubles, never the pad host's sway.
            string hold = Source("PartParityFxHold.cs");
            Assert.Contains("position = slot.Body.GetWorldSurfacePosition(slot.Latitude, slot.Longitude, slot.AltitudeM);", hold);
        }

        [Fact]
        public void AWaveOfHeldJets_FitsTheBandAndTheUnpackRange()
        {
            // Up to four cases 40 m apart: 60 m from the band centre, inside stock's flying unpack
            // range (2000 m) of a host anywhere within the admission's pad distance.
            double reach = Math.Abs(PartParityAirPlan.SlotNorthOffsetM(0, PartParityFxRules.MaxFxWaveCases));
            Assert.Equal(60.0, reach, 9);
            Assert.Equal(40.0, PartParityAirPlan.SlotNorthOffsetM(1, 4) - PartParityAirPlan.SlotNorthOffsetM(0, 4), 9);
            double ground = TestCommandPartParitySweep.AirHostMaxPadDistanceM + PartParityAirPlan.BandEastOfPadM + reach;
            Assert.True(Math.Sqrt(ground * ground + PartParityStateRules.AirSpawnAltitudeM * PartParityStateRules.AirSpawnAltitudeM) < 2000.0);
        }

        [Fact]
        public void TheFullRaise_SitsInTheStateWait_AndTheSpawnGoesThroughSpawnAtPosition()
        {
            string driver = Source("PartParityStateDriver.cs");
            string air = Source("PartParityAirContext.cs");
            int step = driver.IndexOf("internal static void Step(WaveCase wc)", StringComparison.Ordinal);
            int hook = driver.IndexOf("if (run.Air && run.Pressed) PartParityAirContext.StepFull(wc, run, part, now, moving);", StringComparison.Ordinal);
            int reached = driver.IndexOf("if (!run.Reached)", step, StringComparison.Ordinal);
            Assert.True(step >= 0 && hook > step && reached > hook, $"step={step} hook={hook} reached={reached}");
            // A clip held at speed 0 beside the canopy's plays for good: both waits read what moves.
            Assert.Contains("o.AnimationPlaying = moving;", driver.Substring(reached, driver.IndexOf("StateReached(run.Option, o)", reached, StringComparison.Ordinal) - reached));
            Assert.Contains("GhostCoOrbitalRig.SpawnInAir(node, body, lat, lon, alt, PartParityStateRules.AirSpawnDescentMps,", air);
            Assert.DoesNotContain("SpawnCoOrbital", air);
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string rig = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, "Source", "Parsek", "InGameTests", "GhostCoOrbitalRig.cs")));
            int spawn = rig.IndexOf("internal static uint SpawnInAir(", StringComparison.Ordinal);
            Assert.True(spawn >= 0);
            string body = rig.Substring(spawn, rig.IndexOf("return pid;", spawn, StringComparison.Ordinal) - spawn);
            // An inertial velocity (surface + rotating frame) and an upright surface-relative rotation.
            Assert.Contains("Vector3d orbitalVel = surfaceVel + body.getRFrmVel(worldPos);", body);
            Assert.Contains("VesselSpawner.SpawnAtPosition(vesselNode, body, lat, lon, altitudeAsl, orbitalVel, ut,", body);
            Assert.Contains("surfaceRelativeRotation: srfRel", body);
            // The capture of an air case runs its prepare and every view in one frame.
            int prepare = air.IndexOf("PartParityCaseCapture.Prepare(ctx, wc)", StringComparison.Ordinal);
            int view = air.IndexOf("PartParityCaseCapture.CaptureView(ctx, wc, v)", StringComparison.Ordinal);
            Assert.True(prepare > 0 && view > prepare);
            string finish = air.Substring(prepare, view - prepare);
            Assert.DoesNotContain("yield", finish);
        }
    
        // ----- RealChute (todo REALCHUTE-SUPPORT) -----

        [Fact]
        public void ShouldRaiseForFull_RealChute_WaitsForPreDeployed()
        {
            Assert.True(PartParityAirPlan.ShouldRaiseForFull("full", "PREDEPLOYED", false, false, true));
            Assert.False(PartParityAirPlan.ShouldRaiseForFull("full", "SEMIDEPLOYED", false, false, true));
            Assert.False(PartParityAirPlan.ShouldRaiseForFull("full", "PREDEPLOYED", true, false, true));
            Assert.False(PartParityAirPlan.ShouldRaiseForFull("full", "PREDEPLOYED", false, true, true));
            Assert.False(PartParityAirPlan.ShouldRaiseForFull("semi", "PREDEPLOYED", false, false, true));
            // The stock overload is unchanged.
            Assert.False(PartParityAirPlan.ShouldRaiseForFull("full", "PREDEPLOYED", false, false));
        }

        private static ConfigNode RealChuteModuleNode(int canopies)
        {
            var m = new ConfigNode("MODULE");
            m.AddValue("name", "RealChuteModule");
            for (int c = 0; c < canopies; c++)
            {
                ConfigNode p = m.AddNode("PARACHUTE");
                p.AddValue("minIsPressure", "false");
                p.AddValue("minDeployment", "900");
                p.AddValue("deploymentAlt", "700");
                p.AddValue("cutAlt", "250");
            }
            return m;
        }

        [Fact]
        public void AuthorRealChuteCanopies_TargetAtTheDeployAltitude_OthersHeldStowed()
        {
            ConfigNode m = RealChuteModuleNode(2);
            Assert.Equal(2, PartParityAirPlan.AuthorRealChuteCanopies(m, 1, 500.0));
            ConfigNode[] c = m.GetNodes("PARACHUTE");
            Assert.Equal("500", c[1].GetValue("deploymentAlt"));
            Assert.Equal("-1", c[1].GetValue("cutAlt"));
            Assert.Equal("false", c[1].GetValue("minIsPressure"));
            Assert.Equal("True", c[0].GetValue("minIsPressure"));
            Assert.Equal("1000000000", c[0].GetValue("minPressure"));
            Assert.Equal("700", c[0].GetValue("deploymentAlt"));
            Assert.Single(c[0].GetValues("minIsPressure"));
            // A held canopy's cutAlt goes too: under any canopy's cutAlt RealChute lets every
            // canopy of a secondary-chute part deploy, clause or not.
            Assert.Equal("-1", c[0].GetValue("cutAlt"));
            Assert.Single(c[0].GetValues("cutAlt"));
        }

        [Fact]
        public void AuthorRealChuteCanopies_NoTarget_HoldsEveryCanopyStowed()
        {
            ConfigNode m = RealChuteModuleNode(2);
            Assert.Equal(2, PartParityAirPlan.AuthorRealChuteCanopies(m, -1, 500.0));
            Assert.All(m.GetNodes("PARACHUTE"), p => Assert.Equal("True", p.GetValue("minIsPressure")));
            Assert.All(m.GetNodes("PARACHUTE"), p => Assert.Equal("700", p.GetValue("deploymentAlt")));
            Assert.All(m.GetNodes("PARACHUTE"), p => Assert.Equal("-1", p.GetValue("cutAlt")));
            Assert.Equal(0, PartParityAirPlan.AuthorRealChuteCanopies(null, 0, 500.0));
            Assert.Equal(0, PartParityAirPlan.AuthorRealChuteCanopies(RealChuteModuleNode(0), 0, 500.0));
        }
}
}
