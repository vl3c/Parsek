using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Expansions.Serenity.DeployedScience.Runtime;
using FinePrint.Contracts.Parameters;
using HarmonyLib;
using KSP.UI.Screens;
using KSPAchievements;
using SentinelMission;

namespace Parsek
{
    /// <summary>
    /// Marks the stock methods whose screen messages report science or career progress no player
    /// action of the visit caused, so <see cref="RewatchModNoticePatch"/> can hide them in a
    /// Mission Rewatch (<see cref="RewatchStockNotices"/>). Decompiled KSP 1.12.5, what each posts:
    /// <list type="bullet">
    /// <item><c>DeployedScienceExperiment.SendDataToComms</c>: a ground station's "generated and
    /// successfully transmitted" (and the no-connection, no-power and seismic ones), on screen
    /// and in the mailbox (<c>persist: true</c>); <c>CalcSendSeismicScience</c>: an impact its
    /// station could not record.</item>
    /// <item><c>ResearchAndDevelopment.SubmitScienceData</c> (six arguments, the one every
    /// submission ends in): the data and science line, in FLIGHT.</item>
    /// <item><c>ModuleDataTransmitter</c>: start errors, the upload's progress and completion
    /// (the coroutine's MoveNext) and the abort.</item>
    /// <item><c>ModuleScienceLab.OnTransmissionComplete</c> / <c>TransmissionErrorScreenMessage</c>
    /// and <c>ModuleScienceConverter.PostProcess</c> (a lab full of science).</item>
    /// <item><c>SentinelModule.ShowMessage</c>, <c>SentinelParameter.DiscoverAsteroid</c>,
    /// <c>CometDetectionParameter.CometDetected</c>: a Sentinel telescope's scan.</item>
    /// <item><c>PointOfInterest.OnAnomalyLoaded</c>: an anomaly or launch site found (the camera
    /// drone would be the finder).</item>
    /// </list>
    /// The scope is opened in every flight; only the hiding reads the rewatch.
    /// </summary>
    [HarmonyPatch]
    internal static class RewatchStockNoticeSourcePatch
    {
        private const string Tag = "Rewatch";

        /// <summary>One listed stock source: its type, its method and whether the message comes from the coroutine body.</summary>
        internal struct Source
        {
            internal Type Type;
            internal string Method;
            internal bool Coroutine;

            internal string Name => Type.Name + "." + Method;
        }

        internal static Source[] Sources()
        {
            return new[]
            {
                new Source { Type = typeof(DeployedScienceExperiment), Method = "SendDataToComms" },
                new Source { Type = typeof(DeployedScienceExperiment), Method = "CalcSendSeismicScience" },
                new Source { Type = typeof(ResearchAndDevelopment), Method = "SubmitScienceData" },
                new Source { Type = typeof(ModuleDataTransmitter), Method = "StartTransmission" },
                new Source { Type = typeof(ModuleDataTransmitter), Method = "transmitQueuedData", Coroutine = true },
                new Source { Type = typeof(ModuleDataTransmitter), Method = "AbortTransmission" },
                new Source { Type = typeof(ModuleScienceLab), Method = "OnTransmissionComplete" },
                new Source { Type = typeof(ModuleScienceLab), Method = "TransmissionErrorScreenMessage" },
                new Source { Type = typeof(ModuleScienceConverter), Method = "PostProcess" },
                new Source { Type = typeof(SentinelModule), Method = "ShowMessage" },
                new Source { Type = typeof(SentinelParameter), Method = "DiscoverAsteroid" },
                new Source { Type = typeof(CometDetectionParameter), Method = "CometDetected" },
                new Source { Type = typeof(PointOfInterest), Method = "OnAnomalyLoaded" },
            };
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            var missing = new List<string>();
            List<MethodBase> targets = ResolveTargets(missing);
            if (missing.Count > 0)
                ParsekLog.Warn(Tag, "stock notice sources not found: " + string.Join(", ", missing.ToArray())
                    + "; their messages show in a rewatch");
            return targets;
        }

        internal static List<MethodBase> ResolveTargets(List<string> missing)
        {
            var targets = new List<MethodBase>();
            foreach (Source source in Sources())
            {
                MethodBase found = Resolve(source);
                if (found != null) targets.Add(found);
                else missing.Add(source.Name);
            }
            return targets;
        }

