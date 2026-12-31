using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens;

namespace Parsek.Patches
{
    internal enum TrackingStationGhostActionKind
    {
        Focus,
        SetTarget,
        ShowRecording,
        Materialize,
        Fly,
        Delete,
        Recover
    }

    internal enum TrackingStationGhostActionSafety
    {
        SafeOnGhost,
        SafeWhenEligible,
        SafeOnlyAfterMaterialization,
        BlockedOnGhost
    }

    internal readonly struct TrackingStationGhostActionState
    {
        internal TrackingStationGhostActionState(
            TrackingStationGhostActionKind kind,
            string label,
            TrackingStationGhostActionSafety safety,
            bool enabled,
            string reason)
        {
            Kind = kind;
            Label = label ?? string.Empty;
            Safety = safety;
            Enabled = enabled;
            Reason = reason ?? string.Empty;
        }

        internal TrackingStationGhostActionKind Kind { get; }
        internal string Label { get; }
        internal TrackingStationGhostActionSafety Safety { get; }
        internal bool Enabled { get; }
        internal string Reason { get; }
    }

    internal readonly struct TrackingStationGhostActionContext
    {
        internal TrackingStationGhostActionContext(
            bool hasGhostVessel,
            bool canFocus,
            bool canSetTarget,
            int recordingIndex,
            bool hasRecording,
            bool materializeEligible,
            string materializeReason,
            bool alreadyMaterialized,
            bool materializeFastForwardEligible = false)
        {
            HasGhostVessel = hasGhostVessel;
            CanFocus = canFocus;
            CanSetTarget = canSetTarget;
            RecordingIndex = recordingIndex;
            HasRecording = hasRecording;
            MaterializeEligible = materializeEligible;
            MaterializeReason = materializeReason;
            AlreadyMaterialized = alreadyMaterialized;
            MaterializeFastForwardEligible = materializeFastForwardEligible;
        }

        internal bool HasGhostVessel { get; }
        internal bool CanFocus { get; }
        internal bool CanSetTarget { get; }
        internal int RecordingIndex { get; }
        internal bool HasRecording { get; }
        internal bool MaterializeEligible { get; }
        internal string MaterializeReason { get; }
        internal bool AlreadyMaterialized { get; }
        internal bool MaterializeFastForwardEligible { get; }
    }

    internal static class TrackingStationGhostActionPresentation
    {
        /// <summary>The ghost is a loop replay (<see cref="GhostPlaybackLogic.IsLoopReplay"/>).</summary>
        internal const string MaterializeReasonLoopReplay = "loop-replay";

        // Stock Fly / Delete / Recover are intentionally absent from the
        // ghost popup: they remain disabled by the GhostTracking{Fly,Delete,
        // Recover} patches until materialization selects the real vessel.
        // Native Tracking Station selection already focuses the selected object.
        // The popup only needs the materialization action when the interaction
        // source is a ghost icon or custom atmospheric marker, not the stock list.
        // Set As Target and the old details button also stay out; the popup text
        // carries the status line instead.
        internal static TrackingStationGhostActionState[] BuildActionStates(
            TrackingStationGhostActionContext context)
        {
            bool hasRecording = context.RecordingIndex >= 0 && context.HasRecording;
            bool canMaterialize = hasRecording
                && (context.MaterializeEligible
                    || context.MaterializeFastForwardEligible)
                && !context.AlreadyMaterialized;

            return new[]
            {
                new TrackingStationGhostActionState(
                    TrackingStationGhostActionKind.Materialize,
                    "Warp to Spawn",
                    TrackingStationGhostActionSafety.SafeWhenEligible,
                    canMaterialize,
                    DescribeMaterializeReason(context, hasRecording))
            };
        }

        private static string DescribeMaterializeReason(
            TrackingStationGhostActionContext context,
            bool hasRecording)
        {
            if (!hasRecording)
                return "No committed recording is attached to this ghost.";
            if (context.AlreadyMaterialized)
                return "The owning recording has already spawned.";
            if (context.MaterializeEligible)
                return "Spawn the recorded vessel at its resolved Tracking Station endpoint.";
            if (context.MaterializeFastForwardEligible)
                return "Warp to the endpoint and spawn the recorded vessel.";

            switch (context.MaterializeReason)
            {
                case GhostMapPresence.TrackingStationSpawnSkipBeforeEnd:
                    return "Recording endpoint is not eligible to spawn.";
                case MaterializeReasonLoopReplay:
                    return "A looped replay never becomes a real vessel.";
                case GhostMapPresence.TrackingStationSpawnSkipRewindPending:
                    return "Waiting for the pending rewind UT adjustment.";
                case GhostMapPresence.TrackingStationSpawnSkipIntermediateChainSegment:
                case GhostMapPresence.TrackingStationSpawnSkipIntermediateGhostChainLink:
                    return "Intermediate chain segments spawn through their chain tip.";
                case null:
                case "":
                    return "Recording is not eligible to spawn yet.";
                default:
                    return "Warp to Spawn blocked: " + context.MaterializeReason;
            }
        }
    }

    internal readonly struct TrackingStationGhostSelectionInfo
    {
        internal TrackingStationGhostSelectionInfo(
            uint ghostPid,
            string vesselName,
            int recordingIndex,
            string recordingId,
            double startUT,
            double endUT,
            TerminalState? terminalState,
            bool vesselSpawned,
            uint spawnedVesselPersistentId,
            bool hasRecording,
            bool showPopup = true,
            long loopCopyCycle = -1,
            bool endingWasFlownPast = false)
        {
            GhostPid = ghostPid;
            VesselName = vesselName ?? "Ghost";
            RecordingIndex = recordingIndex;
            RecordingId = recordingId;
            StartUT = startUT;
            EndUT = endUT;
            TerminalState = terminalState;
            VesselSpawned = vesselSpawned;
            SpawnedVesselPersistentId = spawnedVesselPersistentId;
            HasRecording = hasRecording;
            ShowPopup = showPopup;
            LoopCopyCycle = loopCopyCycle;
            EndingWasFlownPast = endingWasFlownPast;
        }

        internal uint GhostPid { get; }
        internal string VesselName { get; }
        internal int RecordingIndex { get; }
        internal string RecordingId { get; }
        internal double StartUT { get; }
        internal double EndUT { get; }
        internal TerminalState? TerminalState { get; }
        internal bool VesselSpawned { get; }
        internal uint SpawnedVesselPersistentId { get; }
        internal bool HasRecording { get; }
        internal bool ShowPopup { get; }

        /// <summary>
        /// The loop cycle of the clicked copy when several copies of one recording are out at once
        /// (0 = the recording's own flight), negative when the ghost is the recording's only one.
        /// </summary>
        internal long LoopCopyCycle { get; }

        /// <summary>The row's crash never happened: a later flight went on from it
        /// (<see cref="RecordingChainQueries.EndingWasFlownPast"/>).</summary>
        internal bool EndingWasFlownPast { get; }
    }

    /// <summary>
    /// Prevents tracking station actions (Fly, Delete, Recover) on ghost map ProtoVessels.
    /// Ghost vessels are transient map-presence objects — they cannot be flown, deleted, or recovered.
    /// Shows a screen message explaining the ghost status instead.
    ///
    /// IMPORTANT: Delete and Recover patches must call OnDialogDismiss on the SpaceTracking
    /// instance to release the input lock set by the confirmation dialog. Returning false
    /// skips the original method which contains the unlock call.
    /// </summary>

