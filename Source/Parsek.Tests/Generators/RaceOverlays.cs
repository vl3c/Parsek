using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// The committed race overlays under <c>harness/fixtures/race-overlay/</c> (multiplayer T-48), by
    /// <c>&lt;race&gt;/slot&lt;site&gt;</c>: what a player's save has of a race and a single-player save has not,
    /// made by the code that seats a player who starts over (<see cref="RaceJoinPlan"/>).
    /// </summary>
    internal static class RaceOverlays
    {
        // As typed: the plan takes no brace, and staging looks for the harness's own token.
        private const string Folder = "C:/raceShared", Token = "${raceShared}";

        /// <summary>
        /// The table is named here and is not the newest one: the committed files stay as they are when the
        /// mod gets another.
        /// </summary>
        internal const string ContentTableId = "race-content-1";

        /// <summary>
        /// The made-up table under that id: a build without the real one knows it as
        /// <see cref="RaceContentTables.ExtraForTesting"/>.
        /// </summary>
        internal static RaceContentTable Table()
        {
            RaceContentTable table = SyntheticRaceContent.Table();
            table.Id = ContentTableId;
            return table;
        }

        internal static readonly SortedDictionary<string, Func<SortedDictionary<string, byte[]>>> All =
            new SortedDictionary<string, Func<SortedDictionary<string, byte[]>>>(StringComparer.Ordinal)
        {
            // RACE-17: with gameplay mods, and the creator turned "allow play without scoring" off.
            { "career-mods-no-unscored/slot1", () => Files(Race("CAREER", false).WithMods(RaceFixtureFolders.StockMinimalMods), 1) },
            // RACE-16, RACE-28: no gameplay mods, and the switch is off as well.
            { "career-no-unscored/slot1", () => Files(Race("CAREER", false), 1) },
            // RCA-k and RCB-k, the race campaign: they say what its first folder, campaign-start, says.
            { "cs-career/slot0", () => Files(RaceFixtureFolders.CampaignStart(), 0) },
            { "cs-career/slot2", () => Files(RaceFixtureFolders.CampaignStart(), 2) },
            // RACE-26: Bob's save of the same race with "No retakes".
            { "cs-career-noretakes/slot2", () => Files(RaceFixtureFolders.CampaignNoRetakes(), 2) },
            // RACE-15: no part set but the base game's counts.
            { "sandbox/slot0", () => Files(Race("SANDBOX", true), 0) },
        };

        private static RaceFolderBuilder Race(string mode, bool allowUnscoredPlay)
        {
            RaceFolderBuilder race = new RaceFolderBuilder().TestGame();
            race.Manifest.GameMode = mode;
            race.Manifest.ContentTableId = ContentTableId;
            race.Manifest.AllowUnscoredPlay = allowUnscoredPlay;
            race.Player("Ana");
            race.Player("Bob");
            return race;
        }

        private static SortedDictionary<string, byte[]> Files(RaceFolderBuilder race, int slot)
        {
            var shared = new InMemoryRaceFolder();
            race.WriteTo(shared);
            RaceJoinView view;
            RaceJoinPlan plan;
            string reason;
            var request = new RaceJoinRequest { SharedFolderPath = Folder, StartOverPlayerId = race.Players.Single(p => p.Look.SiteSlot == slot).Id, SaveName = "race" };
            if (!RaceJoinView.TryRead(shared, out view, out reason)
                || !RaceJoinPlan.TryBuild(request, view, RaceSetupInstall(race), taken => false, out plan, out reason))
                throw new InvalidOperationException(reason);

            // As ParsekRaceSetup's Mark puts it into a new save.
            var named = new ConfigNode("SCENARIO");
            named.AddValue("name", RaceFormat.ScenarioModuleName);
            var proto = new ProtoScenarioModule(named);
            proto.SetTargetScenes(((KSPScenario)Attribute.GetCustomAttribute(typeof(ParsekRaceScenario), typeof(KSPScenario))).TargetScenes);
            RaceLinkCodec.Write(proto.GetData(), plan.Link);
            var root = new ConfigNode();
            root.AddNode(proto.GetData());

            string local = Encoding.UTF8.GetString(plan.LocalFile), tokened = local.Replace(Folder, Token);
            if (tokened == local)
                throw new InvalidDataException("no folder in " + RaceManifestCodec.LocalFileName);
            var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
            {
                { "race-scenario.cfg", RaceFolderBuilder.Cfg(root) },
                { "Race/" + RaceManifestCodec.RaceFileName, plan.RaceFile },
                { "Race/" + RaceManifestCodec.LocalFileName, Encoding.UTF8.GetBytes(tokened) },
                { "Race/" + RaceSession.OwnPlayerPath, plan.PlayerFile },
            };
            if (plan.ContentFile != null)
                files.Add("Race/" + RaceGameTable.FileName, plan.ContentFile);
            return files;
        }

        private static RaceInstall RaceSetupInstall(RaceFolderBuilder race)
        {
            RaceInstall install = RaceJoinPlanTests.Install();
            install.GameMode = race.Manifest.GameMode;
            install.Mods = RaceModCheck.ModsOf(race.Manifest.ContentTableId)
                .Select(m => new RaceInstalledMod { Folder = m.Folder, Title = m.Title, Version = m.Version, IsGameplay = true }).ToList();
            install.Difficulty = race.Manifest.Difficulty;
            return install;
        }
    }
}
