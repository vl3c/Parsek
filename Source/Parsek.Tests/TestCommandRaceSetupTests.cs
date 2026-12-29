using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The pure half of the <c>RaceSetup</c> seam verb (<see cref="TestCommandRaceSetup"/>).</summary>
    public class TestCommandRaceSetupTests
    {
        private static Dictionary<string, string> Args(params string[] extra)
        {
            var args = new Dictionary<string, string>
            {
                ["action"] = "create", ["race"] = "Mun or Bust", ["name"] = "Vera", ["folder"] = "C:\\rs\\0",
                ["mode"] = "CAREER", ["preset"] = "Hard",
            };
            for (int i = 0; i < extra.Length; i += 2)
            {
                if (extra[i + 1] == null)
                    args.Remove(extra[i]);
                else
                    args[extra[i]] = extra[i + 1];
            }
            return args;
        }

        private static string Parse(Dictionary<string, string> args, out RaceCreateRequest request)
        {
            NewGameMode mode;
            NewGamePreset preset;
            string reject;
            bool ok = TestCommandRaceSetup.TryParse(key => args.TryGetValue(key, out string value) ? value : null,
                out request, out mode, out preset, out _, out reject);
            Assert.Equal(ok, reject == null);
            Assert.Equal(ok, request != null);
            if (ok)
            {
                Assert.Equal(NewGameMode.Career, mode);
                Assert.Equal(NewGamePreset.Hard, preset);
            }
            return reject;
        }

        [Fact]
        public void Defaults()
        {
            RaceCreateRequest request;
            Assert.Null(Parse(Args(), out request));
            Assert.Equal("Mun or Bust", request.RaceName);
            Assert.Equal("Vera", request.DisplayName);
            Assert.Equal("C:\\rs\\0", request.SharedFolderPath);
            Assert.Equal(0, request.Look);
            Assert.False(request.AlternateSites || request.NoRetakes);
            Assert.True(request.AllowUnscoredPlay);

            // The applier sets TestGame, so that one file in the mod does (GrepAuditTests).
            Assert.False(request.AlternateSites || request.NoRetakes || request.TestGame);
            Assert.Null(request.EndRealTime);
            Assert.Null(request.SaveName);
            // None, not the installed ones: a lane never depends on its install by accident.
            Assert.Empty(request.PartSets);
        }

        [Fact]
        public void EveryArgument()
        {
            RaceCreateRequest request;
            Assert.Null(Parse(Args("look", "3", "sites", "on", "noRetakes", "on", "parts", "rsp,mh",
                "endDate", "2026-12-24T00:00:00Z", "as", "camp-b", "unscored", "off"), out request));
            Assert.False(request.AllowUnscoredPlay);
            Assert.Equal(3, request.Look);
            Assert.True(request.AlternateSites && request.NoRetakes);
            Assert.Equal(new[] { "restock-plus", "making-history" }, request.PartSets);
            Assert.Equal(new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc), request.EndRealTime);
            Assert.Equal("camp-b", request.SaveName);
            Assert.Null(Parse(Args("parts", "installed"), out request));
            Assert.Null(request.PartSets);
            Assert.Null(Parse(Args("parts", "bg"), out request));
            Assert.Equal(new[] { "breaking-ground" }, request.PartSets);

            // Left out it is all there are, as the page offers it, and so is `all`.
            Assert.Null(request.Mods);
            Assert.Null(Parse(Args("mods", "all"), out request));
            Assert.Null(request.Mods);
            Assert.True(request.AllowTeleportTest);
            Assert.Null(Parse(Args("teleport", "off"), out request));
            Assert.False(request.AllowTeleportTest);
            Assert.Null(Parse(Args("mods", "none"), out request));
            Assert.Empty(request.Mods);
            Assert.Null(Parse(Args("mods", "MechJeb2,UmbraSpaceIndustries/LifeSupport"), out request));
            Assert.Equal(new[] { "MechJeb2", "UmbraSpaceIndustries/LifeSupport" }, request.Mods);
        }

        [Theory]
        [InlineData("race", null, "missing-arg race")]
        [InlineData("name", null, "missing-arg name")]
        [InlineData("folder", null, "missing-arg folder")]
        [InlineData("mode", null, "missing-arg mode")]
        [InlineData("preset", null, "missing-arg preset")]
        [InlineData("mode", "MISSION", "racesetup-arg-invalid mode=MISSION")]
        [InlineData("preset", "Custom", "racesetup-arg-invalid preset=Custom")]
        [InlineData("look", "-1", "racesetup-arg-invalid look=-1")]
        [InlineData("look", "", "racesetup-arg-invalid look=")]
        [InlineData("sites", "true", "racesetup-arg-invalid sites=true")]
        [InlineData("noRetakes", "On", "racesetup-arg-invalid noRetakes=On")]
        [InlineData("unscored", "yes", "racesetup-arg-invalid unscored=yes")]
        [InlineData("teleport", "yes", "racesetup-arg-invalid teleport=yes")]
        [InlineData("parts", "", "racesetup-arg-invalid parts=")]
        [InlineData("parts", "mh,installed", "racesetup-arg-invalid parts=mh,installed")]
        [InlineData("mods", "", "racesetup-arg-invalid mods=")]
        [InlineData("mods", "MechJeb2,,kOS", "racesetup-arg-invalid mods=MechJeb2,,kOS")]
        [InlineData("endDate", "tomorrow", "racesetup-arg-invalid endDate=tomorrow")]
        [InlineData("as", "../x", "racesetup-arg-invalid as=../x")]
        public void Refusals(string key, string value, string expected)
        {
            RaceCreateRequest request;
            Assert.Equal(expected, Parse(Args(key, value), out request));
        }

        [Fact]
        public void Actions()
        {
            Assert.Null(TestCommandRaceSetup.ParseAction("create"));
            Assert.Null(TestCommandRaceSetup.ParseAction("join"));
            Assert.Equal("missing-arg action", TestCommandRaceSetup.ParseAction(null));
            Assert.Equal("missing-arg action", TestCommandRaceSetup.ParseAction(""));
            Assert.Equal("unknown-action", TestCommandRaceSetup.ParseAction("Create"));
            Assert.Equal("unknown-action", TestCommandRaceSetup.ParseAction("startover"));
        }

        private static string ParseJoin(out RaceJoinRequest request, params string[] args)
        {
            var given = new Dictionary<string, string> { ["action"] = "join" };
            for (int i = 0; i < args.Length; i += 2)
                given[args[i]] = args[i + 1];
            string reject;
            bool ok = TestCommandRaceSetup.TryParseJoin(key => given.TryGetValue(key, out string value) ? value : null,
                out request, out _, out reject);
            Assert.Equal(ok, reject == null);
            Assert.Equal(ok, request != null);
            return reject;
        }

        [Fact]
        public void Join_Arguments()
        {
            RaceJoinRequest request;
            Assert.Null(ParseJoin(out request, "folder", "C:\\rs\\0", "name", "Bob"));
            Assert.Equal("C:\\rs\\0", request.SharedFolderPath);
            Assert.Equal("Bob", request.DisplayName);
            Assert.Null(request.Look);
            Assert.Null(request.StartOverPlayerId);
            Assert.Null(request.SaveName);
            Assert.False(request.JoinAnyway);

            Assert.Null(ParseJoin(out request, "folder", "f", "name", "Bob", "look", "2", "anyway", "on", "as", "camp-j"));
            Assert.Equal(2, request.Look);
            Assert.True(request.JoinAnyway);
            Assert.Equal("camp-j", request.SaveName);

            Assert.Null(ParseJoin(out request, "folder", "f", "startOverPlayerId", "p_x"));
            Assert.Equal("p_x", request.StartOverPlayerId);
            Assert.Null(request.DisplayName);
        }

        [Fact]
        public void Join_Refusals()
        {
            RaceJoinRequest request;
            Assert.Equal("missing-arg folder", ParseJoin(out request, "name", "Bob"));
            Assert.Equal("missing-arg name", ParseJoin(out request, "folder", "f"));
            Assert.Equal("racesetup-arg-invalid look=two", ParseJoin(out request, "folder", "f", "name", "Bob", "look", "two"));
            Assert.Equal("racesetup-arg-invalid anyway=yes", ParseJoin(out request, "folder", "f", "name", "Bob", "anyway", "yes"));
            Assert.Equal("racesetup-arg-invalid as=../x", ParseJoin(out request, "folder", "f", "name", "Bob", "as", "../x"));
            // The seat keeps its name and look.
            Assert.Equal("racesetup-arg-invalid name=Bob",
                ParseJoin(out request, "folder", "f", "startOverPlayerId", "p_x", "name", "Bob"));
            Assert.Equal("racesetup-arg-invalid look=1",
                ParseJoin(out request, "folder", "f", "startOverPlayerId", "p_x", "look", "1"));
        }

        [Theory]
        [InlineData(null, true, false)]
        [InlineData("cancel", true, false)]
        [InlineData("continue", true, true)]
        [InlineData("", false, false)]
        [InlineData("Continue", false, false)]
        [InlineData("yes", false, false)]
        public void TheAnswerToTheUnscoredWarning(string raw, bool ok, bool goOn)
        {
            bool read;
            Assert.Equal(ok, TestCommandRaceSetup.TryParseUnscoredConfirm(raw, out read));
            Assert.Equal(goOn, read);

            RaceCreateRequest create;
            string refused = "racesetup-arg-invalid unscoredConfirm=" + raw;
            Assert.Equal(ok ? null : refused, Parse(Args("unscoredConfirm", raw), out create));
            RaceJoinRequest join;
            Assert.Equal(ok ? null : refused, ParseJoin(out join, "folder", "f", "name", "Bob", "unscoredConfirm", raw));
        }

        [Fact]
        public void TheTables()
        {
            Assert.Equal(RacePartSets.All.Length, TestCommandRaceSetup.PartTokens.Length);
            Assert.Equal(300.0, DeferralBudget.BudgetSeconds("RaceSetup"));
            Assert.True(TestCommandVerbs.IsStateMutatingVerb("RaceSetup"));
        }

        [Fact]
        public void ThePayload_NamesTheRaceThenTheSave()
        {
            RaceCreatePlan plan = RaceCreatePlanTests.Plan();
            RaceLink link = plan.Link;
            var save = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("mode", "CAREER") };
            string line = string.Join(" ", TestCommandRaceSetup.BuildCompletePayload(plan, save)
                .Select(f => f.Key + "=" + f.Value));
            Assert.Equal("action=create raceId=" + link.RaceId + " playerId=" + link.PlayerId
                + " slot=0 sites=off partSets=making-history,restock-plus contentTable=" + (RaceContentTables.CurrentId ?? "none")
                + " mods=0 unscored=on teleport=on mode=CAREER", line);
        }

        [Fact]
        public void TheJoinPayload_NamesTheDifferences()
        {
            RaceJoinPlan plan = RaceJoinPlanTests.Plan(RaceJoinPlanTests.Request(),
                RaceJoinPlanTests.Shared(noRetakes: true).With("players/" + RaceJoinPlanTests.CreatorId + "/standings/00001.pstd", "x"));
            string line = string.Join(" ", TestCommandRaceSetup.BuildCompletePayload(plan, new List<KeyValuePair<string, string>>())
                .Select(f => f.Key + "=" + f.Value));
            Assert.Equal("action=join raceId=" + plan.Link.RaceId + " playerId=" + plan.Link.PlayerId
                + " slot=1 sites=off partSets=making-history,restock-plus contentTable=" + (plan.Link.ContentTableId ?? "none") + " mods=0 unscored=on teleport=on look=0 startedOver=false late=true"
                + " onlyUntouchedFirsts=true setsMissing=making-history modsMissing=Mech modsExtra=Kopernicus"
                + " modsChanged=Parsek 1.0.3.0 (here 1.0.4.0) gameModsChanged=none", line);
        }

        /// <summary>The main menu is still the open scene for some polls after the start, and the exit to it was a scene change
        /// too: left standing, that one makes the poll read the menu as a start that came back to it.</summary>
        [Fact]
        public void TheStart_ForgetsTheSceneChangeOfTheExit()
        {
            string addon = SourceScanText.NormalizeLineEndings(SourceScanText.ReadCode(Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "TestCommands", "ParsekTestCommandAddon.RaceSetup.cs"))));
            string start = SourceScanText.BraceMatchedBlock(addon, addon.IndexOf('{', addon.IndexOf("void StartRaceGame(", StringComparison.Ordinal)));
            int forgotten = start.IndexOf("loadSceneChangeSeen = false;", StringComparison.Ordinal);
            // The call starts the game itself.
            Assert.InRange(forgotten, 0, start.IndexOf("p.Race(", StringComparison.Ordinal));
        }
    }
}
