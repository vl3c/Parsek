using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The race gate's host (multiplayer plan R1-04): the one process-lifetime race addon and the
    /// one race handler of <c>onGameSceneLoadRequested</c>. It decides <see cref="RaceGate"/> twice
    /// per scene.
    ///
    /// <para>At the request, before anything of the new scene exists, from the game being ENTERED
    /// (<see cref="EntersFlightCache"/>). Two ways in still show the old game there: a Space Center
    /// save loaded in game and a revert to the editor write <c>persistent.sfs</c> and then ask for
    /// the scene (decompiled <c>QuickSaveLoad</c>, <c>FlightDriver.RevertToPrelaunch</c>). They load
    /// from the same save folder, so the mark is normally the same.</para>
    ///
    /// <para>Again after the load, which wins: <see cref="ParsekRaceScenario"/> decides from its
    /// loaded node, and this addon decides once the scene's Start methods have run, because a game
    /// with no mark has no race scenario module and because a load that turns Parsek off
    /// (<c>ParsekScenario.OnLoad</c>) may do so after the race module loaded.</para>
    ///
    /// <para>It also hosts the race freeze (<see cref="RaceFreeze"/>, plan R1-25): it hands it the
    /// rewatch's answer and the reader of a leftover return point, has that read again at the same
    /// two points, and asks there and at the main menu, so the log dates the freeze even when no
    /// race file was about to be written.</para>
    ///
    /// <para>It starts the exchange of each scene's session and gives it a part of each frame
    /// (<see cref="RaceSyncDriver"/>), and keeps what the exchange remembers of the save across its
    /// scenes.</para>
    ///
    /// <para>In a single-player game it adds nothing to the save and logs one line per scene.</para>
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class ParsekRaceBoot : MonoBehaviour
    {
        // Its own constant: the race scenario calls this type, so naming the scenario here would
        // tie the two into a cycle.
        private const string Tag = "Race";

        /// <summary>What the gate needs to know of a game: read once, then decided purely.</summary>
        internal struct GameFacts
        {
            /// <summary>False when no game is loaded (the main menu, its settings and credits).</summary>
            internal bool HasGame;
            /// <summary>The game's race scenario node; null when it has none.</summary>
            internal ConfigNode RaceNode;
            internal bool ActiveGameMode;
            internal bool ParsekInert;
            internal string SaveFolder;
        }

        // The "not a race save" lines written since the last main menu, by save, scene and reason.
        private readonly HashSet<string> loggedNotRace = new HashSet<string>();

        // Counts scene requests, so an after-load decision that a newer request overtook is dropped.
        private int requestSerial;

        // Of the race save last entered, until the main menu.
        private SyncMemory syncMemory;
        private RaceExportSource exportSource;
        private string syncKey;

        public void Awake()
        {
            DontDestroyOnLoad(gameObject);
            RaceFreeze.Install(RewatchHooks.CallIsRunning);
            RaceFreeze.InstallReturnPoint(ReadReturnPointOpen);
            // Instance handlers: stock's event delegate throws on a static one.
            GameEvents.onGameSceneLoadRequested.Add(OnSceneRequest);
            GameEvents.onLevelWasLoaded.Add(HandleLevelLoaded);
        }

        public void OnDestroy()
        {
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneRequest);
            GameEvents.onLevelWasLoaded.Remove(HandleLevelLoaded);
        }

        private void OnSceneRequest(GameScenes scene)
        {
            requestSerial++;
            if (scene == GameScenes.MAINMENU)
                syncKey = null;
            DecideAtRequest(scene, scene == GameScenes.MAINMENU ? default(GameFacts) : ReadEnteredGame(scene));
            RaceFreeze.ForgetReturnPoint();
            RaceFreeze.WritesAllowed(out _);
        }

        // Not named OnLevelWasLoaded: Unity looks that name up as its own message and logs an error.
        private void HandleLevelLoaded(GameScenes scene)
        {
            if (scene != GameScenes.MAINMENU)
                StartCoroutine(DecideWhenLoaded(scene, requestSerial));
            else
                // A visit that ends at the main menu ended in RewatchRecoveryAddon.Awake, before this.
                RaceFreeze.WritesAllowed(out _);
        }

        private IEnumerator DecideWhenLoaded(GameScenes scene, int serial)
        {
            // Every game scene loads its game inside its first Start step (decompiled FlightDriver,
            // SpaceCenterMain, SpaceTracking, EditorDriver). One frame on, that has happened
            // whichever side of the Start methods the event fired on.
            yield return null;
            if (serial != requestSerial)
                yield break;
            GameFacts game = ReadLoadedGame();
            RaceSession session = null;
            if (game.HasGame)
            {
                ApplyAfterLoad(DecideFor(game), scene.ToString());
                session = ReconcileSession(false);
            }
            // A rewatch's return ends in ParsekScenario.OnLoad, which has run by now.
            RaceFreeze.ForgetReturnPoint();
            RaceFreeze.WritesAllowed(out _);
            if (session == null || !SharesIn(scene))
                yield break;
            StartSync(session, game.SaveFolder);
            while (session.Sync.Step())
            {
                yield return null;
                if (serial != requestSerial || RaceSession.Current != session)
                    yield break;
            }
        }

        /// <summary>
        /// Not in flight: a quickload or a mission flown on takes that mission's flights out of the
        /// committed ones until the merge, and rivals would be told that they are gone.
        /// </summary>
        internal static bool SharesIn(GameScenes scene)
        {
            return scene != GameScenes.FLIGHT;
        }

        internal void StartSync(RaceSession session, string saveFolder)
        {
            string key = saveFolder + "|" + session.Link.RaceId + "|" + session.Link.PlayerId;
            if (key != syncKey)
            {
                syncMemory = new SyncMemory();
                exportSource = new RaceExportSource(syncMemory.Files, GravParameterOf);
                syncKey = key;
            }
            session.StartSync(exportSource, syncMemory);
        }

        /// <summary>Of a body of the loaded game; 0 for a name it does not have.</summary>
        internal static double GravParameterOf(string body)
        {
            return CoastBridgePlayback.LiveBodies(body)?.Rotation.GravParameter ?? 0.0;
        }

        /// <summary>
        /// Makes the race session follow the gate: none while the race is not active, else one for
        /// the gate's mark. The race scenario asks for a fresh one as its scene loads
        /// (<paramref name="fresh"/>). The host asks again after the load, because the gate can
        /// still change then: Parsek may turn itself off, or on, after the race module loaded.
        /// Outside an active race it reads no file. Returns the attached session, or null.
        /// </summary>
        internal static RaceSession ReconcileSession(bool fresh)
        {
            RaceSession current = RaceSession.Current;
            if (!RaceGate.IsRaceActive)
            {
                current?.Detach();
                return null;
            }
            if (!fresh && current != null && RaceGate.SameLink(current.Link, RaceGate.CurrentLink))
                return current;
            RaceSession opened = RaceSession.Open(RaceGate.CurrentLink, RaceFolder.ForCurrentSave());
            opened.Attach();
            return opened;
        }

        /// <summary>The first decision: what the game about to be entered says.</summary>
        internal void DecideAtRequest(GameScenes scene, GameFacts game)
        {
            RaceGateDecision previous;
            RaceGateTransition transition;
            if (scene == GameScenes.MAINMENU || !game.HasGame)
            {
                transition = RaceGate.Clear(out previous);
                // The scene's race scenario detaches its own; this drops one it never owned.
                RaceSession.Current?.Detach();
                if (scene == GameScenes.MAINMENU)
                {
                    loggedNotRace.Clear();
                    if (transition != RaceGateTransition.None)
                        ParsekLog.Info(Tag, "Gate: cleared at main menu");
                }
                LogTransition(transition, previous, "none");
                return;
            }

            RaceGateDecision next = DecideFor(game);
            transition = RaceGate.Apply(next, out previous);
            if (RaceGate.HasRaceMark)
            {
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Gate: race save raceId={0} playerId={1} slot={2} scene={3} mark=True active={4} reason={5}",
                    next.Link.RaceId, next.Link.PlayerId, next.Link.SiteSlot, scene,
                    RaceGate.IsRaceActive, next.Reason));
            }
            else if (loggedNotRace.Add(game.SaveFolder + "|" + scene + "|" + next.Reason))
            {
                ParsekLog.Info(Tag,
                    "Gate: not a race save reason=" + next.Reason + " scene=" + scene + " mark=False active=False");
            }
            LogTransition(transition, previous, next.ToString());
        }

        /// <summary>
        /// The second decision, from the loaded game: replaces the first, and logs only when the
        /// answer changed.
        /// </summary>
        internal static void ApplyAfterLoad(RaceGateDecision loaded, string site)
        {
            RaceGateDecision previous;
            RaceGateTransition transition = RaceGate.Apply(loaded, out previous);
            if (RaceGate.SameDecision(previous, loaded))
                return;
            ParsekLog.Info(Tag,
                "Gate: corrected after load from=" + previous + " to=" + loaded + " site=" + site);
            LogTransition(transition, previous, loaded.ToString());
        }

        internal static RaceGateDecision DecideFor(GameFacts game)
        {
            return RaceGate.Decide(game.RaceNode, game.ActiveGameMode, game.ParsekInert);
        }

        private static void LogTransition(RaceGateTransition transition, RaceGateDecision previous, string to)
        {
            if (transition == RaceGateTransition.None)
                return;
            ParsekLog.Info(Tag, "Gate: transition "
                + (transition == RaceGateTransition.Entered ? "entered"
                    : transition == RaceGateTransition.Left ? "left" : "switched")
                + " from=" + previous + " to=" + to);
        }

        /// <summary>
        /// Pure: whether a request for <paramref name="target"/> enters
        /// <c>FlightDriver.FlightStateCache</c> and not <c>HighLogic.CurrentGame</c>.
        ///
        /// <para>Decompiled KSP 1.12.5: the only four stock methods that ask for FLIGHT are
        /// FlightDriver's, and each sets <c>StartupBehaviour</c> first. A revert to launch and
        /// <c>StartAndFocusVessel(Game, ..)</c> (a flight quickload, a flight save loaded from the
        /// menu or the Space Center) put the new game in the cache and set
        /// <c>RESUME_SAVED_CACHE</c>; <c>FlightDriver.Start</c> then loads no file and
        /// runs <c>FlightStateCache.Load()</c>, which is where <c>CurrentGame</c> changes. The other
        /// two (a new launch, a vessel flown from the Tracking Station) read a save file in Start,
        /// and until then the cache may hold an older flight's game. The behaviour stays set after the
        /// flight, so it means nothing for another scene.</para>
        /// </summary>
        internal static bool EntersFlightCache(GameScenes target, FlightDriver.StartupBehaviours startup)
        {
            return target == GameScenes.FLIGHT
                && startup == FlightDriver.StartupBehaviours.RESUME_SAVED_CACHE;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static GameFacts ReadEnteredGame(GameScenes target)
        {
            Game cached = EntersFlightCache(target, FlightDriver.StartupBehaviour)
                ? FlightDriver.FlightStateCache
                : null;
            return ReadFacts(cached ?? HighLogic.CurrentGame);
        }

        // HighLogic.SaveFolder names the save being entered from before the scene request on.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadReturnPointOpen()
        {
            return RewatchHooks.CallReturnPointPending(HighLogic.SaveFolder);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static GameFacts ReadLoadedGame()
        {
            return ReadFacts(HighLogic.CurrentGame);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GameFacts ReadFacts(Game game)
        {
            if (game == null)
                return default(GameFacts);
            return new GameFacts
            {
                HasGame = true,
                RaceNode = ScenarioNodeLookup.FindInProtoList(game.scenarios, RaceFormat.ScenarioModuleName),
                ActiveGameMode = ParsekGameModeGate.IsActiveMode(game.Mode),
                ParsekInert = ParsekGameModeGate.IsInertInMode(game.Mode),
                SaveFolder = HighLogic.SaveFolder,
            };
        }
    }
}
