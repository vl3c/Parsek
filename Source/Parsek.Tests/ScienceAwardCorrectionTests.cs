using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A mod's correction of the science stock is paying (DMagic Orbital Science's asteroid
    /// science, <c>DMRecoveryWatcher</c>: <c>AddScience(own - paid, ScienceTransmission)</c>
    /// from inside <c>OnScienceRecieved</c>) is filed as a row bound to the award: it belongs
    /// to the award's flight, scales with what the career counts of the award, and never
    /// disturbs the award's own capture. Both signs and both listener orders.
    /// </summary>
    [Collection("Sequential")]
    public class ScienceAwardCorrectionTests : IDisposable
    {
        private const string Subject = "asteroidSample@KerbinSrfLanded";
        private const string Craft = "Rock Hopper";
        private const string Guid1 = "f77e42072e3d4c59b04581daba628b55";
        private const uint Pid = 2905720181u;
        private const double RecoveryUt = 353.94;

        private readonly List<string> logLines = new List<string>();

        public ScienceAwardCorrectionTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;
            ResetAll();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateRecorder.TagResolverForTesting = () => "";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => false;
            GameStateRecorder.HasActiveUncommittedTreeProviderForTesting = () => false;
        }

        public void Dispose()
        {
            ResetAll();
            KspStatePatcher.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetAll()
        {
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(null, null, null);
            ConversionCauseScope.ResetForTesting();
            RecoveryDispatchScope.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            LedgerOrchestrator.ResetForTesting();
        }

        // ------------------------------------------------------------------
        // Stock's recovery, with the mod's handler before or after Parsek's
        // ------------------------------------------------------------------

        private static string CommitFlight(string suffix)
        {
            var root = new Recording
            {
                RecordingId = "root_" + suffix, TreeId = "tree_" + suffix, VesselName = Craft,
                VesselPersistentId = Pid, RecordedVesselGuid = Guid1,
                TerminalStateValue = TerminalState.Recovered,
            };
            root.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin" });
            root.Points.Add(new TrajectoryPoint { ut = 353.8, bodyName = "Kerbin" });
            var tree = new RecordingTree
            {
                Id = root.TreeId, TreeName = Craft, RootRecordingId = root.RecordingId,
                ActiveRecordingId = root.RecordingId,
            };
            tree.AddOrReplaceRecording(root);
            tree.RebuildBackgroundMap();
            RecordingStore.AddCommittedInternal(root);
            RecordingStore.AddCommittedTreeForTesting(tree);
            return root.RecordingId;
        }

        private static void Correct(double amount, double strategyDelta = 0.0)
        {
            int token = ConversionCauseScope.OpenScienceCorrection(Subject, "ScienceTransmission");
            GameStateRecorder.CaptureConversionLegs(new StrategyConversionQuery
            {
                InputScience = amount, DeltaScience = strategyDelta, Reason = "ScienceTransmission",
            }, RecoveryUt);
            ConversionCauseScope.Close(token);
        }

        private static void Recover(GameStateRecorder recorder, bool modFirst, double correction)
        {
            RecoveryDispatchScope.Open(RecoveredVesselIdentity.FromRawName(Craft, Guid1, Pid), Pid, "test");
            int award = ConversionCauseScope.Open(GameActionType.ScienceEarning, Subject,
                "ScienceTransmission", "VesselRecovery");
            recorder.SetLatestScienceChangeCaptureForTesting(new GameStateRecorder.RecentScienceChangeCapture
            {
                Ut = RecoveryUt, ReasonKey = "VesselRecovery", Delta = 40f, RecordingId = "", Valid = true,
            });
            if (modFirst) Correct(correction);
            recorder.CaptureScienceSubject(40f, Subject, 40f, 200f, 1f, RecoveryUt, Craft, Guid1, Pid);
            if (!modFirst) Correct(correction);
            ConversionCauseScope.Close(award);
            RecoveryDispatchScope.Close("test");
        }

        private static void Seed(float science)
        {
            Ledger.AddAction(new GameAction
            {
                ActionId = "seed", UT = 0, Type = GameActionType.ScienceInitial, InitialScience = science,
            });
        }

        private static GameAction CorrectionRow() => Ledger.Actions.Single(a => a.AwardCorrection);

        private static GameAction Earning() => Ledger.Actions.Single(a => a.Type == GameActionType.ScienceEarning);

        private static double WalkScience(IEnumerable<GameAction> rows, double? now = null)
        {
            var modules = new RecalculationModuleSet();
            var science = new ScienceModule();
            modules.Register(science, RecalculationModuleSet.ModuleTier.FirstTier);
            if (now.HasValue) RecalculationEngine.Recalculate(modules, rows.ToList(), now.Value);
            else RecalculationEngine.Recalculate(modules, rows.ToList());
            return science.GetRunningScience();
        }

        // catches: the correction filed with no flight, no cause, or twice.
        [Theory]
        [InlineData(true, -25.0)]
        [InlineData(false, -25.0)]
        [InlineData(true, 10.0)]
        [InlineData(false, 10.0)]
        public void ACorrection_IsFiledOnTheAwardsFlight_AndCountsWithIt(bool modFirst, double correction)
        {
            string flight = CommitFlight("a");
            Seed(100);
            Recover(new GameStateRecorder(), modFirst, correction);

            GameAction row = CorrectionRow();
            Assert.Equal(correction < 0 ? GameActionType.StrategyScienceDebit : GameActionType.StrategyScienceCredit, row.Type);
            Assert.Equal("ScienceEarning|Science|" + Subject, row.ConversionCause);
            GameAction earning = Earning();
            Assert.Equal(ScienceMethod.Recovered, earning.Method);
            Assert.Equal(flight, earning.RecordingId);
            Assert.Equal(flight, row.RecordingId);
            Assert.Equal(140.0 + correction, WalkScience(Ledger.Actions), 4);
            Assert.DoesNotContain(Ledger.Actions, a => a.Type == GameActionType.StockPoolAdjustment);
            Assert.Contains(logLines, l => l.Contains("award correction by a mod"));

            // A Re-Fly that retires the flight retires both, and nothing is left behind.
            Assert.True(TombstoneEligibility.IsSupersedeTombstoneEligible(row));
            Assert.Equal(100.0, WalkScience(Ledger.Actions.Where(a => a.RecordingId != flight)), 4);
        }

        // catches: the correction kept in full when the same science was already earned.
        [Theory]
        [InlineData(-25.0, 40f)]    // earned in full earlier: the later award and its correction count nothing
        [InlineData(-25.0, 20f)]    // half of it left: half of the correction
        [InlineData(10.0, 40f)]
        [InlineData(10.0, 20f)]
        public void AnAwardTheCapCuts_CutsItsCorrection(double correction, float earned)
        {
            CommitFlight("b");
            Recover(new GameStateRecorder(), true, correction);
            GameAction later = Earning();
            later.SubjectMaxValue = 40f;
            double share = (40.0 - earned) / 40.0;
            var rows = new List<GameAction>
            {
                new GameAction { ActionId = "seed", UT = 0, Type = GameActionType.ScienceInitial },
                // An earlier flight after a rewind, with its own correction.
                new GameAction
                {
                    ActionId = "early", UT = 200, CaptureSequence = 900, Type = GameActionType.ScienceEarning,
                    SubjectId = Subject, ScienceAwarded = earned, SubjectMaxValue = 40f,
                },
                new GameAction
                {
                    ActionId = "earlyFix", UT = 200, CaptureSequence = 901, AwardCorrection = true,
                    Type = correction < 0 ? GameActionType.StrategyScienceDebit : GameActionType.StrategyScienceCredit,
                    ConversionSource = StrategyConversionSource.Converter,
                    Cost = correction < 0 ? (float)(-correction * earned / 40.0) : 0f,
                    ScienceAwarded = correction > 0 ? (float)(correction * earned / 40.0) : 0f,
                    ConversionCause = "ScienceEarning|Science|" + Subject,
                },
            };
            rows.AddRange(Ledger.Actions);

            double total = WalkScience(rows);
            Assert.Equal(share, CorrectionRow().ConversionShare, 4);
            Assert.Equal(40.0 + correction, total, 4);
        }

        // catches: the correction's own change replacing or clearing the award's capture, which
        // filed the award as a transmission with no flight.
        [Fact]
        public void TheCorrectionsOwnChange_IsNoEvent_AndOnlyInsideTheScope()
        {
            Assert.False(GameStateRecorder.IsAwardCorrectionChange("ScienceTransmission", -25));
            int outer = ConversionCauseScope.Open(GameActionType.ScienceEarning, Subject, "ScienceTransmission");
            Assert.False(GameStateRecorder.IsAwardCorrectionChange("ScienceTransmission", 40));
            int token = ConversionCauseScope.OpenScienceCorrection(Subject, "ScienceTransmission");
            Assert.True(GameStateRecorder.IsAwardCorrectionChange("ScienceTransmission", -25));
            Assert.False(GameStateRecorder.IsAwardCorrectionChange("StrategyInput", -25));
            ConversionCauseScope.Close(token);
            token = ConversionCauseScope.OpenScienceCorrection(null, "ScienceTransmission");
            Assert.False(GameStateRecorder.IsAwardCorrectionChange("ScienceTransmission", -25));
            ConversionCauseScope.Close(token);
            ConversionCauseScope.Close(outer);

            string source = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.GetFullPath(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                    "Source", "Parsek", "GameActions", "GameStateRecorder.cs"))));
            int handler = source.IndexOf("void OnScienceChanged(", StringComparison.Ordinal);
            int check = source.IndexOf("if (IsAwardCorrectionChange(reasonKey, delta)) return;", handler, StringComparison.Ordinal);
            int capture = source.IndexOf("latestScienceChangeCapture = NextScienceChangeCapture(", handler, StringComparison.Ordinal);
            Assert.True(handler >= 0 && check > handler && capture > check);
        }

        // catches: a strategy's share of the correction lost with its event.
        [Fact]
        public void AStrategyThatChangesTheCorrection_IsInItsOneRow()
        {
            Correct(-20.0, strategyDelta: 2.0);
            Assert.Equal(18f, CorrectionRow().Cost);
            Assert.Single(Ledger.Actions, ConversionLegBinding.IsStrategyConversionRow);
        }

        // catches: a reconcile grossing the award's event up by a correction that is in no event.
        [Theory]
        [InlineData(-25.0)]
        [InlineData(10.0)]
        public void Reconciles_LeaveTheCorrectionOut(double correction)
        {
            CommitFlight("c");
            Seed(100);
            Recover(new GameStateRecorder(), true, correction);
            GameAction row = CorrectionRow();
            var events = new List<GameStateEvent>
            {
                new GameStateEvent
                {
                    ut = RecoveryUt, eventType = GameStateEventType.ScienceChanged, key = "VesselRecovery",
                    valueBefore = 100, valueAfter = 140, recordingId = "",
                },
            };

            Assert.Equal(0.0, LedgerOrchestrator.ComputePendingRecentKscScienceCredit(
                events, Ledger.Actions.ToList(), RecoveryUt), 4);
            Assert.False(PostWalkActionReconciler.TryClassifyConverterLeg(
                row, GameStateEventType.ScienceChanged, out bool _, out double _));

            WalkScience(Ledger.Actions);
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(true, true, true);
            logLines.Clear();
            PostWalkActionReconciler.ReconcilePostWalk(events, Ledger.Actions.ToList(), null);
            Assert.DoesNotContain(logLines, l => l.Contains("][WARN]") || l.Contains("][ERROR]"));
        }

        [Fact]
        public void TheRow_RoundTrips_AndTheTimelineNamesIt()
        {
            Correct(-25.0);
            GameAction row = CorrectionRow();
            var root = new ConfigNode("R");
            row.SerializeInto(root);
            Assert.True(GameAction.DeserializeFrom(root.GetNodes()[0]).AwardCorrection);
            Assert.Equal("Mod's science correction -25 sci", GameActionDisplay.GetDescription(row, null));

            row.AwardCorrection = false;
            var plain = new ConfigNode("R");
            row.SerializeInto(plain);
            Assert.Null(plain.GetNodes()[0].GetValue(GameAction.AwardCorrectionKey));
            Assert.Equal("Strategy exchange -25 sci", GameActionDisplay.GetDescription(row, null));
        }

        // ------------------------------------------------------------------
        // The hook
        // ------------------------------------------------------------------

