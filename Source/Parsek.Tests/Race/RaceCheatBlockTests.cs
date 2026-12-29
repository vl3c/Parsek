using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar.Screens;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using KSP.UI.Screens.DebugToolbar.Screens.GamePlay;
using Parsek.Patches;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>KSP's cheats are off in a multiplayer game (plan R7-03, design 7.12).</summary>
    [Collection("Sequential")]
    public class RaceCheatBlockTests : IDisposable
    {
        private const string Folder = "camp-a";
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> messages = new List<string>();

        public RaceCheatBlockTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => messages.Add(text);
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            ParsekGameModeGate.SaveFolderOverrideForTesting = Folder;
        }

        public void Dispose()
        {
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekGameModeGate.ResetForTesting();
            RaceGate.Clear(out _);
            RaceSession.Current?.Detach();
            ParsekRaceCheatHold.ResetForTesting();
            FactCapture.ArmForLoadedSave(false, "test");
            Ledger.ResetForTesting();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            DebugActions.ResetForTesting();
            CheatTeleportPlayerScope.ResetForTesting();
            foreach (FieldInfo field in Switches())
                field.SetValue(null, false);
        }

        private static List<FieldInfo> Switches()
        {
            return typeof(CheatOptions).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(bool)).ToList();
        }

        private static void InARace(bool inert = false)
        {
            RaceGate.Apply(RaceGate.Decide(RaceLinkCodecTests.BuildLinkNode(), true, inert), out _);
            if (inert)
                PreParsekBackup.ArmHold(Folder, "test", PreParsekBackup.HoldKind.LoadFault);
        }

        // ------------------------------------------------------------------ the list

        /// <summary>
        /// Every control of the debug menu that stays, by page and handler. What is on no list of
        /// <see cref="RaceCheats"/> and not here is a control nobody has thought about.
        /// </summary>
        private static readonly string[] Free = new[]
        {
            // The teleports, refused where they would act, and what picks their target.
            "ConsoleCommands OnRendezvousCommand",
            "SetOrbit OnSetOrbitClick OnRendezvousClick OnBodyBackClick OnBodyForwardClick OnVesselBackClick OnVesselForwardClick",
            "SetPosition OnSetPositionClick OnBodyBackClick OnBodyForwardClick",
            // The four CheatOptions fields of CheatOptionsWatch.Free.
            "AllowPartClipping OnToggleChanged", "NonStrictPartAttachment OnToggleChanged",
            "BiomesVisibleInMap OnToggleChanged", "PauseOnVesselUnpack OnToggleChanged",
            // Reachable only once a refused switch is on (stock greys them until then).
            "HackGravity OnSliderChanged OnResetClick",
            // Fills in a form whose last button is refused.
            "CheatsObjectThrower OnObjectPrev OnObjectNext OnSizeSet OnSpeedSet OnMassSet",
            "ScreenContractNewItem OnTrivialClicked OnSignificantClicked OnExceptionalClicked",
            "ScreenKerbalCreate OnNameEdit OnRandomClicked OnGenderToggle OnClassToggle OnExperienceLevelSet OnCourageLevelSet "
                + "OnStupidityLevelSet OnVeteranToggle OnBadassToggle",
            // Shows or logs something: overlays, lists, a waypoint, how a comet looks, texts.
            "ConsoleCommands OnHelpCommand OnTimeCommand OnCommentCommand OnInfoCommand OnStackTraceCommand OnVesselsCommand "
                + "OnWaypointCommand OnKSCCommand",
            "CheatsComets OnVesselBackClick OnVesselForwardClick OnCollidersClick OnGeysersClick OnDustClick OnComaClick OnIonTailClick "
                + "OnDustTailClick OnGeyserMultiplierChange OnSnowMultiplierChange OnDustMultiplierChange OnIonMultiplierChange "
                + "OnDustSizeMultiplierChange OnReprimeParticles",
            "ScreenAero OnDataActionMenusToggle OnDataGUIToggle OnForcesInFlightToggle OnForceDisplayScaleSet",
            "ScreenThermal OnDataActionMenusToggle OnDataGUIToggle OnDebugColorsToggle",
            "ScreenResources OnDebugInfoToggle", "ScreenRobotics OnDataActionMenusToggle",
            "ScreenROCs OnROCFinderToggle OnROCScanPointsToggle OnROCStatsEnabledToggle",
            "ScreenDatabaseStrings OnSearchClicked", "ScreenDeltaVInfo OnLogVerboseToggle",
            "Debugging OnMissingKeysToggle OnShowLocalizationKeysToggle OnShowVesselNamingPartsToggle OnUIMasterPixelPerfectToggle "
                + "OnErrorToggle OnExceptionToggle OnInstantFlushToggle",
            "StringsMissingKeysToggle OnToggleChanged", "StringsOverrideMELock OnToggleChanged", "StringsShowKeysToggle OnToggleChanged",
            // What stock offers elsewhere too, or files the content check reads: vessel and target choice, KSP's settings, input
            // locks, the database read again.
            "ConsoleCommands OnSwitchCommand OnTargetvCommand OnSettingsLoadCommand OnSettingsSaveCommand",
            "ScreenPhysics OnSaveClicked OnAutostrutVisualizeToggled OnLegacyOrbitTargetingToggled",
            "ShowInputLocks OnClearClick", "ScreenDatabaseOverview OnReloadClicked OnReloadTextsClicked",
            // Does nothing (decompiled).
            "ScreenMissionExistingItem OnLeftButtonClicked OnRightButtonClicked",
            // The menu itself, and stock's own events.
            "DebugScreen OnExitClick", "DebugScreenScreenToggle OnToggleClick", "DebugScreenInputDouble OnInputChanged",
            "DebugScreenSlider OnSliderChanged", "DebugScreenToggle OnToggleChanged",
            "DebugScreenConsole OnGameSceneLoadRequested OnInputEndEdit OnSubmitclick OnMemoryLogUpdated",
            "SetPosition OnVesselChanged OnVesselSituationChanged OnSceneExit", "ScreenROCs OnStatsChanged",
            "KerbalScreen OnGameStateCreated OnGameStateLoaded OnKerbalAdded OnKerbalRemoved",
            "ScreenAddContracts OnGameStateCreated OnGameStateLoaded", "ScreenAddMissions OnGameStateCreated OnGameStateLoaded",
            "ScreenContractList OnGameStateCreated OnGameStateLoaded OnContractsModified",
            "ScreenMissionList OnGameStateCreated OnGameStateLoaded OnContractsModified",
        }.SelectMany(page => page.Split(' ').Skip(1).Select(handler => page.Split(' ')[0] + "." + handler)).ToArray();

        [Fact]
        public void EveryControlOfTheDebugMenu_IsBlocked_ATeleport_OrNamedAsFree()
        {
            var blocked = new HashSet<MethodBase>(RaceCheatButtonPatch.TargetMethods().Concat(RaceCheatSwitchPatch.TargetMethods())
                .Concat(RaceCheatPhysicsPatch.TargetMethods()));
            foreach (Type patch in new[] { typeof(RaceCheatThrowerPatch), typeof(RaceCheatHeatPatch), typeof(RaceCheatGravityPatch) })
            {
                HarmonyMethod on = patch.GetCustomAttribute<HarmonyPatch>().info;
                blocked.Add(AccessTools.DeclaredMethod(on.declaringType, on.methodName));
            }
            Assert.DoesNotContain(null, blocked);
            Assert.Empty(logLines);

            string[] others = StockTypes()
                .Where(t => t == typeof(ConsoleCommands) || (t.Namespace ?? "").StartsWith("KSP.UI.Screens.DebugToolbar", StringComparison.Ordinal))
                .Where(t => !t.Name.StartsWith("<", StringComparison.Ordinal))
                .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                .Where(m => !blocked.Contains(m) && IsAControl(m))
                .Select(m => m.DeclaringType.Name + "." + m.Name).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(string.Join("\n", Free.OrderBy(n => n, StringComparer.Ordinal)), string.Join("\n", others));
        }

        // One type of the game needs an assembly the tests do not have.
        private static IEnumerable<Type> StockTypes()
        {
            try
            {
                return typeof(CheatOptions).Assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                return ex.Types.Where(t => t != null);
            }
        }

        // Stock names the handler of a control On<something>.
        private static bool IsAControl(MethodInfo m)
        {
            ParameterInfo[] takes = m.GetParameters();
            return m.Name.StartsWith("On", StringComparison.Ordinal) && takes.Length <= 1
                && !new[] { "OnDestroy", "OnEnable", "OnDisable", "OnAwake" }.Contains(m.Name);
        }

        /// <summary>One switch of the list that has no page of its own would stay pressable.</summary>
        [Fact]
        public void EveryBlockedSwitch_HasItsControl()
        {
            foreach (string name in CheatOptionsWatch.Switches.Where(n => n != RaceCheats.AgencySwitch))
            {
                Type page = RaceCheats.SwitchPage(name);
                Assert.True(page != null && page.IsSubclassOf(typeof(DebugScreenToggle)), name);
            }
            Assert.Contains(RaceCheats.AgencySwitch, CheatOptionsWatch.Switches);
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(Difficulty), "Update"));
        }

        [Fact]
        public void EveryPhysicsControl_IsPutBackFromItsOwnValue()
        {
            foreach (RaceCheats.PhysicsControl control in RaceCheats.PhysicsControls)
            {
                Type widget = AccessTools.Field(control.Page, control.Widget)?.FieldType;
                Type value = AccessTools.Property(typeof(PhysicsGlobals), control.Value)?.PropertyType;
                Assert.True(widget?.Name == (value == typeof(bool) ? "Toggle" : "Slider"), control.Handler);
                Assert.True(value == typeof(bool) || value == typeof(float) || value == typeof(double), control.Handler);
            }
        }

        /// <summary>The Comet Kill patch does its button's work itself, so it must find the press refused.</summary>
        [Fact]
        public void ThePressIsRefused_BeforeAnyPatchThatWouldDoItsWork()
        {
            Assert.True(RaceCheats.BeforeAll > Priority.First);
            Assert.Equal(RaceCheats.BeforeAll, typeof(RaceCheatButtonPatch).GetMethod("Prefix", BindingFlags.NonPublic | BindingFlags.Static)
                .GetCustomAttribute<HarmonyPriority>().info.priority);
        }

        // ------------------------------------------------------------------ when they are off

        [Fact]
        public void TheCheatsAreOff_InANormalGame_AlsoWhileParsekIsOff_AndNowhereElse()
        {
            Assert.False(ParsekRaceCheatHold.Applies);
            InARace();
            Assert.True(ParsekRaceCheatHold.Applies);
            InARace(inert: true);
            Assert.True(ParsekRaceCheatHold.Applies);
            ParsekRaceCheatHold.TestGameForTesting = true;
            Assert.False(ParsekRaceCheatHold.Applies);
            ParsekRaceCheatHold.TestGameForTesting = null;
            OffTimelineMode.Enter(Folder, "back", 1.0, "test");
            Assert.False(ParsekRaceCheatHold.Applies);
            OffTimelineMode.Clear("test");
            OffTimelineMode.Enter("another save", "back", 1.0, "test");
            Assert.True(ParsekRaceCheatHold.Applies);
        }

        /// <summary>The race file says it, by the session that has read it.</summary>
        [Fact]
        public void ATestGame_IsKnownByItsRaceFile()
        {
            foreach (bool test in new[] { false, true })
            {
                RaceCreateRequest request = RaceCreatePlanTests.Request();
                request.TestGame = test;
                RaceCreatePlan plan;
                string reason;
                Assert.True(RaceCreatePlan.TryBuild(request, RaceCreatePlanTests.Install(), out plan, out reason), reason);
                var folder = new InMemoryRaceFolder();
                folder.Files[RaceManifestCodec.RaceFileName] = plan.RaceFile;
                RaceGate.Apply(new RaceGateDecision(plan.Link, false, RaceGate.ReasonRace), out _);
                RaceSession session = RaceSession.Open(plan.Link, folder);
                session.Attach();
                Assert.Equal(test, RaceSession.Current.Manifest.TestGame);
                Assert.Equal(!test, ParsekRaceCheatHold.Applies);
                session.Detach();
            }
        }

        // ------------------------------------------------------------------ a scene of the save

        [Fact]
        public void AScene_SwitchesOffWhatIsOn_AndSaysSoOnce()
        {
            Switches().ForEach(f => f.SetValue(null, true));
            InARace();
            Assert.Equal(CheatOptionsWatch.Switches, ParsekRaceCheatHold.Sweep("SPACECENTER"));
            foreach (FieldInfo field in Switches())
                Assert.Equal(CheatOptionsWatch.Free.Contains(field.Name), (bool)field.GetValue(null));
            Assert.Equal(new[] { ParsekRaceCheatHold.SwitchedOffMessage }, messages);
            Assert.Contains(logLines, l => l.Contains("[Race]") && l.Contains("Cheats switched off: names=" + string.Join(",", CheatOptionsWatch.Switches) + " at=SPACECENTER"));

            logLines.Clear();
            Assert.Empty(ParsekRaceCheatHold.Sweep("FLIGHT"));
            Assert.Single(messages);
            Assert.Empty(logLines);

            // What was switched off is plainly off in the player's own game too, and his to switch on again there.
            RaceGate.Clear(out _);
            Assert.False(CheatOptions.InfinitePropellant);
            CheatOptions.InfinitePropellant = true;
            Assert.Empty(ParsekRaceCheatHold.Sweep("SPACECENTER"));
            Assert.True(CheatOptions.InfinitePropellant);
        }

        [Fact]
        public void TheHeatOfDrillsAndConverters_IsBackOn()
        {
            DebugActions.NoteHeatSwitch(false, 1);
            InARace();
            Assert.Equal(new[] { DebugActions.HeatGeneration }, ParsekRaceCheatHold.Sweep("FLIGHT"));
            Assert.Empty(DebugActions.LeftOn());
        }

        // ------------------------------------------------------------------ a press

        [Fact]
        public void APress_IsRefused_WithOneMessage_AndMarksNothing()
        {
            // With Parsek off nothing would file what a funds cheat did, so there every one is refused.
            InARace(inert: true);
            FactCapture.ArmForLoadedSave(true, "race");
            foreach (MethodBase button in RaceCheatButtonPatch.TargetMethods().ToList())
            {
                messages.Clear();
                ParsekRaceCheatHold.ResetForTesting();
                Assert.False(RaceCheatButtonPatch.Prefix(button, null, out _), button.Name);
                Assert.Equal(new[] { ParsekRaceCheatHold.RefusedMessage }, messages);
                var args = new object[] { button, null, null };
                typeof(DebugActionPressPatch).GetMethod("Prefix", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
                Assert.Null(args[2]);
            }
            Assert.Contains(logLines, l => l.Contains("[Race]") && l.Contains("Cheat refused: control=" + DebugActions.MaxTech));
            Assert.Contains(logLines, l => l.Contains("Cheat refused: control=console-funds"));

            Assert.False(RaceCheatSwitchPatch.Prefix(Page<NoCrashDamage>(), true));
            Assert.Contains(logLines, l => l.Contains("Cheat refused: control=NoCrashDamage"));
            Assert.False(RaceCheatThrowerPatch.Prefix(Page<CheatsObjectThrower>(), true));
            Assert.False(RaceCheatHeatPatch.Prefix(Page<KSP.UI.Screens.DebugToolbar.Screens.Resources.ScreenResources>(), false));
            foreach (Type patch in new[] { typeof(DebugObjectThrowerPatch), typeof(DebugHeatSwitchPatch) })
                patch.GetMethod("Postfix", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { patch == typeof(DebugObjectThrowerPatch) });
            Assert.Empty(DebugActions.LeftOn());
            Assert.Empty(FactCapture.DebugCompletions());

            CheatOptions.IgnoreAgencyMindsetOnContracts = true;
            RaceCheatAgencyPatch.Prefix();
            Assert.False(CheatOptions.IgnoreAgencyMindsetOnContracts);
            Assert.Contains(logLines, l => l.Contains("Cheat refused: control=" + RaceCheats.AgencySwitch));
        }

        private static readonly string[] Allowed =
        {
            "CheatsCareer.OnFundsNegBigClick", "CheatsCareer.OnFundsNegClick", "CheatsCareer.OnFundsPosClick", "CheatsCareer.OnFundsPosBigClick",
            "CheatsCareer.OnScienceNegBigClick", "CheatsCareer.OnScienceNegClick", "CheatsCareer.OnSciencePosClick", "CheatsCareer.OnSciencePosBigClick",
            "ConsoleCommands.OnFundsCommand", "ConsoleCommands.OnScienceCommand",
        };

        /// <summary>Owner, 2026-12-29: cheats that add funds or science are allowed, and end that player's scoring.</summary>
        [Fact]
        public void FundsAndScience_AreAllowed_AndEveryOtherButtonIsRefused()
        {
            InARace();
            string[] through = RaceCheatButtonPatch.TargetMethods().Where(b => RaceCheatButtonPatch.Prefix(b, null, out _))
                .Select(b => b.DeclaringType.Name + "." + b.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(Allowed.OrderBy(n => n, StringComparer.Ordinal), through);
        }

        [Theory]
        [InlineData("OnFundsPosClick", GameActionType.FundsEarning, "funds")]
        [InlineData("OnScienceCommand", GameActionType.ScienceEarning, "science")]
        public void AnAllowedCheat_SaysOnceThatItEndsTheScoring(string handler, GameActionType filed, string pool)
        {
            InARace();
            MethodBase button = RaceCheatButtonPatch.TargetMethods().Single(b => b.Name == handler);
            void Press(double ut)
            {
                double before;
                Assert.True(RaceCheatButtonPatch.Prefix(button, null, out before));
                if (!double.IsNaN(ut))
                    Ledger.AddAction(new GameAction { UT = ut, Type = filed, IncomeReason = LiveOnlyIncome.CheatReason });
                RaceCheatButtonPatch.Postfix(button, before);
            }

            // A press that changed nothing, such as a console command without a number.
            Press(double.NaN);
            Assert.Empty(messages);
            Press(500);
            Assert.Equal(new[] { "You changed your " + pool + " with a cheat. From now on you do not score in this game." }, messages);
            Assert.Contains(logLines, l => l.Contains("[Race]") && l.Contains("Cheat ends the scoring: control=") && l.EndsWith(" fromUT=500"));
            Press(600);
            Assert.Single(messages);
            // Back before the first one, his scoring still ran.
            Press(400);
            Assert.Equal(2, messages.Count);
        }

        /// <summary>Stock's console takes these for numbers, and no ledger row can tell a change to or from such a pool, so
        /// the money that comes after it would leave no mark.</summary>
        [Theory]
        [InlineData("NaN", false)]
        [InlineData("Infinity", false)]
        [InlineData("-Infinity", false)]
        [InlineData("1e300", false)]
        [InlineData("1000000", true)]
        [InlineData("-5.5", true)]
        [InlineData("much", true)]
        [InlineData("", true)]
        public void AConsoleAmount_ThatCannotBeFiled_IsRefused(string argument, bool taken)
        {
            InARace();
            foreach (MethodBase command in RaceCheatButtonPatch.TargetMethods().Where(b => b.Name == "OnFundsCommand" || b.Name == "OnScienceCommand").ToList())
                Assert.Equal(taken, RaceCheatButtonPatch.Prefix(command, new object[] { argument }, out _));
            Assert.Equal(taken, messages.Count == 0);
        }

        [Fact]
        public void InASinglePlayerSave_ACheatSaysNothing()
        {
            MethodBase button = RaceCheatButtonPatch.TargetMethods().Single(b => b.Name == "OnFundsPosClick");
            double before;
            Assert.True(RaceCheatButtonPatch.Prefix(button, null, out before));
            Assert.True(double.IsNaN(before));
            Ledger.AddAction(new GameAction { UT = 5, Type = GameActionType.FundsEarning, IncomeReason = LiveOnlyIncome.CheatReason });
            RaceCheatButtonPatch.Postfix(button, before);
            Assert.Empty(messages);
        }

        /// <summary>A dragged slider asks every frame; it says so once.</summary>
        [Fact]
        public void TheSameControlAgainAtOnce_SaysNothingNew()
        {
            InARace();
            ParsekRaceCheatHold.Refuse("physics-DragMultiplier");
            ParsekRaceCheatHold.Refuse("physics-DragMultiplier");
            Assert.Single(messages);
            ParsekRaceCheatHold.Refuse("funds");
            Assert.Equal(2, messages.Count);
        }

        [Fact]
        public void PressingOneOff_IsLeftToKsp()
        {
            InARace();
            Assert.True(RaceCheatSwitchPatch.Prefix(Page<NoCrashDamage>(), false));
            Assert.True(RaceCheatThrowerPatch.Prefix(Page<CheatsObjectThrower>(), false));
            Assert.True(RaceCheatHeatPatch.Prefix(null, true));
            // Hack gravity is refused in every Parsek game; the race's own answer is for a save Parsek is off in.
            Assert.True(RaceCheatGravityPatch.Prefix(null, true));
            InARace(inert: true);
            Assert.True(RaceCheatGravityPatch.Prefix(null, false));
            Assert.False(RaceCheatGravityPatch.Prefix(Page<HackGravity>(), true));
            Assert.Equal(new[] { ParsekRaceCheatHold.RefusedMessage }, messages);
        }

        [Fact]
        public void ATestGame_KeepsItsButtons()
        {
            InARace();
            ParsekRaceCheatHold.TestGameForTesting = true;
            Assert.True(RaceCheatButtonPatch.Prefix(RaceCheatButtonPatch.TargetMethods().First(), null, out _));
            Assert.True(RaceCheatSwitchPatch.Prefix(null, true));
            Assert.Empty(messages);
        }

        // No Unity object behind it: its fields are null, as its widgets are to the patch.
        private static T Page<T>() where T : class
        {
            return (T)FormatterServices.GetUninitializedObject(typeof(T));
        }

        // ------------------------------------------------------------------ the teleports

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATeleport_IsRefused(bool parsekOff)
        {
            InARace(parsekOff);
            var facts = new TeleportEntryFacts { InFlightWithVessel = true, ClearToSave = true, OffInARace = RaceGate.HasRaceMark };
            Assert.Equal("Teleporting is off in multiplayer games. Try it in a single-player sandbox game.",
                CheatTeleportTestMode.RefusalMessage(CheatTeleportTestMode.DecideEntryRefusal(facts)));

            // It never reaches KSP, also where Parsek is off and would else stand aside.
            CheatTeleportPlayerScope.Open("test");
            Assert.True(CheatTeleportPlayerScope.ShouldIntercept(true, "SetShipOrbit"));
        }

        [Fact]
        public void ATeleport_InTheTestModeAndInAnInertSinglePlayerSave_IsKsps()
        {
            CheatTeleportPlayerScope.Open("test");
            InARace(inert: true);
            OffTimelineMode.Enter(Folder, "back", 1.0, "test");
            Assert.False(CheatTeleportPlayerScope.ShouldIntercept(true, "SetShipOrbit"));
            OffTimelineMode.Clear("test");
            RaceGate.Clear(out _);
            PreParsekBackup.ArmHold(Folder, "test", PreParsekBackup.HoldKind.LoadFault);
            Assert.False(CheatTeleportPlayerScope.ShouldIntercept(true, "SetShipOrbit"));
        }

        // ------------------------------------------------------------------ the wiring

        /// <summary>The sweep comes after the session, which says whether it is a test game.</summary>
        [Fact]
        public void EveryScene_IsSwept_OnceItsSessionStands()
        {
            string host = SourceTextCache.ReadAllText(System.IO.Path.Combine(Race1LaneLogTests.Repo("Source", "Parsek"), "Controllers", "ParsekRaceBoot.cs"));
            int loaded = host.IndexOf("IEnumerator DecideWhenLoaded(", StringComparison.Ordinal);
            int session = host.IndexOf("session = ReconcileSession(false);", loaded, StringComparison.Ordinal);
            int sweep = host.IndexOf("ParsekRaceCheatHold.Sweep(scene.ToString());", session, StringComparison.Ordinal);
            Assert.True(loaded > 0 && session > loaded && sweep > session);
            Assert.True(host.IndexOf("yield break;", session, StringComparison.Ordinal) > sweep);
            string teleport = SourceTextCache.ReadAllText(System.IO.Path.Combine(
                Race1LaneLogTests.Repo("Source", "Parsek"), "Controllers", "ParsekScenario.OffTimeline.cs"));
            Assert.Contains("f.OffInARace = RaceGate.HasRaceMark;", teleport);
        }
    }
}
