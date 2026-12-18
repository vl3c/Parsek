using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Timeline's start rows (owner ruling B, 2026-12-18): on a career Parsek joined
    /// mid-way the seed rows show at the install moment as "When Parsek started: ...", ahead
    /// of the contracts adopted at that moment; a new career keeps today's
    /// "Starting funds" rows at Y1 D1. The seed rows keep ledger UT 0 either way.
    /// </summary>
    [Collection("Sequential")]
    public class TimelineParsekStartRowTests : IDisposable
    {
        private const double InstallUT = 5_000_000.0;
        private readonly List<string> logLines = new List<string>();

        public TimelineParsekStartRowTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            ParsekTimeFormat.ResetForTesting();
        }

        private static List<GameAction> Seeds(double parsekStartUT)
        {
            return new List<GameAction>
            {
                new GameAction
                {
                    UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 1_523_456f,
                    ParsekStartUT = parsekStartUT, Effective = true
                },
                new GameAction
                {
                    UT = 0, Type = GameActionType.ScienceInitial, InitialScience = 812.5f,
                    ParsekStartUT = parsekStartUT, Effective = true
                },
                new GameAction
                {
                    UT = 0, Type = GameActionType.ReputationInitial, InitialReputation = 245.7f,
                    ParsekStartUT = parsekStartUT, Effective = true
                },
            };
        }

        private static List<TimelineEntry> Build(List<GameAction> actions)
        {
            return TimelineBuilder.Build(
                new List<Recording>(), actions, new List<Milestone>(), _ => true, Game.Modes.CAREER);
        }

        [Fact]
        public void MidCareerInstall_SeedRowsShowAtTheInstallMoment_WithTheStartWording()
        {
            var actions = Seeds(InstallUT);

            var result = Build(actions);

            Assert.Equal(3, result.Count);
            Assert.All(result, e => Assert.Equal(InstallUT, e.UT));
            Assert.Contains(result, e => e.Type == TimelineEntryType.FundsInitial
                && e.DisplayText == "When Parsek started: 1.52m funds");
            Assert.Contains(result, e => e.Type == TimelineEntryType.ScienceInitial
                && e.DisplayText == "When Parsek started: 812 science");
            Assert.Contains(result, e => e.Type == TimelineEntryType.ReputationInitial
                && e.DisplayText == "When Parsek started: 245 reputation");
            // Display only: the ledger rows stay at UT 0.
            Assert.All(actions, a => Assert.Equal(0.0, a.UT));
            Assert.Contains(logLines, l => l.Contains("[Timeline]")
                && l.Contains("Showed 3 seed row(s) at the Parsek start ut=5000000"));
        }

        [Fact]
        public void MidCareerInstall_StartRowsSortBeforeTheContractsAdoptedAtThatMoment()
        {
            var actions = new List<GameAction>
            {
                new GameAction
                {
                    UT = InstallUT, Type = GameActionType.ContractAccept, ContractId = "c-1",
                    ContractTitle = "Rescue Bill", Effective = true
                },
                new GameAction
                {
                    UT = InstallUT + 3600.0, Type = GameActionType.FundsSpending, FundsSpent = 500f,
                    Effective = true
                },
            };
            actions.AddRange(Seeds(InstallUT));

            var result = Build(actions);
            TimelineBuilder.SortEntries(result);

            var atInstall = result.Where(e => e.UT == InstallUT).ToList();
            Assert.Equal(4, atInstall.Count);
            int lastStart = atInstall.FindLastIndex(e => e.DisplayText.StartsWith("When Parsek started:", StringComparison.Ordinal));
            int accept = atInstall.FindIndex(e => e.Type == TimelineEntryType.ContractAccept);
            Assert.Equal(2, lastStart);
            Assert.Equal(3, accept);
        }

        [Theory]
        [InlineData(double.NaN)] // no stamp: a seed from before the stamp existed
        [InlineData(0.0)]        // a new career seeded at its start
        [InlineData(21599.0)]    // within the first day
        public void NewCareerOrUnstamped_SeedRowsLookExactlyAsBefore(double parsekStartUT)
        {
            var result = Build(Seeds(parsekStartUT));

            Assert.Equal(3, result.Count);
            Assert.All(result, e => Assert.Equal(0.0, e.UT));
            Assert.DoesNotContain(result, e => e.DisplayText.Contains("When Parsek started"));
            Assert.Contains(result, e => e.DisplayText.StartsWith("Starting funds", StringComparison.Ordinal));
            Assert.Contains(result, e => e.DisplayText == "Starting science: 812.5");
            Assert.DoesNotContain(logLines, l => l.Contains("at the Parsek start"));
        }

        [Fact]
        public void ResolveStartUT_TakesTheEarliestStampedSeed_AndIgnoresOtherRows()
        {
            var actions = new List<GameAction>
            {
                new GameAction { Type = GameActionType.FundsInitial, ParsekStartUT = 7000.0 },
                new GameAction { Type = GameActionType.ScienceInitial, ParsekStartUT = double.NaN },
                new GameAction { Type = GameActionType.ReputationInitial, ParsekStartUT = 6500.0 },
                new GameAction { Type = GameActionType.ContractAccept, ParsekStartUT = 10.0 },
                null,
            };

            Assert.Equal(6500.0, ParsekStartMoment.ResolveStartUT(actions));
            Assert.True(double.IsNaN(ParsekStartMoment.ResolveStartUT(new List<GameAction>())));
            Assert.True(double.IsNaN(ParsekStartMoment.ResolveStartUT(null)));
        }

        // catches: the install moment the Timeline and the contract adoption share drifting:
        // a mid-career stamp is the moment; a new career's stamp, an unstamped seed (an
        // install before the stamp existed, never backfilled) and a mix with no mid-career
        // stamp read as the career start; no seed row is unknown.
        [Fact]
        public void TryResolveInstallMoment_IsTheStampOrTheCareerStart()
        {
            double ut;
            Assert.True(ParsekStartMoment.TryResolveInstallMoment(Seeds(4_000_000.0), out ut));
            Assert.Equal(4_000_000.0, ut);
            Assert.True(ParsekStartMoment.TryResolveInstallMoment(Seeds(120.0), out ut));
            Assert.Equal(0.0, ut);
            Assert.True(ParsekStartMoment.TryResolveInstallMoment(Seeds(double.NaN), out ut));
            Assert.Equal(0.0, ut);
            Assert.False(ParsekStartMoment.TryResolveInstallMoment(
                new List<GameAction> { new GameAction { Type = GameActionType.ContractAccept, UT = 10.0 } }, out ut));
            Assert.True(double.IsNaN(ut));
            Assert.False(ParsekStartMoment.TryResolveInstallMoment(null, out ut));
        }

        [Theory]
        [InlineData(double.NaN, false)]
        [InlineData(double.PositiveInfinity, false)]
        [InlineData(0.0, false)]
        [InlineData(21599.9, false)]
        [InlineData(21600.0, true)]
        [InlineData(4_000_000.0, true)]
        public void IsMidCareerStart_IsAStartPastTheFirstDay(double startUT, bool expected)
        {
            Assert.Equal(expected, ParsekStartMoment.IsMidCareerStart(startUT));
        }

        [Theory]
        [InlineData(1_523_456.0, "1.52m")]
        [InlineData(9_999.9, "9999")]
        [InlineData(0.0, "0")]
        [InlineData(-12_500.0, "-12.5k")]
        [InlineData(-0.4, "0")]
        [InlineData(double.NaN, "0")]
        public void FormatParsekStartAmount_IsTheCompactFormWithItsSign(double value, string expected)
        {
            Assert.Equal(expected, TimelineEntryDisplay.FormatParsekStartAmount(value));
        }

        [Fact]
        public void GetParsekStartText_IsEmptyForANonSeedRow()
        {
            Assert.Equal("", TimelineEntryDisplay.GetParsekStartText(null));
            Assert.Equal("", TimelineEntryDisplay.GetParsekStartText(
                new GameAction { Type = GameActionType.ContractAccept }));
        }
    }
}
