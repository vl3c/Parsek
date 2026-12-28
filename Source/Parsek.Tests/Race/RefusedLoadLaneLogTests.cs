using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.TestCommands;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lanes RACE-15 (multiplayer T-41), RACE-16 and RACE-17 (T-42) before they fly: the race save each
    /// lays over its fixture is loaded through the code that writes the lines in the game, and every pattern
    /// of the lane is matched against them.
    /// </summary>
    [Collection("Sequential")]
    public class RefusedLoadLaneLogTests : IDisposable
    {
        private const string Launch = "RACE-15-content-check-launch-warning", Modded = "RACE-16-refused-load-modded-kerbin",
            Unscored = "RACE-17-unscored-off-at-load";
        private const string Case = "mumech.MJ2.AR202";

        private readonly List<string> log = new List<string>();
        private readonly FakeRaceSitesWorld world = new FakeRaceSitesWorld();
        private readonly RaceContentSeen seen = SyntheticRaceContent.Seen();
        /// <summary>The gameplay mods of the lane's install; MechJeb is the automation's own (<see cref="RaceModProbe.ArmForSeam"/>).</summary>
        private readonly List<RaceInstalledMod> mods = new List<RaceInstalledMod>();

        public RefusedLoadLaneLogTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => { };
            ParsekGameModeGate.ResetForTesting();
            ParsekRaceContentGate.ResetForTesting();
            RaceSites.WorldForTesting = world;
            RaceContentTables.ExtraForTesting = RaceOverlays.Table();
            ContentProbe.ResetForTesting();
            ContentProbe.ReadForTesting = () => seen;
            ContentProbe.ReadWorldForTesting = SyntheticRaceContent.World;
            RaceContentTables.ResetGamesForTesting();
            RaceModProbe.ReadForTesting = () => mods;
            RaceGate.Clear(out _);
        }

        public void Dispose()
        {
            RaceSession.Current?.Detach();
            RaceGate.Clear(out _);
            RaceSites.Reconcile(SitesState.Stock, "test");
            RaceSites.WorldForTesting = null;
            RaceContentTables.ExtraForTesting = null;
            ContentProbe.ResetForTesting();
            RaceModProbe.ResetForTesting();
            RaceContentTables.ResetGamesForTesting();
            ParsekRaceContentGate.ResetForTesting();
            ParsekGameModeGate.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static string SpecText(string lane)
            => File.ReadAllText(Path.Combine(FixtureCorpus.RepoRoot(), "harness", "scenarios", lane + ".toml"));

        // The lane's own overlay, as its spec names it.
        private static string Overlay(string lane)
        {
            string text = SpecText(lane);
            return Regex.Match(text, "from = \"fixtures/race-overlay/(.+)\"").Groups[1].Value
                + "/slot" + Regex.Match(text, "(?m)^slot = ([0-9]+)").Groups[1].Value;
        }

        private static RaceLink Link(string lane, out ConfigNode mark) => RaceOverlayTests.Link(Overlay(lane), out mark);

        private static InMemoryRaceFolder RaceFiles(string lane)
        {
            var folder = new InMemoryRaceFolder();
            string files = Path.Combine(RaceOverlayTests.Root, Overlay(lane), "Race");
            foreach (string path in Directory.GetFiles(files, "*", SearchOption.AllDirectories))
                folder.Files[path.Substring(files.Length + 1).Replace('\\', '/')] = File.ReadAllBytes(path);
            return folder;
        }

        /// <summary>As stock's Load button and the seam start a game (<c>ParsekRaceBoot.AllowsStart</c>).</summary>
        private bool Load(string lane, string save)
        {
            ConfigNode mark;
            RaceLink link = Link(lane, out mark);
            var game = new ParsekRaceBoot.GameFacts { HasGame = true, RaceNode = mark, ActiveGameMode = true, SaveFolder = save };
            string reason = ParsekRaceBoot.RefuseStart(game, "SPACECENTER",
                asked => ParsekRaceContentGate.Judge(null, asked, false, true, null, RaceFiles(lane), null, out _));
            if (reason != null)
            {
                ParsekLog.Warn("Race", "Race load refused: reason=" + reason + " path=MAINMENU->SPACECENTER save=" + save);
                return false;
            }
            RaceGateDecision gate = ParsekRaceBoot.DecideFor(game);
            RaceGate.Apply(gate, out _);
            ParsekLog.Info("Race", "Gate: race save raceId=" + link.RaceId + " playerId=" + link.PlayerId + " slot=" + link.SiteSlot
                + " scene=SPACECENTER mark=True active=" + RaceGate.IsRaceActive + " reason=" + gate.Reason);
            InMemoryRaceFolder folder = RaceFiles(lane);
            folder.Files[RaceManifestCodec.LocalFileName] = System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8
                .GetString(folder.Files[RaceManifestCodec.LocalFileName]).Replace("${raceShared}", "D:\\ksp\\rs\\0"));
            RaceSession.Open(link, folder);
            return true;
        }

        private static UncountedPartsWarning.FlownVessel Rocket(bool onPad)
        {
            return new UncountedPartsWarning.FlownVessel
            {
                Name = "Uncounted Flea", IsActive = true, OnPad = onPad,
                Parts = new[] { "chutePod", "rtg", Case }.Select(p => new FlownPart { Name = p, Title = "The " + p }).ToList(),
            };
        }

        private string Fly(string lane)
        {
            ConfigNode mark;
            switch (lane)
            {
                case Modded:
                    world.Kerbin.PlanetMod = "Kopernicus";
                    seen.Nodes.RemoveAt(0);
                    Assert.False(Load(lane, "fresh-career"));
                    break;
                case Unscored:
                    mods.Add(new RaceInstalledMod { FolderName = "CommunityTechTree", Title = "Community Tech Tree", Version = "3.4.4", IsGameplay = true });
                    mods.Add(new RaceInstalledMod { FolderName = "ProbesBeforeCrew", Title = "Probes Before Crew", Version = "2.93", IsGameplay = true });
                    seen.Nodes.RemoveAt(0);
                    Assert.False(Load(lane, "fresh-career"));
                    break;
                default:
                    Assert.True(Load(lane, "fresh-sandbox"));
                    var warning = new UncountedPartsWarning(Link(lane, out mark), () => new RaceContentDiff());
                    ParsekLog.Info("TestCommands", TestCommandEditorRoute.FormatLaunchCompleteLine("Uncounted Flea", 7, "LaunchPad", "PRELAUNCH", 4));
                    warning.FlightReady(Rocket(true));
                    warning.Look(Rocket(true));
                    ParsekLog.Info("TestCommands", TestCommandPartAction.FormatAppliedLine(PartActionKind.EngineActivate, 7, "solidBooster.sm.v2", 8,
                        "Activate", 0, "", 1, 1, 7, "Uncounted Flea"));
                    warning.Look(Rocket(false));
                    warning.Look(Rocket(false));
                    ParsekLog.Info("TestCommands", TestCommandMissionMark.FormatMarkMessage("race15-flying", 12.5));
                    break;
            }
            return string.Join("\n", log) + "\n";
        }

        private static bool Passes(string lane, string text)
            => SinglePlayerInertnessTests.Patterns(SpecText(lane), "required").All(p => Regex.IsMatch(text, p))
                && !SinglePlayerInertnessTests.Patterns(SpecText(lane), "forbidden").Any(p => Regex.IsMatch(text, p));

        [Theory]
        [InlineData(Launch)]
        [InlineData(Modded)]
        [InlineData(Unscored)]
        public void EveryPattern_ReadsTheLinesTheGameWrites(string lane)
        {
            string text = Fly(lane);
            Assert.All(SinglePlayerInertnessTests.Patterns(SpecText(lane), "required"), p => Assert.Matches(p, text));
            Assert.All(SinglePlayerInertnessTests.Patterns(SpecText(lane), "forbidden"), p => Assert.DoesNotMatch(p, text));
        }

        /// <summary>What each kind of defect would write instead.</summary>
        [Theory]
        [InlineData(Launch, "no word", ".*Unscored flight warned.*", "")]
        [InlineData(Launch, "told twice", "(.*Unscored flight warned.*)", "$1\n$1")]
        [InlineData(Launch, "told on the pad", "(.*partaction applied.*)\\n(.*Unscored flight warned.*)", "$2\n$1")]
        [InlineData(Launch, "a counted part named", "parts=" + Case, "parts=mk1pod.v2," + Case)]
        [InlineData(Launch, "a part with other values", "changed=none", "changed=mk1pod.v2")]
        [InlineData(Launch, "an install that differs", "result=pass (.*) differences=0", "result=warn $1 differences=1")]
        [InlineData(Launch, "a race that is not on", "active=True", "active=False")]
        [InlineData(Modded, "no refusal", ".*Race load refused.*", "")]
        [InlineData(Modded, "the parts blamed", "reason=kerbin-changed mod:Kopernicus path", "reason=content-differs path")]
        [InlineData(Modded, "the save's first scene", "\\z", "[Race] Gate: race save raceId=race_1 \n")]
        [InlineData(Unscored, "no refusal", ".*Race load refused.*", "")]
        [InlineData(Unscored, "a question", "result=refuse", "result=warn")]
        [InlineData(Unscored, "a table that is not there", "reason=mods-not-allowed .* path", "reason=content-table-unknown path")]
        [InlineData(Unscored, "the mods not named", "reason=mods-not-allowed .* path", "reason=content-differs The tech tree has no Start. path")]
        [InlineData(Unscored, "the sites moved first", "\\A", "[RaceSites] Reconcile: scene=start-SPACECENTER applied=stock\n")]
        public void ADefect_TurnsTheLaneRed(string lane, string defect, string line, string instead)
        {
            string text = Fly(lane), changed = Regex.Replace(text, line, instead);
            Assert.True(Passes(lane, text), lane);
            Assert.NotEqual(text, changed);
            Assert.False(Passes(lane, changed), defect + " passes the lane");
        }

        /// <summary>Until the real table is in the build, which RACE-15 and RACE-17 need, they are red and RACE-16 is not.</summary>
        [Theory]
        [InlineData(Modded, true)]
        [InlineData(Unscored, false)]
        public void WithoutTheTable_OnlyTheChangedKerbinIsRefusedAsItsLaneSays(string lane, bool passes)
        {
            RaceContentTables.ExtraForTesting = null;
            Assert.Equal(passes || RaceContentTables.IsKnown(RaceOverlays.ContentTableId), Passes(lane, Fly(lane)));
        }
    }
}
