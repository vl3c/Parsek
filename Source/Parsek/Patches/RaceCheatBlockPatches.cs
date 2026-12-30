using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar.Screens;
using KSP.UI.Screens.DebugToolbar.Screens.Cheats;
using KSP.UI.Screens.DebugToolbar.Screens.GamePlay;
using KSP.UI.Screens.DebugToolbar.Screens.Physics;
using KSP.UI.Screens.DebugToolbar.Screens.Resources;
using UnityEngine.UI;

namespace Parsek.Patches
{
    /// <summary>
    /// What the Alt+F12 debug menu offers and what of it a multiplayer game refuses (design 7.12, plan R7-03). All
    /// of it was read in stock's code (decompiled, KSP 1.12.5): each page wires its controls to the handlers named
    /// here. A handler in none of the lists of this class turns <c>RaceCheatBlockTests</c> red.
    ///
    /// <para>Free is what only shows something, the editor's two placement switches, and the difficulty settings,
    /// which stock's own window has too. The teleports are refused where they
    /// would act (<see cref="TeleportEntryRefusal.OffInARace"/>); hack gravity is refused in every Parsek game
    /// (<see cref="HackGravityTogglePatch"/>).</para>
    /// </summary>
    internal static class RaceCheats
    {
        /// <summary>
        /// Before <see cref="DebugActionPressPatch"/> and the Comet Kill patch, which does the work of its button
        /// itself.
        /// </summary>
        internal const int BeforeAll = Priority.First + 100;

        /// <summary>Beside <see cref="DebugActionPressPatch.Handlers"/>: what no debug mark is needed for, because a ledger
        /// row or the content check tells of it. Type, handler and the name in the log.</summary>
        internal static readonly KeyValuePair<Type, string[]>[] MoreHandlers =
        {
            DebugActionPressPatch.On(typeof(CheatsCareer),
                "OnFundsNegBigClick", ParsekRaceCheatHold.FundsControl, "OnFundsNegClick", ParsekRaceCheatHold.FundsControl,
                "OnFundsPosClick", ParsekRaceCheatHold.FundsControl, "OnFundsPosBigClick", ParsekRaceCheatHold.FundsControl,
                "OnScienceNegBigClick", ParsekRaceCheatHold.ScienceControl, "OnScienceNegClick", ParsekRaceCheatHold.ScienceControl,
                "OnSciencePosClick", ParsekRaceCheatHold.ScienceControl, "OnSciencePosBigClick", ParsekRaceCheatHold.ScienceControl,
                "OnRepNegBigClick", "reputation", "OnRepNegClick", "reputation", "OnRepPosClick", "reputation", "OnRepPosBigClick", "reputation"),
            DebugActionPressPatch.On(typeof(ConsoleCommands),
                "OnFundsCommand", ParsekRaceCheatHold.ConsoleFundsControl, "OnScienceCommand", ParsekRaceCheatHold.ConsoleScienceControl,
                "OnReputationCommand", "console-reputation"),
            DebugActionPressPatch.On(typeof(ScreenKerbalEVAMaterial), "ApplyChanges", "kerbal-material"),
        };

        /// <summary>A control of the Physics pages: its handler, its widget's field, and the <c>PhysicsGlobals</c> value both are for.</summary>
        internal struct PhysicsControl
        {
            internal Type Page;
            internal string Handler, Widget, Value;
        }

        internal static readonly PhysicsControl[] PhysicsControls =
        {
            On(typeof(ScreenAero), "OnGlobalLiftSet", "globalLiftSlider", "LiftMultiplier"),
            On(typeof(ScreenAero), "OnLiftDragSet", "liftDragSlider", "LiftDragMultiplier"),
            On(typeof(ScreenAero), "OnBodyLiftSet", "bodyLiftSlider", "BodyLiftMultiplier"),
            On(typeof(ScreenDrag), "OnApplyDragToggle", "applyDrag", "ApplyDrag"),
            On(typeof(ScreenDrag), "OnDragSpheresToggle", "dragSpheres", "DragCubesUseSpherical"),
            On(typeof(ScreenDrag), "OnDragAccelerationToggle", "dragAcceleration", "DragUsesAcceleration"),
            On(typeof(ScreenDrag), "OnNonPhysicalDragToggle", "nonPhysicalDrag", "ApplyDragToNonPhysicsParts"),
            On(typeof(ScreenDrag), "OnNonPhysicalCoMToggle", "nonPhysicalCoM", "ApplyDragToNonPhysicsPartsAtParentCoM"),
            On(typeof(ScreenDrag), "OnGlobalDragSet", "globalDragSlider", "DragMultiplier"),
            On(typeof(ScreenDrag), "OnCubeMultiplierSet", "cubeMultiplierSlider", "DragCubeMultiplier"),
            On(typeof(ScreenDrag), "OnAngularDragSet", "angularDragSlider", "AngularDragMultiplier"),
            On(typeof(ScreenThermal), "OnRadiationEnabledToggle", "radiationEnabled", "ThermalRadiationEnabled"),
            On(typeof(ScreenThermal), "OnRadiationFactorSet", "radiationFactorSlider", "RadiationFactor"),
            On(typeof(ScreenThermal), "OnConductionEnabledToggle", "conductionEnabled", "ThermalConductionEnabled"),
            On(typeof(ScreenThermal), "OnConductionFactorSet", "conductionFactorSlider", "ConductionFactor"),
            On(typeof(ScreenThermal), "OnConvectionEnabledToggle", "convectionEnabled", "ThermalConvectionEnabled"),
            On(typeof(ScreenThermal), "OnConvectionFactorSet", "convectionFactorSlider", "MachConvectionFactor"),
            On(typeof(ScreenThermal), "OnGenerationFactorSet", "generationFactorSlider", "InternalHeatProductionFactor"),
            On(typeof(ScreenThermal), "OnNewtonianFactorSet", "newtonianFactorSlider", "NewtonianTemperatureFactor"),
            On(typeof(ScreenThermal), "OnLuminosityFactorSet", "luminosityFactorSlider", "SolarLuminosityAtHome"),
            On(typeof(ScreenThermal), "OnInsolationFactorSet", "insolationFactorSlider", "SolarInsolationAtHome"),
        };

