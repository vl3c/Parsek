using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine.UI;

namespace Parsek.Patches
{
    /// <summary>
    /// The race suit is locked (design 7.4): in a race save stock's suit window shows the kerbal in the
    /// suit he wears and offers no other. The window itself opens, and the helmet, the neck ring and
    /// the suit light stay the player's. Every patch here reads <see cref="RaceGate.HasRaceMark"/> first,
    /// so the lock holds while Parsek is off in the save, and the grey buttons, the reason on stock's own suit label and the refused choice go together.
    /// Outside a race save stock runs untouched.
    ///
    /// <para>Stock (<c>HelmetSuitPickerWindow</c>, <c>SuitButton</c>, <c>ComboSelector</c>,
    /// <c>ComboButton</c>, decompiled, KSP 1.12.5): every suit choice arrives as
    /// <c>GameEvents.onSuitComboSelection</c> at the private <c>OnComboSelected</c>. The helmet and the
    /// light button of a suit's panel fire it too, with the panel's own suit. And opening the window for
    /// a kerbal who has never been outside puts him in the first suit of the list by itself
    /// (<c>InitSelection</c>).</para>
    /// </summary>
    internal static class RaceSuitPicker
    {
        internal const string Reason = "Race suits are locked to your race look";
        internal const string Tag = "RaceLooks";

        internal static readonly string[] SuitButtonFields = { "button" };
        internal static readonly string[] SelectorButtonFields = { "buttonPrevious", "buttonNext" };
        internal static readonly string[] ComboButtonFields = { "buttonMain" };

        internal static MethodBase Target(string method, params Type[] parameters)
        {
            MethodBase target = AccessTools.Method(typeof(HelmetSuitPickerWindow), method, parameters);
            if (target == null)
                ParsekLog.Warn(Tag, "HelmetSuitPickerWindow." + method + " not found - its half of the race suit lock is off");
            return target;
        }

        /// <summary>The suit he wears may be chosen again: the helmet and light buttons do that.</summary>
        internal static bool Refuses(string worn, string chosen) => chosen != worn;

        internal static void Grey(HelmetSuitPickerWindow window)
        {
            foreach (SuitButton suit in window.suitButtons)
            {
                Grey(suit, SuitButtonFields);
                Grey(suit.comboSelector, SelectorButtonFields);
                foreach (ComboButton combo in suit.comboSelector.comboList)
                    Grey(combo, ComboButtonFields);
            }
        }

        private static void Grey(object owner, string[] fields)
        {
            foreach (string field in fields)
                if (AccessTools.Field(owner.GetType(), field)?.GetValue(owner) is Button button)
                    button.interactable = false;
        }
    }

    [HarmonyPatch]
    internal static class RaceSuitPickerSetupPatch
    {
        internal static MethodBase TargetMethod() => RaceSuitPicker.Target("SetupSuitTypeButtons",
            typeof(KSP.UI.CrewListItem), typeof(ProtoCrewMember), typeof(KSP.UI.CrewListItem.KerbalTypes));

        internal static void Postfix(HelmetSuitPickerWindow __instance, ProtoCrewMember crew)
        {
            if (!RaceGate.HasRaceMark)
                return;
            RaceSuitPicker.Grey(__instance);
            ParsekLog.Verbose(RaceSuitPicker.Tag, "Suit choice blocked: kerbal=" + crew.name + " suit=" + crew.ComboId);
        }
    }

    /// <summary>Selects the suit he wears, as stock does for a kerbal who has been outside.</summary>
    [HarmonyPatch]
    internal static class RaceSuitPickerInitPatch
    {
        internal static MethodBase TargetMethod() => RaceSuitPicker.Target("InitSelection");

        private static readonly MethodInfo InitFromKerbal =
            AccessTools.Method(typeof(HelmetSuitPickerWindow), "InitFromProtoCrewData", Type.EmptyTypes);

        internal static bool Prefix(HelmetSuitPickerWindow __instance)
        {
            if (!RaceGate.HasRaceMark || InitFromKerbal == null)
                return true;
            InitFromKerbal.Invoke(__instance, null);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class RaceSuitPickerChoicePatch
    {
        internal static MethodBase TargetMethod() => RaceSuitPicker.Target("OnComboSelected",
            typeof(ComboSelector), typeof(string), typeof(int));

        internal static bool Prefix(string comboId, ProtoCrewMember ___crew)
        {
            if (!RaceGate.HasRaceMark || ___crew == null || !RaceSuitPicker.Refuses(___crew.ComboId, comboId))
                return true;
            ParsekLog.Verbose(RaceSuitPicker.Tag, "Suit choice refused: kerbal=" + ___crew.name + " suit=" + ___crew.ComboId
                + " chosen=" + comboId);
            return false;
        }
    }

    /// <summary>Stock writes the suit's name into the window's label here, on opening and again after
    /// each helmet or light click, so the reason is added here.</summary>
    [HarmonyPatch]
    internal static class RaceSuitPickerLabelPatch
    {
        internal static MethodBase TargetMethod() => RaceSuitPicker.Target("UpdateDisplayName",
            typeof(string), typeof(ProtoCrewMember.KerbalSuit));

        internal static void Postfix(HelmetSuitPickerWindow __instance)
        {
            if (!RaceGate.HasRaceMark)
                return;
            foreach (SuitButton suit in __instance.suitButtons)
                if (suit.ComboName != null)
                    suit.ComboName.text += "\n" + RaceSuitPicker.Reason;
        }
    }
}
