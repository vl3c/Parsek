using System;
using System.Collections.Generic;
using System.Globalization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo NOT-CHARGED-LINE-SWALLOWED-BY-SUPPRESSED-WALK: a keyed log helper called while
    /// <see cref="ParsekLog.SuppressLogging"/> is set (a <see cref="ParsekLog.SuppressScope"/>
    /// around a projection or probe walk) must leave its per-key state alone, so the next
    /// VISIBLE call for that key inside the interval still prints, with no
    /// <c>| suppressed=</c> count for the hidden call. A visible call followed by a visible
    /// call inside the interval stays throttled.
    /// </summary>
    [Collection("Sequential")]
    public class SuppressedCallClaimsNoLogSlotTests : IDisposable
    {
        private const double Year = 1000.0;
        private const string Node = "basicRocketry";
        private const string Pod = "mk1pod.v2";

        private readonly List<string> logLines = new List<string>();
        private readonly RecalculationModuleSet modules = new RecalculationModuleSet();
        private double now = 5000.0;
        private int factoryCalls;

        public SuppressedCallClaimsNoLogSlotTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ClockOverrideForTesting = () => now;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            logLines.Clear();
        }

        public void Dispose()
        {
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ================================================================
        // Every keyed helper
        // ================================================================

        public static IEnumerable<object[]> Helpers()
        {
            foreach (string h in new[]
            {
                "InfoRateLimited", "WarnRateLimited",
                "VerboseRateLimited", "VerboseRateLimitedFactory",
                "VerboseRateLimitedComposed", "VerboseRateLimitedComposedState",
                "VerboseOnChange", "VerboseOnChangeFactory", "VerboseOnChangeComposedState",
                "VerboseRateLimitedInterpolated", "VerboseRateLimitedInterpolatedKey",
                "VerboseOnChangeInterpolated", "VerboseOnChangeInterpolatedKeys",
                "TryClaimRateLimitSlot",
            })
                yield return new object[] { h };
        }

        // One call of the named helper under one key (and, for the on-change helpers, one
        // unchanged state key), its line carrying the given text. TryClaimRateLimitSlot is
        // driven the way its callers drive it: format and write only when it grants the slot.
        private void Call(string helper, string text)
        {
            const string sub = "UnitTest";
            const string key = "k";
            const string state = "s1";
            int one = 1;
            Func<string> factory = () => { factoryCalls++; return text; };
            switch (helper)
            {
                case "VerboseRateLimitedInterpolated":
                    ParsekLog.VerboseRateLimited(sub, key, $"{factory()}");
                    break;
                case "VerboseRateLimitedInterpolatedKey":
                    ParsekLog.VerboseRateLimited(sub, $"k{one}", $"{factory()}");
                    break;
                case "VerboseOnChangeInterpolated":
                    ParsekLog.VerboseOnChange(sub, key, state, $"{factory()}");
                    break;
                case "VerboseOnChangeInterpolatedKeys":
                    ParsekLog.VerboseOnChange(sub, $"k{one}", $"s{one}", $"{factory()}");
                    break;
                case "InfoRateLimited": ParsekLog.InfoRateLimited(sub, key, text); break;
                case "WarnRateLimited": ParsekLog.WarnRateLimited(sub, key, text); break;
                case "VerboseRateLimited": ParsekLog.VerboseRateLimited(sub, key, text); break;
                case "VerboseRateLimitedFactory": ParsekLog.VerboseRateLimited(sub, key, factory); break;
                case "VerboseRateLimitedComposed":
                    ParsekLog.VerboseRateLimitedComposed(sub, ParsekLog.ComposeKey(sub, key), factory);
                    break;
                case "VerboseRateLimitedComposedState":
                    ParsekLog.VerboseRateLimitedComposed(sub, ParsekLog.ComposeKey(sub, key), text,
                        t => { factoryCalls++; return t; });
                    break;
                case "VerboseOnChange": ParsekLog.VerboseOnChange(sub, key, state, text); break;
                case "VerboseOnChangeFactory": ParsekLog.VerboseOnChange(sub, key, state, factory); break;
                case "VerboseOnChangeComposedState":
                    ParsekLog.VerboseOnChangeComposed(sub, ParsekLog.ComposeKey(sub, key), state, text,
                        t => { factoryCalls++; return t; });
                    break;
                case "TryClaimRateLimitSlot":
                    if (ParsekLog.TryClaimRateLimitSlot("T|" + sub + "|" + key,
                            ParsekLog.DefaultRateLimitSeconds, out int suppressed))
                    {
                        factoryCalls++;
                        ParsekLog.Info(sub, suppressed > 0
                            ? text + " | suppressed=" + suppressed.ToString(CultureInfo.InvariantCulture)
                            : text);
                    }
                    break;
                default: throw new ArgumentException(helper);
            }
        }

        // catches: a hidden call claiming the slot (or storing the on-change key), so the
        // visible call a few ms later prints nothing or carries a suppressed= count.
        [Theory]
        [MemberData(nameof(Helpers))]
        public void ASuppressedCall_ThenAVisibleCallInsideTheInterval_PrintsTheVisibleLine(string helper)
        {
            using (ParsekLog.SuppressScope())
            {
                Call(helper, "hidden");
                now += 0.5;
                Call(helper, "hidden");
            }
            Assert.Empty(logLines);
            Assert.Equal(0, factoryCalls);
            Assert.Equal(0, ParsekLog.RateLimitKeyCount);
            Assert.Equal(0, ParsekLog.OnChangeKeyCount);

            now += 0.016;
            Call(helper, "visible");

            Assert.Single(logLines);
            Assert.Contains("[UnitTest] visible", logLines[0]);
            Assert.DoesNotContain("suppressed=", logLines[0]);
        }

        // catches: the fix dropping the ordinary throttle.
        [Theory]
        [MemberData(nameof(Helpers))]
        public void AVisibleCall_ThenAVisibleCallInsideTheInterval_IsStillThrottled(string helper)
        {
            Call(helper, "first");
            now += 0.5;
            Call(helper, "second");

            Assert.Single(logLines);
            Assert.Contains("[UnitTest] first", logLines[0]);
        }

        // catches: a hidden call between two visible ones counted into the next line's
        // suppressed= suffix (only the visible repeat inside the interval is counted).
        [Theory]
        [InlineData("InfoRateLimited")]
        [InlineData("WarnRateLimited")]
        [InlineData("VerboseRateLimited")]
        [InlineData("TryClaimRateLimitSlot")]
        public void AHiddenCallBetweenVisibleOnes_IsNotCountedInTheSuffix(string helper)
        {
            Call(helper, "first");
            now += 0.5;
            Call(helper, "repeat");
            using (ParsekLog.SuppressScope())
                Call(helper, "hidden");
            now += ParsekLog.DefaultRateLimitSeconds;
            Call(helper, "later");

            Assert.Equal(2, logLines.Count);
            Assert.EndsWith("later | suppressed=1", logLines[1]);
        }

        // catches: an on-change identity storing a hidden state, so the first visible call
        // carrying that state reads as unchanged.
        [Fact]
        public void VerboseOnChange_AHiddenStateChange_StillPrintsOnTheFirstVisibleCallWithIt()
        {
            ParsekLog.VerboseOnChange("UnitTest", "id", "A", "state A");
            using (ParsekLog.SuppressScope())
                ParsekLog.VerboseOnChange("UnitTest", "id", "B", "state B hidden");
            ParsekLog.VerboseOnChange("UnitTest", "id", "B", "state B");

            Assert.Equal(2, logLines.Count);
            Assert.EndsWith("[UnitTest] state B", logLines[1]);
        }

        // ================================================================
        // The flight shape through the real modules
        // ================================================================

        private void WalkTo(List<GameAction> actions, double? cutoff = null)
        {
            modules.Clear();
            modules.Register(new MilestonesModule(), RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(new ContractsModule(), RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(new ScienceModule(), RecalculationModuleSet.ModuleTier.FirstTier);
            modules.Register(new FundsModule(), RecalculationModuleSet.ModuleTier.SecondTier);
            modules.Register(new ReputationModule(), RecalculationModuleSet.ModuleTier.SecondTier);
            modules.Register(new FacilitiesModule(), RecalculationModuleSet.ModuleTier.Facilities);
            RecalculationEngine.Recalculate(modules, actions, cutoff);
        }

        // A committed purchase at year 4 (cseq 11) and the same item bought earlier, at
        // year 1, after a rewind (cseq 20): the year-4 row is owned and not charged.
        private static List<GameAction> OwnedPartLedger() => new List<GameAction>
        {
            new GameAction { UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 10000f },
            new GameAction { UT = 0, Type = GameActionType.ScienceInitial, InitialScience = 0f },
            new GameAction { UT = 0, Type = GameActionType.ReputationInitial, InitialReputation = 0f },
            new GameAction
            {
                UT = 4 * Year, CaptureSequence = 11, Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other, DedupKey = Pod, FundsSpent = 1600f
            },
            new GameAction
            {
                UT = 1 * Year, CaptureSequence = 20, Type = GameActionType.FundsSpending,
                FundsSpendingSource = FundsSpendingSource.Other, DedupKey = Pod, FundsSpent = 1600f
            },
        };

        private static List<GameAction> OwnedTechLedger() => new List<GameAction>
        {
            new GameAction { UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 0f },
            new GameAction { UT = 0, Type = GameActionType.ScienceInitial, InitialScience = 100f },
            new GameAction { UT = 0, Type = GameActionType.ReputationInitial, InitialReputation = 0f },
            new GameAction
            {
                UT = 4 * Year, CaptureSequence = 11, Type = GameActionType.ScienceSpending, NodeId = Node, Cost = 40f
            },
            new GameAction
            {
                UT = 1 * Year, CaptureSequence = 20, Type = GameActionType.ScienceSpending, NodeId = Node, Cost = 40f
            },
        };

        private const string PartNotCharged = "FundsSpending not charged: part '" + Pod + "' is already owned at ut=";
        private const string TechNotCharged = "Spending not charged: tech '" + Node + "' is already researched at ut=";

        // catches: the RW-23 / L11 shape: a log-suppressed walk reaches the owned row a few
        // ms before the visible walk, and the visible walk's not-charged line is swallowed.
        [Fact]
        public void Part_ASuppressedWalk_ThenTheVisibleWalkInsideTheInterval_PrintsTheNotChargedLine()
        {
            var ledger = OwnedPartLedger();
            using (ParsekLog.SuppressScope())
                WalkTo(ledger);
            Assert.DoesNotContain(logLines, l => l.Contains(PartNotCharged));

            now += 0.016;
            WalkTo(ledger);

            Assert.Single(logLines, l => l.Contains("[INFO][Funds]") && l.Contains(PartNotCharged));
            Assert.DoesNotContain(logLines, l => l.Contains(PartNotCharged) && l.Contains("suppressed="));
        }

        // catches: the SH-1 shape for research.
        [Fact]
        public void Tech_ASuppressedWalk_ThenTheVisibleWalkInsideTheInterval_PrintsTheNotChargedLine()
        {
            var ledger = OwnedTechLedger();
            using (ParsekLog.SuppressScope())
                WalkTo(ledger);
            Assert.DoesNotContain(logLines, l => l.Contains(TechNotCharged));

            now += 0.016;
            WalkTo(ledger);

            Assert.Single(logLines, l => l.Contains("[INFO][ScienceModule]") && l.Contains(TechNotCharged));
        }

        // catches: the clock-crossing walk itself: a cutoff walk runs its full-timeline
        // projection under SuppressScope first, which reaches the owned row before the visible
        // walk does, inside one Recalculate.
        [Fact]
        public void ACutoffWalkPastTheOwnedRow_PrintsTheNotChargedLine_ThoughItsProjectionRanFirst()
        {
            WalkTo(OwnedPartLedger(), 4 * Year + 1);
            Assert.Single(logLines, l => l.Contains("[INFO][Funds]") && l.Contains(PartNotCharged));

            logLines.Clear();
            ParsekLog.ResetRateLimitsForTesting();
            WalkTo(OwnedTechLedger(), 4 * Year + 1);
            Assert.Single(logLines, l => l.Contains("[INFO][ScienceModule]") && l.Contains(TechNotCharged));
        }

        // catches: the fix letting a second visible walk inside the interval print again.
        [Fact]
        public void TwoVisibleWalksInsideTheInterval_PrintTheNotChargedLineOnce()
        {
            var ledger = OwnedPartLedger();
            WalkTo(ledger);
            now += 0.5;
            WalkTo(ledger);

            Assert.Single(logLines, l => l.Contains(PartNotCharged));
        }
    }
}
