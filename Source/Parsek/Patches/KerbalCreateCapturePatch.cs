using System;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens.DebugToolbar.Screens.GamePlay;

namespace Parsek.Patches
{
    /// <summary>
    /// Captures the Alt+F12 debug menu's Create kerbal button (Gameplay > Kerbals > Create,
    /// private <c>ScreenKerbalCreate.OnSubmitClicked</c>, decompiled KSP 1.12.5): stock builds
    /// a <c>ProtoCrewMember(Crew)</c> Available with the chosen trait, level, courage,
    /// stupidity, veteran and badass flags and calls <c>CrewRoster.AddCrewMember</c>, with no
    /// hire cost and no <c>OnCrewmemberHired</c>. The prefix reads the name the screen will
    /// use and whether the roster already has it; the postfix files the made kerbal through
    /// <see cref="Capture"/> when the press added him. Stock's
    /// <c>AddCrewMember</c> is called by stock's own roster generation too, so the button is
    /// the only seam that names a cheat.
    /// </summary>
    [HarmonyPatch]
    internal static class KerbalCreateCapturePatch
    {
        /// <summary>What the prefix saw before stock ran: the name and whether it existed.</summary>
        internal sealed class PressState
        {
            public string Name;
            public bool ExistedBefore;
        }

        private static readonly FieldInfo CurrentNameField =
            AccessTools.Field(typeof(ScreenKerbalCreate), "currentName");

        static MethodBase TargetMethod()
        {
            var method = ResolveTargetMethodForTesting();
            if (method == null)
                ParsekLog.Warn(CheatKerbalCreation.Tag,
                    "ScreenKerbalCreate.OnSubmitClicked not found - a kerbal the debug menu makes will not be filed. " +
                    "Harmony will skip this patch (caught by ParsekHarmony try/catch).");
            return method;
        }

        internal static MethodBase ResolveTargetMethodForTesting()
        {
            return AccessTools.Method(typeof(ScreenKerbalCreate), "OnSubmitClicked", Type.EmptyTypes);
        }

        static void Prefix(ScreenKerbalCreate __instance, out PressState __state)
        {
            __state = null;
            if (ParsekGameModeGate.CheckInert("KerbalCreateCapturePatch.Prefix")) return; // S9 game-mode gate
            try
            {
                string name = __instance != null && CurrentNameField != null
                    ? CurrentNameField.GetValue(__instance) as string
                    : null;
                __state = new PressState { Name = name, ExistedBefore = ReadType(name).HasValue };
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(CheatKerbalCreation.Tag,
                    "Debug menu Create kerbal: reading the name failed (" + ex.GetType().Name + ") - not filed");
            }
        }

        static void Postfix(PressState __state)
        {
            if (ParsekGameModeGate.CheckInert("KerbalCreateCapturePatch.Postfix")) return; // S9 game-mode gate
            if (__state == null) return;
            try
            {
                ProtoCrewMember.KerbalType? typeAfter = ReadType(__state.Name);
                CheatKerbalCreation.CaptureDecision decision =
                    CheatKerbalCreation.DecideCapture(__state.Name, __state.ExistedBefore, typeAfter);
                if (decision != CheatKerbalCreation.CaptureDecision.Capture)
                {
                    ParsekLog.Info(CheatKerbalCreation.Tag,
                        $"Debug menu Create kerbal '{__state.Name ?? "(none)"}' not filed: {decision} " +
                        $"(typeAfter={(typeAfter.HasValue ? typeAfter.Value.ToString() : "absent")})");
                    return;
                }
                Capture(HighLogic.CurrentGame.CrewRoster[__state.Name],
                    Planetarium.GetUniversalTime());
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(CheatKerbalCreation.Tag,
                    "Debug menu Create kerbal capture failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>
        /// Files the row for a kerbal the debug menu just made, at the live UT, through the
        /// live-only door (<see cref="LedgerOrchestrator.OnLiveOnlyIncome"/>).
        /// </summary>
        internal static void Capture(ProtoCrewMember pcm, double ut)
        {
            if (pcm == null) return;
            GameAction row = CheatKerbalCreation.BuildRow(pcm.name, pcm.trait, pcm.gender.ToString(),
                pcm.experienceLevel, pcm.courage, pcm.stupidity, pcm.veteran, pcm.isBadass, ut);
            ParsekLog.Info(CheatKerbalCreation.Tag,
                $"Debug menu made kerbal {CheatKerbalCreation.Describe(row)} " +
                $"ut={ut.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}: filed as a free " +
                "live-only hire (a rewind or Re-Fly to before it makes him again when the clock reaches it; " +
                "loading a save made before him or reverting this flight undoes him unless a committed "
                + "recording flies him)");
            LedgerOrchestrator.OnLiveOnlyIncome(ut, new System.Collections.Generic.List<GameAction> { row },
                CheatKerbalCreation.Reason);
        }

        private static ProtoCrewMember.KerbalType? ReadType(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            KerbalRoster roster = HighLogic.CurrentGame?.CrewRoster;
            ProtoCrewMember pcm = roster != null ? roster[name] : null;
            return pcm != null ? pcm.type : (ProtoCrewMember.KerbalType?)null;
        }
    }
}