        /// <summary>
        /// The declared method (of an overloaded name the one with the most parameters, which the
        /// others call), or its iterator's MoveNext for a coroutine.
        /// </summary>
        private static MethodBase Resolve(Source source)
        {
            MethodInfo best = null;
            foreach (MethodInfo m in AccessTools.GetDeclaredMethods(source.Type))
            {
                if (m.Name != source.Method) continue;
                if (best == null || m.GetParameters().Length > best.GetParameters().Length)
                    best = m;
            }
            if (best == null || !source.Coroutine)
                return best;
            foreach (Type nested in source.Type.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public))
                if (nested.Name.StartsWith("<" + source.Method + ">", StringComparison.Ordinal))
                    return AccessTools.DeclaredMethod(nested, "MoveNext");
            return null;
        }

        /// <summary>The name a target is logged under: a coroutine body goes by its method.</summary>
        internal static string SourceName(MethodBase target)
        {
            Type type = target != null ? target.DeclaringType : null;
            if (type == null) return "(unknown)";
            int end = type.Name.IndexOf('>');
            return type.Name.StartsWith("<", StringComparison.Ordinal) && end > 1 && type.DeclaringType != null
                ? type.DeclaringType.Name + "." + type.Name.Substring(1, end - 1)
                : type.Name + "." + target.Name;
        }

        static void Prefix(MethodBase __originalMethod, out bool __state)
        {
            __state = false;
            if (ParsekGameModeGate.CheckInert("RewatchStockNoticeSourcePatch.Prefix")) return; // S9 game-mode gate
            // Outside the visit the scope has no reader: a transmitter runs its MoveNext every frame.
            if (!RewatchHooks.CallIsInVisitFlight()) return;
            RewatchStockNotices.EnterSource(SourceName(__originalMethod));
            __state = true;
        }

        static Exception Finalizer(Exception __exception, bool __state)
        {
            if (__state) RewatchStockNotices.ExitSource();
            return __exception;
        }
    }

    /// <summary>
    /// The mailbox takes no new message during a rewatch flight (<see cref="RewatchStockNotices"/>).
    /// Decompiled: every stock post (contract and parameter state, strategy, trait, world firsts,
    /// anomaly, the <c>persist</c> copy of a screen message) goes through
    /// <c>MessageSystem.AddMessage(Message, bool)</c>, which also starts the toolbar button's
    /// blink; a loaded save's own messages do not (<c>LoadMessages</c> calls the internal add).
    /// The <c>Message</c> constructor has already made the row and button objects, or queued the
    /// message when the mailbox is not ready, so a refused one is cleaned up here.
    /// </summary>
    [HarmonyPatch(typeof(MessageSystem), nameof(MessageSystem.AddMessage),
        new[] { typeof(MessageSystem.Message), typeof(bool) })]
    internal static class RewatchMailboxPatch
    {
        static bool Prefix(MessageSystem __instance, MessageSystem.Message __0)
        {
            if (ParsekGameModeGate.CheckInert("RewatchMailboxPatch.Prefix")) return true; // S9 game-mode gate
            if (__0 == null || !RewatchStockNotices.ShouldHideMail(RewatchHooks.CallIsInVisitFlight()))
                return true;
            ParsekLog.VerboseRateLimited("Rewatch", "mail-hidden-" + __0.messageTitle,
                RewatchStockNotices.FormatHiddenMail(__0.messageTitle, RewatchStockNotices.OpenSource), 10.0);
            try
            {
                DropMessage(__instance, __0);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("Rewatch", "mail-drop-threw",
                    "hidden mailbox message cleanup threw " + ex.GetType().Name + ": " + ex.Message, 30.0);
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DropMessage(MessageSystem mailbox, MessageSystem.Message message)
        {
            var queue = AccessTools.Field(typeof(MessageSystem), "messageQueue")?.GetValue(mailbox)
                as List<MessageSystem.Message>;
            // By reference: Message.Equals compares the texts, and an equal one may be the player's.
            queue?.RemoveAll(m => ReferenceEquals(m, message));
            if (message.button != null)
                UnityEngine.Object.Destroy(message.button.gameObject);
            if (message.advancedListItem != null)
                UnityEngine.Object.Destroy(message.advancedListItem.gameObject);
        }
    }
}