#pragma warning disable IDE0051, IDE0060
        private class WatcherShape
        {
            private void RecoveryWatcher(float sci, ScienceSubject sub, ProtoVessel pv, bool reverse) { }
        }

        private class OtherShape
        {
            private void RecoveryWatcher(float sci, ScienceSubject sub) { }
        }
#pragma warning restore IDE0051, IDE0060

        [Fact]
        public void TheHook_ResolvesTheModsHandler_AndOnlyThatShape()
        {
            Assert.NotNull(DMagicScienceCorrectionPatch.ResolveHandler(typeof(WatcherShape)));
            Assert.Null(DMagicScienceCorrectionPatch.ResolveHandler(typeof(OtherShape)));
            Assert.Null(DMagicScienceCorrectionPatch.ResolveHandler(null));

            // The mod is not loaded here: Harmony must skip the class.
            MethodInfo prepare = typeof(DMagicScienceCorrectionPatch).GetMethod(
                "Prepare", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.False((bool)prepare.Invoke(null, null));
            Assert.Contains(logLines, l => l.Contains("DMagic Orbital Science not loaded"));
        }

        [Fact]
        public void TheHook_NamesTheSubject_AndClosesItsScope_AlsoOnAThrow()
        {
            var subject = (ScienceSubject)System.Runtime.Serialization.FormatterServices
                .GetUninitializedObject(typeof(ScienceSubject));
            subject.id = Subject;
            DMagicScienceCorrectionPatch.Prefix(subject, out int token);
            Assert.True(ConversionCauseScope.IsCorrection("ScienceTransmission"));
            var thrown = new InvalidOperationException("the mod threw");
            Assert.Same(thrown, DMagicScienceCorrectionPatch.Finalizer(thrown, token));
            Assert.Equal(0, ConversionCauseScope.Depth);
        }
    }
}
