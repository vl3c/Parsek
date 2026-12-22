using System;
using System.Collections.Generic;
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
                out request, out mode, out preset, out reject);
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
                "endDate", "2026-12-24T00:00:00Z", "as", "camp-b"), out request));
            Assert.Equal(3, request.Look);
            Assert.True(request.AlternateSites && request.NoRetakes);
            Assert.Equal(new[] { "restock-plus", "making-history" }, request.PartSets);
            Assert.Equal(new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc), request.EndRealTime);
            Assert.Equal("camp-b", request.SaveName);
            Assert.Null(Parse(Args("parts", "installed"), out request));
            Assert.Null(request.PartSets);
            Assert.Null(Parse(Args("parts", "bg"), out request));
            Assert.Equal(new[] { "breaking-ground" }, request.PartSets);
        }

        [Theory]
        [InlineData("action", null, "missing-arg action")]
        [InlineData("action", "join", "unknown-action")]
        [InlineData("action", "Create", "unknown-action")]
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
        [InlineData("parts", "", "racesetup-arg-invalid parts=")]
        [InlineData("parts", "mh,installed", "racesetup-arg-invalid parts=mh,installed")]
        [InlineData("endDate", "tomorrow", "racesetup-arg-invalid endDate=tomorrow")]
        [InlineData("as", "../x", "racesetup-arg-invalid as=../x")]
        public void Refusals(string key, string value, string expected)
        {
            RaceCreateRequest request;
            Assert.Equal(expected, Parse(Args(key, value), out request));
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
            RaceLink link = RaceCreatePlanTests.Plan().Link;
            var save = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("mode", "CAREER") };
            string line = string.Join(" ", TestCommandRaceSetup.BuildCompletePayload(link, save)
                .Select(f => f.Key + "=" + f.Value));
            Assert.Equal("action=create raceId=" + link.RaceId + " playerId=" + link.PlayerId
                + " slot=0 sites=off partSets=making-history,restock-plus mode=CAREER", line);
        }
    }
}
