using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Which space center stands when (multiplayer R2-01, design 7.3, 15.7): the pure decision, its
    /// log line, and every way from one scene or save to another. The ways are modelled after the
    /// decompiled KSP 1.12.5: what each leaves in <c>CurrentGame</c>, the flight cache and
    /// <c>onGameStatePostLoad</c> when it asks for the scene, which is all the host has to go by.
    /// </summary>
    [Collection("Sequential")]
    public class RaceSitesTests : IDisposable
    {
        private const string Table = RaceFormat.SiteTableKerbinEquator1;
        private readonly List<string> logLines = new List<string>();
        private readonly FakeRaceSitesWorld kerbin = new FakeRaceSitesWorld();

        public RaceSitesTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekGameModeGate.ResetForTesting();
            RaceSites.WorldForTesting = kerbin;
            BackToStock();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            kerbin.Fails = null;
            BackToStock();
            RaceSites.WorldForTesting = null;
            ParsekGameModeGate.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static void BackToStock()
        {
            RaceGate.Clear(out _);
            RaceSites.Reconcile(SitesState.Stock, "test");
        }

        private string[] SitesLines() => logLines.Where(l => l.Contains("[RaceSites]") && !l.Contains("Kerbin read:")).ToArray();

        // ------------------------------------------------------------------ the decision

        [Theory]
        [InlineData(-1, -1, "Nothing", -1)]
        [InlineData(-1, 0, "Apply", 0)]
        [InlineData(-1, 2, "Apply", 2)]
        [InlineData(0, 0, "Nothing", 0)]
        [InlineData(2, 2, "Nothing", 2)]
        [InlineData(0, -1, "Restore", -1)]
        [InlineData(2, -1, "Restore", -1)]
        [InlineData(2, 1, "RestoreThenApply", 1)]
        [InlineData(0, 3, "RestoreThenApply", 3)]
        [InlineData(3, 0, "RestoreThenApply", 0)]
        public void Decide_Table(int applied, int wanted, string action, int result)
        {
            SitesDecision d = RaceSitesPlan.Decide(Slot(applied), Slot(wanted));
            Assert.Equal(action, d.Action.ToString());
            Assert.True(d.Result.SameAs(Slot(result)), d.Result.ToString());
            Assert.Null(d.Reason);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(2)]
        public void Decide_AnUnknownTable_IsRefused_AndChangesNothing(int applied)
        {
            SitesDecision d = RaceSitesPlan.Decide(Slot(applied), new SitesState("kerbin-equator-9", 2));
            Assert.Equal(SitesAction.Refuse, d.Action);
            Assert.True(d.Result.SameAs(Slot(applied)));
            Assert.Equal("unknown-site-table", d.Reason);
        }

        private static SitesState Slot(int slot) => slot < 0 ? SitesState.Stock : new SitesState(Table, slot);

        // ------------------------------------------------------------------ the log line

        /// <summary>Lane RACE-1 asserts these lines.</summary>
        [Fact]
        public void ReconcileLines_OnePerSceneOfARace_AndTheMainMenuAfterIt()
        {
            var game = new Session();
            game.Resume(RaceSlot2);
            game.Launch();
            game.MainMenu();
            game.Resume(RaceSlot1);
            game.SeamLoad(RaceSlot2);
            game.SeamLoad(SinglePlayer);
            Assert.Equal(new[]
            {
                "Reconcile: scene=SPACECENTER applied=stock wanted=kerbin-equator-1/2 action=Apply",
                "Reconcile: scene=FLIGHT applied=kerbin-equator-1/2 wanted=kerbin-equator-1/2 action=Nothing",
                "Reconcile: scene=MAINMENU applied=kerbin-equator-1/2 wanted=stock action=Restore",
                "Reconcile: scene=SPACECENTER applied=stock wanted=kerbin-equator-1/1 action=Apply",
                "Reconcile: scene=SPACECENTER applied=kerbin-equator-1/1 wanted=kerbin-equator-1/2 action=RestoreThenApply",
                "Reconcile: scene=SPACECENTER applied=kerbin-equator-1/2 wanted=stock action=Restore",
            }, SitesLines().Where(l => l.Contains("Reconcile:")).Select(l => l.Substring(l.IndexOf("Reconcile:", StringComparison.Ordinal))).ToArray());
            Assert.All(SitesLines(), l => Assert.Contains("[INFO]", l));
        }

        [Fact]
        public void EachChangeIsLoggedOnce_WithWhereTheHomeSiteIs()
        {
            var game = new Session();
            game.Resume(RaceSlot2);
            game.Launch();
            game.SeamLoad(RaceSlot1);
            game.MainMenu();
            string[] done = SitesLines().Where(l => l.Contains("Sites ")).ToArray();
            Assert.Equal(3, done.Length);
            Assert.Contains("[INFO][RaceSites] Sites applied: table=kerbin-equator-1 home=2 lat=-0.0740 lon=18.8000 height=520.0 ms=", done[0]);
            Assert.Contains("Sites applied: table=kerbin-equator-1 home=1 lat=-0.0740 lon=106.7000 height=135.0 ms=", done[1]);
            Assert.Contains("Sites restored to stock: scene=MAINMENU ms=", done[2]);
        }

        /// <summary>Kerbin that cannot take the sites stays stock, says why, and is asked again at
        /// the next scene request.</summary>
        [Fact]
        public void AFailedApply_LeavesStockKerbin_AndIsTriedAgain()
        {
            var game = new Session();
            kerbin.Fails = "add-ground";
            game.Resume(RaceSlot2);
            Assert.Contains(SitesLines(), l => l.Contains("[WARN]")
                && l.Contains("Sites apply failed at step=add-ground: refused add-ground; standing=stock"));
            Assert.Empty(kerbin.Ground);
            kerbin.Fails = null;
            game.Launch();
            AssertSites(RaceSlot2, "the next scene");
            Assert.Equal(new[] { 1, 2, 3 }, kerbin.Ground);
        }

        // ------------------------------------------------------------------ the refused load

        private static string RefuseStart(Save save) => ParsekRaceBoot.RefuseStart(save.Facts(), "SPACECENTER");

        /// <summary>The start sets the sites up, so that the scene request finds them standing.</summary>
        [Fact]
        public void TheStartOfARaceSave_SetsUpItsSites()
        {
            Assert.Null(RefuseStart(RaceSlot2));
            Assert.Equal(2, kerbin.Home);
            int steps = kerbin.Steps.Count;
            Assert.Null(RefuseStart(RaceSlot2));
            Assert.Equal(steps, kerbin.Steps.Count);
            Assert.False(RaceGate.HasRaceMark);
        }

        /// <summary>
        /// Left on by a game Parsek leaves alone, the cheat would read as a mod's Kerbin. It is put back
        /// before Kerbin is read, and no other game's start touches it.
        /// </summary>
        [Fact]
        public void HackGravityLeftOn_IsPutBackBeforeKerbinIsRead()
        {
            double stock = kerbin.Kerbin.GravParameter;
            kerbin.Kerbin.GravParameter = stock * 0.1;
            GravityHackDetector.RestoreOverrideForTesting = site =>
            {
                Assert.Equal("RaceLoad", site);
                kerbin.Kerbin.GravParameter = stock;
                return 1;
            };
            try
            {
                Assert.Null(RefuseStart(Mission));
                Assert.Null(RefuseStart(SinglePlayer));
                Assert.Equal(stock * 0.1, kerbin.Kerbin.GravParameter);
                Assert.Null(RefuseStart(RaceSlot2));
                Assert.Equal(2, kerbin.Home);
            }
            finally
            {
                GravityHackDetector.ResetForTesting();
            }
        }

        [Fact]
        public void ASinglePlayerSaveAndAMissionWithAMark_StartUnasked()
        {
            Save missionMark = AllSaves.Single(s => s.Name == "mission with a mark");
            kerbin.Kerbin.PlanetMod = "KSCSwitcher";
            Assert.Null(RefuseStart(SinglePlayer));
            Assert.Null(RefuseStart(Mission));
            Assert.Null(RefuseStart(missionMark));
            Assert.Empty(kerbin.Steps);
            Assert.Empty(logLines);
        }

        [Fact]
        public void OnAChangedKerbin_NoRaceSaveStarts_AndNothingIsBuilt()
        {
            kerbin.Kerbin.PlanetMod = "KSCSwitcher";
            Assert.Equal("kerbin-changed mod:KSCSwitcher", RefuseStart(RaceSlot0));
            Assert.Equal("kerbin-changed mod:KSCSwitcher", RefuseStart(RaceSlot2));
            Assert.Empty(kerbin.Steps);
            Assert.Contains(SitesLines(), l => l.Contains("[WARN]") && l.Contains("Reconcile: scene=start-SPACECENTER applied=stock wanted="
                + Table + "/2 action=Refuse reason=kerbin-changed mod:KSCSwitcher"));
        }

        [Fact]
        public void AKerbinThatDoesNotRead_IsAChangedOne()
        {
            kerbin.Kerbin = null;
            string difference;
            Assert.False(RaceSites.CheckKerbinStock(out difference));
            Assert.Equal("unreadable:NullReferenceException", difference);
        }

        /// <summary>The moved space center is what a race makes of stock Kerbin, not a change of it.</summary>
        [Fact]
        public void WhileSitesStand_KerbinPassed()
        {
            Assert.Null(RefuseStart(RaceSlot2));
            kerbin.Kerbin = null;
            string difference;
            Assert.True(RaceSites.CheckKerbinStock(out difference));
            Assert.Null(RefuseStart(RaceSlot1));
        }

        [Theory]
        [InlineData("add-ground")]
        [InlineData("move-home")]
        [InlineData("build-copies")]
        public void SitesThatCannotBeSetUp_RefuseTheStart_AndLeaveStockKerbin(string step)
        {
            kerbin.Fails = step;
            Assert.Equal("site-setup-failed " + step + ": refused " + step, RefuseStart(RaceSlot2));
            kerbin.Fails = null;
            Assert.Equal(0, kerbin.Home);
            Assert.Empty(kerbin.Ground);
            Assert.Empty(kerbin.Copies);
            Assert.Null(RefuseStart(RaceSlot2));
        }

        [Fact]
        public void AMarkThatDoesNotRead_IsRefusedAtTheStart()
        {
            Save newer = Race("newer", "race_a", "2");
            newer.Mark.SetValue(RaceLinkCodec.KeyRaceLinkFormat, "99");
            Assert.Equal("link-newer", RefuseStart(newer));
            Save damaged = Race("damaged", "race_a", "2");
            damaged.Mark.RemoveValue(RaceLinkCodec.KeyRaceId);
            Assert.StartsWith("link-invalid:", RefuseStart(damaged));
            Save otherTable = Race("other table", "race_a", "2");
            otherTable.Mark.SetValue(RaceLinkCodec.KeySiteTableId, "kerbin-equator-9");
            Assert.Equal("unknown-site-table", RefuseStart(otherTable));
            Assert.Empty(kerbin.Steps);
        }

        [Theory]
        [InlineData("link-newer", "It was made with a newer version of Parsek.")]
        [InlineData("unknown-site-table", "It was made with a newer version of Parsek.")]
        [InlineData("kerbin-changed mod:KSCSwitcher", "A mod changes Kerbin in this KSP. A multiplayer game needs KSP's own Kerbin.")]
        [InlineData("site-setup-failed move-home: no-space-center", "Its space centers could not be set up.")]
        [InlineData("link-invalid:raceId", "Its multiplayer data cannot be read.")]
        [InlineData("content-table-unknown", "It was made with a newer version of Parsek.")]
        [InlineData("content-differs Mun is made of cheese.", "This KSP is not the one this game was made for: "
            + "Mun is made of cheese.")]
        [InlineData("content-not-confirmed", "This KSP is not the one this game was made for, so your flights would not score. "
            + "Open it from the main menu to choose.")]
        public void TheMessage_SaysWhy(string reason, string why)
        {
            Assert.Equal("This multiplayer save was not loaded, and nothing in it was changed. " + why,
                RaceLoadRefusal.MessageFor(reason));
        }

        /// <summary>The camera goes down by the site's height over the stock KSC's, is asked for
        /// until it is there, and stays alone at the stock KSC and in a single-player save.</summary>
        [Fact]
        public void TheCamera_FollowsTheHomeSite()
        {
            var game = new Session();
            Assert.True(RaceSites.LowerCamera());
            game.Resume(RaceSlot0);
            Assert.True(RaceSites.LowerCamera());
            Assert.Empty(kerbin.Lowered);
            game.SeamLoad(RaceSlot2);
            kerbin.CameraStands = false;
            Assert.False(RaceSites.LowerCamera());
            kerbin.CameraStands = true;
            Assert.True(RaceSites.LowerCamera());
            Assert.Equal(new[] { 454.0, 454.0 }, kerbin.Lowered);
        }

        [Fact]
        public void ASinglePlayerSession_LogsNothing_AndTouchesNothing()
        {
            var game = new Session();
            foreach (Save save in new[] { SinglePlayer, SinglePlayerInert, Mission })
            {
                game.Resume(save);
                foreach (Action<Session> way in WaysInsideASave.Values)
                    way(game);
                game.MainMenu();
            }
            Assert.Empty(SitesLines());
            Assert.Empty(kerbin.Steps);
        }

        // ------------------------------------------------------------------ every way in

        [Fact]
        public void EveryWayBetweenSavesAndScenes_EndsWithTheSitesOfTheSaveEntered()
        {
            int checks = 0;
            foreach (Save from in AllSaves)
                foreach (Save to in AllSaves)
                    foreach (KeyValuePair<string, Action<Session, Save>> between in WaysBetweenSaves)
                    {
                        BackToStock();
                        var game = new Session();
                        game.Resume(from);
                        between.Value(game, to);
                        AssertSites(to, from.Name + " -> " + between.Key + " -> " + to.Name);
                        foreach (KeyValuePair<string, Action<Session>> inside in WaysInsideASave)
                        {
                            inside.Value(game);
                            AssertSites(to, from.Name + " -> " + between.Key + " -> " + to.Name + ", " + inside.Key);
                            checks++;
                        }
                        game.MainMenu();
                        AssertSites(null, "main menu after " + to.Name);
                    }
            Assert.Equal(AllSaves.Length * AllSaves.Length * WaysBetweenSaves.Count * WaysInsideASave.Count, checks);
            // No scene was ever built for a game other than the one it then loaded.
            Assert.DoesNotContain(logLines, l => l.Contains("Loaded game wants other sites"));
        }

        /// <summary>
        /// Whoever has a craft in the world keeps his space center (R1-27). Without a planetarium, as in the
        /// editor, there are no live vessels and the saved ones count; when neither is there he keeps it too.
        /// </summary>
        [Theory]
        [InlineData("Ship", null, true)]
        [InlineData("SpaceObject", null, false)]
        [InlineData("", null, false)]
        [InlineData("", "Ship", false)]
        [InlineData(null, "Ship", true)]
        [InlineData(null, "SpaceObject,Unknown", false)]
        [InlineData(null, "SpaceObject,EVA", true)]
        [InlineData(null, "", false)]
        [InlineData(null, null, true)]
        public void ACraftInTheWorld_IsLookedForWhereTheSceneHasThem(string live, string saved, bool own)
        {
            IEnumerable<KeyValuePair<uint, VesselType>> Read(string types) => types?.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => new KeyValuePair<uint, VesselType>(4000000001, (VesselType)Enum.Parse(typeof(VesselType), t)));
            Assert.Equal(own, ParsekRaceBoot.AnyOwnCraft(Read(live), Read(saved)));
        }

        /// <summary>
        /// The later of two on one site moves (multiplayer R1-27). The scene that stands stays as it was built.
        /// After it every way into a save of this folder leads to the new site, though the save itself still has
        /// the old one: a quickload to before the move is such a save.
        /// </summary>
        [Fact]
        public void AfterAMove_EveryWayIn_LeadsToTheNewSite()
        {
            foreach (KeyValuePair<string, Action<Session>> inside in WaysInsideASave)
            {
                BackToStock();
                Save save = Race("moves", "race_a", "2");
                save.Files = new InMemoryRaceFolder().With("local.cfg", InMemoryRaceFolder.LocalCfg());
                var game = new Session();
                game.Resume(save);
                game.Launch();
                game.Go(GameScenes.SPACECENTER);
                ConfigNode local = InMemoryRaceFolder.LocalCfg();
                local.AddNode(RaceManifestCodec.WriteMoved(RaceGate.CurrentLink.PlayerId, 3));
                save.Files.With("local.cfg", local);
                AssertSites(save, "the scene it moved in");

                save.Slot = 3;
                logLines.Clear();
                inside.Value(game);
                AssertSites(save, inside.Key);
                Assert.Equal("2", save.Mark.GetValue(RaceLinkCodec.KeySiteSlot));
                Assert.Single(logLines, l => l.Contains("Gate: transition switched"));
                Assert.DoesNotContain(logLines, l => l.Contains("corrected after load from=race") && l.Contains("/2"));
                game.MainMenu();
                BackToStock();
                Assert.Null(RefuseStart(save));
                AssertSites(save, "the start of " + inside.Key);
            }
        }

        /// <summary>
        /// A race whose site table this build does not know, reached although it should have been
        /// refused: nothing is changed, every line warns, and the next save gets its own sites.
        /// </summary>
        [Fact]
        public void ARefusedRace_ChangesNothing_AndTheNextSaveIsRight()
        {
            Save unknown = Race("unknown table", "race_x", "1");
            unknown.Mark.SetValue(RaceLinkCodec.KeySiteTableId, "kerbin-equator-9");

            var game = new Session();
            game.Resume(RaceSlot2);
            logLines.Clear();
            game.SeamLoad(unknown);
            string line = Assert.Single(SitesLines());
            Assert.Contains("[WARN]", line);
            Assert.EndsWith("applied=kerbin-equator-1/2 wanted=kerbin-equator-9/1 action=Refuse reason=unknown-site-table", line);
            game.MainMenu();
            AssertSites(null, "main menu after the refusal");
            game.Resume(SinglePlayer);
            AssertSites(SinglePlayer, "single player after the refusal");
        }

        /// <summary>A load turned back before its scene request (stock's own refusals, and the one
        /// R2-02 adds) leaves the sites alone, and its announced game is not taken for the next.</summary>
        [Fact]
        public void ALoadThatAsksForNoScene_ChangesNothing()
        {
            var game = new Session();
            game.TurnedBack(RaceSlot2);
            AssertSites(null, "turned back at the main menu");
            game.Resume(SinglePlayer);
            game.TurnedBack(RaceSlot1);
            AssertSites(SinglePlayer, "turned back in game");
            game.Go(GameScenes.EDITOR);
            AssertSites(SinglePlayer, "the scene after it");
            Assert.Empty(SitesLines());
            Assert.Empty(kerbin.Steps);
        }

        /// <summary>The net under the model: a scene built for the wrong game is warned about once,
        /// and the next scene request puts the sites right.</summary>
        [Fact]
        public void AWrongGameAtTheRequest_IsWarnedAbout_AndTheNextSceneIsRight()
        {
            var game = new Session();
            game.Resume(RaceSlot2);
            game.UnannouncedLoad(SinglePlayer);
            Assert.Contains("[WARN]", SitesLines().Last());
            Assert.EndsWith("Loaded game wants other sites: scene=SPACECENTER applied=kerbin-equator-1/2 "
                + "wanted=stock due=Restore (at the next scene request)", SitesLines().Last());
            game.Go(GameScenes.EDITOR);
            AssertSites(SinglePlayer, "the scene after it");
        }

        /// <summary>
        /// Whether Parsek is off in a save goes by its folder, and at every Resume stock still names
        /// the previous save's folder when it announces the game. Read at that moment, a race
        /// resumed after a save Parsek is held off in would start with the race inactive, and the
        /// held save after any other would start with it active.
        /// </summary>
        [Fact]
        public void AResume_IsJudgedByTheFolderItEnters_NotByThePreviousSaves()
        {
            Save held = Race("race b slot 1, Parsek off", "race_b", "1");
            held.Inert = true;
            var game = new Session();
            game.Resume(held);
            game.MainMenu();
            // The hold outlives the main menu; only a load releases it.
            Assert.True(PreParsekBackup.IsHoldActiveFor(held.Name));
            AssertRequestStandsAfterTheLoad(game, RaceSlot2, active: true);

            game.MainMenu();
            PreParsekBackup.ArmHold(held.Name, "test");
            AssertRequestStandsAfterTheLoad(game, held, active: false);
        }

        private void AssertRequestStandsAfterTheLoad(Session game, Save save, bool active)
        {
            logLines.Clear();
            game.Resume(save);
            Assert.Contains("mark=True active=" + active, Assert.Single(logLines, l => l.Contains("Gate: race save")));
            Assert.DoesNotContain(logLines, l => l.Contains("corrected after load"));
        }

        private void AssertSites(Save save, string where)
        {
            SitesState expected = save == null || save.Slot < 0 ? SitesState.Stock : new SitesState(Table, save.Slot);
            SitesDecision standing = RaceSites.Reconcile(expected, "assert");
            Assert.True(standing.Action == SitesAction.Nothing, where + ": not " + expected + ", " + standing.Action);
            Assert.True(kerbin.Home == expected.HomeSlot, where + ": the space center is at site " + kerbin.Home);
        }

        // ------------------------------------------------------------------ the saves

        private sealed class Save
        {
            /// <summary>Also its save folder.</summary>
            internal string Name;
            internal ConfigNode Mark;
            internal Game.Modes Mode = Game.Modes.CAREER;
            /// <summary>Its load turns Parsek off in the folder it is loaded from.</summary>
            internal bool Inert;
            /// <summary>The home slot its sites belong to; -1 for stock Kerbin.</summary>
            internal int Slot = -1;

            /// <summary>Its race directory; null: it has none.</summary>
            internal InMemoryRaceFolder Files;

            internal ParsekRaceBoot.GameFacts Facts() => ParsekRaceBoot.FactsOf(Mark, Mode, Files);

            internal ConfigNode GameNode()
            {
                var game = new ConfigNode("GAME");
                game.AddValue("Mode", Mode.ToString());
                if (Mark != null)
                    game.AddNode(Mark);
                return game;
            }
        }

        private static Save Race(string name, string raceId, string slot)
        {
            ConfigNode mark = RaceLinkCodecTests.BuildLinkNode();
            mark.SetValue(RaceLinkCodec.KeyRaceId, raceId);
            mark.SetValue(RaceLinkCodec.KeySiteSlot, slot);
            return new Save { Name = name, Mark = mark, Slot = int.Parse(slot) };
        }

        private static readonly Save SinglePlayer = new Save { Name = "single player" };
        private static readonly Save SinglePlayerInert = new Save { Name = "single player, Parsek off", Inert = true };
        private static readonly Save Mission = new Save { Name = "mission", Mode = Game.Modes.MISSION };
        private static readonly Save RaceSlot0 = Race("race a slot 0", "race_a", "0");
        private static readonly Save RaceSlot1 = Race("race a slot 1", "race_a", "1");
        private static readonly Save RaceSlot2 = Race("race a slot 2", "race_a", "2");

        private static readonly Save[] AllSaves = BuildSaves();

        private static Save[] BuildSaves()
        {
            Save inert = Race("race a slot 2, Parsek off", "race_a", "2");
            inert.Inert = true;
            // A mark in a game mode Parsek never runs in is no race (RaceGate, inactive-mode).
            Save missionMark = Race("mission with a mark", "race_a", "2");
            missionMark.Mode = Game.Modes.MISSION;
            missionMark.Slot = -1;
            return new[]
            {
                SinglePlayer, SinglePlayerInert, Mission, RaceSlot1, RaceSlot2, inert, missionMark,
                Race("race a slot 0", "race_a", "0"), Race("race b slot 2", "race_b", "2"),
            };
        }

        // ------------------------------------------------------------------ the ways

        private static readonly Dictionary<string, Action<Session, Save>> WaysBetweenSaves =
            new Dictionary<string, Action<Session, Save>>
            {
                ["main menu, Resume"] = (g, s) => { g.MainMenu(); g.Resume(s); },
                ["main menu, a new game"] = (g, s) => { g.MainMenu(); g.SeamLoad(s); },
                ["main menu, a flight save"] = (g, s) => { g.MainMenu(); g.ResumeInFlight(s); },
                ["main menu, a turned back load first"] = (g, s) => { g.MainMenu(); g.TurnedBack(RaceSlot1); g.Resume(s); },
                ["a direct load in game (seam LoadGame, Game.Start)"] = (g, s) => g.SeamLoad(s),
                // The file can come from another save's folder, copied by hand.
                ["quickload of a Space Center save"] = (g, s) => g.QuickloadAtSpaceCenter(s),
                ["quickload of a flight save"] = (g, s) => g.QuickloadInFlight(s),
                ["a flight first, then a quickload of a Space Center save"] = (g, s) => { g.Launch(); g.QuickloadAtSpaceCenter(s); },
            };

        private static readonly Dictionary<string, Action<Session>> WaysInsideASave =
            new Dictionary<string, Action<Session>>
            {
                ["editor"] = g => g.Go(GameScenes.EDITOR),
                ["launch"] = g => g.Launch(),
                ["revert to launch"] = g => g.RevertToLaunch(),
                ["revert to editor"] = g => g.RevertToEditor(),
                ["launch again"] = g => g.Launch(),
                ["flight quickload"] = g => g.QuickloadInFlight(g.Current),
                ["back to the Space Center"] = g => g.Go(GameScenes.SPACECENTER),
                ["Tracking Station"] = g => g.Go(GameScenes.TRACKSTATION),
                ["fly a vessel"] = g => g.Launch(),
                ["quickload of a Space Center save"] = g => g.QuickloadAtSpaceCenter(g.Current),
                ["rewind"] = g => g.Rewind(),
                ["Re-Fly"] = g => g.StartAndFocus(g.Current),
                ["Mission Rewatch"] = g => { g.Rewind(); g.StartAndFocus(g.Current); },
                ["Mission Rewatch return"] = g => g.Rewind(),
                ["teleport test mode, Parsek off"] = g => { g.WithParsekOff(x => { x.StartAndFocus(x.Current); x.Go(GameScenes.SPACECENTER); }); },
                ["teleport test mode left"] = g => g.StartAndFocus(g.Current),
            };

        /// <summary>One KSP process: the statics stock leaves behind at each scene request, the save
        /// folder included.</summary>
        private sealed class Session
        {
            private readonly ParsekRaceBoot boot = new ParsekRaceBoot();
            private Save flightCache;
            private FlightDriver.StartupBehaviours startup = FlightDriver.StartupBehaviours.NEW_FROM_FILE;
            private ParsekRaceBoot.AnnouncedGame announced;
            private int announcedFrame = -1;
            private int frame;

            internal Session()
            {
                Enter("the save before");
            }

            private static void Enter(string folder) => ParsekGameModeGate.SaveFolderOverrideForTesting = folder;

            private static bool ParsekIsOff
                => PreParsekBackup.IsHoldActiveFor(ParsekGameModeGate.SaveFolderOverrideForTesting);

            /// <summary>The host's handler: what it keeps is what it can know at this moment.</summary>
            private void Announce(Save save)
            {
                announced = ParsekRaceBoot.ReadAnnouncedGame(save.GameNode());
                announcedFrame = frame;
            }

            internal Save Current { get; private set; }

            /// <summary>The request, then the load of <paramref name="entered"/> by the new scene.</summary>
            private void Request(GameScenes scene, Save entered, bool misread = false)
            {
                Save read = ParsekRaceBoot.EntersFlightCache(scene, startup) ? flightCache ?? Current : Current;
                boot.DecideAtRequest(scene, scene == GameScenes.MAINMENU
                    ? default(ParsekRaceBoot.GameFacts)
                    : ParsekRaceBoot.Entered(scene, announced, announcedFrame == frame, read.Facts(), entered.Files));
                announced = default(ParsekRaceBoot.AnnouncedGame);
                frame++;
                Current = entered;
                if (!misread)
                    Assert.Equal(entered != null && entered.Slot >= 0 && !ParsekIsOff, RaceGate.IsRaceActive);
                if (entered == null)
                    return;
                // ParsekScenario.OnLoad.
                if (entered.Inert)
                    PreParsekBackup.ArmHold(ParsekGameModeGate.SaveFolderOverrideForTesting, "test");
                else
                    PreParsekBackup.ClearHold("test");
                if (scene == GameScenes.FLIGHT)
                    flightCache = entered;
                ParsekRaceBoot.ApplyAfterLoad(ParsekRaceBoot.DecideFor(entered.Facts()), scene.ToString());
                RaceSites.CheckLoadedGame(ParsekRaceBoot.WantedSites(), scene.ToString());
            }

            /// <summary>MainMenu.Start clears both games.</summary>
            internal void MainMenu()
            {
                Request(GameScenes.MAINMENU, null);
                flightCache = null;
            }

            /// <summary>Leave for a scene of the same save: persistent.sfs is written, then read.</summary>
            internal void Go(GameScenes scene) => Request(scene, Current);

            /// <summary>MainMenu.OnLoadDialogPipelineFinished: the game is announced before
            /// <c>HighLogic.SaveFolder</c> is set, so the folder is still the previous save's.</summary>
            internal void Resume(Save save)
            {
                Current = save;
                Announce(save);
                Enter(save.Name);
                Request(GameScenes.SPACECENTER, save);
            }

            internal void ResumeInFlight(Save save)
            {
                Current = save;
                Announce(save);
                Enter(save.Name);
                StartAndFocus(save);
            }

            /// <summary>The seam's LoadGame and NewGame, and stock's new game: CurrentGame and the
            /// folder are set, nothing is announced.</summary>
            internal void SeamLoad(Save save)
            {
                Current = save;
                Enter(save.Name);
                Request(GameScenes.SPACECENTER, save);
            }

            /// <summary>FlightDriver.StartWithNewLaunch and StartAndFocusVessel(string, int): the
            /// cache still holds an older flight until the scene's Start.</summary>
            internal void Launch()
            {
                startup = FlightDriver.StartupBehaviours.NEW_FROM_FILE;
                Request(GameScenes.FLIGHT, Current);
            }

            /// <summary>FlightDriver.StartAndFocusVessel(Game, int).</summary>
            internal void StartAndFocus(Save save)
            {
                flightCache = save;
                startup = FlightDriver.StartupBehaviours.RESUME_SAVED_CACHE;
                Request(GameScenes.FLIGHT, save);
            }

            internal void QuickloadInFlight(Save save)
            {
                Announce(save);
                StartAndFocus(save);
            }

            /// <summary>QuickSaveLoad.onQuickloadPipelineFinished, KSCPauseMenu.onPipelineFinished:
            /// CurrentGame is still the old game.</summary>
            internal void QuickloadAtSpaceCenter(Save save)
            {
                Announce(save);
                Request(GameScenes.SPACECENTER, save);
            }

            internal void RevertToLaunch()
            {
                Announce(Current);
                StartAndFocus(Current);
            }

            /// <summary>FlightDriver.RevertToPrelaunch.</summary>
            internal void RevertToEditor()
            {
                Announce(flightCache);
                Request(GameScenes.EDITOR, Current);
            }

            /// <summary>RewindLauncher: CurrentGame is set to the rewind save's game.</summary>
            internal void Rewind() => Request(GameScenes.SPACECENTER, Current);

            /// <summary>The save with Parsek switched off in it, then on again.</summary>
            internal void WithParsekOff(Action<Session> play)
            {
                Save on = Current;
                Current = new Save { Name = on.Name, Mark = on.Mark, Mode = on.Mode, Slot = on.Slot, Inert = true, Files = on.Files };
                play(this);
                Current = on;
            }

            /// <summary>Announced, then no scene request.</summary>
            internal void TurnedBack(Save save)
            {
                Announce(save);
                frame++;
            }

            /// <summary>No stock path does this: persistent.sfs replaced and the scene asked for
            /// with neither CurrentGame nor the event saying so.</summary>
            internal void UnannouncedLoad(Save save) => Request(GameScenes.SPACECENTER, save, misread: true);
        }
    }
}
