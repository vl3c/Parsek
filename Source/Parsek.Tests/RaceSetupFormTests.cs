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
            return new RaceSetupForm(installed, RaceModsTests.Installed())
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
            Assert.False(request.AllowUnscoredPlay);
            Assert.True(request.AllowTeleportTest);
            Assert.Null(request.EndRealTime);
            Assert.Null(request.SaveName);
            Assert.Equal(0, request.Look);
            Assert.Null(request.Mods);
        }

        [Fact]
        public void EveryChoiceReachesTheRace()
        {
            RaceSetupForm form = Filled("making-history", "restock-plus");
            form.Look = 3;
            form.NoRetakes = true;
            form.AllowUnscoredPlay = true;
            form.AllowTeleportTest = false;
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
            Assert.True(race.AllowUnscoredPlay);
            Assert.False(race.AllowTeleportTest);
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
            Assert.Equal("Making History\n(installed, earns no points)", form.PartSetLabel("making-history"));
            Assert.Equal("ReStock+\n(not installed)", form.PartSetLabel("restock-plus"));
            Assert.True(form.Counts("restock-plus"));
        }

        /// <summary>Owner, 2026-12-29: a plain list, and the game takes every gameplay mod there is at Create.</summary>
        [Fact]
        public void TheGameplayModsAreListed_AndNoneCanBeLeftOut()
        {
            RaceSetupForm form = Filled();
            Assert.Equal(new[] { "Community Tech Tree 3.4.4", "MechJeb 2 2.14.3.0 (1 part)" }, form.Mods.Select(RaceSetupForm.ModLabel));
            form.Mods[0].Parts = 12;
            Assert.Equal("Community Tech Tree 3.4.4 (12 parts)", RaceSetupForm.ModLabel(form.Mods[0]));
            Assert.Null(Request(form).Mods);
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
                // The one detail that is the player's to read.
                bool names = reason == RaceSetupReasons.ModsMissing || reason == RaceSetupReasons.ModsNotAllowed;
                string detail = reason == RaceSetupReasons.ContentDiffers ? "" : names ? " Big Tanks" : " io:IOException";
                string line = RaceSetupText.ForReason(reason + detail);
                Assert.StartsWith(RaceSetupText.Reasons[reason] + (names ? " Big Tanks. " : ""), line);
                Assert.True(names || line == RaceSetupText.Reasons[reason], line);
                // The differences follow this one.
                Assert.Equal(reason == RaceSetupReasons.ContentDiffers, line.EndsWith(":", StringComparison.Ordinal));
                line = line.TrimEnd(':') + (reason == RaceSetupReasons.ContentDiffers ? "." : "");
                Assert.True(line.EndsWith(".", StringComparison.Ordinal) || line.EndsWith("game", StringComparison.Ordinal), line);
                // A sentence, never the token of the log.
                Assert.DoesNotContain(reason, line);
                Assert.DoesNotContain("race", line, StringComparison.OrdinalIgnoreCase);
                Assert.All(line, c => Assert.InRange(c, ' ', '~'));
                Assert.InRange(line.Length, 10, 130);
            }
        }

        /// <summary>The words settled on 2026-12-29. The page is a line higher for the longer one (<c>LaunchSitesLine</c>).</summary>
        [Fact]
        public void WhatTheTicksOfThePartSetsDo()
        {
            Assert.Equal("KSP's own parts always count. Tick which of these count too: a ship with an unticked part on board earns no points. "
                + "Players without them can still join.", RaceSetupText.PartsThatCount(false));
            Assert.EndsWith(" The other launch sites are on: only players who have Making History can join.", RaceSetupText.PartsThatCount(true));
            Assert.InRange(RaceSetupText.PartsThatCount(false).Length, 100, 170);
            Assert.InRange(RaceSetupText.PartsThatCount(true).Length, 176, 255);
        }

        /// <summary>The lengths keep the height the pages count with: about 88 characters a line, two lines on Create, three on Join, and one.</summary>
        [Fact]
        public void HowToConnectIsSaidFirst()
        {
            // The owner's words, 2026-12-29.
            Assert.Equal("Every player needs the same folder, synced by a program such as Dropbox, OneDrive, Google Drive or Syncthing.", RaceSetupText.ConnectCreate);
            Assert.StartsWith(RaceSetupText.ConnectCreate + " ", RaceSetupText.ConnectJoin);
            Assert.InRange(RaceSetupText.ConnectCreate.Length, 100, 160);
            Assert.InRange(RaceSetupText.ConnectJoin.Length, 100, 235);
            Assert.InRange(RaceSetupText.HowToWin.Length, 40, 86);
            foreach (string text in new[] { RaceSetupText.ConnectCreate, RaceSetupText.ConnectJoin, RaceSetupText.HowToWin })
            {
                Assert.DoesNotContain("race", text, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("ghost", text, StringComparison.OrdinalIgnoreCase);
                Assert.All(text, c => Assert.InRange(c, ' ', '~'));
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
            Assert.Equal("This folder is ready. " + RaceSetupText.Ends(utc), RaceSetupText.Ready(utc));
        }

        [Theory]
        [InlineData("", true)]
        [InlineData("   ", true)]
        [InlineData(null, true)]
        [InlineData("never", true)]
        [InlineData(" Never ", true)]
        [InlineData("never ever", false)]
        [InlineData("2027-02-30 20:00", false)]
        [InlineData("2027-01-31 25:00", false)]
        public void NoEndAndNoDate(string typed, bool reads)
        {
            DateTime? utc;
            Assert.Equal(reads, RaceSetupText.TryReadEnd(typed, out utc));
            Assert.Null(utc);
            Assert.Equal("The game never ends.", RaceSetupText.Ends(utc));
            Assert.Equal("This folder is ready.", RaceSetupText.Ready(utc));
        }

        [Theory]
        [InlineData(3600, 21600, 9201600, "Dates count in Kerbin's days of 6 hours")]
        [InlineData(3600, 86400, 31536000, "Dates count in Earth's days of 24 hours")]
        [InlineData(3600, 36000, 15768000, "Dates count in days of 10 hours and years of 438 days")]
        [InlineData(3600, 21549, 9203545, "Dates count in days of 5.99 hours and years of 427.1 days")]
        [InlineData(1800, 1800, 1800, "Dates count in days of 1 hour and years of 1 day")]
        public void TheDaysOfAPlanetPackAreToldByTheirLengths(int hour, int day, int year, string expected)
        {
            GameCalendar calendar;
            Assert.True(GameCalendar.TryFromMod(60, hour, day, year, out calendar));
            Assert.Equal(expected, RaceSetupText.DaysOf(calendar));
        }

        [Fact]
        public void SmallWords()
        {
            Assert.Equal("C:\\Sync\\Race", RaceSetupText.EndOfPath("C:\\Sync\\Race", 12));
            Assert.Equal("...\\Race", RaceSetupText.EndOfPath("C:\\Users\\Vera\\Race", 8));
            // Typed, not checked yet, and shown in a label that reads styles.
            Assert.Equal("C:\\size=90Race", RaceSetupText.EndOfPath("C:\\<size=90>Race", 46));
            Assert.Equal("a, b, c", RaceSetupText.Few(new[] { "a", "b", "c" }));
            Assert.Equal("a, b, c and 2 more", RaceSetupText.Few(new[] { "a", "b", "c", "d", "e" }));
            Assert.StartsWith("1 player found.", RaceSetupText.PlayersFound(1));
            Assert.StartsWith("3 players found.", RaceSetupText.PlayersFound(3));
            Assert.Equal(4, Enumerable.Range(0, RaceSlots.SeatCount).Select(RaceSetupText.PlaceOfSlot).Distinct().Count());
            Assert.StartsWith("space center 2, on the other side", RaceSetupText.PlaceOfSlot(1));
        }
    }

    /// <summary>What the Join pages show of a race and ask for (multiplayer R1-17).</summary>
    public class RaceJoinFormTests
    {
        private static RaceJoinForm Shown(InMemoryRaceFolder shared, RaceJoinForm form = null, string[] installed = null)
        {
            RaceJoinView view;
            string reason;
            Assert.True(RaceJoinView.TryRead(shared, out view, out reason), reason);
            form = form ?? new RaceJoinForm { SharedFolder = "C:\\Sync\\Race", DisplayName = "Dan" };
            RaceInstall install = RaceJoinPlanTests.Install();
            install.PartSets = installed ?? install.PartSets;
            form.Show(view, install);
            return form;
        }

        [Theory]
        [InlineData("Mun or Bust", "Mun or Bust - Test game")]
        // A name as long as they get does not push the words off its end.
        [InlineData("0123456789012345678901234567890123456789012345678901234567890123", "0123456789012345678901234567890123456789012345678901234567890123 - Test game")]
        public void ATestGameSaysSo(string name, string expected)
        {
            Assert.Equal(expected, Shown(RaceJoinPlanTests.Shared(change: request =>
            {
                request.RaceName = name;
                request.TestGame = true;
            })).GameName);
        }

        [Fact]
        public void TheRulesTheCreatorPicked()
        {
            string rules = Shown(RaceJoinPlanTests.Shared(change: request => request.AllowUnscoredPlay = false)).Rules(mode => mode);
            Assert.EndsWith("\nA KSP with other gameplay mods, another tech tree or changed parts cannot play.", rules);
            Assert.Contains(" Teleport test mode is allowed.", rules);
            Assert.Contains(" Teleport test mode is off.",
                Shown(RaceJoinPlanTests.Shared(change: request => request.AllowTeleportTest = false)).Rules(mode => mode));
        }

        /// <summary>A game that went on after its first end shows the one it has now (design 7.10).</summary>
        [Fact]
        public void TheEndIsTheOneTheGameHasNow()
        {
            var first = new DateTime(2030, 1, 10, 20, 0, 0, DateTimeKind.Utc);
            InMemoryRaceFolder shared = RaceJoinPlanTests.Shared(change: request => request.EndRealTime = first);
            Assert.Contains(RaceSetupText.Ends(first), Shown(shared).Rules(mode => mode));

            var newest = new Standing { RaceFormat = 1, PlayerId = RaceJoinPlanTests.CreatorId, Seq = 1, ExportedRealTime = first.AddDays(1), Look = new StandingLook { DisplayName = "Vera", Look = 2 } };
            newest.Stages.Add(new StageRow { From = first, To = first.AddDays(28), By = RaceJoinPlanTests.CreatorId, MadeAt = first.AddDays(1) });
            shared.Files["players/" + RaceJoinPlanTests.CreatorId + "/standings/" + RaceFileNames.Standing(1)] = StandingCodec.Write(newest, 1);
            Assert.Contains(RaceSetupText.Ends(first.AddDays(28)), Shown(shared).Rules(mode => mode));
        }

        // Vera made the race: site 0, look 2.
        [Fact]
        public void TheSecondPlayer()
        {
            InMemoryRaceFolder shared = RaceJoinPlanTests.Shared();
            RaceJoinForm form = Shown(shared);
            Assert.Equal("Mun or Bust", form.GameName);
            Assert.Equal(new[] { null, null, "Vera", null }, Enumerable.Range(0, 4).Select(form.WhoHasLook));
            Assert.Equal(0, form.Look);
            Assert.Equal(1, form.PlayersFound);
            Assert.True(form.CanJoin);
            Assert.False(form.IsFull || form.StillArriving);
            Assert.Equal("You will have " + RaceSetupText.PlaceOfSlot(1) + ".", form.Site());
            Assert.Equal("mode of CAREER. The game never ends. Teleport test mode is allowed.\nParts that score: the base game, Making History, ReStock+.\n"
                + "A KSP with other gameplay mods, another tech tree or changed parts can play, without scoring.",
                form.Rules(mode => "mode of " + mode));
            Assert.Contains("Breaking Ground does not count in this game and you have it: a ship with one of its parts on board earns no points.",
                Shown(shared, installed: new[] { "making-history", "breaking-ground" }).Notes());
            Assert.DoesNotContain(Shown(shared, installed: new[] { "making-history", "breaking-ground" }).Notes(), n => n.StartsWith("Making History", StringComparison.Ordinal));
            Assert.Equal(new[]
            {
                "You have exactly the gameplay mods of this game.",
                "Making History counts in this game and you do not have it: you can still join, with fewer parts.",
                "Mods you do not have: Mech.",
                "Mods only you have: Kopernicus.",
                "Mods in another version: Parsek 1.0.3.0 (here 1.0.4.0).",
            }, form.Notes());

            // The page says what the join then does.
            RaceJoinPlan plan = RaceJoinPlanTests.Plan(form.Request(), shared);
            Assert.Equal(0, plan.Look);
            Assert.Equal(1, plan.Link.SiteSlot);
        }

        [Fact]
        public void ATakenLookMovesThePickToAFreeOne()
        {
            // Vera's own file is still on its way, so her look seems free.
            RaceJoinForm form = Shown(RaceJoinPlanTests.Shared(creator: false));
            form.Pick(2);
            Assert.Equal(2, form.Look);
            Assert.Equal(0, Shown(RaceJoinPlanTests.Shared(), form).Look);
            form.Pick(1);
            Assert.Equal(1, form.Look);
            Shown(RaceJoinPlanTests.Shared().WithPlayer(RaceJoinPlanTests.Player('b', "<b>Ana", 1, 1)), form);
            Assert.Equal(0, form.Look);
            Assert.Equal("<b>Ana", form.WhoHasLook(1));
        }

        [Fact]
        public void ATakenLookIsNeverPicked()
        {
            RaceJoinForm form = Shown(RaceJoinPlanTests.Shared());
            form.Pick(3);
            form.Pick(2);
            Assert.Equal(3, form.Look);
            Assert.Equal(3, form.Request().Look);
        }

        [Fact]
        public void AFullGameCanOnlyBeStartedOver()
        {
            InMemoryRaceFolder shared = RaceJoinPlanTests.Shared();
            shared.WithPlayer(RaceJoinPlanTests.Player('b', "Ana", 0, 1)).WithPlayer(RaceJoinPlanTests.Player('c', "Dan", 1, 2))
                .WithPlayer(RaceJoinPlanTests.Player('d', "Eve", 3, 3));
            RaceJoinForm form = Shown(shared);
            Assert.True(form.IsFull);
            Assert.False(form.CanJoin);
            Assert.StartsWith("All four seats", form.Site());
            Assert.All(Enumerable.Range(0, 4), look => Assert.NotNull(form.WhoHasLook(look)));
            Assert.Equal(new[] { "Vera", "Ana", "Dan", "Eve" }, form.Players.Select(p => p.DisplayName));

            RaceJoinRequest request = form.StartOverRequest(form.Players[1]);
            Assert.True(RaceJoinPlanTests.Plan(request, shared).StartsOver);
        }

        [Fact]
        public void APlayerStillOnHisWay_IsWaitedForOrPassedOver()
        {
            RaceJoinForm form = Shown(RaceJoinPlanTests.Shared(creator: false));
            Assert.True(form.StillArriving);
            Assert.False(form.CanJoin);
            form.JoinAnyway = true;
            Assert.True(form.CanJoin && form.Request().JoinAnyway);
            // The same thing seen again keeps the answer; the player there takes it back.
            Shown(RaceJoinPlanTests.Shared(), form);
            Assert.False(form.JoinAnyway);
        }

        [Fact]
        public void LateWithoutRetakes()
        {
            InMemoryRaceFolder shared = RaceJoinPlanTests.Shared(noRetakes: true);
            const string means = "Once your rival hits a milestone or achievement first, it is theirs! Rewinding and flying earlier cannot take back "
                + "first place. Players who join later can only be first where nobody has been yet.";
            Assert.Equal(means, RaceSetupText.NoRetakesMeans(true));
            Assert.Equal("Once your rival hits a milestone or achievement first, rewinding and flying earlier can take back first place! "
                + "This allows players who joined later to compete.", RaceSetupText.NoRetakesMeans(false));
            Assert.Contains(means, Shown(shared).Notes());
            Assert.DoesNotContain(means, Shown(RaceJoinPlanTests.Shared()).Notes());
            Assert.Contains("No retakes.", Shown(shared).Rules(mode => mode));
            shared.Files["players/" + RaceJoinPlanTests.CreatorId + "/standings/1.cfg"] = new byte[] { 1 };
            RaceJoinForm form = Shown(shared);

            // Starting over as somebody who has shared takes his flights out; as another it costs nothing.
            Assert.Contains("Everything Vera has flown", RaceJoinForm.StartOverWarning(form.Players[0]));
            Assert.Contains("nothing is lost", RaceJoinForm.StartOverWarning(
                Shown(RaceJoinPlanTests.Shared()).Players[0]));
        }
    }
}
