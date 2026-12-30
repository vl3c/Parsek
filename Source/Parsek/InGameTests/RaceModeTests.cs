using System.Collections;
using System.Collections.Generic;
using System.Linq;
using KSP.UI;
using TMPro;
using UnityEngine.UI;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live proof of the race mark and the race gate (multiplayer R1-03, R1-04, R1-24, R1-25). The xUnit
    /// suite proves the codec, the module's verbatim round trip and the gate's decision table; only
    /// the real game proves what stock does with the proto, and what the live game hands the gate.
    /// Hosted by RACE-9 (a race save); the cells that need no race run in any save that has a
    /// persistent.sfs.
    /// </summary>
    public class RaceModeTests
    {
        private const string Tag = "RaceModeInGame";
        private const string ProbeRaceId = "race_r103probe00000000000000000000000";
        private const string ProbePlayerId = "p_r103probe000000000000000000000000";
        private const string ProbeUnknownKey = "r103FutureKey";
        private const string ProbeUnknownChild = "R103_FUTURE_CHILD";

        [InGameTest(Category = "RaceMode", Scene = GameScenes.SPACECENTER,
            Description = "A ParsekRaceScenario proto added to a scratch copy of the loaded game "
                + "survives stock's Game load, UpdateScenarioModules, Game.Save and a second load "
                + "byte-equal, unknown key and child included; in a race save the live module is "
                + "instantiated and writes its node back verbatim.")]
        public void MarkSurvivesSaveLoad()
        {
            string saveFolder = HighLogic.SaveFolder;
            if (HighLogic.CurrentGame == null || string.IsNullOrEmpty(saveFolder))
            {
                InGameAssert.Skip("requires a loaded game with a save folder");
                return;
            }
            ConfigNode root = GamePersistence.LoadSFSFile("persistent", saveFolder);
            ConfigNode gameNode = root != null ? root.GetNode("GAME") : null;
            if (gameNode == null)
            {
                InGameAssert.Skip("requires the save's persistent.sfs with a GAME node");
                return;
            }

            // The scratch game must not build vessels (protovessels register live pids) and
            // must carry exactly the probe mark.
            gameNode.RemoveNodes("FLIGHTSTATE");
            RemoveRaceScenarioNodes(gameNode);
            ConfigNode probe = BuildProbeNode();
            gameNode.AddNode(probe.CreateCopy());
            string expected = probe.ToString();

            // Stock Game(ConfigNode) looks for the GAME node inside the node it is given.
            var scratch = new Game(root);
            AssertProtoEquals(scratch, expected, "after new Game(node)");

            GamePersistence.UpdateScenarioModules(scratch);
            AssertProtoEquals(scratch, expected, "after GamePersistence.UpdateScenarioModules");

            var saved = new ConfigNode();
            scratch.Save(saved);
            ConfigNode savedGame = saved.GetNode("GAME");
            InGameAssert.IsNotNull(savedGame, "Game.Save must write a GAME node");
            List<ConfigNode> savedMarks = FindRaceScenarioNodes(savedGame);
            InGameAssert.AreEqual(1, savedMarks.Count, "Game.Save must write exactly one race mark");
            InGameAssert.AreEqual(expected, savedMarks[0].ToString(),
                "the race mark Game.Save wrote must equal the probe byte for byte");

            var reloaded = new Game(saved);
            AssertProtoEquals(reloaded, expected, "after a second new Game(saved node)");

            RaceLink parsed;
            string reason;
            InGameAssert.IsTrue(RaceLinkCodec.TryRead(savedMarks[0], out parsed, out reason),
                "the round-tripped mark must read: " + reason);
            InGameAssert.AreEqual(ProbeRaceId, parsed.RaceId, "round-tripped raceId");

            ParsekLog.Info(Tag, "MarkSurvivesSaveLoad: scratch round trip byte-equal ("
                + probe.values.Count + " values, " + probe.nodes.Count + " child)");

            CheckLiveModuleIfRaceSave();
        }

        /// <summary>
        /// In a race save (RACE-9): stock instantiated the module from its proto in this scene,
        /// and the module writes back exactly what it loaded.
        /// </summary>
        private static void CheckLiveModuleIfRaceSave()
        {
            ProtoScenarioModule proto = RaceTestContext.FindRaceProto(HighLogic.CurrentGame);
            if (proto == null)
            {
                ParsekLog.Info(Tag, "MarkSurvivesSaveLoad: no race mark in the loaded game; live half not run");
                return;
            }
            InGameAssert.IsTrue(proto.targetScenes.Contains(GameScenes.SPACECENTER),
                "the race mark proto must target SPACECENTER");
            var module = proto.moduleRef as ParsekRaceScenario;
            InGameAssert.IsNotNull(module,
                "stock must instantiate ParsekRaceScenario from the loaded race mark proto");
            InGameAssert.IsNotNull(module.Link, "the loaded race mark must read");

            var written = new ConfigNode("SCENARIO");
            module.Save(written);
            InGameAssert.AreEqual(proto.GetData().ToString(), written.ToString(),
                "the live module must write back the node it loaded");
            ParsekLog.Info(Tag, "MarkSurvivesSaveLoad: live module instantiated and verbatim, raceId="
                + module.Link.RaceId);
        }

        [InGameTest(Category = "RaceMode", Scene = GameScenes.SPACECENTER,
            Description = "In a loaded race save the race gate holds the save's own mark and answers "
                + "yes to both questions, decided from the live game.")]
        public void GateIsTrueInARaceSave()
        {
            ParsekRaceScenario module = RequireRunningRace();
            if (module == null)
                return;
            InGameAssert.IsTrue(RaceGate.HasRaceMark, "RaceGate.HasRaceMark in a race save");
            InGameAssert.IsTrue(RaceGate.IsRaceActive, "RaceGate.IsRaceActive in a race save with Parsek running");
            InGameAssert.IsTrue(RaceGate.SameLink(module.Link, RaceGate.CurrentLink),
                "the gate must hold the mark the live race scenario loaded");

            // Leaving for any scene but a resumed flight reads this same game, before its modules go.
            RaceGateDecision next = ParsekRaceBoot.DecideFor(ParsekRaceBoot.ReadEnteredGame(GameScenes.EDITOR));
            InGameAssert.IsTrue(next.IsRaceActive && RaceGate.SameLink(module.Link, next.Link),
                "a scene request from this save must decide the same race: " + next);
            ParsekLog.Info(Tag, "GateIsTrueInARaceSave: raceId=" + RaceGate.CurrentLink.RaceId);
        }

        [InGameTest(Category = "RaceMode", Scene = GameScenes.SPACECENTER,
            Description = "With Parsek inert in a race save (the off-timeline state set for this save), "
                + "HasRaceMark stays true and IsRaceActive turns false; both are true again after it.")]
        public void InertKeepsTheMark()
        {
            if (RequireRunningRace() == null)
                return;
            RaceLink link = RaceGate.CurrentLink;
            // One frame: nothing saves or leaves the scene while the state is set.
            OffTimelineMode.Enter(HighLogic.SaveFolder, null, 0.0, "RaceModeTests.InertKeepsTheMark");
            try
            {
                InGameAssert.IsTrue(ParsekGameModeGate.IsInertForCurrentGame, "the forced inert state must read inert");
                ParsekRaceBoot.ApplyAfterLoad(
                    ParsekRaceBoot.DecideFor(ParsekRaceBoot.ReadLoadedGame()), "RaceModeTests");
                InGameAssert.IsTrue(RaceGate.HasRaceMark, "HasRaceMark must hold while Parsek is inert");
                InGameAssert.IsFalse(RaceGate.IsRaceActive, "IsRaceActive must be false while Parsek is inert");
                InGameAssert.IsTrue(RaceGate.SameLink(link, RaceGate.CurrentLink), "the mark must be unchanged");
            }
            finally
            {
                OffTimelineMode.Clear("RaceModeTests.InertKeepsTheMark");
                ParsekRaceBoot.ApplyAfterLoad(
                    ParsekRaceBoot.DecideFor(ParsekRaceBoot.ReadLoadedGame()), "RaceModeTests");
            }
            InGameAssert.IsTrue(RaceGate.IsRaceActive, "the race must be active again after the inert state");
            ParsekLog.Info(Tag, "InertKeepsTheMark: mark held while inert, active again after");
        }

        [InGameTest(Category = "RaceMode", Scene = GameScenes.SPACECENTER,
            Description = "In a race save the race host has wired the race freeze to the live rewatch "
                + "answer and writes are allowed; with that answer forced to yes a write is refused and "
                + "logged once, and it is allowed again after.")]
        public void FrozenWhileRewatching()
        {
            if (RequireRunningRace() == null)
                return;
            string reason;
            InGameAssert.IsTrue(RaceFreeze.WritesAllowed(out reason), "writes before the forced rewatch: " + reason);

            var freezeLines = new List<string>();
            System.Action<string> previousObserver = ParsekLog.TestObserverForTesting;
            System.Func<bool> live = RaceFreeze.Install(() => true);
            try
            {
                InGameAssert.IsNotNull(live, "the race host must have wired the rewatch answer");
                ParsekLog.TestObserverForTesting = line =>
                {
                    if (line != null && line.Contains("[Race] Freeze:"))
                        freezeLines.Add(line);
                    if (previousObserver != null)
                        previousObserver(line);
                };
                InGameAssert.IsFalse(RaceFreeze.WritesAllowed(out reason), "a write during a rewatch must be refused");
                InGameAssert.AreEqual(RaceFreeze.ReasonRewatch, reason, "the refusal's reason");
                InGameAssert.IsFalse(RaceFreeze.WritesAllowed(out reason), "a second write must be refused too");
                RaceFreeze.Install(live);
                InGameAssert.IsTrue(RaceFreeze.WritesAllowed(out reason), "writes after the rewatch: " + reason);
            }
            finally
            {
                RaceFreeze.Install(live);
                RaceFreeze.WritesAllowed(out reason);
                ParsekLog.TestObserverForTesting = previousObserver;
            }
            InGameAssert.AreEqual(2, freezeLines.Count, "one log line when the freeze begins and one when it ends");
            InGameAssert.IsTrue(freezeLines[0].Contains("Freeze: on reason=rewatch"), freezeLines[0]);
            InGameAssert.IsTrue(freezeLines[1].Contains("Freeze: off after="), freezeLines[1]);
            ParsekLog.Info(Tag, "FrozenWhileRewatching: refused while rewatching, allowed after");
        }

        [InGameTest(Category = "RaceMode", Scene = GameScenes.SPACECENTER,
            Description = "A request for a flight resumed from FlightDriver.FlightStateCache reads that "
                + "game's race mark, a game stock announced in the same frame is read before HighLogic.CurrentGame, "
                + "and every other request, and an empty cache, reads HighLogic.CurrentGame.")]
        public void GateReadsTheGameBeingEntered()
        {
            string saveFolder = HighLogic.SaveFolder;
            ConfigNode root = HighLogic.CurrentGame == null || string.IsNullOrEmpty(saveFolder)
                ? null
                : GamePersistence.LoadSFSFile("persistent", saveFolder);
            ConfigNode gameNode = root != null ? root.GetNode("GAME") : null;
            if (gameNode == null)
            {
                InGameAssert.Skip("requires a loaded game with a persistent.sfs");
                return;
            }
            gameNode.RemoveNodes("FLIGHTSTATE");
            RemoveRaceScenarioNodes(gameNode);
            gameNode.AddNode(BuildProbeNode());
            var cached = new Game(root);
            ProtoScenarioModule own = RaceTestContext.FindRaceProto(HighLogic.CurrentGame);
            string ownNode = own != null ? own.GetData().ToString() : null;

            // F9 onto a Space Center save: stock announces the new game while CurrentGame is the old one.
            RaceGateDecision announced = ParsekRaceBoot.DecideFor(ParsekRaceBoot.Entered(GameScenes.SPACECENTER,
                ParsekRaceBoot.ReadAnnouncedGame(root), true, ParsekRaceBoot.ReadEnteredGame(GameScenes.SPACECENTER)));
            InGameAssert.IsTrue(announced.HasRaceMark && announced.Link.RaceId == ProbeRaceId,
                "a game announced in the request's frame must be the one entered: " + announced);

            FlightDriver.StartupBehaviours startup = FlightDriver.StartupBehaviour;
            Game cache = FlightDriver.FlightStateCache;
            try
            {
                FlightDriver.FlightStateCache = cached;
                FlightDriver.StartupBehaviour = FlightDriver.StartupBehaviours.RESUME_SAVED_CACHE;
                RaceGateDecision resumed = ParsekRaceBoot.DecideFor(ParsekRaceBoot.ReadEnteredGame(GameScenes.FLIGHT));
                InGameAssert.IsTrue(resumed.HasRaceMark, "a resumed flight must read the cached game: " + resumed);
                InGameAssert.AreEqual(ProbeRaceId, resumed.Link.RaceId, "the cached game's raceId");
                AssertReadsOwnGame(GameScenes.SPACECENTER, ownNode, "a Space Center request with a flight cached");

                FlightDriver.StartupBehaviour = FlightDriver.StartupBehaviours.NEW_FROM_FILE;
                AssertReadsOwnGame(GameScenes.FLIGHT, ownNode, "a new launch with an older flight cached");

                FlightDriver.FlightStateCache = null;
                FlightDriver.StartupBehaviour = FlightDriver.StartupBehaviours.RESUME_SAVED_CACHE;
                AssertReadsOwnGame(GameScenes.FLIGHT, ownNode, "a resume with an empty cache");
            }
            finally
            {
                FlightDriver.FlightStateCache = cache;
                FlightDriver.StartupBehaviour = startup;
            }
            ParsekLog.Info(Tag, "GateReadsTheGameBeingEntered: cached and current games told apart, own mark="
                + (ownNode != null));
        }

        [InGameTest(Category = "RaceMode", Scene = GameScenes.SPACECENTER,
            Description = "In a race save the two pages Settings opens (the shared folder; the name, color and suit) "
                + "are built from stock's parts in the main menu's skin, lock the game while they are up and leave no "
                + "lock behind; nothing is changed. The second page needs the race's shared folder. Photographs both.")]
        public IEnumerator SettingsPagesOpenAndClose()
        {
            if (RequireRunningRace() == null)
                yield break;
            RaceSession session = RaceSession.Current;
            InGameAssert.IsNotNull(session, "a running race has a session");
            string name = session.DisplayName, folder = session.Local != null ? session.Local.SharedFolderPath : null;
            int look = session.Look;
            RaceSetupDialog dialog = RaceSetupDialog.InGame(session);
            try
            {
                dialog.ChangeFolder();
                yield return RaceSetupMenuTests.Frames(5);
                CheckPage(dialog, RaceSetupPage.ChangeFolder);
                RaceSetupMenuTests.CheckRows(dialog.Popup);
                yield return RaceSetupMenuTests.Shot("r118-shared-folder");
                // Check only reads, and this folder is not there.
                string missing = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "parsek-r701-missing");
                TMP_InputField field = dialog.Popup.GetComponentInChildren<TMP_InputField>();
                field.text = RaceSetupMenuTests.Pasted(missing);
                dialog.Popup.GetComponentsInChildren<Button>().First(b => b.GetComponentInChildren<TMP_Text>().text == "Check").onClick.Invoke();
                InGameAssert.AreEqual(missing, field.text, "a path pasted in quotes is corrected in its field");
                InGameAssert.IsTrue(dialog.changeAnswer.Contains(RaceSetupText.Reasons[RaceSetupReasons.FolderMissing]), "and checked: " + dialog.changeAnswer);
                dialog.Press(RaceSetupAct.Cancel);
                yield return RaceSetupMenuTests.Frames(3);
                CheckClosed(dialog);

                foreach (float scale in new[] { 0f, 1.5f, 2f })
                {
                    if (scale > 0f)
                        UIMasterController.Instance.SetScale(scale);
                    yield return RaceSetupMenuTests.Frames(5);
                    dialog.ChangePlayer();
                    yield return RaceSetupMenuTests.Frames(5);
                    if (session.FolderSeen == RaceStatus.FolderOk)
                    {
                        CheckPage(dialog, RaceSetupPage.ChangePlayer);
                        RaceSetupMenuTests.CheckRows(dialog.Popup);
                        yield return RaceSetupMenuTests.Shot("r118-name-and-suit" + (scale > 0f ? RaceSetupMenuTests.Suffix(scale) : ""));
                        dialog.Press(RaceSetupAct.Cancel);
                        yield return RaceSetupMenuTests.Frames(3);
                    }
                    CheckClosed(dialog);
                }
            }
            finally
            {
                dialog.Close();
                UIMasterController.Instance.SetScale(GameSettings.UI_SCALE);
            }
            InGameAssert.IsTrue(name == session.DisplayName && look == session.Look
                && folder == (session.Local != null ? session.Local.SharedFolderPath : null), "Cancel changes nothing");
            ParsekLog.Info(Tag, "SettingsPagesOpenAndClose: folder=" + session.FolderSeen);
        }

        [InGameTest(Category = "RaceMode", Scene = GameScenes.SPACECENTER,
            Description = "The tech tree that the race's content check reads is the one stock's R&D holds: the same nodes, "
                + "costs and parents; the parts, resources, physics settings and planets it reads are there, and nothing differs "
                + "from the content table once there is one.")]
        public void ContentProbeMatchesRnD()
        {
            ProtoRDNode[] stock = AssetBase.RnDTechTree != null ? AssetBase.RnDTechTree.GetTreeNodes() : null;
            if (stock == null || stock.Length == 0)
            {
                InGameAssert.Skip("requires stock's R&D tree, which this game has not read");
                return;
            }
            RaceContentSeen seen = ContentProbe.ReadInstall();
            var ids = new HashSet<string>();
            foreach (ProtoRDNode node in stock)
            {
                ids.Add(node.tech.techID);
                var parents = new List<string>();
                foreach (ProtoRDNode parent in node.parents)
                    parents.Add(parent.tech.techID);
                parents.Sort(System.StringComparer.Ordinal);
                string expected = node.tech.scienceCost + "|" + node.AnyParentToUnlock + "|" + string.Join(",", parents.ToArray());
                RaceTechNode read = seen.Nodes.Find(n => n.Id == node.tech.techID
                    && n.Cost + "|" + n.AnyToUnlock + "|" + string.Join(",", n.Parents) == expected);
                InGameAssert.IsNotNull(read, "the check reads stock's node " + node.tech.techID + " as " + expected);
            }
            foreach (RaceTechNode node in seen.Nodes)
                InGameAssert.IsTrue(ids.Contains(node.Id), "stock's tree has the node the check reads: " + node.Id);
            InGameAssert.IsGreaterThan(seen.Parts.Count, 300, "the stock game alone has more parts");
            InGameAssert.IsTrue(seen.Resources.ContainsKey("LiquidFuel") && seen.Bodies.ContainsKey("Kerbin")
                && seen.Experiments.ContainsKey("crewReport"), "resources, bodies and experiments are read");
            RaceWorldReading world = WorldValuesProbe.Read();
            InGameAssert.AreEqual(RaceWorldValues.PhysicsNames.Count, world.Physics.Count, "every physics setting is read");
            InGameAssert.IsTrue(RaceWorldValues.Near(world.Planets["Kerbin"][0], KerbinFingerprint.RadiusMeters)
                && world.Planets.Count == seen.Bodies.Count, "every planet is read");
            string table = RaceContentTables.CurrentId;
            if (table != null)
            {
                RaceContentDiff diff = ContentProbe.DiffFor(table, "CAREER", RacePartSets.All, false);
                InGameAssert.IsFalse(diff.Any, "stock KSP is as the table has it: " + RaceSetupText.Describe(diff));
            }
            ParsekLog.Info(Tag, "ContentProbeMatchesRnD: nodes=" + ids.Count + " parts=" + seen.Parts.Count
                + " physics=" + world.Physics.Count + " planets=" + world.Planets.Count + " table=" + (table ?? "none"));
        }

        [InGameTest(Category = "RaceMode", Scene = GameScenes.SPACECENTER,
            Description = "A physics setting changed in the running game, as stock's debug menu does it, is named by the race's "
                + "content check at once, and is gone from it when the setting is back.")]
        public void PhysicsChangeIsNamed()
        {
            // Against the running game itself, because the build may ship no table yet.
            var table = new RaceContentTable();
            RaceWorldReading before = WorldValuesProbe.Read();
            foreach (KeyValuePair<string, double[]> value in before.Physics)
                table.World.Physics.Add(value.Key, value.Value);
            foreach (KeyValuePair<string, double[]> planet in before.Planets)
            {
                table.World.Planets.Add(planet.Key, planet.Value);
                table.World.Places.Add(planet.Key, before.Places[planet.Key]);
            }
            float drag = PhysicsGlobals.DragMultiplier;
            RaceContentDiff changed;
            try
            {
                PhysicsGlobals.DragMultiplier = drag / 2f;
                changed = RaceContentCheck.WithWorld(RaceContentDiff.None, table, WorldValuesProbe.Read());
            }
            finally
            {
                PhysicsGlobals.DragMultiplier = drag;
            }
            string said = RaceSetupText.Describe(changed);
            InGameAssert.IsTrue(changed.PhysicsDiffers && !changed.PlanetsDiffer && changed.Differences.Count == 1
                && said.StartsWith("KSP's physics settings (DragMultiplier "), "the drag setting is the one difference: " + said);
            InGameAssert.IsFalse(RaceContentCheck.WithWorld(RaceContentDiff.None, table, WorldValuesProbe.Read()).Any,
                "nothing differs when it is back");
            ParsekLog.Info(Tag, "PhysicsChangeIsNamed: " + said);
        }

        private static void CheckPage(RaceSetupDialog dialog, RaceSetupPage page)
        {
            InGameAssert.AreEqual(page, dialog.Page, "the page is open");
            InGameAssert.IsTrue(dialog.Popup != null, "its window stands: " + page);
            InGameAssert.IsTrue(InputLockManager.GetControlLock(RaceSetupDialog.LockId) == ControlTypes.All,
                "the game sleeps behind " + page);
        }

        private static void CheckClosed(RaceSetupDialog dialog)
        {
            InGameAssert.AreEqual(RaceSetupPage.Closed, dialog.Page, "no page is open");
            InGameAssert.IsTrue(InputLockManager.GetControlLock(RaceSetupDialog.LockId) == ControlTypes.None, "no lock is left");
        }

        private static void AssertReadsOwnGame(GameScenes target, string ownNode, string what)
        {
            ParsekRaceBoot.GameFacts facts = ParsekRaceBoot.ReadEnteredGame(target);
            InGameAssert.IsTrue(facts.HasGame, what + " must read the loaded game");
            InGameAssert.AreEqual(ownNode ?? "", facts.RaceNode != null ? facts.RaceNode.ToString() : "",
                what + " must read the loaded game's own race mark");
        }

        private static ParsekRaceScenario RequireRunningRace()
        {
            return RaceTestContext.RequireRace();
        }

        internal static ConfigNode BuildProbeNode()
        {
            var node = new ConfigNode("SCENARIO");
            node.AddValue("name", RaceFormat.ScenarioModuleName);
            node.AddValue("scene", "7, 8, 5, 6");
            node.AddValue(RaceLinkCodec.KeyRaceLinkFormat, RaceFormat.LinkCurrent.ToString());
            node.AddValue(RaceLinkCodec.KeyRaceId, ProbeRaceId);
            node.AddValue(RaceLinkCodec.KeyPlayerId, ProbePlayerId);
            node.AddValue(RaceLinkCodec.KeySiteSlot, "2");
            node.AddValue(RaceLinkCodec.KeySiteTableId, RaceFormat.SiteTableKerbinEquator1);
            node.AddValue(RaceLinkCodec.KeyLadderId, RaceFormat.LadderStandard1);
            node.AddValue(RaceLinkCodec.KeyDateUnit, RaceFormat.DateUnitSecond);
            node.AddValue(RaceLinkCodec.KeyCalendar, "KERBIN");
            node.AddValue(RaceLinkCodec.KeyAlternateSites, "False");
            node.AddValue(RaceLinkCodec.KeyGameMode, "CAREER");
            node.AddValue(RaceLinkCodec.KeyDifficultyDigest, "r103-probe-digest");
            node.AddValue(ProbeUnknownKey, "kept");
            ConfigNode child = node.AddNode(ProbeUnknownChild);
            child.AddValue("a", "1");
            return node;
        }

        private static void AssertProtoEquals(Game game, string expected, string stage)
        {
            ProtoScenarioModule proto = RaceTestContext.FindRaceProto(game);
            InGameAssert.IsNotNull(proto, "the race mark proto must be in game.scenarios " + stage);
            InGameAssert.AreEqual(expected, proto.GetData().ToString(),
                "the race mark proto must equal the probe byte for byte " + stage);
        }

        private static List<ConfigNode> FindRaceScenarioNodes(ConfigNode gameNode)
        {
            var found = new List<ConfigNode>();
            ConfigNode[] scenarios = gameNode.GetNodes("SCENARIO");
            for (int i = 0; i < scenarios.Length; i++)
                if (scenarios[i].GetValue("name") == RaceFormat.ScenarioModuleName)
                    found.Add(scenarios[i]);
            return found;
        }

        private static void RemoveRaceScenarioNodes(ConfigNode gameNode)
        {
            List<ConfigNode> marks = FindRaceScenarioNodes(gameNode);
            for (int i = 0; i < marks.Count; i++)
                gameNode.RemoveNode(marks[i]);
        }
    }
}