    /// <summary>
    /// Ensures ghost vessels have orbit renderers before buildVesselsList iterates them,
    /// and suppresses any remaining NREs as a safety net.
    ///
    /// Root cause (#195): ghost ProtoVessels are created in the SpaceTracking.Awake prefix
    /// when MapView.fetch may not yet be initialized (Unity Awake ordering is undefined).
    /// Vessel.AddOrbitRenderer() silently bails when MapView.fetch is null, leaving
    /// orbitRenderer null. buildVesselsList (decompiled line 751) unconditionally accesses
    /// vessel.orbitRenderer.onVesselIconClicked.Add(...) with NO try/catch in the for loop,
    /// so a single NRE aborts the entire method including ConstructUIList().
    ///
    /// The Prefix calls EnsureGhostOrbitRenderers() which uses Traverse to invoke the
    /// private AddOrbitRenderer() on ghosts with null orbitRenderer. By the time
    /// buildVesselsList runs (from Start or event handlers), all Awakes have completed
    /// and MapView.fetch is guaranteed available.
    ///
    /// The Finalizer remains a safety net for ONE shape only: #195's
    /// KnownGhostMissingRenderer, classified from the live vessel scan. Everything else is
    /// logged and left visible so it is not hidden behind Parsek's ghost guard.
    ///
    /// WHY THERE IS NO SECOND, SCAN-BLIND CLASS (tried and withdrawn 2026-08-01). A
    /// `GhostTeardownScanBlind` class was written to attribute the case where the context
    /// scan ITSELF throws — classifying from an in-progress Parsek ghost teardown instead of
    /// from counts the failed scan never populated. Flying it
    /// (`2026-08-01_1628_H23-tracking-station`) showed the trade is bad:
    ///   - The NRE that lane actually produces is a STOCK APPLICATION-SHUTDOWN race. It fires
    ///     715 ms after Application.Quit from Vessel:OnDestroy() -> onVesselDestroy ->
    ///     buildVesselsList, against a TS UI that UIApp/KbApp OnDestroy have already partly
    ///     torn down. Parsek does not cause it and must not swallow it.
    ///   - ParsekTrackingStation.OnDestroy calls GhostMapPresence.RemoveAllGhostVessels, so
    ///     leaving the TS with any ghost still registered runs OUR Die() inside that same
    ///     stock teardown window — which would have satisfied every conjunct and suppressed
    ///     exactly the stock bug above.
    ///   - The conjuncts were also weaker than they looked: RegisteredGhostMapVesselCount > 0
    ///     is very nearly implied by a teardown being in progress (all four sites remove the
    ///     pid only after EndGhostTeardown; the one gap is RemoveOverlapInstance, which raises
    ///     the scope for a vessel whose persistentId may be 0), and the IL-offset check never
    ///     rules anything out in production — Harmony's DynamicMethod frame carries no [0x..]
    ///     offset, so StackTraceRulesOutKnownGhostRendererNre abstains on every real trace. That
    ///     is still true after BUILDVESSELSLIST-IL-OFFSET-GATE-INERT was fixed on 2026-08-02: the
    ///     fix stopped the resolver aborting at the first offsetless frame and wrote the
    ///     abstention down as a decision, but it did not give Mono an offset to print.
    /// The hole it closed has never been observed; the over-suppression it enabled was
    /// reachable. So the DIAGNOSTIC half is kept and the suppression is not: the warn line
    /// carries ghostTeardownInProgress= and registeredGhostMapVessels=, which is what turned
    /// that flight into a one-flight diagnosis instead of a mystery.
    /// </summary>
    [HarmonyPatch(typeof(SpaceTracking), "buildVesselsList")]
    internal static class GhostTrackingBuildVesselsListPatch
    {
        // KSP 1.12.5 Assembly-CSharp.dll: vessel.orbitRenderer.onVesselIconClicked. Compared only
        // against a trace that actually carries an offset for this method, which the shipped game
        // does not produce — see StackTraceRulesOutKnownGhostRendererNre.
        private const int BuildVesselsListOrbitRendererLoadOffset = 0x00b4;
        private const int BuildVesselsListIconEventLoadOffset = 0x00b9;

        static void Prefix()
        {
            GhostMapPresence.RefillVesselIdTable();
            GhostMapPresence.EnsureGhostOrbitRenderers();
        }

        static Exception Finalizer(Exception __exception)
        {
            if (__exception == null)
                return null;

            return FinalizeBuildVesselsListException(
                __exception,
                CreateBuildVesselsListExceptionContext(),
                __exception.StackTrace);
        }

        internal static Exception FinalizeBuildVesselsListExceptionForTesting(
            Exception exception,
            int totalVessels,
            int ghostVesselCount,
            int ghostMissingOrbitRendererCount,
            int nonGhostMissingOrbitRendererCount,
            bool firstMissingOrbitRendererIsGhost,
            int potentialEarlierStockNullCandidateCount = 0,
            string scanError = null,
            string exceptionStackTrace = null,
            int registeredGhostMapVessels = 0,
            bool ghostTeardownInProgress = false)
        {
            return FinalizeBuildVesselsListException(
                exception,
                new BuildVesselsListExceptionContext
                {
                    TotalVessels = totalVessels,
                    GhostVesselCount = ghostVesselCount,
                    GhostMissingOrbitRendererCount = ghostMissingOrbitRendererCount,
                    NonGhostMissingOrbitRendererCount = nonGhostMissingOrbitRendererCount,
                    FirstMissingOrbitRendererIsGhost = firstMissingOrbitRendererIsGhost,
                    PotentialEarlierStockNullCandidateCount = potentialEarlierStockNullCandidateCount,
                    ScanError = scanError,
                    RegisteredGhostMapVessels = registeredGhostMapVessels,
                    GhostTeardownInProgress = ghostTeardownInProgress
                },
                exceptionStackTrace);
        }

        private static Exception FinalizeBuildVesselsListException(
            Exception exception,
            BuildVesselsListExceptionContext context,
            string exceptionStackTrace)
        {
            if (exception == null)
                return null;

            // Resolved ONCE and REPORTED on both lines below. That reporting is not decoration:
            // BUILDVESSELSLIST-IL-OFFSET-GATE-INERT survived from #556 to 2026-08-02 precisely
            // because nothing in the log ever said which way this gate read, so an offset the
            // resolver could never find looked identical to one it found and accepted.
            bool haveIlOffset = TryFindBuildVesselsListIlOffset(exceptionStackTrace, out int ilOffset);

            BuildVesselsListNreClass classification =
                ClassifyBuildVesselsListException(exception, context, haveIlOffset, ilOffset);

            if (classification == BuildVesselsListNreClass.KnownGhostMissingRenderer)
            {
                ParsekLog.VerboseRateLimited("GhostMap", "buildVesselsListGhostNRE",
                    string.Format(CultureInfo.InvariantCulture,
                        "Suppressed known ghost ProtoVessel SpaceTracking.buildVesselsList NRE: " +
                        "type={0} totalVessels={1} ghostVessels={2} ghostMissingOrbitRenderers={3} " +
                        "firstMissingOrbitRenderer=ghost ilOffset={4}",
                        exception.GetType().Name,
                        context.TotalVessels,
                        context.GhostVesselCount,
                        context.GhostMissingOrbitRendererCount,
                        FormatIlOffset(haveIlOffset, ilOffset)));
                return null; // swallow — return null tells Harmony to suppress the exception
            }

            // After the quit latch this is the stock shutdown race (Unity destroying vessels
            // under SpaceTracking.onVesselDestroyed) and nothing can act on it, so it drops to
            // Verbose; the exception itself is still left visible either way.
            bool quitting = ParsekProcess.IsApplicationQuitting;
            string leftVisibleLine =
                string.Format(CultureInfo.InvariantCulture,
                    "SpaceTracking.buildVesselsList exception left visible: type={0} " +
                    "totalVessels={1} ghostVessels={2} ghostMissingOrbitRenderers={3} " +
                    "nonGhostMissingOrbitRenderers={4} firstMissingOrbitRenderer={5} " +
                    "priorStockNullCandidates={6} ghostTeardownInProgress={7} " +
                    "registeredGhostMapVessels={8} ilOffset={9}{10} message=\"{11}\"",
                    exception.GetType().Name,
                    context.TotalVessels,
                    context.GhostVesselCount,
                    context.GhostMissingOrbitRendererCount,
                    context.NonGhostMissingOrbitRendererCount,
                    context.FirstMissingOrbitRendererIsGhost ? "ghost" : "non-ghost-or-none",
                    context.PotentialEarlierStockNullCandidateCount,
                    context.GhostTeardownInProgress ? 1 : 0,
                    context.RegisteredGhostMapVessels,
                    FormatIlOffset(haveIlOffset, ilOffset),
                    FormatScanError(context.ScanError),
                    exception.Message ?? string.Empty)
                + (quitting ? " applicationQuitting=1" : string.Empty);
            if (quitting)
                ParsekLog.Verbose("GhostMap", leftVisibleLine);
            else
                ParsekLog.Warn("GhostMap", leftVisibleLine);
            return exception;
        }

        /// <summary>
        /// How a <c>buildVesselsList</c> exception was attributed. ONE suppressing class, one
        /// leave-visible default; the default is what a suppressor OWES an unattributable failure.
        /// </summary>
        private enum BuildVesselsListNreClass
        {
            /// <summary>Not attributable to Parsek — warn and return it to Harmony.</summary>
            Unclassified = 0,

            /// <summary>#195's shape: the live scan SAW a ghost with a null orbitRenderer failing first.</summary>
            KnownGhostMissingRenderer = 1,
        }

