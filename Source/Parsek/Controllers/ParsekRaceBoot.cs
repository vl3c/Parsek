using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The race gate's host (multiplayer plan R1-04): the one process-lifetime race addon. It
    /// decides <see cref="RaceGate"/> twice per scene.
    ///
    /// <para>At the request, before anything of the new scene exists, from the game being ENTERED:
    /// the flight cache for a resumed flight (<see cref="EntersFlightCache"/>), the game stock has
    /// just announced (<see cref="Entered"/>), else the current one. The space center sites follow
    /// this decision at once (<see cref="RaceSites"/>, plan R2-01), because a built scene cannot
    /// take a move. Only the Space Center's camera waits for its scene (R2-04).</para>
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
    /// <para>And the two holds on the difficulty window: the launch rules' (<see cref="ParsekRaceLaunchHold"/>,
    /// plan R2-08) and the progression settings' (<see cref="ParsekRaceDifficultyHold"/>, plan R1-21).</para>
    ///
    /// <para>And it switches KSP's cheats off in each scene of the save (<see cref="ParsekRaceCheatHold"/>, plan
    /// R7-03).</para>
    ///
    /// <para>It starts the exchange of each scene's session and gives it a part of each frame
    /// (<see cref="RaceSyncDriver"/>; <see cref="ParsekRaceScenario"/> ends it with the scene),
    /// and keeps what the exchange remembers of the save across its scenes.</para>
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

        /// <summary>
        /// What <c>onGameStatePostLoad</c> says of a game. Never its save folder, nor whether Parsek
        /// is inert in it, which goes by the folder: decompiled KSP 1.12.5,
        /// <c>MainMenu.OnLoadDialogPipelineFinished</c> (every Resume) fires the event while
        /// <c>HighLogic.SaveFolder</c> still names the previous save, and sets it only afterwards.
        /// </summary>
        internal struct AnnouncedGame
        {
            internal bool HasGame;
            internal ConfigNode RaceNode;
            internal Game.Modes Mode;
        }

        // The "not a race save" lines written since the last main menu, by save, scene and reason.
        private readonly HashSet<string> loggedNotRace = new HashSet<string>();

        // The game stock announced last (onGameStatePostLoad) and the frame it did so in.
        private AnnouncedGame announced;
        private int announcedFrame = -1;

        // Frames after the load event at which to stop asking for the Space Center's camera, which comes
        // with its scene.
        private const int CameraGiveUpFrame = 120;

        // Counts scene requests, so an after-load decision that a newer request overtook is dropped.
        private int requestSerial;

        // Of the race save last entered, until the main menu.
        private SyncMemory syncMemory;
        private RaceExportSource exportSource;
        /// <summary>Of the same race; null when it has no content table.</summary>
        private PayloadPathNodes payloadNodes;
        private string syncKey;
        private IRaceTransport transport;
        private string transportKey;

        public void Awake()
        {
            DontDestroyOnLoad(gameObject);
            FactCapture.InstallContentLook(LookAtContentAgain);
            RaceFreeze.Install(RewatchHooks.CallIsRunning);
            RaceFreeze.InstallReturnPoint(ReadReturnPointOpen);
            // Instance handlers: stock's event delegate throws on a static one.
            GameEvents.onGameSceneLoadRequested.Add(OnSceneRequest);
            GameEvents.onLevelWasLoaded.Add(HandleLevelLoaded);
            GameEvents.onGameStatePostLoad.Add(HandleGameAnnounced);
            GameEvents.OnDifficultySettingsShown.Add(HandleDifficultyShown);
            GameEvents.OnDifficultySettingsDismiss.Add(HandleDifficultyClosed);
        }

        public void OnDestroy()
        {
            GameEvents.onGameSceneLoadRequested.Remove(OnSceneRequest);
            GameEvents.onLevelWasLoaded.Remove(HandleLevelLoaded);
            GameEvents.onGameStatePostLoad.Remove(HandleGameAnnounced);
            GameEvents.OnDifficultySettingsShown.Remove(HandleDifficultyShown);
            GameEvents.OnDifficultySettingsDismiss.Remove(HandleDifficultyClosed);
        }

        private void HandleDifficultyShown(DifficultyOptionsMenu menu)
        {
            if (!RaceGate.HasRaceMark)
                return;
            ParsekRaceLaunchHold.GreyOption();
            ParsekRaceDifficultyHold.GreyControls();
        }

        private void HandleDifficultyClosed(DifficultyOptionsMenu menu, bool applied)
        {
            if (!RaceGate.HasRaceMark)
                return;
            ParsekRaceLaunchHold.Hold("difficulty-window");
            ParsekRaceDifficultyHold.Hold(true);
        }

        private void OnSceneRequest(GameScenes scene)
        {
            requestSerial++;
            if (scene == GameScenes.MAINMENU)
                syncKey = transportKey = null;
            DecideAtRequest(scene, scene == GameScenes.MAINMENU
                ? default(GameFacts)
                : Entered(scene, announced, announcedFrame == Time.frameCount, ReadEnteredGame(scene)));
            announced = default(AnnouncedGame);
            RaceFreeze.ForgetReturnPoint();
            RaceFreeze.WritesAllowed(out _);
        }

        private void HandleGameAnnounced(ConfigNode node)
        {
            announced = ReadAnnouncedGame(node);
            announcedFrame = Time.frameCount;
        }

        /// <summary>
        /// The game a request for <paramref name="target"/> enters, given the one stock
        /// announced last and whether it did so in this frame, and the one
        /// <see cref="ReadEnteredGame"/> reads. An older announcement was of a load that was turned
        /// back, or that has long been entered.
        ///
        /// <para>Decompiled KSP 1.12.5: a Space Center save loaded in game (F9 and the load dialog,
        /// <c>QuickSaveLoad.onQuickloadPipelineFinished</c>, <c>KSCPauseMenu.onPipelineFinished</c>)
        /// and a revert to the editor (<c>FlightDriver.RevertToPrelaunch</c>) leave
        /// <c>CurrentGame</c> on the OLD game: they fire <c>onGameStatePostLoad</c> with the new
        /// one, write <c>persistent.sfs</c> and ask for the scene, all in one call. The file is in
        /// the loaded save's folder, but a player can have copied it there from another save. Every
        /// other announced load has already set <c>CurrentGame</c>, or the flight cache, to the
        /// same game. By the request every one of them has set the save folder too, so the folder
        /// and Parsek's inertness are read here.</para>
        /// </summary>
        internal static GameFacts Entered(GameScenes target, AnnouncedGame announced, bool inThisFrame, GameFacts read,
            IRaceFolder ownFolder = null)
        {
            return target != GameScenes.FLIGHT && inThisFrame && announced.HasGame
                ? FactsOf(announced.RaceNode, announced.Mode, ownFolder)
                : read;
        }

        /// <summary>
        /// Pure: the mark and mode in <paramref name="node"/>: the GAME node, or a root that holds it
        /// (stock passes either). No game for anything else.
        /// </summary>
        internal static AnnouncedGame ReadAnnouncedGame(ConfigNode node)
        {
            ConfigNode game = node == null ? null : node.GetNode("GAME") ?? (node.name == "GAME" ? node : null);
            if (game == null)
                return default(AnnouncedGame);
            // No mode reads as SANDBOX, as in stock's Game(ConfigNode).
            Game.Modes mode;
            Enum.TryParse(game.GetValue("Mode"), out mode);
            return new AnnouncedGame
            {
                HasGame = true,
                RaceNode = ScenarioNodeLookup.FindInGameNode(game, RaceFormat.ScenarioModuleName),
                Mode = mode,
            };
        }

        // Not named OnLevelWasLoaded: Unity looks that name up as its own message and logs an error.
        private void HandleLevelLoaded(GameScenes scene)
        {
            if (scene == GameScenes.SPACECENTER)
                StartCoroutine(LowerCamera(requestSerial));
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
                RaceSites.CheckLoadedGame(WantedSites(), scene.ToString());
                session = ReconcileSession(false);
                // The session tells a test game, which keeps its cheats.
                ParsekRaceCheatHold.Sweep(scene.ToString());
            }
            // A rewatch's return ends in ParsekScenario.OnLoad, which has run by now.
            RaceFreeze.ForgetReturnPoint();
            RaceFreeze.WritesAllowed(out _);
            if (session == null)
                yield break;
            StartSync(session, game.SaveFolder, scene == GameScenes.FLIGHT, CameFromSave(ParsekScenario.Instance?.LoadedAs));
            // For as long as the scene lasts: there is a poll every minute, and more to share after each commit.
            while (serial == requestSerial && RaceSession.Current == session)
            {
                session.Sync.Step();
                ParsekRaceStageEnd.Tick(session);
                yield return null;
            }
        }

        /// <summary>
        /// Whether a load of this kind can have brought an older timeline in. A scene change cannot, nor a
        /// revert or a rewind: they keep what was committed.
        /// </summary>
        internal static bool CameFromSave(LoadKind? loadedAs)
        {
            return loadedAs == LoadKind.Cold || loadedAs == LoadKind.QuickloadFlight;
        }

        private static Recording LoopTailOf(Recording rec, double untilUT, Recording next)
        {
            return LoopTails.Kept(rec, untilUT, next);
        }

        internal void StartSync(RaceSession session, string saveFolder, bool inFlight, bool loadedSave)
        {
            string key = saveFolder + "|" + session.Link.RaceId + "|" + session.Link.PlayerId;
            if (key != syncKey)
            {
                syncMemory = new SyncMemory();
                RaceContentTables.TryGet(session.Link.ContentTableId, out RaceContentTable content);
                exportSource = new RaceExportSource(syncMemory.Files, GravParameterOf, FlownTree,
                    OwnVesselForTesting ?? HasOwnVessel, content, session.Link.PartSets) { ReachedBody = ReachedBodyOf, DrawnOn = LoopTailOf, BodyOf = BodyForTesting ?? FlightBodyOf,
                    DensityOf = ResourceDensityOf, HasSharedOre = RaceOreMap.Asked(session.Link.RaceId, RaceOreMap.ReadSeed) };
                SyncMemory memory = syncMemory;
                string player = session.Link.PlayerId;
                exportSource.TheirFlags = () => RaceExportSource.FlagsOfRivals(memory.Board, player);
                payloadNodes = content != null ? new PayloadPathNodes(content, session.Link.PartSets) : null;
                syncKey = key;
            }
            exportSource.InFlight = inFlight;
            exportSource.ReadRace(session.Manifest);
            session.Sync.TakesResult = ParsekRaceStageEnd.TakesResult;
            // It knows which files their sync program was asked to bring, so it lasts as long as its folder.
            key += "|" + session.Local?.SharedFolderPath;
            if (key != transportKey)
            {
                transport = session.OpenTransport();
                transportKey = key;
            }
            session.StartSync(exportSource, transport, syncMemory, LiveBodyNames(), RaceInstallFacts.ReadRunning(TestToolingUsed, ContentDiffers()), inFlight, loadedSave,
                saveFolder, payloadNodes);
        }

        /// <summary>As the ledger writes them in a milestone's id; null with no game's bodies.</summary>
        internal static HashSet<string> LiveBodyNames()
        {
            try
            {
                List<CelestialBody> bodies = ParsekFlight.PlaybackBodies();
                return bodies == null ? null : new HashSet<string>(bodies.ConvertAll(b => b.name));
            }
            catch (TypeInitializationException)
            {
                // No live game (a headless host).
                return null;
            }
        }

        /// <summary>The mission that is being flown, or null.</summary>
        internal static RecordingTree FlownTree()
        {
            return ParsekFlight.Instance?.ActiveTreeForSerialization;
        }

        /// <summary>Stands for <see cref="HasOwnVessel"/> in a test, which has no world.</summary>
        internal Func<bool> OwnVesselForTesting;

        /// <summary>Stands for <see cref="FlightBodyOf"/> in a test, which has no planets; null counts no flight there.</summary>
        internal Func<string, FlightBody?> BodyForTesting;

        /// <summary>
        /// A craft of the player is in the loaded game's world. An asteroid or comet is nobody's, and a ghost
        /// is a recording. Stock loads vessels only into a scene with a planetarium, but keeps the empty
        /// FlightGlobals over the editor and the other scenes (decompiled <c>Game.Load</c>), so there the
        /// game's saved world is asked.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool HasOwnVessel()
        {
            List<Vessel> live = HighLogic.LoadedSceneHasPlanetarium && FlightGlobals.fetch != null ? FlightGlobals.Vessels : null;
            return AnyOwnCraft(
                live?.Where(v => v != null).Select(v => new KeyValuePair<uint, VesselType>(v.persistentId, v.vesselType)),
                HighLogic.CurrentGame?.flightState?.protoVessels?
                    .Select(p => new KeyValuePair<uint, VesselType>(p.persistentId, p.vesselType)));
        }

        /// <summary>
        /// The live vessels where the scene has them, else the saved ones. With neither list the answer is yes,
        /// because no is what lets a space center move (R1-27).
        /// </summary>
        internal static bool AnyOwnCraft(IEnumerable<KeyValuePair<uint, VesselType>> live, IEnumerable<KeyValuePair<uint, VesselType>> saved)
        {
            return (live ?? saved)?.Any(v => IsOwnCraft(v.Value, v.Key)) ?? true;
        }

        private static bool IsOwnCraft(VesselType type, uint persistentId)
        {
            return type != VesselType.SpaceObject && type != VesselType.Unknown && !GhostMapPresence.IsGhostMapVessel(persistentId);
        }

        /// <summary>Of a body of the loaded game; 0 for a name it does not have.</summary>
        internal static double GravParameterOf(string body)
        {
            return CoastBridgePlayback.LiveBodies(body)?.Rotation.GravParameter ?? 0.0;
        }

        /// <summary>A body of the loaded game and the way it goes; null for a name it does not have, and for the Sun.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static ReachedBody? ReachedBodyOf(string name)
        {
            CelestialBody body = FlightGlobals.fetch != null ? FlightGlobals.Bodies.Find(b => b.name == name) : null;
            Orbit orbit = body != null && body.orbitDriver != null ? body.orbitDriver.orbit : null;
            if (orbit == null || orbit.referenceBody == null)
                return null;
            return new ReachedBody
            {
                Around = orbit.referenceBody.name,
                GravParameterAround = orbit.referenceBody.gravParameter,
                SphereRadius = body.sphereOfInfluence,
                Orbit = WayOf(body, orbit),
            };
        }

        private static OrbitSegment WayOf(CelestialBody body, Orbit orbit)
        {
            return new OrbitSegment
            {
                bodyName = body.name, semiMajorAxis = orbit.semiMajorAxis, eccentricity = orbit.eccentricity, inclination = orbit.inclination,
                longitudeOfAscendingNode = orbit.LAN, argumentOfPeriapsis = orbit.argumentOfPeriapsis,
                meanAnomalyAtEpoch = orbit.meanAnomalyAtEpoch, epoch = orbit.epoch,
            };
        }

        /// <summary>A body of the loaded game for the reading of flights (<see cref="FlightFactsPass"/>); null for a name it does not have.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static FlightBody? FlightBodyOf(string name)
        {
            CelestialBody body = FlightGlobals.fetch != null ? FlightGlobals.Bodies.Find(b => b.name == name) : null;
            if (body == null)
                return null;
            Orbit orbit = body.orbitDriver != null ? body.orbitDriver.orbit : null;
            bool isSun = orbit == null || orbit.referenceBody == null || orbit.referenceBody == body;
            return new FlightBody
            {
                Name = body.name, Around = isSun ? null : orbit.referenceBody.name, Radius = body.Radius, GravParameter = body.gravParameter,
                RotationSeconds = body.rotates ? body.rotationPeriod : 0, AirHeight = body.atmosphere ? body.atmosphereDepth : 0,
                SphereRadius = isSun ? double.PositiveInfinity : body.sphereOfInfluence, HasGround = body.hasSolidSurface, HasSea = body.ocean,
                Orbit = isSun ? new OrbitSegment() : WayOf(body, orbit),
            };
        }

        /// <summary>Tonnes of one unit.</summary>
        private static double ResourceDensityOf(string name) => PartResourceLibrary.Instance?.GetDefinition(name)?.density ?? double.NaN;

        /// <summary>
        /// Lowers the camera of a built Space Center to its site (<see cref="RaceSites.LowerCamera"/>).
        /// </summary>
        private IEnumerator LowerCamera(int serial)
        {
            for (int frame = 1; frame <= CameraGiveUpFrame; frame++)
            {
                yield return null;
                if (serial != requestSerial || RaceSites.LowerCamera())
                    yield break;
            }
            ParsekLog.Warn(Tag, "Space Center camera not found, so it was not lowered");
        }

        /// <summary>
        /// Makes the race session follow the gate: none while the race is not active, else one for
        /// the gate's mark. The race scenario asks for a fresh one as its scene loads
        /// (<paramref name="fresh"/>). The host asks again after the load, because the gate can
        /// still change then: Parsek may turn itself off, or on, after the race module loaded.
        /// Outside an active race it reads no file. Returns the attached session, or null.
        ///
        /// <para>The race-only facts (<see cref="FactCapture"/>) follow the same answer, on every way
        /// out, a session that stays included: a Cold load's reset in <c>ParsekScenario.OnLoad</c>
        /// disarms them, and it can run after the race module's own load, because stock loads the
        /// modules in the save's node order. The pass after the load then arms them again.</para>
        /// </summary>
        internal static RaceSession ReconcileSession(bool fresh)
        {
            FactCapture.ArmForLoadedSave(RaceGate.IsRaceActive, RaceGate.CurrentReason);
            RaceSession current = RaceSession.Current;
            if (!RaceGate.IsRaceActive)
            {
                current?.Detach();
                return null;
            }
            if (!fresh && current != null && RaceGate.SameLink(current.Link, RaceGate.CurrentLink))
            {
                TakeFactsOfSave(current);
                NoteContentOf(current);
                return current;
            }
            RaceSession opened = RaceSession.Open(RaceGate.CurrentLink, RaceFolder.ForCurrentSave());
            opened.Attach();
            // As the race module loads, the game is not whole yet; the pass after the load comes here again.
            if (!fresh)
                NoteContentOf(opened);
            return opened;
        }

        /// <summary>
        /// What this install differs in from the race's content table, for the flights that are recorded from
        /// now on. Read again after each load: the physics settings and the planets can change in a running game.
        /// </summary>
        private static void NoteContentOf(RaceSession session)
        {
            settingsSeen = null;
            RaceContentDiff differs = session.Link.ContentTableId != null ? session.ContentDiff : RaceContentDiff.None;
            FactCapture.NoteContentDiffers(differs.TreeDiffers, differs.PhysicsDiffers, differs.PlanetsDiffer, differs.ModsDiffer, differs.Changed);
        }

        // PhysicsGlobals at the last look; null when it is the first after a load, and one may have moved in between.
        private static double[] settingsSeen;
        internal static Func<double[]> ReadSettingsForTesting;

        /// <summary>
        /// Asked at a recording's start and end and once a second between (<see cref="FactCapture.LookAtContentAgain"/>): a
        /// slider of the debug menu's Physics page has no event. The whole comparison runs only when a setting moved.
        /// </summary>
        internal static void LookAtContentAgain()
        {
            RaceSession session = RaceSession.Current;
            if (session == null || session.Link.ContentTableId == null)
                return;
            double[] now;
            try
            {
                now = ReadSettingsForTesting != null ? ReadSettingsForTesting() : WorldValuesProbe.ReadSettings();
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "physics-look", "Physics settings not read during a flight: " + ex.Message);
                return;
            }
            if (settingsSeen == null || !now.SequenceEqual(settingsSeen))
                NoteContentOf(session);
            settingsSeen = now;
        }

        /// <summary><see cref="StandingGame.ContentDiffers"/> of this game.</summary>
        internal static string ContentDiffers()
        {
            var differs = new List<string>();
            if (FactCapture.ContentTreeDiffers)
                differs.Add(RaceDisclosure.DiffersInTree);
            if (FactCapture.ContentPhysicsDiffers)
                differs.Add(RaceDisclosure.DiffersInPhysics);
            if (FactCapture.ContentPlanetsDiffer)
                differs.Add(RaceDisclosure.DiffersInPlanets);
            if (FactCapture.ContentModsDiffer)
                differs.Add(RaceDisclosure.DiffersInMods);
            if (FactCapture.ChangedPartNames != null)
                differs.Add(RaceDisclosure.DiffersInParts);
            return differs.Count > 0 ? string.Join(",", differs) : null;
        }

        internal static bool TestToolingUsed => FactCapture.TestToolingUsed;

        /// <summary>The save's dated marks as a race file holds them.</summary>
        internal static List<StandingMark> SaveMarks()
        {
            return RaceExportSource.KeptSaveMarks();
        }

        /// <summary>
        /// What the race would say against this game if it were shared now: for the automation seam. The mods and the
        /// difficulty are left out.
        /// </summary>
        internal static RaceDisclosure OwnDisclosure(double ut)
        {
            var now = new Standing { FrontierUT = ut, Game = new StandingGame { TestTooling = TestToolingUsed, ContentDiffers = ContentDiffers() } };
            now.SaveMarks.AddRange(RaceExportSource.SaveMarks(EffectiveState.ComputeELS()));
            now.DebugCompletions.AddRange(RaceExportSource.DebugCompletions());
            return RaceDisclosure.Of(now, new RaceManifest());
        }

        /// <summary>
        /// Adds what the loaded save knows of the player's game to what this game knows. Once as the race module
        /// loads and again after the load, for the same reason as the switch: the reset in between forgets it.
        /// </summary>
        internal static void TakeFactsOfSave(RaceSession session)
        {
            if (session.TestToolingInSave)
                FactCapture.NoteTestTooling("in-save");
            foreach (StandingMark mark in session.SaveMarksInSave)
                FactCapture.NoteSaveMark(mark.MarkKind, mark.Detail, mark.UT);
            foreach (StandingDebugCompletion completion in session.DebugCompletionsInSave)
                FactCapture.NoteDebugCompletion(completion.MilestoneId, completion.UT);
            foreach (FlybyFact flyby in session.FlybysInSave)
                FactCapture.NoteFlyby(flyby);
        }

        /// <summary>
        /// The first decision: what the game about to be entered says. The sites follow it.
        /// </summary>
        internal void DecideAtRequest(GameScenes scene, GameFacts game)
        {
            DecideGateAtRequest(scene, game);
            RaceSites.Reconcile(WantedSites(), scene.ToString());
        }

        /// <summary>
        /// The sites the gate's game wants. By the mark, never by <c>IsRaceActive</c>: with Parsek
        /// inert in a race save, its pads, runways and parked vessels still stand at the home site.
        /// </summary>
        internal static SitesState WantedSites()
        {
            return RaceGate.HasRaceMark ? SitesOf(RaceGate.CurrentLink) : SitesState.Stock;
        }

        private static SitesState SitesOf(RaceLink link) => new SitesState(link.SiteTableId, link.SiteSlot);

        /// <summary>
        /// Whether stock may start this game, asked before it does (<c>Patches.RaceLoadGatePatch</c>).
        /// A race save that cannot have its sites, or whose race this install's mods, tree and parts keep out,
        /// is turned back with one message: no scene of it is built, so nothing is written to it. From the main menu the player stays there; from inside a
        /// game they go there, because the scene they are in belongs to a game that is gone. A game
        /// without a race mark passes without a log line.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool AllowsStart(Game game)
        {
            GameScenes from = HighLogic.LoadedScene;
            string folder = HighLogic.SaveFolder;
            bool waits = false;
            string reason = RefuseStart(ReadFacts(game), game.startScene.ToString(), link => ParsekRaceContentGate.Judge(game, link,
                game.Parameters.Difficulty.BypassEntryPurchaseAfterResearch, from == GameScenes.MAINMENU, () =>
                {
                    HighLogic.CurrentGame = game;
                    HighLogic.SaveFolder = folder;
                    ParsekRaceContentGate.StartAccepted(game, game.Start);
                }, RaceFolder.ForCurrentSave(), RaceSharedFolder.Open, out waits));
            if (waits)
            {
                // As after a refusal: the menu goes on without a game until the player has answered.
                HighLogic.CurrentGame = null;
                return false;
            }
            if (reason == null)
                return true;
            ParsekLog.Warn(Tag, "Race load refused: reason=" + reason + " path=" + from + "->" + game.startScene
                + " save=" + HighLogic.SaveFolder);
            ParsekLog.ScreenMessage(RaceLoadRefusal.MessageFor(reason), RaceLoadRefusal.MessageSeconds);
            if (from == GameScenes.MAINMENU)
                HighLogic.CurrentGame = null;
            else
                HighLogic.LoadScene(GameScenes.MAINMENU);
            return false;
        }

        /// <summary>
        /// Why <paramref name="game"/> must not start, or null. A Hack Gravity left on by a game Parsek leaves
        /// alone is put back first: stock keeps it until KSP is closed, and Kerbin would read as changed. Sets up its sites already, so that a
        /// step that fails is known before the first scene; the scene request then finds nothing left
        /// to do. A mark that does not read (a newer build's, a damaged one) is refused as well: where
        /// its home site is nobody can tell.
        /// </summary>
        /// <param name="content">
        /// The check of the mods, the tree and the parts: a reason, or null. Asked on stock's own Kerbin only, and before the
        /// sites are set up, because its question can wait for the player.
        /// </param>
        internal static string RefuseStart(GameFacts game, string scene, Func<RaceLink, string> content = null)
        {
            if (game.RaceNode == null || !game.ActiveGameMode)
                return null;
            RaceGateDecision gate = DecideFor(game);
            if (gate.Link == null)
                return gate.Reason;
            GravityHackDetector.RestoreActiveHack("RaceLoad");
            string differs = content != null && SiteTable.Get(gate.Link.SiteTableId) != null && RaceSites.CheckKerbinStock(out _)
                ? content(gate.Link) : null;
            if (differs != null)
                return differs;
            SitesDecision sites = RaceSites.Reconcile(SitesOf(gate.Link), "start-" + scene);
            return sites.Action == SitesAction.Refuse ? sites.Reason : null;
        }

        private void DecideGateAtRequest(GameScenes scene, GameFacts game)
        {
            RaceGateDecision previous;
            RaceGateTransition transition;
            if (scene == GameScenes.MAINMENU || !game.HasGame)
            {
                transition = RaceGate.Clear(out previous);
                // The scene's race scenario detaches its own; this drops one it never owned, and
                // disarms the race-only facts, which no scenario load does at the main menu.
                ReconcileSession(false);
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
                    : transition == RaceGateTransition.LeftRace ? "left" : "switched")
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
            return FactsOf(
                ScenarioNodeLookup.FindInProtoList(game.scenarios, RaceFormat.ScenarioModuleName), game.Mode);
        }

        /// <summary>
        /// The facts of a game with this mark and mode in the save folder of this moment, so only at
        /// or after the scene request that enters it. The mark is the one that counts now
        /// (<see cref="RaceSession.MarkNow"/>); a game without one reads no file.
        /// </summary>
        /// <param name="ownFolder">The save's race directory; null: that of the save of this moment.</param>
        internal static GameFacts FactsOf(ConfigNode raceNode, Game.Modes mode, IRaceFolder ownFolder = null)
        {
            return new GameFacts
            {
                HasGame = true,
                RaceNode = raceNode == null ? null : RaceSession.MarkNow(raceNode, ownFolder ?? RaceFolder.ForCurrentSave()),
                ActiveGameMode = ParsekGameModeGate.IsActiveMode(mode),
                ParsekInert = ParsekGameModeGate.IsInertInMode(mode),
                SaveFolder = ParsekGameModeGate.ReadSaveFolder(),
            };
        }
    }
}
