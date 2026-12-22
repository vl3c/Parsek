using System;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>What the Create pages hold and ask for (multiplayer R1-15).</summary>
    public class RaceSetupFormTests
    {
        private static RaceCreateRequest Request(RaceSetupForm form)
        {
            RaceCreateRequest request;
            string problem;
            Assert.True(form.TryRequest(out request, out problem), problem);
            Assert.Null(problem);
            return request;
        }

        private static RaceSetupForm Filled(params string[] installed)
        {
            return new RaceSetupForm(installed)
            {
                RaceName = "Mun or Bust", DisplayName = "Vera", SharedFolder = "C:\\Sync\\Race",
            };
        }

        [Theory]
        [InlineData("")]
        [InlineData("restock-plus")]
        [InlineData("making-history,breaking-ground,restock-plus")]
        public void AnUntouchedPageAsksForTheDefaults(string installed)
        {
            string[] sets = installed.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            RaceCreateRequest request = Request(Filled(sets));
            Assert.Equal(sets, request.PartSets);
            Assert.False(request.AlternateSites);
            Assert.False(request.NoRetakes);
            Assert.Null(request.EndRealTime);
            Assert.Null(request.SaveName);
            Assert.Equal(0, request.Look);
        }

        [Fact]
        public void EveryChoiceReachesTheRace()
        {
            RaceSetupForm form = Filled("making-history", "restock-plus");
            form.Look = 3;
            form.NoRetakes = true;
            form.AlternateSites = true;
            form.End = " 2027-01-31 20:00 ";
            form.SetCounts("restock-plus", false);
            form.SetCounts("breaking-ground", true);
            form.SetCounts("breaking-ground", true);

            RaceCreatePlan plan;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(Request(form), RaceCreatePlanTests.Install(), out plan, out reason), reason);
            RaceManifest race;
            Assert.True(RaceManifestCodec.TryReadRace(RaceCreatePlanTests.Parse(plan.RaceFile), out race, out reason), reason);
            Assert.Equal("Mun or Bust", race.Name);
            Assert.Equal("Mun or Bust - Vera", plan.SaveName);
            Assert.Equal("C:\\Sync\\Race", plan.SharedFolderPath);
            Assert.Equal(3, plan.Look);
            Assert.True(race.NoRetakes && race.AlternateSites);
            Assert.Equal(new[] { "making-history", "breaking-ground" }, race.PartSets);
            Assert.Equal(new DateTime(2027, 1, 31, 20, 0, 0, DateTimeKind.Local).ToUniversalTime(), race.EndRealTime);
        }

        [Fact]
        public void AnEndThatDoesNotReadIsNotSilentlyNoEnd()
        {
            RaceSetupForm form = Filled();
            form.End = "31.01.2027";
            RaceCreateRequest request;
            string problem;
            Assert.False(form.TryRequest(out request, out problem));
            Assert.Null(request);
            Assert.Equal(RaceSetupText.EndUnreadable, problem);
        }

        [Fact]
        public void PartSetLabelsSayWhatIsOddAboutTheChoice()
        {
            RaceSetupForm form = Filled("making-history");
            Assert.Equal("Making History", form.PartSetLabel("making-history"));
            Assert.Equal("ReStock+\n(not installed)", form.PartSetLabel("restock-plus"));
            form.SetCounts("making-history", false);
            form.SetCounts("restock-plus", true);
            Assert.Equal("Making History\n(installed, will not score)", form.PartSetLabel("making-history"));
            Assert.Equal("ReStock+\n(not installed)", form.PartSetLabel("restock-plus"));
            Assert.True(form.Counts("restock-plus"));
        }

        [Theory]
        [InlineData("making-history", true, true)]
        [InlineData("making-history", false, false)]
        // Its presets turn the switch on although the panel does not draw it.
        [InlineData("restock-plus", true, false)]
        public void TheLaunchSiteSwitchOfThePanelIsThisOne(string installed, bool panel, bool expected)
        {
            RaceSetupForm form = Filled(installed);
            form.AlternateSites = !panel && form.HasMakingHistory;
            form.TakeFromPanel(panel);
            Assert.Equal(expected, Request(form).AlternateSites);
        }
    }

    /// <summary>The words of the Create and Join pages.</summary>
    public class RaceSetupTextTests
    {
        [Fact]
        public void EveryReasonHasItsLine()
        {
            Assert.Equal(RaceSetupReasons.All.OrderBy(r => r, StringComparer.Ordinal),
                RaceSetupText.Reasons.Keys.OrderBy(r => r, StringComparer.Ordinal));
            foreach (string reason in RaceSetupReasons.All)
            {
                string line = RaceSetupText.ForReason(reason + " io:IOException");
                Assert.Equal(RaceSetupText.Reasons[reason], line);
                Assert.True(line.EndsWith(".", StringComparison.Ordinal) || line.EndsWith("game", StringComparison.Ordinal), line);
                // A sentence, never the token of the log.
                Assert.DoesNotContain(reason, line);
                Assert.DoesNotContain("race", line, StringComparison.OrdinalIgnoreCase);
                Assert.All(line, c => Assert.InRange(c, ' ', '~'));
                Assert.InRange(line.Length, 10, 130);
            }
        }

        [Fact]
        public void WhatIsLeftBehindIsSaid()
        {
            Assert.Equal("Your save could not be written. Nothing was left behind.", RaceSetupText.ForReason("save-not-written disk"));
            Assert.Equal("Your save could not be written. Some of its files could not be removed; KSP.log names them.",
                RaceSetupText.ForReason("save-not-written disk left-behind"));
            Assert.Contains("something-new", RaceSetupText.ForReason("something-new x"));
        }

        [Theory]
        [InlineData("2027-01-31 20:00", 20, 0)]
        [InlineData("2027-1-31 9:05", 9, 5)]
        [InlineData("2027-01-31", 23, 59)]
        public void TheEndIsTypedInLocalTimeAndKeptInUtc(string typed, int hour, int minute)
        {
            DateTime? utc;
            Assert.True(RaceSetupText.TryReadEnd(typed, out utc));
            Assert.Equal(DateTimeKind.Utc, utc.Value.Kind);
            var local = new DateTime(2027, 1, 31, hour, minute, 0, DateTimeKind.Local);
            Assert.Equal(local.ToUniversalTime(), utc);
            Assert.Equal("Ends 31 Jan 2027, " + hour.ToString("00") + ":" + minute.ToString("00") + ", your time.", RaceSetupText.Ends(utc));
        }

        [Theory]
        [InlineData("", true)]
        [InlineData("   ", true)]
        [InlineData(null, true)]
        [InlineData("never", false)]
        [InlineData("2027-02-30 20:00", false)]
        [InlineData("2027-01-31 25:00", false)]
        public void NoEndAndNoDate(string typed, bool reads)
        {
            DateTime? utc;
            Assert.Equal(reads, RaceSetupText.TryReadEnd(typed, out utc));
            Assert.Null(utc);
            Assert.Equal("The game never ends.", RaceSetupText.Ends(utc));
        }

        [Fact]
        public void SmallWords()
        {
            Assert.Equal("C:\\Sync\\Race", RaceSetupText.EndOfPath("C:\\Sync\\Race", 12));
            Assert.Equal("...\\Race", RaceSetupText.EndOfPath("C:\\Users\\Vera\\Race", 8));
            Assert.Equal("a, b, c", RaceSetupText.Few(new[] { "a", "b", "c" }));
            Assert.Equal("a, b, c and 2 more", RaceSetupText.Few(new[] { "a", "b", "c", "d", "e" }));
            Assert.StartsWith("1 player found.", RaceSetupText.PlayersFound(1));
            Assert.StartsWith("3 players found.", RaceSetupText.PlayersFound(3));
            Assert.Equal(4, Enumerable.Range(0, RaceSlots.SeatCount).Select(RaceSetupText.PlaceOfSlot).Distinct().Count());
            Assert.StartsWith("space center 2, on the other side", RaceSetupText.PlaceOfSlot(1));
        }
    }
}
