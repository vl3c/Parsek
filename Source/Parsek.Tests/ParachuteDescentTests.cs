using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner rulings Q4 / Q4b / Q4c: a stage left under open parachutes descends at chute
    /// speed in the replay and ends Landed / Splashed where it comes down, even when stock
    /// deletes it out of range; the predicted touchdown keeps the separation open.
    /// </summary>
    [Collection("Sequential")]
    public class ParachuteDescentTests : IDisposable
    {
        private const uint BoosterPid = 4242u;
        private readonly List<string> logLines = new List<string>();

        public ParachuteDescentTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingFinalizationCacheProducer.ResetForTesting();
            IncompleteBallisticSceneExitFinalizer.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ResetRateLimitsForTesting();
        }

        public void Dispose()
        {
            RecordingFinalizationCacheProducer.ResetForTesting();
            IncompleteBallisticSceneExitFinalizer.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static ParachuteDescentInput Input(
            ParachuteCanopyState canopy,
            double altitude,
            double verticalSpeed,
            double terrain = 70.0,
            bool ocean = true,
            double deployAgl = double.NaN,
            double rootHeight = double.NaN)
        {
            return new ParachuteDescentInput
            {
                BodyName = "Kerbin",
                StartUT = 1000.0,
                Latitude = -0.1,
                Longitude = -74.5,
                Altitude = altitude,
                VerticalSpeed = verticalSpeed,
                Canopy = canopy,
                FullDeployAltitudeAgl = deployAgl,
                TerrainAltitude = terrain,
                BodyHasOcean = ocean,
                InAtmosphere = true,
                RootHeightAboveLowestPoint = rootHeight,
                SurfaceRelativeRotation = Quaternion.identity,
                WorldUp = new Vector3(0f, 1f, 0f),
            };
        }

        // ------------------------------------------------------------------ opening to full

        // Stock ModuleParachute grows the drag from semi to full by animTime ^ deploymentCurve
        // after the state already reads DEPLOYED.
        private static ParachuteDescentInput StockOpening(
            double animTime, double altitude, double verticalSpeed, double openingSeconds = 5.0)
        {
            var tally = new OpenChuteTally();
            tally.NoteStockChute(ParachuteCanopyState.Deployed, 500.0, 7u, 1.0, 500.0,
                animTime, 2.5, openingSeconds);
            ParachuteDescentInput input = Input(tally.Canopy, altitude, verticalSpeed);
            input.OpenChuteDragSource = tally.CombineDrag(
                out input.OpenChuteDragNow, out input.OpenChuteDragFull);
            input.OpeningDrag = tally.SampleOpening(input.OpenChuteDragNow, out input.OpeningSeconds);
            return input;
        }

        // catches: a stock stage read in the first moment after its canopy's full-deploy event
        // predicted to crash at the half open speed.
        [Fact]
        public void Opening_StockCanopyJustDeployed_LandsAtTheFullCanopysSpeed()
        {
            ParachuteDescentInput input = StockOpening(0.0, 570.0, -120.0);
            Assert.Equal(1.0, input.OpenChuteDragNow, 6);
            Assert.True(ParachuteDescentPlanner.TryPlan(input, out ParachuteDescentPlan plan, out _));
            Assert.Equal(TerminalState.Landed, plan.Terminal);
            Assert.Equal(120.0 / Math.Sqrt(500.0), plan.LandingRate, 6);
            Assert.Equal("measured-opening", plan.RateSource);
            Assert.Equal(120.0, plan.Phase1Rate, 6);
            Assert.Equal(5.0, plan.OpeningSeconds, 6);
            // Each point is lower and slower than the one before, down to the ground.
            for (int i = 1; i < plan.Points.Count; i++)
            {
                Assert.True(plan.Points[i].altitude < plan.Points[i - 1].altitude);
                Assert.True(plan.Points[i].ut > plan.Points[i - 1].ut);
                Assert.True(-plan.Points[i].velocity.y <= -plan.Points[i - 1].velocity.y + 1e-3f);
            }
            Assert.Equal(70.0, plan.Points[plan.Points.Count - 1].altitude, 6);
            Assert.Equal(plan.TouchdownUT, plan.Points[plan.Points.Count - 1].ut, 6);
        }

        [Fact]
        public void Opening_StockCanopyHalfWay_CountsTheDragItHas()
        {
            ParachuteDescentInput input = StockOpening(0.5, 400.0, -30.0);
            Assert.Equal(1.0 + 499.0 * Math.Pow(0.5, 2.5), input.OpenChuteDragNow, 6);
            Assert.Equal(500.0, input.OpenChuteDragFull, 6);
            Assert.Equal(2.5, input.OpeningSeconds, 6);
        }

        // The ground comes before the canopy is full: the descent ends there, judged on the
        // full canopies' speed (owner ruling Q11).
        [Fact]
        public void Opening_ThatReachesTheGroundFirst_EndsAtTheGround()
        {
            ParachuteDescentInput input = StockOpening(0.0, 120.0, -100.0);
            Assert.True(ParachuteDescentPlanner.TryPlan(input, out ParachuteDescentPlan plan, out _));
            Assert.Equal(TerminalState.Landed, plan.Terminal);
            Assert.InRange(plan.TouchdownUT, 1000.5, 1002.0);
            Assert.Equal(plan.TouchdownUT, plan.Points[plan.Points.Count - 1].ut, 6);
            Assert.Equal(70.0, plan.Points[plan.Points.Count - 1].altitude, 6);
        }

        // catches (mirror): a canopy that is full, or whose clip time is not read, or a stage
        // too heavy for its full canopies, changed by the opening.
        [Theory]
        [InlineData(1.0)]
        [InlineData(double.NaN)]
        public void Opening_OverOrUnread_KeepsTheMeasuredRate(double animTime)
        {
            ParachuteDescentInput input = StockOpening(animTime, 1000.0, -8.0);
            Assert.Null(input.OpeningDrag);
            Assert.Equal(500.0, input.OpenChuteDragNow, 6);
            Assert.True(ParachuteDescentPlanner.TryPlan(input, out ParachuteDescentPlan plan, out _));
            Assert.Equal(8.0, plan.LandingRate, 6);
            Assert.Equal(8.0, plan.Phase2Rate, 6);
            Assert.Equal(2, plan.Points.Count);
        }

        [Fact]
        public void Opening_OfTooSmallACanopy_StillCrashes()
        {
            ParachuteDescentInput input = StockOpening(0.0, 1000.0, -300.0);
            Assert.True(ParachuteDescentPlanner.TryPlan(input, out ParachuteDescentPlan plan, out _));
            Assert.Equal(TerminalState.Destroyed, plan.Terminal);
        }

        // ------------------------------------------------------------------ planner

        // catches: a deployed canopy descending at its measured rate to the ground below
        [Fact]
        public void Plan_Deployed_DescendsAtTheMeasuredRateToTheTerrain()
        {
            Assert.True(ParachuteDescentPlanner.TryPlan(
                Input(ParachuteCanopyState.Deployed, altitude: 770.0, verticalSpeed: -7.0),
                out ParachuteDescentPlan plan, out _));

            Assert.Equal(TerminalState.Landed, plan.Terminal);
            Assert.Equal(7.0, plan.Phase1Rate, 6);
            Assert.Equal("measured", plan.RateSource);
            Assert.Equal(2, plan.Points.Count);
            Assert.Equal(70.0, plan.TouchdownAltitude, 6);
            Assert.Equal(1000.0 + 700.0 / 7.0, plan.TouchdownUT, 6);
            // The body-fixed spot is kept: chutes kill horizontal speed.
            Assert.Equal(-0.1, plan.Points[1].latitude, 9);
            Assert.Equal(-74.5, plan.Points[1].longitude, 9);
            Assert.Equal(-7.0, (double)plan.Points[1].velocity.y, 3);
        }

        [Theory]
        [InlineData(-0.2)]
        [InlineData(3.0)]
        [InlineData(double.NaN)]
        public void Plan_Deployed_NotDescendingYet_TakesTheDefaultFullCanopyRate(double verticalSpeed)
        {
            Assert.True(ParachuteDescentPlanner.TryPlan(
                Input(ParachuteCanopyState.Deployed, 1070.0, verticalSpeed),
                out ParachuteDescentPlan plan, out _));
            Assert.Equal(ParachuteDescentPlanner.DefaultFullCanopyDescentRate, plan.Phase1Rate, 6);
            Assert.Equal("default-not-descending", plan.RateSource);
            Assert.False(plan.LandingRateMeasured);
            Assert.True(plan.SurvivesTouchdown);
        }

        // Owner ruling 2026-11-21: a stage lands safely only at or below 12 m/s under fully
        // open chutes; faster it crashes at the ground like a fall.
        [Fact]
        public void Plan_Deployed_11MetresPerSecond_Lands()
        {
            Assert.True(ParachuteDescentPlanner.TryPlan(
                Input(ParachuteCanopyState.Deployed, 1170.0, -11.0),
                out ParachuteDescentPlan plan, out _));
            Assert.Equal(11.0, plan.LandingRate, 6);
            Assert.True(plan.LandingRateMeasured);
            Assert.True(plan.SurvivesTouchdown);
            Assert.Equal(TerminalState.Landed, plan.Terminal);
            Assert.Equal(1100.0, plan.TouchdownUT, 6);
        }

        // catches: a clamp hiding a fast descent (the old 15 m/s cap) or a crash read as a landing
        [Fact]
        public void Plan_Deployed_13MetresPerSecond_Crashes()
        {
            Assert.True(ParachuteDescentPlanner.TryPlan(
                Input(ParachuteCanopyState.Deployed, 1370.0, -13.0),
                out ParachuteDescentPlan plan, out _));
            Assert.Equal(13.0, plan.LandingRate, 6);
            Assert.False(plan.SurvivesTouchdown);
            Assert.Equal(TerminalState.Destroyed, plan.Terminal);
            Assert.Equal(1100.0, plan.TouchdownUT, 6);
            Assert.Equal(12.0, ParachuteDescentPlanner.MaxSafeLandingRate, 9);
            string described = ParachuteDescentPlanner.Describe(plan);
            Assert.Contains("landingRate=13.00", described);
            Assert.Contains("safeRate=12.0", described);
            Assert.Contains("outcome=crash", described);

            // A fast measured drop is not clamped either.
            Assert.True(ParachuteDescentPlanner.TryPlan(
                Input(ParachuteCanopyState.Deployed, 1070.0, -40.0), out ParachuteDescentPlan fast, out _));
            Assert.Equal(40.0, fast.LandingRate, 6);
            Assert.Equal(TerminalState.Destroyed, fast.Terminal);
        }

        // Nothing to scale from (no chute drag read): the 7 m/s default, named on the log line.
        [Fact]
        public void Plan_SemiDeployed_NoDragData_FallsBackToTheDefaultAndLogsIt()
        {
            ParachuteDescentInput input = Input(ParachuteCanopyState.SemiDeployed, 3070.0, -90.0, deployAgl: 800.0);
            input.DragToWeightRatio = 1.0;
            input.DensityAtAltitude = 0.85;
            input.DensityAtTouchdown = 1.21;
            Assert.True(ParachuteDescentPlanner.TryPlan(input, out ParachuteDescentPlan plan, out _));
            Assert.Equal(ParachuteDescentPlanner.DefaultFullCanopyDescentRate, plan.LandingRate, 6);
            Assert.Equal(ParachuteDescentPlanner.DefaultFullCanopyDescentRate, plan.Phase2Rate, 6);
            Assert.False(plan.LandingRateMeasured);
            Assert.Equal("default-no-drag-data", plan.LandingRateSource);
            Assert.True(plan.SurvivesTouchdown);
            Assert.Equal(TerminalState.Landed, plan.Terminal);

            Assert.True(IncompleteBallisticSceneExitFinalizer.TryBuildParachuteDescentFinalizationResult(
                "rec-nodrag", BoosterPid, input, out _));
            Assert.Contains(logLines, l => l.Contains("[Extrapolator]")
                && l.Contains("Chute descent predicted: rec=rec-nodrag")
                && l.Contains("landingSource=default-no-drag-data")
                && l.Contains("landingRate=7.00"));
        }

        // Owner ruling Q11: judged on the full-canopy rate. A light stage under a fully open
        // main, measured near terminal speed at 1.5 km, comes down slower in the thicker air
        // below (terminal speed scales as 1 / sqrt(density)) and lands.
        [Fact]
        public void Plan_LightStageUnderAFullMain_Lands()
        {
            ParachuteDescentInput input = Input(ParachuteCanopyState.Deployed, 1570.0, -6.5);
            input.DragToWeightRatio = 1.0;
            input.OpenChuteDragNow = 500.0;
            input.OpenChuteDragFull = 500.0;
            input.DensityAtAltitude = 1.08;
            input.DensityAtTouchdown = 1.21;
            Assert.True(ParachuteDescentPlanner.TryPlan(input, out ParachuteDescentPlan plan, out _));
            Assert.Equal(6.5 * Math.Sqrt(1.08 / 1.21), plan.LandingRate, 6);
            Assert.True(plan.LandingRateMeasured);
            Assert.Equal("deployed-measured", plan.LandingRateSource);
            Assert.True(plan.SurvivesTouchdown);
            Assert.Equal(TerminalState.Landed, plan.Terminal);
            // The trajectory keeps the measured rate; only the judgement reads the estimate.
            Assert.Equal(6.5, plan.Phase1Rate, 6);
            Assert.Equal(1000.0 + 1500.0 / 6.5, plan.TouchdownUT, 6);
        }

        // A stage still high under fully open chutes: 13 m/s at 4 km is about 9.3 m/s at the
        // ground, so it lands (the measured rate alone would read a crash).
        [Fact]
        public void Plan_DeployedHighAboveTheGround_IsCorrectedForDensityToTouchdown()
        {
            ParachuteDescentInput input = Input(ParachuteCanopyState.Deployed, 4070.0, -13.0);
            input.DensityAtAltitude = 0.62;
            input.DensityAtTouchdown = 1.21;
            Assert.True(ParachuteDescentPlanner.TryPlan(input, out ParachuteDescentPlan plan, out _));
            Assert.Equal(13.0 * Math.Sqrt(0.62 / 1.21), plan.LandingRate, 6);
            Assert.True(plan.SurvivesTouchdown);
            Assert.Equal(TerminalState.Landed, plan.Terminal);
            Assert.Contains("densityFactor=0.716", ParachuteDescentPlanner.Describe(plan));
        }

        // A heavy stage under ONE drogue (Mk25: semiDeployedDrag 4, fullyDeployedDrag 170),
        // semi-deployed at 3 km on Kerbin at 120 m/s: full open it still comes down at about
        // 15 m/s and crashes (the old 7 m/s default landed it).
        [Fact]
        public void Plan_HeavyStageUnderOneSemiDeployedDrogue_Crashes()
        {
            ParachuteDescentInput input = Input(ParachuteCanopyState.SemiDeployed, 3070.0, -120.0,
                deployAgl: 2500.0);
            input.DragToWeightRatio = 1.0;
            input.OpenChuteDragNow = 4.0;
            input.OpenChuteDragFull = 170.0;
            input.DensityAtAltitude = 0.85;
            input.DensityAtTouchdown = 1.21;
            Assert.True(ParachuteDescentPlanner.TryPlan(input, out ParachuteDescentPlan plan, out _));
            double expected = 120.0 * Math.Sqrt(4.0 / 170.0) * Math.Sqrt(0.85 / 1.21);
            Assert.Equal(expected, plan.LandingRate, 6);
            Assert.Equal(expected, plan.Phase2Rate, 6);
            Assert.True(plan.LandingRateMeasured);
            Assert.Equal("semi-estimated", plan.LandingRateSource);
            Assert.False(plan.SurvivesTouchdown);
            Assert.Equal(TerminalState.Destroyed, plan.Terminal);
            string described = ParachuteDescentPlanner.Describe(plan);
            Assert.Contains("landingSource=semi-estimated", described);
            Assert.Contains("outcome=crash", described);
        }

        // Owner ruling Q10b: only OPEN chutes enter the drag sums; an armed or stowed one adds
        // nothing, and an open one whose drag was not read poisons the sums (the planner then
        // falls back to the default instead of scaling from a partial sum).
        [Fact]
        public void ChuteDragSums_CountOnlyOpenChutes_AndPoisonOnAnUnreadOne()
        {
            double now = 0.0, full = 0.0;
            ParachuteDescentLiveReader.AccumulateChuteDrag(ParachuteCanopyState.SemiDeployed, 4.0, 170.0, ref now, ref full);
            ParachuteDescentLiveReader.AccumulateChuteDrag(ParachuteCanopyState.Deployed, 1.0, 500.0, ref now, ref full);
            ParachuteDescentLiveReader.AccumulateChuteDrag(ParachuteCanopyState.None, 1.0, 500.0, ref now, ref full);
            Assert.Equal(504.0, now, 9);
            Assert.Equal(670.0, full, 9);

            ParachuteDescentLiveReader.AccumulateChuteDrag(ParachuteCanopyState.SemiDeployed, double.NaN, double.NaN, ref now, ref full);
            Assert.True(double.IsNaN(now));
            Assert.True(double.IsNaN(full));
            ParachuteDescentLiveReader.AccumulateChuteDrag(ParachuteCanopyState.Deployed, 1.0, 500.0, ref now, ref full);
            Assert.True(double.IsNaN(now));

            ParachuteDescentInput input = Input(ParachuteCanopyState.SemiDeployed, 3070.0, -120.0, deployAgl: 2500.0);
            input.OpenChuteDragNow = now;
            input.OpenChuteDragFull = full;
            Assert.True(ParachuteDescentPlanner.TryPlan(input, out ParachuteDescentPlan plan, out _));
            Assert.Equal("default-no-drag-data", plan.LandingRateSource);
        }

        [Fact]
        public void PredictedLine_CarriesTheEstimateInputs()
        {
            ParachuteDescentInput input = Input(ParachuteCanopyState.SemiDeployed, 3070.0, -120.0, deployAgl: 2500.0);
            input.DragToWeightRatio = 1.0;
            input.OpenChuteDragNow = 4.0;
            input.OpenChuteDragFull = 170.0;
            input.DensityAtAltitude = 0.85;
            input.DensityAtTouchdown = 1.21;
            Assert.True(IncompleteBallisticSceneExitFinalizer.TryBuildParachuteDescentFinalizationResult(
                "rec-drogue", BoosterPid, input, out IncompleteBallisticFinalizationResult result));
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.Contains(logLines, l => l.Contains("Chute descent predicted: rec=rec-drogue")
                && l.Contains("landingSource=semi-estimated")
                && l.Contains("terminal=read")
                && l.Contains("chuteDragFactor=0.153")
                && l.Contains("density=read")
                && l.Contains("dragToWeight=1.000 chuteDragNow=4.00 chuteDragFull=170.00 rhoAlt=0.8500 rhoGround=1.2100")
                && l.Contains("outcome=crash"));
        }

        // Terminal speed of one craft: v = c * sqrt(g / (rho * D)) (c folds 2 m / (Cd A scale)).
        private static double TerminalSpeed(double c, double g, double rho, double drag)
        {
            return c * Math.Sqrt(g / (rho * drag));
        }

        private static ParachuteDescentInput SemiAt3Km(string body, double g, double rho3Km, double rhoGround)
        {
            // A Mk12-R-like chute (semi 2, full 100) on a craft that lands at 9 m/s on Kerbin.
            const double c = 31.63;
            double vSemi = TerminalSpeed(c, g, rho3Km, 2.0);
            ParachuteDescentInput input = Input(ParachuteCanopyState.SemiDeployed, 3070.0, -vSemi,
                ocean: false, deployAgl: 2500.0);
            input.BodyName = body;
            input.DragToWeightRatio = 1.0;
            input.OpenChuteDragNow = 2.0;
            input.OpenChuteDragFull = 100.0;
            input.DensityAtAltitude = rho3Km;
            input.DensityAtTouchdown = rhoGround;
            return input;
        }

        // The same craft that lands on Kerbin crashes on Duna: thin air (about 0.15 kg/m^3 at the
        // datum) more than cancels its weaker gravity (2.94 m/s^2). The estimate from the
        // semi-deployed rate equals the craft's own terminal speed at the ground on both.
        [Fact]
        public void Plan_SameCraft_LandsOnKerbin_CrashesOnDuna()
        {
            const double c = 31.63;
            Assert.True(ParachuteDescentPlanner.TryPlan(SemiAt3Km("Kerbin", 9.81, 0.85, 1.21),
                out ParachuteDescentPlan kerbin, out _));
            Assert.Equal(TerminalSpeed(c, 9.81, 1.21, 100.0), kerbin.LandingRate, 6);
            Assert.True(kerbin.SurvivesTouchdown);
            Assert.Equal(TerminalState.Landed, kerbin.Terminal);

            Assert.True(ParachuteDescentPlanner.TryPlan(SemiAt3Km("Duna", 2.94, 0.105, 0.15),
                out ParachuteDescentPlan duna, out _));
            Assert.Equal(TerminalSpeed(c, 2.94, 0.15, 100.0), duna.LandingRate, 6);
            Assert.True(duna.LandingRate > ParachuteDescentPlanner.MaxSafeLandingRate);
            Assert.False(duna.SurvivesTouchdown);
            Assert.Equal(TerminalState.Destroyed, duna.Terminal);
        }

        // Not at terminal speed yet: drag over weight scales the measured speed to the
        // terminal one (v_t = v / sqrt(drag / weight)), clamped so a near-free fall or a
        // noisy spike cannot scale it without bound; unread, terminal speed is assumed.
        [Theory]
        [InlineData(4.0, 0.5, "read")]
        [InlineData(0.25, 2.0, "read")]
        [InlineData(0.01, 3.1622776601683795, "clamped")]
        [InlineData(400.0, 0.31622776601683794, "clamped")]
        [InlineData(double.NaN, 1.0, "assumed")]
        [InlineData(0.0, 1.0, "assumed")]
        public void TerminalSpeedFactor_ScalesTheMeasuredSpeed(double dragToWeight, double factor, string state)
        {
            Assert.Equal(factor, ParachuteDescentPlanner.TerminalSpeedFactor(dragToWeight, out string got), 9);
            Assert.Equal(state, got);
        }

        // Owner ruling 2026-11-21: chutes staged but not open yet (armed, waiting for their
        // pressure / altitude) do not count; the stage falls like any other.
        [Fact]
        public void ArmedNotOpenChutes_DoNotCount_TheStageCrashes()
        {
            Assert.Equal(ParachuteCanopyState.None,
                ParachuteDescentLiveReader.Classify(ModuleParachute.deploymentStates.ACTIVE));
            Assert.Equal(ParachuteCanopyState.None,
                ParachuteDescentLiveReader.Classify(ModuleParachute.deploymentStates.STOWED));
            Assert.Equal(ParachuteCanopyState.None,
                ParachuteDescentLiveReader.Classify(ModuleParachute.deploymentStates.CUT));
            Assert.Equal(ParachuteCanopyState.SemiDeployed,
                ParachuteDescentLiveReader.Classify(ModuleParachute.deploymentStates.SEMIDEPLOYED));
            Assert.Equal(ParachuteCanopyState.Deployed,
                ParachuteDescentLiveReader.Classify(ModuleParachute.deploymentStates.DEPLOYED));
            Assert.Equal(ParachuteCanopyState.None, ParachuteDescentLiveReader.ClassifyPersistentState("ACTIVE"));

            // No open canopy: no chute descent, the finalizer keeps its drag-free fall.
            Assert.False(IncompleteBallisticSceneExitFinalizer.TryBuildParachuteDescentFinalizationResult(
                "rec-armed", BoosterPid, Input(ParachuteCanopyState.None, 1070.0, -60.0),
                out IncompleteBallisticFinalizationResult result));
            Assert.Null(result.terminalState);
            Assert.Null(result.predictedDescentPoints);
        }

        [Fact]
        public void FastDescentResult_IsAPredictedCrashAtTheGround()
        {
            ParachuteDescentInput input = Input(ParachuteCanopyState.Deployed, 1370.0, -13.0);
            Assert.True(IncompleteBallisticSceneExitFinalizer.TryBuildParachuteDescentFinalizationResult(
                "rec-fast", BoosterPid, input, out IncompleteBallisticFinalizationResult result));
            Assert.Equal(TerminalState.Destroyed, result.terminalState);
            Assert.Equal(1100.0, result.terminalUT, 6);
            Assert.Equal(2, result.predictedDescentPoints.Count);
            Assert.False(result.terminalPosition.HasValue);
            Assert.Contains(logLines, l => l.Contains("Chute descent predicted: rec=rec-fast")
                && l.Contains("terminal=Destroyed") && l.Contains("outcome=crash"));
        }

        [Fact]
        public void Apply_FastDescent_AppendsTheFallToTheGroundAsAPredictedCrash()
        {
            Recording rec = MakeRecordedBooster();
            ParachuteDescentInput input = Input(ParachuteCanopyState.Deployed, 770.0, -13.0);
            Assert.True(IncompleteBallisticSceneExitFinalizer.TryBuildParachuteDescentFinalizationResult(
                "rec-booster", BoosterPid, input, out IncompleteBallisticFinalizationResult result));
            var cache = new RecordingFinalizationCache
            {
                RecordingId = "rec-booster",
                VesselPersistentId = BoosterPid,
                Status = FinalizationCacheStatus.Fresh,
                RefreshReason = "periodic",
                TerminalState = result.terminalState,
                TerminalUT = result.terminalUT,
                PredictedDescentPoints = result.predictedDescentPoints,
            };

            Assert.True(RecordingFinalizationCacheApplier.TryApply(rec, cache,
                new RecordingFinalizationCacheApplyOptions { ConsumerPath = "test", AllowStale = true },
                out RecordingFinalizationCacheApplyResult applied));

            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.True(rec.TerminalPredicted); // a live-vessel refresh, not a confirmed destruction
            Assert.Equal(1, applied.AppendedDescentPointCount);
            Assert.Equal(TrackSectionSource.Predicted, rec.TrackSections[1].source);
            Assert.Null(rec.TerminalPosition);
            Assert.Equal("FLYING", rec.VesselSnapshot.GetValue("sit"));
        }

        [Fact]
        public void StockDeletion_KeepsAFastDescentAsThePredictedImpact()
        {
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult r) =>
                {
                    ParachuteDescentInput fast = Input(ParachuteCanopyState.Deployed, 1300.0, -13.0);
                    fast.StartUT = refreshUT;
                    return IncompleteBallisticSceneExitFinalizer.TryBuildParachuteDescentFinalizationResult(
                        recording?.RecordingId, BoosterPid, fast, out r);
                };
            var recording = new Recording { RecordingId = "rec-booster", VesselPersistentId = BoosterPid };

            Assert.True(RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording, PackedFlyingView(), 1000.0, FinalizationCacheOwner.BackgroundOnRails,
                "background_destroy", hasMeaningfulThrust: false, out RecordingFinalizationCache cache));

            Assert.Equal(TerminalState.Destroyed, cache.TerminalState);
            Assert.Equal(1000.0 + 1230.0 / 13.0, cache.TerminalUT, 6);
            Assert.Equal(2, cache.PredictedDescentPoints.Count);
            Assert.Contains(logLines, l => l.Contains("Stock deletion refresh")
                && l.Contains("outcome=predicted-impact"));
        }

        // catches: a semi-deployed canopy kept at its drogue speed all the way down
        [Fact]
        public void Plan_SemiDeployed_SwitchesToFullCanopyAtTheDeployAltitude()
        {
            Assert.True(ParachuteDescentPlanner.TryPlan(
                Input(ParachuteCanopyState.SemiDeployed, altitude: 2570.0, verticalSpeed: -50.0,
                    deployAgl: 1000.0),
                out ParachuteDescentPlan plan, out _));

            Assert.Equal(3, plan.Points.Count);
            Assert.Equal(1070.0, plan.SwitchAltitude, 6);
            Assert.Equal(1000.0 + 1500.0 / 50.0, plan.SwitchUT, 6);
            Assert.Equal(ParachuteDescentPlanner.DefaultFullCanopyDescentRate, plan.Phase2Rate, 6);
            Assert.Equal(plan.SwitchUT + 1000.0 / ParachuteDescentPlanner.DefaultFullCanopyDescentRate,
                plan.TouchdownUT, 6);
        }

        [Fact]
        public void Plan_SemiDeployedBelowTheDeployAltitude_IsOnePhaseAtFullCanopy()
        {
            Assert.True(ParachuteDescentPlanner.TryPlan(
                Input(ParachuteCanopyState.SemiDeployed, altitude: 400.0, verticalSpeed: -60.0),
                out ParachuteDescentPlan plan, out _));
            Assert.Equal(2, plan.Points.Count);
            Assert.True(double.IsNaN(plan.SwitchUT));
            Assert.Equal(ParachuteDescentPlanner.DefaultFullCanopyDescentRate, plan.Phase1Rate, 6);
        }

        [Fact]
        public void Plan_OverTheSea_EndsSplashedAtSeaLevel()
        {
            Assert.True(ParachuteDescentPlanner.TryPlan(
                Input(ParachuteCanopyState.Deployed, 500.0, -6.0, terrain: -350.0, ocean: true),
                out ParachuteDescentPlan plan, out _));
            Assert.Equal(TerminalState.Splashed, plan.Terminal);
            Assert.Equal(0.0, plan.TouchdownAltitude, 6);
            Assert.Equal(0.0, plan.GroundAltitude, 6);
        }

        [Fact]
        public void Plan_BelowDatumWithoutAnOcean_LandsOnTheTerrain()
        {
            Assert.True(ParachuteDescentPlanner.TryPlan(
                Input(ParachuteCanopyState.Deployed, 500.0, -6.0, terrain: -300.0, ocean: false,
                    rootHeight: 1.5),
                out ParachuteDescentPlan plan, out _));
            Assert.Equal(TerminalState.Landed, plan.Terminal);
            Assert.Equal(-298.5, plan.TouchdownAltitude, 6);
            Assert.Equal(-300.0, plan.GroundAltitude, 6);
        }

        [Fact]
        public void Plan_Declines_NoChute_OutOfAtmosphere_AtGround()
        {
            Assert.False(ParachuteDescentPlanner.TryPlan(
                Input(ParachuteCanopyState.None, 500.0, -6.0), out _, out string none));
            Assert.Equal("no-open-chute", none);

            ParachuteDescentInput vacuum = Input(ParachuteCanopyState.Deployed, 500.0, -6.0);
            vacuum.InAtmosphere = false;
            Assert.False(ParachuteDescentPlanner.TryPlan(vacuum, out _, out string air));
            Assert.Equal("not-in-atmosphere", air);

            Assert.False(ParachuteDescentPlanner.TryPlan(
                Input(ParachuteCanopyState.Deployed, 60.0, -6.0, terrain: 70.0), out _, out string ground));
            Assert.Equal("at-or-below-ground", ground);
        }

        [Fact]
        public void PersistentState_ClassifiesTheProtoModuleValue()
        {
            Assert.Equal(ParachuteCanopyState.Deployed,
                ParachuteDescentLiveReader.ClassifyPersistentState("DEPLOYED"));
            Assert.Equal(ParachuteCanopyState.SemiDeployed,
                ParachuteDescentLiveReader.ClassifyPersistentState("SEMIDEPLOYED"));
            Assert.Equal(ParachuteCanopyState.None, ParachuteDescentLiveReader.ClassifyPersistentState("ACTIVE"));
            Assert.Equal(ParachuteCanopyState.None, ParachuteDescentLiveReader.ClassifyPersistentState("CUT"));
            Assert.Equal(ParachuteCanopyState.None, ParachuteDescentLiveReader.ClassifyPersistentState(null));
        }

        // ------------------------------------------------------------------ result + cache

        private static IncompleteBallisticFinalizationResult DescentResult(
            double startUT = 1000.0, double altitude = 770.0)
        {
            ParachuteDescentInput input = Input(ParachuteCanopyState.Deployed, altitude, -7.0);
            input.StartUT = startUT;
            Assert.True(IncompleteBallisticSceneExitFinalizer.TryBuildParachuteDescentFinalizationResult(
                "rec-booster", BoosterPid, input, out IncompleteBallisticFinalizationResult result));
            return result;
        }

        [Fact]
        public void FinalizationResult_IsALandedTouchdownWithTheDescent()
        {
            IncompleteBallisticFinalizationResult result = DescentResult();
            Assert.Equal(TerminalState.Landed, result.terminalState);
            Assert.Equal(1100.0, result.terminalUT, 6);
            Assert.Equal(2, result.predictedDescentPoints.Count);
            Assert.True(result.terminalPosition.HasValue);
            Assert.Equal(SurfaceSituation.Landed, result.terminalPosition.Value.situation);
            Assert.Equal(70.0, result.terminalPosition.Value.altitude, 6);
            Assert.Equal(70.0, result.terrainHeightAtEnd.Value, 6);
            Assert.Null(result.appendedOrbitSegments);
            Assert.Contains(logLines, l => l.Contains("[Extrapolator]")
                && l.Contains("Chute descent predicted: rec=rec-booster")
                && l.Contains("terminal=Landed"));
        }

        private void OverrideFinalizerWithDescent()
        {
            RecordingFinalizationCacheProducer.TryBuildDefaultFinalizationResultOverrideForTesting =
                (Recording recording, Vessel vessel, double refreshUT, out IncompleteBallisticFinalizationResult result) =>
                {
                    ParachuteDescentInput input = Input(ParachuteCanopyState.Deployed, 770.0, -7.0);
                    input.StartUT = refreshUT;
                    return IncompleteBallisticSceneExitFinalizer.TryBuildParachuteDescentFinalizationResult(
                        recording?.RecordingId, BoosterPid, input, out result);
                };
        }

        private static FakeFlyingView PackedFlyingView()
        {
            return new FakeFlyingView();
        }

        // Owner ruling 2026-11-21: a chuted craft stock deletes out of range ends Destroyed with
        // its crew dead, as stock decided (no Landed override, no spawn); its ghost comes down
        // under its chutes to the ground and ends there quietly, with no explosion.
        // catches: a stock-deleted chuted craft kept Landed (spawned, crew alive)
        [Fact]
        public void StockDeletion_ChuteTouchdownEndsDestroyedWithTheDescentTail()
        {
            OverrideFinalizerWithDescent();
            var recording = new Recording { RecordingId = "rec-booster", VesselPersistentId = BoosterPid };

            Assert.True(RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording, PackedFlyingView(), 1000.0, FinalizationCacheOwner.BackgroundOnRails,
                "background_destroy", hasMeaningfulThrust: false, out RecordingFinalizationCache cache));

            Assert.Equal(TerminalState.Destroyed, cache.TerminalState);
            Assert.True(cache.QuietEnd);
            Assert.Equal(1100.0, cache.TerminalUT, 6);
            Assert.Equal(2, cache.PredictedDescentPoints.Count);
            Assert.Null(cache.TerminalPosition);
            Assert.Contains(logLines, l => l.Contains("Stock deletion refresh")
                && l.Contains("outcome=chute-touchdown-quiet-end") && l.Contains("extrapolated=Landed")
                && l.Contains("descentPoints=2") && l.Contains("quietEnd=True"));

            // Applied as the destruction it is: not a prediction, so its crew read Dead.
            Recording rec = MakeRecordedBooster();
            cache.RecordingId = rec.RecordingId;
            Assert.True(RecordingFinalizationCacheApplier.TryApply(rec, cache,
                new RecordingFinalizationCacheApplyOptions
                {
                    ConsumerPath = "DeferredDestructionCheck",
                    AllowStale = true,
                    DestructionConfirmed = true,
                },
                out RecordingFinalizationCacheApplyResult applied));
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.False(rec.TerminalPredicted);
            Assert.Equal(1, applied.AppendedDescentPointCount);
            Assert.Null(rec.TerminalPosition);
            Assert.Equal("FLYING", rec.VesselSnapshot.GetValue("sit"));
            Assert.False(GhostPlaybackLogic.IsSpawnableTerminal(rec.TerminalStateValue.Value));
            // Quiet end: the ghost rides the descent and ends with no explosion.
            Assert.True(rec.QuietDestroyedEnd);
            Assert.True(GhostPlaybackLogic.IsQuietDestroyedEnd(rec));
            Assert.Equal(TrackSectionSource.Predicted, rec.TrackSections[1].source);
            // Crew dead, as stock decided (a confirmed, not predicted, destruction).
            Assert.Equal(KerbalEndState.Dead, KerbalsModule.InferCrewEndState(
                "Jebediah Kerman", rec.TerminalStateValue, new HashSet<string> { "Jebediah Kerman" },
                rec.TerminalPredicted, partDestroyed: false));

            // Re-Fly stays offered (a crash is an Unfinished Flight, CommittedProvisional).
            Assert.Equal(TerminalKind.Crashed, TerminalKindClassifier.Classify(rec));

            // Saved and loaded, the marker stays.
            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, rec);
            Assert.Equal("True", node.GetValue("quietEnd"));
        }

        // Todo ABANDONED-STAGE-CONFIRM-DESTRUCTION-QUIETEND: the commit's destruction
        // confirmation re-stamps only a PREDICTED Destroyed. A quiet end comes from a stock
        // deletion (refresh reason background_destroy), which the applier stamps unpredicted
        // even when the consumer does not pass DestructionConfirmed (the commit fallback
        // path), so the confirmation never reaches it; and if a predicted quiet end ever
        // does, the confirmation keeps it quiet.
        // catches: a quietly deleted chuted stage's ghost exploding after the commit
        [Fact]
        public void StockDeletionQuietEnd_IsNeverPredicted_SoTheCommitConfirmationLeavesItQuiet()
        {
            OverrideFinalizerWithDescent();
            var recording = new Recording { RecordingId = "rec-booster", VesselPersistentId = BoosterPid };
            Assert.True(RecordingFinalizationCacheProducer.TryBuildFromLiveVessel(
                recording, PackedFlyingView(), 1000.0, FinalizationCacheOwner.BackgroundOnRails,
                "background_destroy", hasMeaningfulThrust: false, out RecordingFinalizationCache cache));
            Assert.True(cache.QuietEnd);

            Recording rec = MakeRecordedBooster();
            cache.RecordingId = rec.RecordingId;
            // The commit fallback's options: stale allowed, destruction NOT pre-confirmed.
            Assert.True(RecordingFinalizationCacheApplier.TryApply(rec, cache,
                new RecordingFinalizationCacheApplyOptions
                {
                    ConsumerPath = "FinalizeIndividualRecording",
                    AllowStale = true,
                },
                out _));
            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.False(rec.TerminalPredicted);
            Assert.True(rec.QuietDestroyedEnd);

            // An in-flight commit that finds the vessel gone: nothing to confirm.
            Assert.False(ParsekFlight.ConfirmObservedDestruction(
                rec, destroyedDuringRecording: false, vesselMissingOnInFlightCommit: true, "test"));
            Assert.True(rec.QuietDestroyedEnd);
            Assert.True(GhostPlaybackLogic.IsQuietDestroyedEnd(rec));

            // Defensive: a predicted quiet end, confirmed, stays quiet.
            rec.StampTerminalState(TerminalState.Destroyed, "test", predicted: true, quietEnd: true);
            Assert.True(rec.TerminalPredicted);
            Assert.True(ParsekFlight.ConfirmObservedDestruction(
                rec, destroyedDuringRecording: false, vesselMissingOnInFlightCommit: true, "test"));
            Assert.False(rec.TerminalPredicted);
            Assert.True(rec.QuietDestroyedEnd);
            Assert.Contains(logLines, l => l.Contains("[Flight]")
                && l.Contains("predicted crash of 'rec-booster' confirmed")
                && l.Contains("quietEnd=True"));
        }

        [Fact]
        public void QuietEnd_IsOnlyADestroyedEnding_AndAnyRestampClearsIt()
        {
            var rec = new Recording { RecordingId = "rec-quiet" };
            rec.StampTerminalState(TerminalState.Destroyed, "test", quietEnd: true);
            Assert.True(rec.QuietDestroyedEnd);
            rec.StampTerminalState(TerminalState.Landed, "test", quietEnd: true);
            Assert.False(rec.QuietDestroyedEnd);
            rec.StampTerminalState(TerminalState.Destroyed, "test", quietEnd: true);
            rec.StampTerminalState(TerminalState.Destroyed, "test");
            Assert.False(rec.QuietDestroyedEnd);
            Assert.False(GhostPlaybackLogic.IsQuietDestroyedEnd(new MockTrajectory
            {
                TerminalStateValue = TerminalState.Landed,
                QuietDestroyedEnd = true,
            }));
            Assert.True(GhostPlaybackLogic.IsQuietDestroyedEnd(new MockTrajectory
            {
                TerminalStateValue = TerminalState.Destroyed,
                QuietDestroyedEnd = true,
            }));
        }

        [Fact]
        public void StockDeletion_PrefersAPreviousFastDescentOverDestroyedNow()
        {
            var previous = new RecordingFinalizationCache
            {
                RecordingId = "rec-booster",
                VesselPersistentId = BoosterPid,
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Destroyed,
                TerminalUT = 1100.0,
                PredictedDescentPoints = DescentResult().predictedDescentPoints,
            };
            var destroyedNow = new RecordingFinalizationCache
            {
                RecordingId = "rec-booster",
                VesselPersistentId = BoosterPid,
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Destroyed,
                TerminalUT = 1020.0,
            };

            RecordingFinalizationCache chosen = RecordingFinalizationCacheProducer.ResolveStockOnRailsDeletionCache(
                previous, destroyedNow, 1020.0, out string source);

            Assert.Same(previous, chosen);
            Assert.Equal("previous-fall", source);
        }

        // catches: a periodic refresh that keeps "touching" a descent cache to now (the
        // touch is for observed stable endings only)
        [Fact]
        public void ObservedTouch_LeavesADescentCacheAlone()
        {
            var cache = new RecordingFinalizationCache
            {
                Status = FinalizationCacheStatus.Fresh,
                TerminalState = TerminalState.Landed,
                TerminalUT = 1100.0,
                PredictedDescentPoints = DescentResult().predictedDescentPoints,
            };
            Assert.False(RecordingFinalizationCacheProducer.TryTouchObservedTerminalCache(
                cache, 1010.0, "periodic", "digest"));
            Assert.Equal(1100.0, cache.TerminalUT, 6);
        }

        // ------------------------------------------------------------------ applier

        // A booster recorded in one Absolute section up to UT 1000 at 770 m.
        private static Recording MakeRecordedBooster()
        {
            var rec = new Recording
            {
                RecordingId = "rec-booster",
                VesselName = "Booster",
                VesselPersistentId = BoosterPid,
            };
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i <= 4; i++)
            {
                frames.Add(new TrajectoryPoint
                {
                    ut = 960.0 + i * 10.0,
                    latitude = -0.1,
                    longitude = -74.5,
                    altitude = 1050.0 - i * 70.0,
                    rotation = Quaternion.identity,
                    bodyName = "Kerbin",
                    funds = 12345.0,
                    science = 6f,
                    reputation = 7f,
                    recordedGroundClearance = double.NaN,
                });
            }
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 960.0,
                endUT = 1000.0,
                frames = new List<TrajectoryPoint>(frames),
                source = TrackSectionSource.Background,
                sampleRateHz = 0.1f,
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
            });
            rec.Points.AddRange(frames);
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "FLYING");
            snapshot.AddValue("landed", "False");
            snapshot.AddValue("splashed", "False");
            snapshot.AddValue("lat", "-0.1");
            snapshot.AddValue("lon", "-74.5");
            snapshot.AddValue("alt", "1850");
            rec.VesselSnapshot = snapshot;
            return rec;
        }

        private static RecordingFinalizationCache DescentCache(double refreshUT = 995.0)
        {
            IncompleteBallisticFinalizationResult result = DescentResult(startUT: refreshUT, altitude: 805.0);
            return new RecordingFinalizationCache
            {
                RecordingId = "rec-booster",
                VesselPersistentId = BoosterPid,
                Owner = FinalizationCacheOwner.BackgroundOnRails,
                Status = FinalizationCacheStatus.Fresh,
                RefreshReason = "background_destroy",
                TerminalState = result.terminalState,
                TerminalUT = result.terminalUT,
                TerminalBodyName = "Kerbin",
                TerminalPosition = result.terminalPosition,
                TerrainHeightAtEnd = result.terrainHeightAtEnd,
                PredictedDescentPoints = result.predictedDescentPoints,
                TailStartsAtUT = refreshUT,
            };
        }

        // catches: the descent not reaching the recording (no section, terminal SubOrbital,
        // spawn mid-air) and the predicted points read as authored data
        [Fact]
        public void Apply_AppendsThePredictedDescentSectionAndLandsTheSnapshot()
        {
            Recording rec = MakeRecordedBooster();
            RecordingFinalizationCache cache = DescentCache();

            Assert.True(RecordingFinalizationCacheApplier.TryApply(rec, cache,
                new RecordingFinalizationCacheApplyOptions
                {
                    ConsumerPath = "test",
                    AllowStale = true,
                    DestructionConfirmed = true,
                },
                out RecordingFinalizationCacheApplyResult result));

            Assert.Equal(TerminalState.Landed, rec.TerminalStateValue);
            Assert.True(rec.TerminalPredicted);
            Assert.Equal(cache.TerminalUT, rec.ExplicitEndUT, 6);
            Assert.Equal(2, rec.TrackSections.Count);
            TrackSection predicted = rec.TrackSections[1];
            Assert.Equal(TrackSectionSource.Predicted, predicted.source);
            Assert.Equal(ReferenceFrame.Absolute, predicted.referenceFrame);
            Assert.Equal(1000.0, predicted.startUT, 6);
            Assert.Equal(cache.TerminalUT, predicted.endUT, 6);
            // Anchored on the real last sample (deduped), then the touchdown.
            Assert.Equal(2, predicted.frames.Count);
            Assert.Equal(1000.0, predicted.frames[0].ut, 6);
            Assert.Equal(770.0, predicted.frames[0].altitude, 6);
            Assert.Equal(6, rec.Points.Count);
            TrajectoryPoint touchdown = rec.Points[rec.Points.Count - 1];
            Assert.Equal(70.0, touchdown.altitude, 6);
            Assert.Equal(12345.0, touchdown.funds, 6);
            Assert.Equal(1, result.AppendedDescentPointCount);

            // The descent is not authored data: the last real sample stays the anchor.
            Assert.True(RecordingFinalizationCacheApplier.TryGetLastAuthoredUT(rec, out double lastAuthored));
            Assert.Equal(1000.0, lastAuthored, 6);
            // The section payload still stands in for the flat list (section-authoritative).
            Assert.True(TrajectoryTextSidecarCodec.HasTrackSectionPayloadMatchingFlatTrajectory(
                rec, allowRelativeSections: true));

            Assert.Equal("LANDED", rec.VesselSnapshot.GetValue("sit"));
            Assert.Equal("True", rec.VesselSnapshot.GetValue("landed"));
            Assert.Equal(70.0, double.Parse(rec.VesselSnapshot.GetValue("alt"),
                System.Globalization.CultureInfo.InvariantCulture), 6);
            Assert.True(rec.TerminalPosition.HasValue);
            Assert.Equal(70.0, rec.TerrainHeightAtEnd, 6);
            Assert.Contains(logLines, l => l.Contains("[FinalizerCache]")
                && l.Contains("Predicted descent appended: context=RecordingFinalizationCacheApplier rec=")
                && l.Contains("anchor=last-sample"));
            Assert.Contains(logLines, l => l.Contains("Apply accepted") && l.Contains("terminal=Landed"));
        }

        // catches: a repair apply leaving the old descent next to the new ending
        [Fact]
        public void RepairApply_ReplacesTheDescent()
        {
            Recording rec = MakeRecordedBooster();
            Assert.True(RecordingFinalizationCacheApplier.TryApply(rec, DescentCache(),
                new RecordingFinalizationCacheApplyOptions { ConsumerPath = "first", AllowStale = true },
                out _));

            var crash = new RecordingFinalizationCache
            {
                RecordingId = "rec-booster",
                VesselPersistentId = BoosterPid,
                Status = FinalizationCacheStatus.Fresh,
                RefreshReason = "destroy_event",
                TerminalState = TerminalState.Destroyed,
                TerminalUT = 1001.0,
            };
            Assert.True(RecordingFinalizationCacheApplier.TryApply(rec, crash,
                new RecordingFinalizationCacheApplyOptions
                {
                    ConsumerPath = "repair",
                    AllowStale = true,
                    AllowAlreadyFinalizedRepair = true,
                },
                out RecordingFinalizationCacheApplyResult repair));

            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.False(rec.TerminalPredicted);
            Assert.Single(rec.TrackSections);
            Assert.Equal(5, rec.Points.Count);
            Assert.Equal(1, repair.RemovedDescentPointCount);
        }

        // catches: a Relative last sample (metres) used as the descent's first body-fixed frame
        [Fact]
        public void Append_RelativeLastSample_AnchorsOnItsBodyFixedShadow()
        {
            var rec = new Recording { RecordingId = "rec-child", VesselPersistentId = BoosterPid };
            var metres = new TrajectoryPoint { ut = 1000.0, latitude = 12.0, longitude = -3.0, altitude = 4.0, bodyName = "Kerbin" };
            var shadow = new TrajectoryPoint { ut = 1000.0, latitude = -0.1, longitude = -74.5, altitude = 770.0, bodyName = "Kerbin" };
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Relative,
                startUT = 990.0,
                endUT = 1000.0,
                frames = new List<TrajectoryPoint> { metres },
                bodyFixedFrames = new List<TrajectoryPoint> { shadow },
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
            });
            rec.Points.Add(metres);

            List<TrajectoryPoint> descent = DescentResult().predictedDescentPoints;
            int appended = RecordingFinalizationCacheApplier.AppendPredictedDescent(
                rec, descent, 1000.0, 1100.0, "test");

            Assert.Equal(2, appended);
            TrackSection predicted = rec.TrackSections[1];
            Assert.Equal(770.0, predicted.frames[0].altitude, 6);
            Assert.Equal(-74.5, predicted.frames[0].longitude, 9);
            Assert.Equal(3, rec.Points.Count);
            Assert.Contains(logLines, l => l.Contains("anchor=last-sample-shadow"));

            // Removal restores the recorded list exactly.
            Assert.Equal(2, RecordingFinalizationCacheApplier.RemovePredictedDescent(rec, "test"));
            Assert.Single(rec.Points);
            Assert.Single(rec.TrackSections);
        }

        // ------------------------------------------------------------------ takeover

        // catches: flying the stage again mid-descent (before the predicted touchdown) keeping
        // the predicted descent and touchdown
        [Fact]
        public void Takeover_DropsThePredictedDescent()
        {
            Recording rec = MakeRecordedBooster();
            Assert.True(RecordingFinalizationCacheApplier.TryApply(rec, DescentCache(),
                new RecordingFinalizationCacheApplyOptions { ConsumerPath = "test", AllowStale = true },
                out _));
            Assert.True(PredictedEndingTakeover.HasPredictedEnding(rec));
            Assert.True(GhostPlaybackLogic.ShouldHidePredictedTailGhostForScene(
                rec, 1050.0, false, r => true));
            Assert.False(GhostPlaybackLogic.ShouldHidePredictedTailGhostForScene(
                rec, 990.0, false, r => true));

            Assert.True(rec.EndUT > 1050.0);
            PredictedEndingDropResult drop = PredictedEndingTakeover.DropPredictedEndingForTakeover(
                rec, 1050.0, "test");

            Assert.True(drop.Dropped);
            Assert.Equal(1, drop.RemovedDescentPointCount);
            Assert.Null(rec.TerminalStateValue);
            Assert.False(rec.TerminalPredicted);
            Assert.Null(rec.TerminalPosition);
            Assert.Single(rec.TrackSections);
            Assert.Equal(5, rec.Points.Count);
            Assert.Equal(1000.0, rec.EndUT, 6);
        }

        // ------------------------------------------------------------------ persistence

        [Fact]
        public void PredictedTouchdown_StampsAndPersistsThePredictedFlag()
        {
            var rec = new Recording { RecordingId = "rec-flag" };
            rec.StampTerminalState(TerminalState.Splashed, "test", predicted: true);
            Assert.True(rec.TerminalPredicted);
            rec.StampTerminalState(TerminalState.Recovered, "test", predicted: true);
            Assert.False(rec.TerminalPredicted);
            Assert.True(Recording.IsPredictableTerminal(TerminalState.Landed));
            // Owner ruling Q8: a final orbit a predicted tail reached is a prediction too.
            Assert.True(Recording.IsPredictableTerminal(TerminalState.SubOrbital));
            Assert.True(Recording.IsPredictableTerminal(TerminalState.Orbiting));
            Assert.False(Recording.IsPredictableTerminal(TerminalState.Recovered));
            Assert.False(Recording.IsPredictableTerminal(TerminalState.Docked));
        }

        [Fact]
        public void PredictedSectionSource_RoundTripsThroughBothSidecars()
        {
            Recording rec = MakeRecordedBooster();
            rec.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            Assert.True(RecordingFinalizationCacheApplier.TryApply(rec, DescentCache(),
                new RecordingFinalizationCacheApplyOptions { ConsumerPath = "test", AllowStale = true },
                out _));

            var node = new ConfigNode("TRAJ");
            TrajectoryTextSidecarCodec.SerializeTrajectoryInto(node, rec);
            var fromText = new Recording { RecordingId = rec.RecordingId };
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(node, fromText);
            Assert.Equal(TrackSectionSource.Predicted, fromText.TrackSections[1].source);
            Assert.Equal(rec.Points.Count, fromText.Points.Count);

            string tempPath = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "parsek-chute-descent-" + Guid.NewGuid().ToString("N") + ".prec");
            try
            {
                TrajectorySidecarBinary.Write(tempPath, rec, sidecarEpoch: 1);
                Assert.True(TrajectorySidecarBinary.TryProbe(tempPath, out TrajectorySidecarProbe probe));
                var fromBinary = new Recording();
                TrajectorySidecarBinary.Read(tempPath, fromBinary, probe);
                Assert.Equal(TrackSectionSource.Predicted, fromBinary.TrackSections[1].source);
                Assert.Equal(rec.Points.Count, fromBinary.Points.Count);
                Assert.True(RecordingFinalizationCacheApplier.TryGetLastAuthoredUT(fromBinary, out double last));
                Assert.Equal(1000.0, last, 6);
            }
            finally
            {
                if (System.IO.File.Exists(tempPath))
                {
                    try { System.IO.File.Delete(tempPath); } catch { }
                }
            }
        }

        private sealed class FakeFlyingView : IRecordingFinalizationVesselView
        {
            public uint PersistentId => BoosterPid;
            public Vessel.Situations Situation => Vessel.Situations.FLYING;
            public string BodyName => "Kerbin";
            public bool IsInAtmosphere => true;
            public bool IsBelowDeletionAltitude => true;
            public bool IsPacked => true;
            public bool IsLoaded => true;
            public double Latitude => -0.1;
            public double Longitude => -74.5;
            public double Altitude => 770.0;
            public double HeightFromTerrain => 700.0;
            public double GroundAltitude => 70.0;
            public bool IsEva => false;
            public Quaternion SurfaceRelativeRotation => Quaternion.identity;
            public Vessel RawVessel => null;

            public bool TryGetOrbit(out RecordingFinalizationOrbitView orbit)
            {
                orbit = new RecordingFinalizationOrbitView
                {
                    ReferenceBodyName = "Kerbin",
                    ReferenceBodyHasAtmosphere = true,
                    ReferenceBodyAtmosphereDepth = 70000.0,
                    ReferenceBodyPeriapsisFloorAltitude = OrbitClearanceTestValues.KerbinDeletionAltitude,
                    Eccentricity = 0.99,
                    SemiMajorAxis = 301000.0,
                    PeriapsisAltitude = -598000.0,
                };
                return true;
            }
        }
    }
}
