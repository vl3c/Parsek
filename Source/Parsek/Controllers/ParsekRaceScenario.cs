using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The race mark's scenario module (design 6.2): a second, tiny scenario module whose node
    /// holds the <see cref="RaceLink"/> and the children later tasks own. It keeps the loaded node
    /// verbatim and writes it back verbatim, so keys and children this build does not know (a
    /// newer build's) survive every save, and a handler only ever rewrites its own child. One value
    /// can be another one than the save's: the space center (<see cref="RaceSession.MarkNow"/>).
    ///
    /// <para>No code path in single player creates the module: stock instantiates it only from a
    /// <c>SCENARIO</c> proto already in <c>game.scenarios</c> (a race save gets its proto before
    /// it first starts, R1-10). Instance state only: nothing here survives the instance, so the
    /// Cold load roots do not change.</para>
    ///
    /// <para>While Parsek is inert (<see cref="ParsekGameModeGate"/>: a mission or scenario game,
    /// a failed first backup, a load fault, a pre-Parsek backup folder, the teleport test mode) the
    /// whole node goes back as loaded. All but the first of those are decided inside
    /// <c>ParsekScenario.OnLoad</c>, and stock loads the modules in the save's node order
    /// (decompiled <c>ScenarioRunner.LoadModules</c>), so OnSave asks the gate again: a mark that
    /// loaded before ParsekScenario armed a hold is still written back untouched.</para>
    /// </summary>
    // None keeps stock from adding this module to a game on its own and from ever removing it:
    // stock reads the option bits only to add (AddToNew* / AddToExisting*) or remove
    // (RemoveFrom*) a proto, in GamePersistence.CreateNewGame / UpdateScenarioModules. A proto the
    // save carries needs no option (decompiled, KSP 1.12.5): Game(ConfigNode) keeps every SCENARIO
    // child, ScenarioRunner.LoadModules instantiates by type name and target scene, Game.Save
    // writes every proto, and one with no live module goes back as loaded, so the mark also
    // survives a session without Parsek. RaceModeTests.MarkSurvivesSaveLoad is the live proof.
    [KSPScenario(ScenarioCreationOptions.None,
        GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.TRACKSTATION, GameScenes.EDITOR)]
    public sealed class ParsekRaceScenario : ScenarioModule
    {
        internal const string Tag = "Race";

        private ConfigNode keptNode;
        private RaceLink link;
        private bool held;
        private RaceSession session;
        private List<IRaceScenarioChild> childHandlers = new List<IRaceScenarioChild>();
        private RaceSharedMark shared = new RaceSharedMark();
        private RaceFactsNode facts = new RaceFactsNode();

        /// <summary>The parsed race mark, or null when the mark itself does not count (inert, newer, invalid).</summary>
        internal RaceLink Link => link;

        public override void OnAwake()
        {
            // The children of the race scenario node register here, one handler each with its own
            // LoadReconcilePolicy row.
            shared = new RaceSharedMark();
            facts = new RaceFactsNode();
            childHandlers = new List<IRaceScenarioChild> { shared, facts };
        }

        public override void OnLoad(ConfigNode node)
        {
            keptNode = node != null ? node.CreateCopy() : null;
            link = null;
            bool inert = ParsekGameModeGate.CheckInert("ParsekRaceScenario.OnLoad");
            ConfigNode mark = keptNode == null ? null : RaceSession.MarkNow(keptNode, FolderForTesting ?? RaceFolder.ForCurrentSave());
            DecideGateFromLoadedNode(mark, inert);
            ParsekRaceLaunchHold.Hold("load");
            ParsekRaceDifficultyHold.Hold(false);
            session = ParsekRaceBoot.ReconcileSession(true);
            if (inert)
            {
                held = true;
                LogHeld("inert");
                return;
            }
            // From here on the save has the space center the player moved to.
            keptNode = mark;
            string reason;
            if (!RaceLinkCodec.TryRead(keptNode, out link, out reason))
            {
                held = true;
                LogHeld(reason);
                return;
            }
            // Held until every handler has its child: one that fails has a part of it at most, and the next save
            // must not write that part over the whole.
            held = true;
            int handled;
            try
            {
                handled = RaceScenarioChildren.DispatchLoad(keptNode, childHandlers);
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag, "A child of the mark did not load: " + ex);
                LogHeld("child-failed");
                return;
            }
            held = false;
            if (session != null)
            {
                session.SharedThrough = shared.Through;
                session.TestToolingInSave = facts.TestTooling;
                session.SaveMarksInSave = facts.SaveMarks;
                session.DebugCompletionsInSave = facts.DebugCompletions;
                session.FlybysInSave = facts.Flybys;
                ParsekRaceBoot.TakeFactsOfSave(session);
            }
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Mark loaded: raceId={0} playerId={1} slot={2} format={3} children={4} handled={5}",
                link.RaceId, link.PlayerId, link.SiteSlot, link.RaceLinkFormat,
                keptNode.nodes.Count, handled));
        }

        /// <summary>
        /// Unity's message. A handler of its own and not the race host's: decompiled KSP 1.12.5,
        /// <c>EventData.Fire</c> calls the newest handler first, and <c>ScenarioRunner</c>'s own
        /// <c>OnGameSceneLoadRequested</c> destroys every scenario module. This one is newer than that, so the
        /// save's flights can still be asked for, and the merge of a flight that is left for the main menu
        /// is done (<c>SceneExitInterceptor</c>, before stock fires the event).
        /// </summary>
        public void Start()
        {
            GameEvents.onGameSceneLoadRequested.Add(EndSync);
        }

        private void EndSync(GameScenes scene)
        {
            RaceSyncDriver sync = RaceSession.Current?.Sync;
            if (scene == GameScenes.MAINMENU)
                sync?.Leave();
            else
                sync?.Stop();
        }

        /// <summary>Unity's message as the scene ends: the race session goes with its scene.</summary>
        public void OnDestroy()
        {
            GameEvents.onGameSceneLoadRequested.Remove(EndSync);
            session?.Detach();
        }

        /// <summary>
        /// The race gate's second decision, from the node the loaded game really carries. It parses
        /// the node itself: <see cref="Link"/> stays null while Parsek is inert, and an inert race
        /// save still has its mark, at the space center the player moved to. The warning names a mark
        /// that is not the one decided at the scene request, which only a save file from another race
        /// or seat copied into this save folder explains.
        /// </summary>
        private void DecideGateFromLoadedNode(ConfigNode mark, bool inert)
        {
            RaceGateDecision loaded = RaceGate.Decide(
                mark, ParsekGameModeGate.IsCurrentGameActiveMode, inert);
            if (loaded.Link != null && RaceGate.HasRaceMark
                && !RaceGate.SameLink(RaceGate.CurrentLink, loaded.Link))
                ParsekLog.Warn(Tag, "Gate: the loaded race mark is not the one of the scene request, loaded="
                    + loaded);
            ParsekRaceBoot.ApplyAfterLoad(loaded, "ParsekRaceScenario.OnLoad");
        }

        public override void OnSave(ConfigNode node)
        {
            bool verbatim = ParsekGameModeGate.CheckInert("ParsekRaceScenario.OnSave") || held;
            shared.Note(RaceSession.Current?.Sync.SharedThrough ?? 0);
            facts.Note(ParsekRaceBoot.TestToolingUsed, ParsekRaceBoot.SaveMarks(), RaceExportSource.DebugCompletions(), RaceExportSource.KeptFlybys());
            int handlerWritten;
            int written = RaceScenarioChildren.WriteBack(
                keptNode, node, verbatim ? null : childHandlers, out handlerWritten);
            ParsekLog.Verbose(Tag, string.Format(CultureInfo.InvariantCulture,
                "Mark saved: {0} entr{1} written back, {2} child(ren) by handler{3}",
                written, written == 1 ? "y" : "ies", handlerWritten,
                keptNode == null ? " (no node was loaded)" : verbatim ? " (held verbatim)" : ""));
        }

        private void LogHeld(string reason)
        {
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Mark held verbatim: reason={0} values={1} nodes={2}",
                reason,
                keptNode != null ? keptNode.values.Count : 0,
                keptNode != null ? keptNode.nodes.Count : 0));
        }

        /// <summary>The save's race directory in a test, which has no save.</summary>
        internal IRaceFolder FolderForTesting;

        internal void AddChildHandlerForTesting(IRaceScenarioChild handler)
        {
            childHandlers.Add(handler);
        }
    }
}