        private static PhysicsControl On(Type page, string handler, string widget, string value)
        {
            return new PhysicsControl { Page = page, Handler = handler, Widget = widget, Value = value };
        }

        /// <summary>The one handler of that name, or null.</summary>
        internal static MethodInfo Handler(Type page, string name)
        {
            return AccessTools.DeclaredMethod(page, name);
        }

        /// <summary>
        /// The switch pages of <c>CheatOptions</c>, one class each, named like its field. The one of the agencies'
        /// mindset is on the Difficulty page (<see cref="RaceCheatAgencyPatch"/>).
        /// </summary>
        internal static Type SwitchPage(string field)
        {
            return typeof(InfinitePropellant).Assembly.GetType(typeof(InfinitePropellant).Namespace + "." + field);
        }

        internal const string AgencySwitch = "IgnoreAgencyMindsetOnContracts";

        internal static IEnumerable<MethodBase> Found(IEnumerable<KeyValuePair<string, MethodInfo>> named)
        {
            var found = new List<MethodBase>();
            var missing = new List<string>();
            foreach (KeyValuePair<string, MethodInfo> one in named)
            {
                if (one.Value != null)
                    found.Add(one.Value);
                else
                    missing.Add(one.Key);
            }
            Warn(missing);
            return found;
        }

        internal static void Warn(List<string> missing)
        {
            if (missing.Count > 0)
                ParsekLog.Warn("Race", "Debug menu handlers not found, so a multiplayer game does not refuse them: " + string.Join(",", missing));
        }
    }

    /// <summary>The buttons and the console's commands.</summary>
    [HarmonyPatch]
    internal static class RaceCheatButtonPatch
    {
        private static Dictionary<MethodBase, string> controls;

        internal static IEnumerable<MethodBase> TargetMethods()
        {
            var missing = new List<string>();
            controls = DebugActionPressPatch.Resolve(DebugActionPressPatch.Handlers.Concat(RaceCheats.MoreHandlers), missing);
            RaceCheats.Warn(missing);
            return controls.Keys;
        }

        [HarmonyPriority(RaceCheats.BeforeAll)]
        internal static bool Prefix(MethodBase __originalMethod, object[] __args, out double __state)
        {
            if (!RaceGate.HasRaceMark)
            {
                __state = double.NaN;
                return true;
            }
            __state = double.NaN;
            string control = ControlOf(__originalMethod);
            if (ParsekRaceCheatHold.IsAllowed(control) && ParsekRaceCheatHold.IsAnAmount(__args))
            {
                __state = ParsekRaceCheatHold.ScoringEndsUT();
                return true;
            }
            if (!ParsekRaceCheatHold.Applies)
                return true;
            if (__originalMethod.DeclaringType == typeof(ConsoleCommands))
                DebugCheatMenu.WriteConsoleLine(ParsekRaceCheatHold.RefusedMessage);
            ParsekRaceCheatHold.Refuse(control);
            return false;
        }

        /// <summary>By now the change has been filed: stock tells of it before it returns (decompiled <c>Funding.AddFunds</c>,
        /// <c>SetFunds</c> and <c>ResearchAndDevelopment.CheatAddScience</c>, <c>SetScience</c>, all with the reason Cheating).</summary>
        internal static void Postfix(MethodBase __originalMethod, double __state)
        {
            if (!RaceGate.HasRaceMark || double.IsNaN(__state))
                return;
            ParsekRaceCheatHold.NoteAllowed(ControlOf(__originalMethod), __state);
        }

        private static string ControlOf(MethodBase handler)
        {
            string control;
            return controls != null && controls.TryGetValue(handler, out control) ? control : handler.Name;
        }
    }