        private static BuildVesselsListNreClass ClassifyBuildVesselsListException(
            Exception exception,
            BuildVesselsListExceptionContext context,
            bool haveIlOffset,
            int ilOffset)
        {
            if (!(exception is NullReferenceException))
                return BuildVesselsListNreClass.Unclassified;
            if (StackTraceRulesOutKnownGhostRendererNre(haveIlOffset, ilOffset))
                return BuildVesselsListNreClass.Unclassified;

            // A scan that THREW is not classified from, and the exception stays visible.
            //
            // READ THE REASON CAREFULLY, because the obvious one is wrong. It is NOT that the
            // counts are "zero because the scan never ran": `context` is a struct mutated IN
            // PLACE inside the scan's try, and the catch only appends ScanError, so every count
            // accumulated BEFORE the throw survives. A scan that walks three vessels, sets
            // FirstMissingOrbitRendererIsGhost, increments GhostMissingOrbitRendererCount, and
            // only then throws on a half-destroyed Unity object hands us a fully #195-shaped
            // context WITH a ScanError. That state is reachable, and without this gate it
            // suppresses.
            //
            // The real reason is that PARTIAL EVIDENCE IS NOT PROOF. The scan's counts mean
            // "first missing renderer belongs to a ghost" only if the walk COMPLETED; a walk
            // that died partway cannot rule out an earlier non-ghost candidate it never
            // reached, which is exactly the discriminator `PotentialEarlierStockNullCandidateCount`
            // exists to provide. So this gate is load-bearing on its own, not a shortcut past
            // counts that happen to be zero.
            //
            // (The class that used to classify this case from teardown evidence instead was
            // withdrawn — see the type comment. Its two context fields are KEPT and reported on
            // the warn line below, as diagnostics, which is the job they actually did well.)
            if (!string.IsNullOrEmpty(context.ScanError))
                return BuildVesselsListNreClass.Unclassified;

            // The scan RAN, so classify from what it saw — unchanged since #556.
            return (context.GhostMissingOrbitRendererCount > 0
                    && context.FirstMissingOrbitRendererIsGhost
                    && context.PotentialEarlierStockNullCandidateCount == 0)
                ? BuildVesselsListNreClass.KnownGhostMissingRenderer
                : BuildVesselsListNreClass.Unclassified;
        }

        private static BuildVesselsListExceptionContext CreateBuildVesselsListExceptionContext()
        {
            // Captured BEFORE the scan, and outside its try: these two reads cannot throw, and
            // their whole value is that they survive a scan that does.
            var context = new BuildVesselsListExceptionContext
            {
                RegisteredGhostMapVessels = GhostMapPresence.RegisteredGhostMapVesselCount,
                GhostTeardownInProgress = GhostMapPresence.IsGhostTeardownInProgress
            };
            try
            {
                var vessels = FlightGlobals.Vessels;
                if (vessels == null)
                    return context;

                context.TotalVessels = vessels.Count;
                for (int i = 0; i < vessels.Count; i++)
                {
                    Vessel vessel = vessels[i];
                    if (vessel == null)
                    {
                        if (!context.FoundFirstMissingOrbitRenderer)
                            context.PotentialEarlierStockNullCandidateCount++;
                        continue;
                    }

                    bool ghost = GhostMapPresence.IsGhostMapVessel(vessel.persistentId);
                    if (vessel.DiscoveryInfo == null && !context.FoundFirstMissingOrbitRenderer)
                        context.PotentialEarlierStockNullCandidateCount++;

                    bool missingOrbitRenderer = vessel.orbitRenderer == null;
                    if (missingOrbitRenderer && !context.FoundFirstMissingOrbitRenderer)
                    {
                        context.FoundFirstMissingOrbitRenderer = true;
                        context.FirstMissingOrbitRendererIsGhost = ghost;
                    }

                    if (ghost)
                    {
                        context.GhostVesselCount++;
                        if (missingOrbitRenderer)
                            context.GhostMissingOrbitRendererCount++;
                    }
                    else if (missingOrbitRenderer)
                    {
                        context.NonGhostMissingOrbitRendererCount++;
                    }
                }
            }
            catch (Exception ex)
            {
                context.ScanError = $"{ex.GetType().Name}: {ex.Message}";
            }

            return context;
        }

        /// <summary>
        /// VETOES a #556 suppression when the trace names a stock IL offset inside
        /// <c>buildVesselsList</c> that is NOT one of the two <c>vessel.orbitRenderer</c> loads —
        /// i.e. when the trace positively says the NRE came from somewhere else in the method.
        ///
        /// A TRACE WITH NO OFFSET MEANS NOTHING EITHER WAY, and that is a decision, not an
        /// oversight. It is also the ORDINARY production shape rather than an edge case: Harmony
        /// replaces <c>buildVesselsList</c> with a <c>DynamicMethod</c>, and Mono prints that frame
        /// as <c>at (wrapper dynamic-method) …SpaceTracking.buildVesselsList_Patch2(…)</c> with no
        /// <c>[0x…]</c> on it. Reading a missing offset as "not the known offset" would veto every
        /// real trace and silently delete the #556 class; reading it as "is the known offset" would
        /// invent proof the trace does not carry. So it abstains and lets the live vessel scan's
        /// counts decide alone.
        ///
        /// CONSEQUENCE, STATED PLAINLY: against the shipped game this guard is not expected to
        /// fire, so do NOT count it as one of the #556 class's working conjuncts. It is kept
        /// because it is correct and cheap, not because it is load-bearing. (Before 2026-08-02 the
        /// resolver ALSO aborted on the first offsetless match, which is the same inertness arrived
        /// at by a bug: see BUILDVESSELSLIST-IL-OFFSET-GATE-INERT in todo-and-known-bugs.md.)
        ///
        /// THE EVIDENCE FOR THAT, SIZED HONESTLY, because it is a mechanism plus a small sample.
        /// The mechanism: a DynamicMethod carries no sequence points, so Mono has no offset to
        /// print for the wrapper frame. The sample, as of 2026-08-02: FOUR post-fix raises across
        /// three H23 flights (_1436, _1840, and _1846 which raised twice), every one reading
        /// ilOffset=none, plus the pre-fix 2026-08-01_1628 trace whose wrapper frame carries no
        /// offset by inspection. Getting those four cost 23 flights, because the stock race they
        /// ride on fires about one flight in six. That is why the reading is now ON the log line —
        /// a different shape, if one exists, will say so in a flight rather than in a comment.
        /// </summary>
        private static bool StackTraceRulesOutKnownGhostRendererNre(bool haveIlOffset, int ilOffset)
        {
            if (!haveIlOffset)
                return false;

            return ilOffset != BuildVesselsListOrbitRendererLoadOffset
                && ilOffset != BuildVesselsListIconEventLoadOffset;
        }

