using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A kerbal the Alt+F12 debug menu makes (Gameplay > Kerbals > Create) is filed as a free,
    /// live-only KerbalHire row carrying his stats: a rewind to before the creation drops it,
    /// unless a committed recording flew him, in which case the row stays and the reached row
    /// or the end spawn makes him again as made.
    /// </summary>
    [Collection("Sequential")]
    public class CheatKerbalCreationTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public CheatKerbalCreationTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            GameStateStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = () => false;
            GameStateStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            StockPoolReference.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
        }

        public void Dispose()
        {
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            KspStatePatcher.AllowNegativeCurrencyProviderForTesting = null;
            GameStateStore.ResetForTesting();
            StockPoolReference.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static GameAction Made(string name = "Bobbles Kerman", double ut = 150) =>
            CheatKerbalCreation.BuildRow(name, "Engineer", "Female", 3, 0.25f, 0.75f, true, false, ut);

        // ---------------------------------------------------------------- the capture decision

        [Theory]
        [InlineData("Bob", false, ProtoCrewMember.KerbalType.Crew, "Capture")]
        [InlineData("", false, ProtoCrewMember.KerbalType.Crew, "NoName")]
        [InlineData(null, false, ProtoCrewMember.KerbalType.Crew, "NoName")]
        [InlineData("Bob", true, ProtoCrewMember.KerbalType.Crew, "ExistedBefore")]
        [InlineData("Bob", false, ProtoCrewMember.KerbalType.Applicant, "NotCrew")]
        public void DecideCapture_FilesOnlyANewCrewMember(
            string name, bool existedBefore, ProtoCrewMember.KerbalType typeAfter, string expected)
        {
            Assert.Equal(expected, CheatKerbalCreation.DecideCapture(name, existedBefore, typeAfter).ToString());
        }

        [Fact]
        public void DecideCapture_NotAdded_WhenTheRosterHasNoSuchKerbalAfterThePress()
        {
            Assert.Equal(CheatKerbalCreation.CaptureDecision.NotAdded,
                CheatKerbalCreation.DecideCapture("Bob", false, null));
        }

        // ---------------------------------------------------------------- the row

        [Fact]
        public void BuildRow_IsAFreeLiveOnlyHire_CarryingTheMadeStats()
        {
            GameAction row = Made();

            Assert.Equal(GameActionType.KerbalHire, row.Type);
            Assert.Equal(150, row.UT);
            Assert.Equal("Bobbles Kerman", row.KerbalName);
            Assert.Equal("Engineer", row.KerbalRole);
            Assert.Equal(0f, row.HireCost);
            Assert.Equal("Cheating", row.IncomeReason);
            Assert.True(row.IsLiveOnlyIncome);
            Assert.True(row.CarriesCreatedKerbalStats);
            Assert.Equal("Female", row.KerbalGender);
            Assert.Equal(3, row.KerbalLevel);
            Assert.Equal(0.25f, row.Courage);
            Assert.Equal(0.75f, row.Stupidity);
            Assert.True(row.KerbalVeteran);
            Assert.False(row.KerbalBadass);
            Assert.Null(row.RecordingId);
            Assert.Equal("Male", CheatKerbalCreation.BuildRow("x", "Pilot", null, 0, 0, 0, false, false, 1).KerbalGender);
        }

        [Fact]
        public void MadeStats_RoundTrip_AndAnOrdinaryHireWritesNoNewKey()
        {
            var parent = new ConfigNode("LEDGER");
            Made().SerializeInto(parent);
            GameAction read = GameAction.DeserializeFrom(parent.GetNode("GAME_ACTION"));

            Assert.Equal("Cheating", read.IncomeReason);
            Assert.Equal("Female", read.KerbalGender);
            Assert.Equal(3, read.KerbalLevel);
            Assert.Equal(0.25f, read.Courage);
            Assert.Equal(0.75f, read.Stupidity);
            Assert.True(read.KerbalVeteran);
            Assert.False(read.KerbalBadass);

            var plainParent = new ConfigNode("LEDGER");
            new GameAction { Type = GameActionType.KerbalHire, UT = 5, KerbalName = "Jeb", KerbalRole = "Pilot", HireCost = 1000 }
                .SerializeInto(plainParent);
            ConfigNode plain = plainParent.GetNode("GAME_ACTION");
            foreach (string key in new[] { "kerbalGender", "kerbalLevel", "courage", "stupidity", "kerbalVeteran", "kerbalBadass", "incomeReason" })
                Assert.Null(plain.GetValue(key));
            Assert.False(GameAction.DeserializeFrom(plain).CarriesCreatedKerbalStats);
        }

        [Fact]
        public void Display_NamesTheCheatHire()
        {
            Assert.Equal("Hire (Cheating): Bobbles Kerman", GameActionDisplay.GetDescription(Made(), Game.Modes.CAREER));
            Assert.Equal("kerbal=Bobbles Kerman", LiveOnlyIncome.FormatAmount(Made()));
        }

        // ---------------------------------------------------------------- lookups

        [Fact]
        public void FindCreationRow_IsTheLatestMadeRowForThatName()
        {
            var early = Made(ut: 100);
            var late = Made(ut: 200);
            var plainHire = new GameAction { Type = GameActionType.KerbalHire, UT = 300, KerbalName = "Bobbles Kerman", HireCost = 1 };
            var other = Made("Someone Else", 400);
            var actions = new List<GameAction> { early, plainHire, late, other, null };

            Assert.Same(late, CheatKerbalCreation.FindCreationRow(actions, "Bobbles Kerman"));
            Assert.Same(other, CheatKerbalCreation.FindCreationRow(actions, "Someone Else"));
            Assert.Null(CheatKerbalCreation.FindCreationRow(actions, "Jebediah Kerman"));
            Assert.Null(CheatKerbalCreation.FindCreationRow(null, "Bobbles Kerman"));
            Assert.Null(CheatKerbalCreation.FindCreationRow(actions, ""));
        }

        // ---------------------------------------------------------------- the time-travel drop

        [Fact]
        public void ShouldDrop_KeepsAMadeKerbalsRow_OnlyWhenACommittedFlightFlewHim()
        {
            GameAction made = Made(ut: 150);
            var income = new GameAction { Type = GameActionType.FundsEarning, UT = 150, IncomeReason = "Cheating", KerbalName = "Bobbles Kerman" };
            Func<string, bool> flown = name => name == "Bobbles Kerman";

            Assert.True(LiveOnlyIncome.ShouldDrop(made, 100));
            Assert.True(LiveOnlyIncome.ShouldDrop(made, 100, name => false));
            Assert.False(LiveOnlyIncome.ShouldDrop(made, 100, flown));
            Assert.False(LiveOnlyIncome.ShouldDrop(made, 200, null));
            Assert.True(LiveOnlyIncome.ShouldDrop(income, 100, flown));
        }

        [Fact]
        public void TimeTravelLoad_DropsTheMadeKerbal_UnlessACommittedRecordingFlewHim()
        {
            LedgerOrchestrator.OnLiveOnlyIncome(150, new List<GameAction> { Made("Lone Kerman", 150) }, "Cheating");
            LedgerOrchestrator.OnLiveOnlyIncome(160, new List<GameAction> { Made("Flown Kerman", 160) }, "Cheating");
            Assert.Contains(logLines, l => l.Contains("[INFO][LiveOnlyIncome]") && l.Contains("Live-only income filed")
                && l.Contains("type=KerbalHire kerbal=Lone Kerman") && l.Contains("reason=Cheating"));

            RecordingStore.AddRecordingWithTreeForTesting(new Recording { RecordingId = "rec-flown", VesselName = "Flier" });
            Ledger.AddAction(new GameAction
            {
                UT = 170, Type = GameActionType.KerbalAssignment, RecordingId = "rec-flown",
                KerbalName = "Flown Kerman", KerbalRole = "Engineer", StartUT = 170, EndUT = 200
            });
            EffectiveState.ResetCachesForTesting();
            LedgerOrchestrator.RecalculateAndPatch();
            Assert.True(LedgerOrchestrator.Kerbals.IsKerbalInAnyRecording("Flown Kerman"));
            logLines.Clear();

            Assert.Equal(1, LiveOnlyIncome.DropAfterTimeTravelLoad(LoadKind.PlainRewind, 100));

            Assert.DoesNotContain(Ledger.Actions, a => a.KerbalName == "Lone Kerman");
            GameAction kept = Ledger.Actions.Single(a => a.Type == GameActionType.KerbalHire);
            Assert.Equal("Flown Kerman", kept.KerbalName);
            Assert.True(kept.CarriesCreatedKerbalStats);
            Assert.Contains(logLines, l => l.Contains("[INFO][LiveOnlyIncome]")
                && l.Contains("Kept live-only KerbalHire for 'Flown Kerman'") && l.Contains("a committed recording flew him"));
            Assert.Contains(logLines, l => l.Contains("[INFO][LiveOnlyIncome]") && l.Contains("kind=PlainRewind")
                && l.Contains("dropped 1 live-only income row(s)") && l.Contains("keptMadeKerbals=1"));
        }

        // ---------------------------------------------------------------- the reached row

        [Fact]
        public void ReachedHire_MakesAMissingMadeKerbalAgain_AndWarnsOnlyForAnUnknownMissingOne()
        {
            var made = new List<string>();
            int count = KerbalsModule.PromoteReachedCommittedHires(
                new[] { "Made Kerman", "Unknown Kerman", "Broken Kerman", "Applicant Kerman" },
                name => name == "Applicant Kerman" ? ProtoCrewMember.KerbalType.Applicant : (ProtoCrewMember.KerbalType?)null,
                name => true,
                name =>
                {
                    if (name == "Made Kerman") { made.Add(name); return true; }
                    if (name == "Broken Kerman") return false;
                    return null;
                });

            Assert.Equal(2, count);
            Assert.Equal(new[] { "Made Kerman" }, made.ToArray());
            Assert.Contains(logLines, l => l.Contains("[INFO][KerbalsModule]")
                && l.Contains("'Made Kerman' was made by the debug menu") && l.Contains("made again as made"));
            Assert.Contains(logLines, l => l.Contains("[WARN][KerbalsModule]")
                && l.Contains("'Unknown Kerman' is not on the roster; nothing to hire"));
            Assert.Contains(logLines, l => l.Contains("[WARN][KerbalsModule]")
                && l.Contains("making debug-menu kerbal 'Broken Kerman' again failed"));
            Assert.Contains(logLines, l => l.Contains("PromoteReachedCommittedHires: rows=4 promoted=1")
                && l.Contains("missing=1 failed=1 made=1"));
        }

        [Fact]
        public void ReachedHire_WithNoMaker_KeepsTheOldMissingWarn()
        {
            int count = KerbalsModule.PromoteReachedCommittedHires(
                new[] { "Gone Kerman" }, name => null, name => true);

            Assert.Equal(0, count);
            Assert.Contains(logLines, l => l.Contains("[WARN][KerbalsModule]") && l.Contains("'Gone Kerman' is not on the roster"));
        }

        [Fact]
        public void ReachedHire_ApplicantUnderAMadeKerbalsName_IsGivenTheMadeStats()
        {
            // Stock's applicant pool draws from the same name generator as the Create screen
            // and avoids only names on the roster now, so after a load dropped the made kerbal
            // an applicant can carry his name; the reached row must still bring him as made.
            var restored = new List<string>();
            int count = KerbalsModule.PromoteReachedCommittedHires(
                new[] { "Clash Kerman", "Plain Kerman", "Crew Kerman", "Stuck Kerman", "Bad Kerman" },
                name => name == "Crew Kerman" ? ProtoCrewMember.KerbalType.Crew : ProtoCrewMember.KerbalType.Applicant,
                name => name != "Stuck Kerman",
                null,
                name =>
                {
                    restored.Add(name);
                    if (name == "Clash Kerman") return true;
                    if (name == "Bad Kerman") return false;
                    return null;
                });

            Assert.Equal(3, count);
            // Asked only after a successful promote: never for a non-applicant or a failed promote.
            Assert.Equal(new[] { "Clash Kerman", "Plain Kerman", "Bad Kerman" }, restored.ToArray());
            Assert.Contains(logLines, l => l.Contains("[INFO][KerbalsModule]") && l.Contains("'Clash Kerman' was a stock applicant")
                && l.Contains("given the stats he was made with"));
            Assert.DoesNotContain(logLines, l => l.Contains("'Plain Kerman' was a stock applicant"));
            Assert.Contains(logLines, l => l.Contains("[WARN][KerbalsModule]")
                && l.Contains("giving 'Bad Kerman' the stats the debug menu made him with failed"));
            Assert.Contains(logLines, l => l.Contains("PromoteReachedCommittedHires: rows=5 promoted=3")
                && l.Contains("madeStatsRestored=1"));
        }

        [Fact]
        public void ReachedHire_LiveWrapper_GivesAPromotedApplicantTheCreationRowsStats()
        {
            string src = FarWatchSource.Strip(FarWatchSource.Read("Crew", "KerbalsModule.Roster.cs"));
            string wrapper = FarWatchSource.Body(src, "KerbalRoster roster, IList<string> kerbalNames");
            int applyCount = 0, at = 0;
            while ((at = wrapper.IndexOf("CheatKerbalCreation.ApplyStats(pcm, creation)", at, StringComparison.Ordinal)) >= 0)
            {
                applyCount++;
                at++;
            }
            // Once for the kerbal made again, once for the applicant promoted under his name.
            Assert.Equal(2, applyCount);
            Assert.Contains("CarriesCreatedKerbalStats", wrapper);
        }

        // ---------------------------------------------------------------- the patch

        [Fact]
        public void Target_ScreenKerbalCreateSubmit_ResolvesAndBinds()
        {
            var method = KerbalCreateCapturePatch.ResolveTargetMethodForTesting() as MethodInfo;
            Assert.NotNull(method);
            Assert.Equal("OnSubmitClicked", method.Name);
            Assert.Empty(method.GetParameters());
            Assert.False(method.IsStatic);
            MissionControlStockUiTests.AssertPatchBinds(typeof(KerbalCreateCapturePatch), "Prefix", method);
            MissionControlStockUiTests.AssertPatchBinds(typeof(KerbalCreateCapturePatch), "Postfix", method);
            Assert.NotNull(typeof(KerbalCreateCapturePatch).GetField("CurrentNameField",
                BindingFlags.Static | BindingFlags.NonPublic).GetValue(null));
        }

        [Fact]
        public void Postfix_FilesNothing_WithoutAPrefixState()
        {
            var postfix = typeof(KerbalCreateCapturePatch).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
            postfix.Invoke(null, new object[] { null });
            Assert.Empty(Ledger.Actions);
        }
    }
}