    /// <summary>The switches of the Cheats page: one that is pressed on goes back off, one that is on can be pressed off.</summary>
    [HarmonyPatch]
    internal static class RaceCheatSwitchPatch
    {
        internal static IEnumerable<MethodBase> TargetMethods()
        {
            return RaceCheats.Found(CheatOptionsWatch.Switches.Where(name => name != RaceCheats.AgencySwitch).Select(name =>
                new KeyValuePair<string, MethodInfo>(name, RaceCheats.Handler(RaceCheats.SwitchPage(name), "OnToggleChanged"))));
        }

        [HarmonyPriority(RaceCheats.BeforeAll)]
        internal static bool Prefix(DebugScreenToggle __instance, bool __0)
        {
            if (!RaceGate.HasRaceMark || !__0 || !ParsekRaceCheatHold.Applies)
                return true;
            RaceCheatWidgets.Show(__instance.toggle, false);
            ParsekRaceCheatHold.Refuse(__instance.GetType().Name);
            return false;
        }
    }

    /// <summary>
    /// The switch for the agencies' mindset has no handler that could be hooked: the Difficulty page writes the field
    /// in a listener of its own and shows it again each frame (<c>Difficulty.Update</c>), so it is answered there.
    /// </summary>
    [HarmonyPatch(typeof(Difficulty), "Update")]
    internal static class RaceCheatAgencyPatch
    {
        internal static void Prefix()
        {
            if (!RaceGate.HasRaceMark || !CheatOptions.IgnoreAgencyMindsetOnContracts || !ParsekRaceCheatHold.Applies)
                return;
            CheatOptions.IgnoreAgencyMindsetOnContracts = false;
            ParsekRaceCheatHold.Refuse(RaceCheats.AgencySwitch);
        }
    }

    [HarmonyPatch(typeof(CheatsObjectThrower), "OnArmedToggle")]
    internal static class RaceCheatThrowerPatch
    {
        internal static bool Prefix(CheatsObjectThrower __instance, bool __0)
        {
            if (!RaceGate.HasRaceMark || !__0 || !ParsekRaceCheatHold.Applies)
                return true;
            RaceCheatWidgets.Show(__instance.armedToggle, false);
            ParsekRaceCheatHold.Refuse(DebugActions.ObjectThrower);
            return false;
        }
    }

    [HarmonyPatch(typeof(ScreenResources), "OnHeatGenerationToggle")]
    internal static class RaceCheatHeatPatch
    {
        internal static bool Prefix(ScreenResources __instance, bool __0)
        {
            if (!RaceGate.HasRaceMark || __0 || !ParsekRaceCheatHold.Applies)
                return true;
            RaceCheatWidgets.Show(__instance.heatGenerationToggle, true);
            ParsekRaceCheatHold.Refuse(DebugActions.HeatGeneration);
            return false;
        }
    }

    /// <summary>The switches and sliders of the Physics pages.</summary>
    [HarmonyPatch]
    internal static class RaceCheatPhysicsPatch
    {
        internal static IEnumerable<MethodBase> TargetMethods()
        {
            return RaceCheats.Found(RaceCheats.PhysicsControls.Select(c =>
                new KeyValuePair<string, MethodInfo>(c.Page.Name + "." + c.Handler, RaceCheats.Handler(c.Page, c.Handler))));
        }

        internal static bool Prefix(MethodBase __originalMethod, object __instance)
        {
            if (!RaceGate.HasRaceMark || !ParsekRaceCheatHold.Applies)
                return true;
            RaceCheats.PhysicsControl control = Array.Find(RaceCheats.PhysicsControls,
                c => c.Page == __originalMethod.DeclaringType && c.Handler == __originalMethod.Name);
            RaceCheatWidgets.ShowPhysics(__instance, control);
            ParsekRaceCheatHold.Refuse("physics-" + control.Value);
            return false;
        }
    }

    /// <summary>
    /// Hack gravity in a race save whose Parsek is off: <see cref="HackGravityTogglePatch"/> leaves such a save to
    /// stock.
    /// </summary>
    [HarmonyPatch(typeof(HackGravity), "OnToggleChanged")]
    internal static class RaceCheatGravityPatch
    {
        internal static bool Prefix(HackGravity __instance, bool __0)
        {
            if (!RaceGate.HasRaceMark || RaceGate.IsRaceActive || !__0 || !ParsekRaceCheatHold.Applies)
                return true;
            RaceCheatWidgets.Show(__instance.toggle, false);
            ParsekRaceCheatHold.Refuse("hack-gravity");
            return false;
        }
    }

    /// <summary>Puts a refused control back without its handler running again.</summary>
    internal static class RaceCheatWidgets
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Show(Toggle toggle, bool on)
        {
            if (toggle != null)
                toggle.SetIsOnWithoutNotify(on);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ShowPhysics(object page, RaceCheats.PhysicsControl control)
        {
            object widget = AccessTools.Field(control.Page, control.Widget)?.GetValue(page);
            object value = AccessTools.Property(typeof(PhysicsGlobals), control.Value)?.GetValue(null, null);
            if (value == null)
                return;
            if (value is bool on)
                Show(widget as Toggle, on);
            else if (widget is Slider slider && slider != null)
                slider.SetValueWithoutNotify(Convert.ToSingle(value));
        }
    }
}