        /// <summary>
        /// Returns the first PARSEABLE IL offset carried by a frame naming
        /// <c>SpaceTracking.buildVesselsList</c>, scanning EVERY such frame.
        ///
        /// A matching frame that yields no usable offset — Harmony's wrapper frame, a truncated
        /// <c>[0x</c> with no <c>]</c>, unparseable hex — is SKIPPED, not treated as a verdict on
        /// the whole trace. Aborting on it was the defect: the wrapper frame is the FIRST match in
        /// every real trace, so the loop never looked past it and the resolver could not succeed.
        ///
        /// The offset must come off a <c>buildVesselsList</c> frame and no other. Neighbouring
        /// frames DO carry offsets in the real trace (<c>onVesselDestroyed (Vessel v) [0x000f8]</c>
        /// sits directly under the wrapper), and reading one of those would hand the veto an offset
        /// from a different method entirely. The name match is deliberately the QUALIFIED
        /// <c>SpaceTracking.buildVesselsList</c>, not the bare method name, so a frame for some
        /// other type's same-named method cannot supply the offset either.
        ///
        /// ONE SAME-NAME FRAME IS ADMITTED ON PURPOSE, and it is worth naming because the rule
        /// above would otherwise seem to exclude it: Harmony's own
        /// <c>…buildVesselsList_Patch2</c> wrapper matches the substring, and its IL is the PATCHED
        /// method's, not <c>Assembly-CSharp</c>'s — the prologue Harmony prepends shifts every
        /// offset away from the stock constants this resolver's caller compares against. It is
        /// admitted because it is the frame that represents this call, and it is harmless because
        /// Mono prints no offset for it. If a future Mono/Harmony ever did print one, the result
        /// would be a spurious VETO — the suppressor declining to suppress, which is the safe
        /// direction for a suppressor — and the <c>ilOffset=</c> field on the log line is what
        /// would show it happening.
        /// </summary>
        private static bool TryFindBuildVesselsListIlOffset(string stackTrace, out int offset)
        {
            offset = 0;
            if (string.IsNullOrEmpty(stackTrace))
                return false;

            string[] lines = stackTrace.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (!line.Contains("SpaceTracking.buildVesselsList"))
                    continue;

                int marker = line.IndexOf("[0x", StringComparison.OrdinalIgnoreCase);
                if (marker < 0)
                    continue;

                int start = marker + 3;
                int end = line.IndexOf(']', start);
                if (end <= start)
                    continue;

                string hex = line.Substring(start, end - start);
                if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out offset))
                    return true;
            }

            return false;
        }

        private static string FormatIlOffset(bool haveIlOffset, int ilOffset)
        {
            // "none" is the reading both production traces on record produced — see
            // StackTraceRulesOutKnownGhostRendererNre for why that is expected, and for how little
            // "both" is. Spelled out rather than left as an absent field so a log reader can tell
            // "the gate abstained" from "the gate was never consulted".
            return haveIlOffset
                ? "0x" + ilOffset.ToString("x5", CultureInfo.InvariantCulture)
                : "none";
        }

        private static string FormatScanError(string scanError)
        {
            return string.IsNullOrEmpty(scanError)
                ? string.Empty
                : $" scanError=\"{scanError}\"";
        }

        private struct BuildVesselsListExceptionContext
        {
            public int TotalVessels;
            public int GhostVesselCount;
            public int GhostMissingOrbitRendererCount;
            public int NonGhostMissingOrbitRendererCount;
            public bool FoundFirstMissingOrbitRenderer;
            public bool FirstMissingOrbitRendererIsGhost;
            public int PotentialEarlierStockNullCandidateCount;
            public string ScanError;
            public int RegisteredGhostMapVessels;
            public bool GhostTeardownInProgress;
        }
    }

    /// <summary>
    /// Creates ghost map ProtoVessels before SpaceTracking.Start loads the game state.
    /// SpaceTracking.Awake only registers events — vessel iteration happens in
    /// buildVesselsList() called from Start(). Creating ghosts early ensures they are
    /// in FlightGlobals.Vessels before st.Load() and buildVesselsList() run.
    /// Note: orbitRenderer may be null after creation here if MapView.Awake hasn't
    /// run yet — this is fixed by the buildVesselsList Prefix calling
    /// EnsureGhostOrbitRenderers().
    /// </summary>
    [HarmonyPatch(typeof(SpaceTracking), "Awake")]
    internal static class GhostTrackingStationInitPatch
    {
        // A void prefix: Harmony always runs stock Awake after it, unless it throws (Harmony does
        // not catch a prefix's exception). Stock Awake (decompiled, KSP 1.12.5) sets
        // SpaceTracking.Instance, adds its eight GameEvents and creates the vessel widget list, so
        // a throw here would leave the Tracking Station with no working vessel list (todo PAT-3).
        static void Prefix()
        {
            try
            {
                if (ParsekGameModeGate.CheckInert("GhostTrackingStationInitPatch.Prefix")) return; // S9 game-mode gate
                PlaybackRows.Clear(); // the last scene's; the creation below publishes this one's
                int created = GhostMapPresence.CreateGhostVesselsFromCommittedRecordings();
                if (created > 0)
                    ParsekLog.Info("GhostMap",
                        $"Pre-created {created} ghost vessel(s) before SpaceTracking.Awake — " +
                        "ensures map icon click handlers are registered");
            }
            catch (Exception ex)
            {
                ParsekLog.Error("GhostMap",
                    "Ghost pre-create before SpaceTracking.Awake threw, stock Awake still runs and the "
                    + "lifecycle tick creates the ghosts later: " + ex.GetType().Name + ": " + ex.Message
                    + "\n" + ex.StackTrace);
            }
        }
    }

    [HarmonyPatch(typeof(SpaceTracking), "FlyVessel")]
    internal static class GhostTrackingFlyPatch
    {
        static bool Prefix(SpaceTracking __instance, Vessel v)
        {
            if (v != null
                && !GhostMapPresence.IsGhostMapVessel(v.persistentId)
                && ReFlySwitchGate.IsRefused(v.persistentId, ReFlySwitchGate.PathTrackingStationFly))
            {
                // Design section 2.12 Rule 3: a refused Fly does nothing. Skipping the
                // original skips its save + scene load, so release the input lock the
                // selection set, exactly as the ghost block below does.
                Traverse.Create(__instance).Method("OnDialogDismiss").GetValue();
                return false;
            }

            // FLY-GATE-CLAIMED-VESSEL (owner ruling 2026-11-30): a real vessel a committed
            // future flight holds is not flown before its chain tip spawns (its Fly button is
            // greyed by ClaimedVesselDisposalPatches; this is the click-block, which also
            // covers the map-icon double click). Refused like the Re-Fly block above. A ghost
            // map vessel is never held (IsHeldLive answers false), so the ghost block below
            // still owns it.
            if (ClaimedVesselDisposalPatches.RefuseFly(v, "Tracking Station Fly", log: true))
            {
                Traverse.Create(__instance).Method("OnDialogDismiss").GetValue();
                return false;
            }

            if (v == null || !GhostMapPresence.IsGhostMapVessel(v.persistentId))
                return true;

            GhostTrackingStationSelection.SelectGhost(v, "Fly block");
            ScreenMessages.PostScreenMessage(
                ForeignLaneGhostRefusal.RefusedText(v.persistentId, v.vesselName, "flown",
                    $"<b>{v.vesselName}</b> is a ghost vessel — it will materialize when its timeline reaches the spawn point."),
                5f, ScreenMessageStyle.UPPER_CENTER);
            ParsekLog.Info("GhostMap",
                $"Blocked FlyVessel for ghost '{v.vesselName}' pid={v.persistentId}");

            GhostTrackingStationSelection.TryClearSelectedVessel(__instance, out _, out string clearError);
            if (!string.IsNullOrEmpty(clearError))
                ParsekLog.Warn("GhostMap", $"Failed to clear Tracking Station ghost selection after Fly block: {clearError}");

            // Release the input lock that selecting the vessel may have set.
            // The original FlyVessel transitions to flight scene (clearing locks implicitly).
            // Since we skip the original, we must dismiss ourselves to avoid trapping
            // the user in tracking station with a stale input lock.
            Traverse.Create(__instance).Method("OnDialogDismiss").GetValue();
            return false;
        }
    }

    /// <summary>
    /// Arms a <see cref="StockActionIntentMarker"/> when the player clicks Fly on
    /// a real (non-ghost) vessel in the Tracking Station. Composes with the sibling
    /// <see cref="GhostTrackingFlyPatch"/> ghost-blocker by mirroring its ghost guard
    /// and returning <c>true</c> unconditionally — this patch never blocks the
    /// original. The marker authorizes immediate switch-segment start when the FLIGHT
    /// scene-load tail consumes it in Phase C.
    ///
    /// Decompiled SpaceTracking.FlyVessel (KSP 1.12.5 Assembly-CSharp.dll, load-bearing
    /// excerpt): the method calls <c>GamePersistence.SaveGame("persistent", ...)</c>
    /// then <c>FlightDriver.StartAndFocusVessel("persistent", FlightGlobals.Vessels.IndexOf(v))</c>,
    /// which transitions to FLIGHT. The Prefix arms BEFORE the save+scene-transition
    /// so the serialized marker survives into FLIGHT. The method is <c>void</c>, so
    /// there is no synchronous early-return signal a Postfix could read for refusal
    /// cleanup; <see cref="StockActionIntentLoadTie"/> keeps the marker to the
    /// load this click starts, so one that starts none (an object not Owned) leaks nowhere.
    /// </summary>
    [HarmonyPatch(typeof(SpaceTracking), "FlyVessel")]
    // Both this Prefix and the sibling GhostTrackingFlyPatch's Prefix are owned by
    // the same Harmony instance (`com.parsek.mod` from ParsekHarmony.cs). A
    // [HarmonyAfter("com.parsek.mod")] attribute here would be a no-op self-
    // reference; same-owner ordering is governed by [HarmonyPriority]. Mark this
    // patch as Low (on the method: Harmony 2.2.1 ignores a class's) so Harmony
    // schedules the ghost-block Prefix first — the ghost-block runs the early-return path, and the in-method ghost-guard
    // mirror below provides defense in depth if ordering ever shifts.
    internal static class SwitchIntentTrackingStationFlyPatch
    {
        [HarmonyPriority(Priority.Low)]
        static void Prefix(Vessel v)
        {
            if (ParsekGameModeGate.CheckInert("SwitchIntentTrackingStationFlyPatch.Prefix")) return; // S9 game-mode gate
            // Ghost-block guard mirror: if the sibling GhostTrackingFlyPatch
            // would have returned false (cancelling the body), we must NOT arm
            // an intent because the scene transition will not happen. Load-
            // bearing even though HarmonyPriority schedules the ghost-block
            // Prefix first — Prefix early-returns do not skip sibling Prefixes,
            // so this guard is what actually prevents an intent from arming on
            // a ghost-blocked Fly click.
            if (v == null || GhostMapPresence.IsGhostMapVessel(v.persistentId))
                return;

            // Re-Fly switch-block mirror: GhostTrackingFlyPatch refuses this Fly during a
            // Re-Fly session (and logs it); the scene transition will not happen, so do not
            // strip ghosts or arm an intent. Sibling Prefixes still run after a false.
            if (ReFlySwitchGate.IsRefused(v.persistentId, ReFlySwitchGate.PathTrackingStationFly, log: false))
                return;

            // Claimed-vessel Fly mirror: GhostTrackingFlyPatch refuses a held vessel (and logs
            // it); no scene transition follows, so do not strip ghosts or arm an intent.
            if (ClaimedVesselDisposalPatches.RefuseFly(v, "Tracking Station Fly", log: false))
                return;

            // BUG #1 root-cause fix: stock SpaceTracking.FlyVessel identifies the
            // target purely by FlightGlobals.Vessels.IndexOf(v), then loads the
            // persistent.sfs it just saved and focuses the vessel at that same index.
            // Parsek's StripFromSave removes ghost map vessels from the SAVED file but
            // leaves them in the LIVE list, so the live index includes the ghosts that
            // sit ahead of the target while the loaded file does not — landing the
            // player in the WRONG vessel by exactly the ghost count preceding the
            // target. Strip the ghosts from the live list HERE (a Prefix, so before
            // the stock IndexOf + SaveGame) so the live list and the file are both
            // ghost-free and the index is consistent first-time. Only fires on a real
            // (non-ghost) Fly transitioning out of the Tracking Station.
            GhostMapPresence.RemoveAllGhostVesselsBeforeStockFly(v.persistentId);

            var scenario = ParsekScenario.Instance;
            if (scenario == null)
            {
                ParsekLog.Warn("SwitchIntentPatch",
                    $"TS Fly intent not armed: ParsekScenario.Instance is null targetPid={v.persistentId}");
                return;
            }

            var marker = new StockActionIntentMarker
            {
                IntentId = Guid.NewGuid(),
                Action = StockActionType.TrackingStationFly,
                TargetVesselPersistentId = v.persistentId,
                SourceScene = StockActionSourceScene.TrackingStation,
                CapturedRealtime = UnityEngine.Time.realtimeSinceStartup,
                CapturedUT = Planetarium.fetch != null ? Planetarium.GetUniversalTime() : 0.0,
                ProcessSessionId = ParsekProcess.ProcessSessionId,
            };
            scenario.ArmStockActionIntent(marker);
            ParsekLog.Info("SwitchIntentPatch",
                $"TS Fly intent armed: intentId={marker.IntentId:D} action={marker.Action} " +
                $"targetPid={marker.TargetVesselPersistentId} sourceScene={marker.SourceScene} " +
                $"capturedUT={marker.CapturedUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}");
        }
    }

    [HarmonyPatch(typeof(SpaceTracking), "OnVesselDeleteConfirm")]
    internal static class GhostTrackingDeletePatch
    {
        static bool Prefix(SpaceTracking __instance)
        {
            Vessel selected = Traverse.Create(__instance).Field("selectedVessel").GetValue<Vessel>();
            if (selected == null)
            {
                // Null here means either no vessel selected (normal) or the private field was
                // renamed in a KSP update (Traverse failed silently). Log a warning so we notice.
                ParsekLog.Warn("GhostMap", "GhostTrackingDeletePatch: selectedVessel is null — Traverse may have failed");
                return true;
            }
            if (!GhostMapPresence.IsGhostMapVessel(selected.persistentId))
            {
                // GC-2: a real vessel a committed future flight holds is not deleted either
                // (its Delete button is greyed by ClaimedVesselDisposalPatches; this is the
                // click-block reading the same predicate).
                if (!ClaimedVesselDisposalPatches.RefuseTrackingStationDisposal(selected, "Delete"))
                    return true;
                Traverse.Create(__instance).Method("OnDialogDismiss").GetValue();
                return false;
            }

            GhostTrackingStationSelection.SelectGhost(selected, "Delete block");
            ScreenMessages.PostScreenMessage(
                ForeignLaneGhostRefusal.RefusedText(selected.persistentId, selected.vesselName, "deleted",
                    $"<b>{selected.vesselName}</b> is a ghost vessel and cannot be deleted. " +
                    "It will be removed automatically when its chain resolves."),
                5f, ScreenMessageStyle.UPPER_CENTER);
            ParsekLog.Info("GhostMap",
                $"Blocked Delete for ghost '{selected.vesselName}' pid={selected.persistentId}");

            GhostTrackingStationSelection.TryClearSelectedVessel(__instance, out _, out string clearError);
            if (!string.IsNullOrEmpty(clearError))
                ParsekLog.Warn("GhostMap", $"Failed to clear Tracking Station ghost selection after Delete block: {clearError}");

            // Release the input lock that the confirmation dialog set.
            // The original OnVesselDeleteConfirm calls OnDialogDismiss which unlocks UI.
            // Since we skip the original, we must dismiss ourselves.
            Traverse.Create(__instance).Method("OnDialogDismiss").GetValue();
            return false;
        }
    }

    /// <summary>
    /// Prevents SpaceTracking.SetVessel from selecting ghost ProtoVessels.
    /// SetVessel enables the Fly/Delete/Recover buttons for the selected vessel.
    /// If we only block SetVessel, the buttons stay enabled from the previous
    /// selection — clicking Fly would then fly to the wrong vessel (e.g., an
    /// asteroid). We must also lock the buttons after blocking.
    /// </summary>
    [HarmonyPatch(typeof(SpaceTracking), "SetVessel")]
    internal static class GhostTrackingSetVesselPatch
    {
        static bool Prefix(SpaceTracking __instance, Vessel v)
        {
            if (v == null || !GhostMapPresence.IsGhostMapVessel(v.persistentId))
                return true;

            bool showPopup = GhostTrackingStationSelection.ShouldShowPopupForSetVessel(
                v.persistentId,
                UnityEngine.Time.frameCount,
                out string selectionSource);
            if (string.IsNullOrEmpty(selectionSource))
                selectionSource = "SetVessel block";

            GhostTrackingStationSelection.SelectGhost(v, selectionSource, showPopup);
            bool focused = GhostTrackingStationSelection.TryFocusGhostMapObject(
                v,
                selectionSource,
                out string focusError);
            ScreenMessages.PostScreenMessage(
                BuildGhostSelectedMessage(v.vesselName, v.situation),
                5f, ScreenMessageStyle.UPPER_CENTER);

            // Disable Fly/Delete/Recover buttons so the user can't accidentally
            // act on whatever vessel was previously selected internally.
            GhostTrackingStationSelection.DisableStockActionButtons(
                __instance,
                out bool flyDisabled,
                out bool deleteDisabled,
                out bool recoverDisabled);

            bool cleared = GhostTrackingStationSelection.TryClearSelectedVessel(__instance, out object previousSelection, out string clearError);
            if (!string.IsNullOrEmpty(clearError))
                ParsekLog.Warn("GhostMap", $"Failed to clear Tracking Station ghost selection after SetVessel block: {clearError}");

            ParsekLog.Info("GhostMap",
                $"Blocked SetVessel for ghost '{v.vesselName}' pid={v.persistentId} in Tracking Station " +
                $"situation={v.situation} showPopup={showPopup} focused={focused} focusError={(string.IsNullOrEmpty(focusError) ? "(none)" : focusError)} " +
                $"clearedSelection={cleared} hadPreviousSelection={previousSelection != null} " +
                $"flyDisabled={flyDisabled} deleteDisabled={deleteDisabled} recoverDisabled={recoverDisabled}");
            return false;
        }

        internal const string OrbitingMessageTail = "it shows the predicted orbit of a recorded vessel.";
        internal const string NotOrbitingMessageTail = "it replays a recorded flight.";

        /// <summary>
        /// Pure: the screen message a ghost selection posts. Only an ORBITING ghost's message
        /// names an orbit; a sub-orbital, escaping or flying ghost (its situation is set from
        /// its orbit by <see cref="GhostMapSituationPolicy"/>) is on a path that ends, so its
        /// message says only that it replays a recorded flight. The stock "Ghost: " name
        /// prefix is dropped, since the sentence already says "is a ghost".
        /// </summary>
        internal static string BuildGhostSelectedMessage(string vesselName, Vessel.Situations situation)
        {
            string name = GhostMarkerPopup.FormatVesselName(vesselName);
            string tail = situation == Vessel.Situations.ORBITING
                ? OrbitingMessageTail
                : NotOrbitingMessageTail;
            return "<b>" + name + "</b> is a ghost: " + tail;
        }

        static void Postfix(Vessel v)
        {
            if (v == null)
            {
                GhostTrackingStationSelection.ClearSelectedGhost("stock SetVessel(null)");
                return;
            }

            if (!GhostMapPresence.IsGhostMapVessel(v.persistentId))
            {
                GhostTrackingStationSelection.ClearSelectedGhost(
                    $"stock SetVessel '{v.vesselName}' pid={v.persistentId}");
            }
        }
    }

    /// <summary>
    /// A ghost's map icon click. Decompiled <c>SpaceTracking.onVesselIconClick</c> (KSP
    /// 1.12.5) calls <c>RequestVessel(v)</c> for a vessel that is not the selected one, and
    /// <c>RequestVessel</c> runs <c>SetVessel</c> one frame later from a coroutine. The
    /// Prefix arms the popup intent before <c>RequestVessel</c> runs, so
    /// <see cref="GhostTrackingRequestVesselPatch"/> sees it and does not take the click for a
    /// list row click, which opens no popup.
    /// </summary>
    [HarmonyPatch(typeof(SpaceTracking), "onVesselIconClick")]
    internal static class GhostTrackingVesselIconClickPatch
    {
        internal const string Source = "vessel icon click";

        static void Prefix(Vessel v)
        {
            if (v == null || !GhostMapPresence.IsGhostMapVessel(v.persistentId))
                return;

            GhostTrackingStationSelection.RememberSetVesselPopupIntent(
                v.persistentId,
                Source,
                UnityEngine.Time.frameCount);
        }

        static void Postfix(Vessel v)
        {
            if (v == null || !GhostMapPresence.IsGhostMapVessel(v.persistentId))
                return;

            GhostTrackingStationSelection.SelectGhost(v, Source, showPopup: true);
            ParsekLog.Info("GhostMap",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Tracking Station ghost icon click routed to popup: vessel='{0}' pid={1}",
                    v.vesselName ?? "(unknown)",
                    v.persistentId));
        }
    }

    /// <summary>
    /// A ghost's Tracking Station list row click selects and focuses the ghost and opens no
    /// popup (owner ruling 2026-12-30, replacing 2026-11-29); only an icon or marker click on
    /// the map opens it. Decompiled KSP 1.12.5: the row's
    /// <c>TrackingStationWidget.onToggle</c> invokes its click handler only while the mouse
    /// is over the row, and <c>SpaceTracking.ConstructUIList</c> binds that handler to
    /// <c>RequestVessel</c>, whose only other caller is <c>onVesselIconClick</c>. So a
    /// <c>RequestVessel</c> for a ghost is a player click; when no icon click armed the
    /// intent on this frame, it is the row's, and
    /// <see cref="GhostTrackingStationSelection.TakeListRowClick"/> drops an intent an earlier
    /// icon click left behind (it lives 30 frames), which
    /// <see cref="GhostTrackingSetVesselPatch"/> would read one frame later.
    /// </summary>
    [HarmonyPatch(typeof(SpaceTracking), "RequestVessel")]
    internal static class GhostTrackingRequestVesselPatch
    {
        static void Prefix(Vessel v)
        {
            if (v == null || !GhostMapPresence.IsGhostMapVessel(v.persistentId))
                return;

            if (!GhostTrackingStationSelection.TakeListRowClick(v.persistentId, UnityEngine.Time.frameCount))
                return;

            ParsekLog.Info("GhostMap",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Tracking Station ghost row click: focus only, no popup: vessel='{0}' pid={1}",
                    v.vesselName ?? "(unknown)",
                    v.persistentId));
        }
    }

    /// <summary>
    /// A rival's row in the Tracking Station list has its vessel icon in the rival's color, as the icon
    /// on the map has (owner ruling 2026-12-23 12:27). Decompiled KSP 1.12.5: each list build makes new
    /// rows (<c>SpaceTracking.ConstructUIList</c>), <c>SetVessel</c> runs once for each, and
    /// <c>VesselIconSprite</c> only ever swaps the image's sprite, so the color stays as long as the row.
    /// An own ghost's and a real vessel's icon keep stock's color.
    /// </summary>
    [HarmonyPatch(typeof(TrackingStationWidget), nameof(TrackingStationWidget.SetVessel))]
    internal static class GhostTrackingRowColorPatch
    {
        internal static readonly System.Reflection.FieldInfo IconImage = AccessTools.Field(typeof(VesselIconSprite), "image");

        static void Postfix(TrackingStationWidget __instance, Vessel v)
        {
            if (v == null || !GhostMapVessels.TryGetForeignOwner(v.persistentId, out GhostMapVesselOwner owner) || owner.Style == null)
                return;
            var icon = IconImage?.GetValue(__instance.iconSprite) as UnityEngine.UI.Image;
            if (icon == null)
            {
                ParsekLog.WarnRateLimited("GhostMap", "row-color", "Tracking Station row icon not found, it keeps stock's color");
                return;
            }
            icon.color = owner.Style.Color;
            ParsekLog.VerboseRateLimited("GhostMap", "row-color-" + v.persistentId.ToString(CultureInfo.InvariantCulture),
                string.Format(CultureInfo.InvariantCulture, "Tracking Station row colored: pid={0} color={1}", v.persistentId, icon.color));
        }
    }

    /// <summary>
    /// A second click on the same ghost list row focuses the ghost again. Decompiled KSP
    /// 1.12.5 <c>TrackingStationWidget.onToggle(bool st)</c> invokes the row's click handler
    /// only when the widget is not yet <c>selected</c> and the mouse is over it, then sets
    /// <c>selected</c>; afterwards only a double-click reaches the handler. Stock clears
    /// <c>selected</c> through <c>SpaceTracking.SetVessel</c>'s <c>SetAllTogglesOff</c>,
    /// which never runs for a ghost (<see cref="GhostTrackingSetVesselPatch"/> blocks it),
    /// so without this the ghost row stays <c>selected</c> and a later single click does
    /// nothing. The Prefix clears <c>selected</c> on a ghost row under the mouse, so every
    /// click on it reaches <c>RequestVessel</c> as a fresh row click.
    /// </summary>
    [HarmonyPatch(typeof(TrackingStationWidget), "onToggle")]
    internal static class GhostTrackingRowReclickPatch
    {
        static void Prefix(TrackingStationWidget __instance, ref bool ___selected, bool ___hover)
        {
            if (!___selected || !___hover || __instance == null)
                return;
            Vessel v = __instance.vessel;
            if (v == null || !GhostMapPresence.IsGhostMapVessel(v.persistentId))
                return;

            ___selected = false;
            ParsekLog.Verbose("GhostMap",
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Tracking Station ghost row re-click: cleared the row's selected flag so the click reaches RequestVessel: vessel='{0}' pid={1}",
                    v.vesselName ?? "(unknown)",
                    v.persistentId));
        }
    }

    [HarmonyPatch(typeof(SpaceTracking), "OnRecoverConfirm")]
    internal static class GhostTrackingRecoverPatch
    {
        static bool Prefix(SpaceTracking __instance)
        {
            Vessel selected = Traverse.Create(__instance).Field("selectedVessel").GetValue<Vessel>();
            if (selected == null)
            {
                ParsekLog.Warn("GhostMap", "GhostTrackingRecoverPatch: selectedVessel is null — Traverse may have failed");
                return true;
            }
            if (!GhostMapPresence.IsGhostMapVessel(selected.persistentId))
            {
                // GC-2: the click-block for a real vessel a committed future flight holds.
                if (!ClaimedVesselDisposalPatches.RefuseTrackingStationDisposal(selected, "Recover"))
                    return true;
                Traverse.Create(__instance).Method("OnDialogDismiss").GetValue();
                return false;
            }

            GhostTrackingStationSelection.SelectGhost(selected, "Recover block");
            ScreenMessages.PostScreenMessage(
                ForeignLaneGhostRefusal.RefusedText(selected.persistentId, selected.vesselName, "recovered",
                    $"<b>{selected.vesselName}</b> is a ghost vessel and cannot be recovered. " +
                    "It will be removed automatically when its chain resolves."),
                5f, ScreenMessageStyle.UPPER_CENTER);
            ParsekLog.Info("GhostMap",
                $"Blocked Recover for ghost '{selected.vesselName}' pid={selected.persistentId}");

            GhostTrackingStationSelection.TryClearSelectedVessel(__instance, out _, out string clearError);
            if (!string.IsNullOrEmpty(clearError))
                ParsekLog.Warn("GhostMap", $"Failed to clear Tracking Station ghost selection after Recover block: {clearError}");

            // Release input lock (same reason as Delete patch above)
            Traverse.Create(__instance).Method("OnDialogDismiss").GetValue();
            return false;
        }
    }

    internal static class GhostTrackingStationSelection
    {
        private const int PopupIntentLifetimeFrames = 30;
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;
        private static TrackingStationGhostSelectionInfo selectedGhost;
        private static bool hasSelectedGhost;
        private static uint setVesselPopupIntentGhostPid;
        private static int setVesselPopupIntentUntilFrame;
        private static string setVesselPopupIntentSource;

        internal static bool HasSelectedGhost => hasSelectedGhost;

        internal static TrackingStationGhostSelectionInfo SelectedGhost => selectedGhost;

        internal static void RememberSetVesselPopupIntent(
            uint ghostPid,
            string source,
            int currentFrame)
        {
            if (ghostPid == 0)
                return;

            setVesselPopupIntentGhostPid = ghostPid;
            setVesselPopupIntentUntilFrame = currentFrame + PopupIntentLifetimeFrames;
            setVesselPopupIntentSource = string.IsNullOrEmpty(source)
                ? "vessel icon click"
                : source;
            ParsekLog.Verbose("GhostMap",
                string.Format(ic,
                    "Remembered Tracking Station ghost popup intent: pid={0} source={1} currentFrame={2} untilFrame={3}",
                    setVesselPopupIntentGhostPid,
                    setVesselPopupIntentSource,
                    currentFrame,
                    setVesselPopupIntentUntilFrame));
        }

        /// <summary>
        /// Whether a <c>RequestVessel</c> for <paramref name="ghostPid"/> is a list row click,
        /// which opens no popup: any intent left by an earlier icon click is dropped. False when
        /// an icon click armed the intent for this ghost on <paramref name="currentFrame"/> (the
        /// icon click's own <c>RequestVessel</c>); its intent stays.
        /// </summary>
        internal static bool TakeListRowClick(uint ghostPid, int currentFrame)
        {
            if (ghostPid == 0)
                return false;
            bool armedThisFrame = setVesselPopupIntentGhostPid == ghostPid
                && setVesselPopupIntentUntilFrame == currentFrame + PopupIntentLifetimeFrames;
            if (armedThisFrame)
                return false;
            ClearSetVesselPopupIntent("list-row-click");
            return true;
        }

        internal static bool ShouldShowPopupForSetVessel(
            uint ghostPid,
            int currentFrame,
            out string source)
        {
            source = null;
            if (ghostPid == 0 || setVesselPopupIntentGhostPid == 0)
                return false;

            if (currentFrame > setVesselPopupIntentUntilFrame)
            {
                ClearSetVesselPopupIntent(
                    string.Format(ic,
                        "expired currentFrame={0} untilFrame={1}",
                        currentFrame,
                        setVesselPopupIntentUntilFrame));
                return false;
            }

            if (ghostPid != setVesselPopupIntentGhostPid)
            {
                ClearSetVesselPopupIntent(
                    string.Format(ic,
                        "different-ghost requestedPid={0}",
                        ghostPid));
                return false;
            }

            source = setVesselPopupIntentSource ?? "vessel icon click";
            ParsekLog.Verbose("GhostMap",
                string.Format(ic,
                    "Applied Tracking Station ghost popup intent to SetVessel: pid={0} source={1} currentFrame={2} untilFrame={3}",
                    ghostPid,
                    source,
                    currentFrame,
                    setVesselPopupIntentUntilFrame));
            return true;
        }

        private static void ClearSetVesselPopupIntent(string reason)
        {
            if (setVesselPopupIntentGhostPid != 0)
            {
                ParsekLog.Verbose("GhostMap",
                    string.Format(ic,
                        "Cleared Tracking Station ghost popup intent: pid={0} source={1} reason={2}",
                        setVesselPopupIntentGhostPid,
                        setVesselPopupIntentSource ?? "(none)",
                        reason ?? "(unknown)"));
            }

            setVesselPopupIntentGhostPid = 0;
            setVesselPopupIntentUntilFrame = 0;
            setVesselPopupIntentSource = null;
        }

        /// <summary>
        /// The site's foreign-lane decision: true for a ghost a foreign lane owns, which
        /// <see cref="SelectGhost"/> does not select; an own ghost selected before is let go.
        /// </summary>
        internal static bool ShouldRefuseForeignLaneGhost(uint pid)
        {
            return ForeignLaneGhostRefusal.TryRefuse(pid, ForeignLaneGhostRefusal.SiteTrackingStationSelect);
        }

        internal static void SelectGhost(Vessel vessel, string source, bool showPopup = false)
        {
            if (vessel == null)
                return;

            if (ShouldRefuseForeignLaneGhost(vessel.persistentId))
            {
                ClearSelectedGhost("foreign-lane ghost");
                return;
            }

            int recordingIndex = GhostMapPresence.FindRecordingIndexByVesselPid(vessel.persistentId);
            string recordingId = GhostMapPresence.FindRecordingIdByVesselPid(vessel.persistentId);
            Recording rec = TryGetRecording(recordingId, recordingIndex);
            if (string.IsNullOrEmpty(recordingId))
                recordingId = rec?.RecordingId;
            selectedGhost = new TrackingStationGhostSelectionInfo(
                vessel.persistentId,
                vessel.vesselName,
                recordingIndex,
                recordingId,
                rec != null ? rec.StartUT : double.NaN,
                rec != null ? rec.EndUT : double.NaN,
                rec?.TerminalStateValue,
                rec != null && rec.VesselSpawned,
                rec != null ? rec.SpawnedVesselPersistentId : 0u,
                rec != null,
                showPopup,
                GhostMapPresence.TryGetOverlapCycleForPid(vessel.persistentId, out _, out long copyCycle)
                    ? copyCycle
                    : -1,
                RecordingChainQueries.EndingWasFlownPast(rec));
            hasSelectedGhost = true;

            ParsekLog.Info("GhostMap",
                string.Format(ic,
                    "Selected Tracking Station ghost '{0}' pid={1} recIndex={2} recId={3} source={4} showPopup={5}",
                    selectedGhost.VesselName,
                    selectedGhost.GhostPid,
                    selectedGhost.RecordingIndex,
                    selectedGhost.RecordingId ?? "(none)",
                    source ?? "(unknown)",
                    selectedGhost.ShowPopup));
        }

        internal static void SelectRecordingMarker(
            int recordingIndex,
            Recording rec,
            string source,
            long loopCopyCycle = -1)
        {
            if (rec == null)
                return;

            selectedGhost = new TrackingStationGhostSelectionInfo(
                0u,
                rec.VesselName,
                recordingIndex,
                rec.RecordingId,
                rec.StartUT,
                rec.EndUT,
                rec.TerminalStateValue,
                rec.VesselSpawned,
                rec.SpawnedVesselPersistentId,
                hasRecording: true,
                showPopup: true,
                loopCopyCycle: loopCopyCycle,
                endingWasFlownPast: RecordingChainQueries.EndingWasFlownPast(rec));
            hasSelectedGhost = true;

            ParsekLog.Info("GhostMap",
                string.Format(ic,
                    "Selected Tracking Station ghost marker '{0}' recIndex={1} recId={2} source={3} showPopup={4} copyCycle={5}",
                    selectedGhost.VesselName,
                    selectedGhost.RecordingIndex,
                    selectedGhost.RecordingId ?? "(none)",
                    source ?? "(unknown)",
                    selectedGhost.ShowPopup,
                    selectedGhost.LoopCopyCycle));
        }

        internal static void ClearSelectedGhost(string reason)
        {
            ClearSetVesselPopupIntent(
                "ghost-selection-cleared " + (reason ?? "(none)"));
            if (!hasSelectedGhost)
                return;

            ParsekLog.Verbose("GhostMap",
                string.Format(ic,
                    "Cleared Tracking Station ghost selection '{0}' pid={1} reason={2}",
                    selectedGhost.VesselName,
                    selectedGhost.GhostPid,
                    reason ?? "(none)"));
            selectedGhost = default;
            hasSelectedGhost = false;
        }

        internal static TrackingStationGhostActionContext BuildActionContext(
            TrackingStationGhostSelectionInfo selection,
            bool hasGhostVessel,
            bool canFocus,
            bool canSetTarget,
            double currentUT,
            Dictionary<uint, GhostChain> chains,
            bool loopReplay = false)
        {
            bool hasRecording = TryResolveRecording(
                selection,
                out Recording rec,
                out int recordingIndex);
            bool alreadyMaterialized = GhostMapPresence.IsTrackingStationRecordingAlreadyMaterialized(rec);
            var materialize = hasRecording
                ? GhostMapPresence.ShouldSpawnAtTrackingStationEnd(rec, currentUT, chains)
                : (needsSpawn: false, reason: "no-recording");
            bool materializeFastForwardEligible = false;
            if (hasRecording && loopReplay)
            {
                materialize = (false, TrackingStationGhostActionPresentation.MaterializeReasonLoopReplay);
            }
            else if (hasRecording
                && !alreadyMaterialized
                && materialize.reason == GhostMapPresence.TrackingStationSpawnSkipBeforeEnd)
            {
                var endpointMaterialize = EvaluateMaterializeAtEndpoint(rec);
                materializeFastForwardEligible = endpointMaterialize.needsSpawn;
                if (!materializeFastForwardEligible)
                    materialize = endpointMaterialize;
            }

            return new TrackingStationGhostActionContext(
                hasGhostVessel,
                canFocus,
                canSetTarget,
                recordingIndex,
                hasRecording,
                materialize.needsSpawn,
                materialize.reason,
                alreadyMaterialized,
                materializeFastForwardEligible);
        }

        internal static (bool needsSpawn, string reason) EvaluateMaterializeAtEndpoint(Recording rec)
        {
            if (rec == null)
                return (false, "null");
            if (double.IsNaN(rec.EndUT) || double.IsInfinity(rec.EndUT))
                return (false, "invalid-end-ut");

            Dictionary<uint, GhostChain> endpointChains =
                GhostChainWalker.ComputeAllGhostChains(
                    RecordingStore.CommittedTrees,
                    rec.EndUT);
            return GhostMapPresence.ShouldSpawnAtTrackingStationEnd(
                rec,
                rec.EndUT,
                endpointChains);
        }

        internal static void SetSelectedGhostForTesting(TrackingStationGhostSelectionInfo selection)
        {
            selectedGhost = selection;
            hasSelectedGhost = selection.GhostPid != 0;
        }

        internal static void ClearSelectedGhostForTesting()
        {
            selectedGhost = default;
            hasSelectedGhost = false;
            ClearSetVesselPopupIntent("testing reset");
        }

        private static Recording TryGetRecording(string recordingId, int recordingIndex)
        {
            if (!string.IsNullOrEmpty(recordingId))
            {
                return GhostMapPresence.TryGetCommittedRecordingById(
                    recordingId,
                    out _,
                    out Recording recording)
                    ? recording
                    : null;
            }

            return GhostMapPresence.GetCommittedRecordingByRawIndex(recordingIndex);
        }

        internal static bool TryResolveRecording(
            TrackingStationGhostSelectionInfo selection,
            out Recording recording,
            out int recordingIndex)
        {
            if (!string.IsNullOrEmpty(selection.RecordingId)
                && GhostMapPresence.TryGetCommittedRecordingById(
                    selection.RecordingId,
                    out recordingIndex,
                    out recording))
            {
                return true;
            }

            recordingIndex = selection.RecordingIndex;
            recording = GhostMapPresence.GetCommittedRecordingByRawIndex(recordingIndex);
            return recording != null;
        }

        internal static bool TryClearSelectedVessel(object trackingInstance, out object previousSelection, out string error)
        {
            previousSelection = null;
            error = null;

            if (trackingInstance == null)
                return false;

            try
            {
                FieldInfo selectedField = trackingInstance.GetType().GetField(
                    "selectedVessel",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (selectedField == null)
                {
                    error = "selectedVessel field not found";
                    return false;
                }

                previousSelection = selectedField.GetValue(trackingInstance);
                if (previousSelection == null)
                    return false;

                error = TryClearPreviousSelectionArtifacts(previousSelection);
                selectedField.SetValue(trackingInstance, null);

                return true;
            }
            catch (Exception ex)
            {
                error = $"{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }

        internal static bool TryGetSelectedVesselPid(
            object trackingInstance,
            out uint selectedPid,
            out string error)
        {
            selectedPid = 0;
            error = null;

            if (trackingInstance == null)
                return false;

            try
            {
                FieldInfo selectedField = trackingInstance.GetType().GetField(
                    "selectedVessel",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (selectedField == null)
                {
                    error = "selectedVessel field not found";
                    return false;
                }

                object selected = selectedField.GetValue(trackingInstance);
                if (selected == null)
                    return true;

                if (selected is Vessel vessel)
                {
                    selectedPid = vessel.persistentId;
                    return true;
                }

                if (TryReadPersistentId(selected, out selectedPid))
                    return true;

                error = "selectedVessel persistentId not found";
                return false;
            }
            catch (Exception ex)
            {
                error = $"{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }

        private static bool TryReadPersistentId(object selected, out uint persistentId)
        {
            persistentId = 0;
            if (selected == null)
                return false;

            const BindingFlags flags =
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type type = selected.GetType();
            FieldInfo field = type.GetField("persistentId", flags);
            if (TryConvertPersistentId(field != null ? field.GetValue(selected) : null, out persistentId))
                return true;

            PropertyInfo property = type.GetProperty("persistentId", flags);
            return TryConvertPersistentId(
                property != null ? property.GetValue(selected, null) : null,
                out persistentId);
        }

        private static bool TryConvertPersistentId(object raw, out uint persistentId)
        {
            persistentId = 0;
            if (raw is uint uintValue)
            {
                persistentId = uintValue;
                return true;
            }
            if (raw is int intValue && intValue >= 0)
            {
                persistentId = (uint)intValue;
                return true;
            }
            if (raw is long longValue && longValue >= 0 && longValue <= uint.MaxValue)
            {
                persistentId = (uint)longValue;
                return true;
            }
            if (raw is ulong ulongValue && ulongValue <= uint.MaxValue)
            {
                persistentId = (uint)ulongValue;
                return true;
            }

            return false;
        }

        internal static void DisableStockActionButtons(
            SpaceTracking tracking,
            out bool flyDisabled,
            out bool deleteDisabled,
            out bool recoverDisabled)
        {
            flyDisabled = DisableStockButton(tracking != null ? tracking.FlyButton : null);
            deleteDisabled = DisableStockButton(tracking != null ? tracking.DeleteButton : null);
            recoverDisabled = DisableStockButton(tracking != null ? tracking.RecoverButton : null);
        }

        private static bool DisableStockButton(UnityEngine.UI.Button button)
        {
            if (button == null)
                return false;

            button.interactable = false;
            return true;
        }

        internal static bool TryFocusGhostMapObject(
            Vessel vessel,
            string source,
            out string error)
        {
            error = null;
            if (vessel == null)
            {
                error = "vessel-null";
                ParsekLog.Warn("GhostMap",
                    string.Format(ic,
                        "Failed to focus Tracking Station ghost via {0}: {1}",
                        source ?? "(unknown)",
                        error));
                return false;
            }

            if (PlanetariumCamera.fetch == null)
            {
                error = "camera-null";
                ParsekLog.Warn("GhostMap",
                    string.Format(ic,
                        "Failed to focus Tracking Station ghost '{0}' pid={1} via {2}: {3}",
                        vessel.vesselName ?? "(unknown)",
                        vessel.persistentId,
                        source ?? "(unknown)",
                        error));
                return false;
            }

            if (vessel.mapObject == null)
            {
                error = "map-object-null";
                ParsekLog.Warn("GhostMap",
                    string.Format(ic,
                        "Failed to focus Tracking Station ghost '{0}' pid={1} via {2}: {3}",
                        vessel.vesselName ?? "(unknown)",
                        vessel.persistentId,
                        source ?? "(unknown)",
                        error));
                return false;
            }

            try
            {
                PlanetariumCamera.fetch.SetTarget(vessel.mapObject);
                ParsekLog.Info("GhostMap",
                    string.Format(ic,
                        "Focused Tracking Station ghost '{0}' pid={1} via {2}",
                        vessel.vesselName ?? "(unknown)",
                        vessel.persistentId,
                        source ?? "(unknown)"));
                return true;
            }
            catch (Exception ex)
            {
                error = string.Format(ic,
                    "{0}: {1}",
                    ex.GetType().Name,
                    ex.Message);
                ParsekLog.Warn("GhostMap",
                    string.Format(ic,
                        "Failed to focus Tracking Station ghost '{0}' pid={1} via {2}: {3}",
                        vessel.vesselName ?? "(unknown)",
                        vessel.persistentId,
                        source ?? "(unknown)",
                        error));
                return false;
            }
        }

        // Mirror the deselection-only part of SpaceTracking.SetVessel without
        // its Tracking Station tab-switch side effects in mission modes.
        private static string TryClearPreviousSelectionArtifacts(object previousSelection)
        {
            Vessel previousVessel = previousSelection as Vessel;
            if (previousVessel == null)
                return null;

            try
            {
                if (previousVessel.orbitRenderer != null)
                {
                    previousVessel.orbitRenderer.isFocused = false;
                    previousVessel.orbitRenderer.drawIcons = OrbitRendererBase.DrawIcons.OBJ;
                }

                previousVessel.DetachPatchedConicsSolver();
                return null;
            }
            catch (Exception ex)
            {
                return $"selectedVessel cleanup failed: {ex.GetType().Name}: {ex.Message}";
            }
        }
    }
}
