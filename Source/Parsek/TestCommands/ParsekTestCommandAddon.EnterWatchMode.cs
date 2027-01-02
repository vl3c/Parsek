// [ERS-exempt] The EnterWatchMode seam verb reads PlaybackRows.All (the raw
// RecordingStore.CommittedRecordings, then the rows of further ships of looped flights):
// every ghost-engine API it drives (HasActiveGhost / IsGhostOnSameBody /
// IsGhostWithinVisualRange / WatchedRecordingIndex / EnterWatchMode) is keyed on that
// ROW index, not the ERS index (which shifts after a Re-Fly supersede), so an
// ERS-filtered list would silently address a different vessel. Identical rationale to the
// production caller this verb reproduces (UI/MissionsWindowUI.DrawMissionWatchButton, which
// carries the same [ERS-exempt] note) and to RouteOrchestrator's list-alignment exemption.
// Test-command surface: unreachable without PARSEK_TEST_COMMANDS=1. File allowlisted in
// scripts/ers-els-audit-allowlist.txt.
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Player-workflow-lane partial: the thin Unity applier for the DEFERRED
    /// <c>EnterWatchMode</c> verb (the FOURTH strict reserved-name promotion since
    /// M-C1; wire token byte-identical before and after, only the response changes).
    ///
    /// <para>
    /// WHY THIS VERB EXISTS. Warping to a looped mission's next departure only pays
    /// off if something then WATCHES the replay - the Missions / Recordings window's
    /// "Watch" button, which points the flight camera at a ghost. Nothing unattended
    /// could reach it, so the flight-scene half of the player loop ended at the warp.
    /// </para>
    ///
    /// <para>
    /// ARGS. <c>index=&lt;playback row index&gt;</c> or <c>rec=&lt;recording id&gt;</c> (OPTIONAL;
    /// <c>&lt;recording id&gt;#ship&lt;n&gt;</c> names a further ship of a looped flight) and
    /// <c>tree=&lt;treeId&gt;</c> (OPTIONAL), plus the camera framing
    /// <c>distance=&lt;metres&gt;</c>, <c>pitch=&lt;degrees&gt;</c> and
    /// <c>heading=&lt;degrees&gt;</c> (all OPTIONAL; applied once watch entry is observed, or
    /// at once on an already-watching call, so a lane can photograph a ghost up close and
    /// re-frame it mid-flight). With no <c>index</c> the verb
    /// AUTO-SELECTS product-style, replicating
    /// <c>MissionsWindowUI.ResolveMissionWatchTarget</c>'s conjunction verbatim -
    /// the first candidate with <c>HasActiveGhost &amp;&amp; IsGhostOnSameBody
    /// &amp;&amp; IsGhostWithinVisualRange</c> - over ALL committed recordings,
    /// narrowed to one tree's members when <c>tree</c> is given. The narrowing uses
    /// the plain <c>RecordingTree.Recordings</c> membership walk rather than
    /// <c>MissionMemberWindows.ComputeTrimmedMemberWindows</c>: the trimmed-window
    /// path needs a MissionThroughLineView and the UI's composition roots, i.e. the
    /// whole Missions-window view pipeline, to answer a question this verb only asks
    /// as a SCOPE filter (which vessels belong to this flight). The trim exists to
    /// stop the UI offering a member the loop will not spawn; here the watchability
    /// conjunction already answers that from live engine truth - an untrimmed member
    /// has no active ghost.
    /// </para>
    ///
    /// <para>
    /// CRITICAL SEMANTICS. <c>ParsekFlight.EnterWatchMode(index)</c> is a TOGGLE
    /// (<c>WatchModeController.EnterWatchMode</c>: "if already watching this
    /// recording, exit") and is silent-failure-heavy - it returns void and simply
    /// returns on an out-of-range index, an unresolvable watch state, or a failed
    /// session start. So: (a) when the target is ALREADY the watched recording the
    /// verb completes OK immediately WITHOUT calling the toggle (calling it would
    /// EXIT watch mode - the exact inverse of what was asked); (b) otherwise it calls
    /// the toggle and DEFERS on the observed read-back
    /// <c>IsWatchingGhost &amp;&amp; WatchedRecordingIndex == index</c> - the same
    /// pair the in-game RuntimeTests assert on - so a silent refusal reports
    /// <c>ERROR watch-not-entered</c> instead of a false OK. The refusal CLASS is not
    /// re-derived here: the distance / body / resolve guards each log their own line,
    /// and re-deriving them would produce a second opinion that can disagree with the
    /// one that actually refused.
    /// </para>
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        // EnterWatchMode two-phase state: the target committed index, the recording
        // id echoed in the terminal payload, and the settle-frame countdown. Re-armed
        // wholesale at the start of every EnterWatchModeImpl (like the TimeJump and
        // StartLoopPlayback fields), so they are deliberately not cleared in
        // ClearTwoPhase and no stale value can be read across commands.
        private int watchTargetIndex;
        private string watchTargetRecordingId;
        private int watchSettleFramesRemaining;
        // Optional camera framing (distance / pitch / heading) applied once watch entry is observed.
        private TestCommandEnterWatchMode.CameraFraming watchCameraFraming;

        private void EnterWatchModeImpl(ParsedCommand cmd)
        {
            string indexArg = ArgOrNull(cmd, "index");
            string recArg = ArgOrNull(cmd, "rec");
            string treeArg = ArgOrNull(cmd, "tree");
            string distanceArg = ArgOrNull(cmd, "distance");
            string pitchArg = ArgOrNull(cmd, "pitch");
            string headingArg = ArgOrNull(cmd, "heading");
            if (!TryResolveTreeHandleArg("enterwatchmode", treeArg, out treeArg))
                return;

            string framingReject = TestCommandEnterWatchMode.TryParseCameraFraming(
                distanceArg, pitchArg, headingArg,
                out TestCommandEnterWatchMode.CameraFraming cameraFraming);
            if (framingReject != null)
            {
                ParsekLog.Warn(Tag,
                    $"enterwatchmode rejected reason={framingReject} distance={distanceArg ?? string.Empty} " +
                    $"pitch={pitchArg ?? string.Empty} heading={headingArg ?? string.Empty}");
                SetExecResult("REJECTED", null, framingReject);
                return;
            }

            if (!TestCommandEnterWatchMode.TryParseIndexArg(indexArg, out int requestedIndex)
                || (requestedIndex >= 0 && !string.IsNullOrEmpty(recArg)))
            {
                ParsekLog.Warn(Tag,
                    $"enterwatchmode rejected reason=index-arg-invalid index={indexArg ?? string.Empty}");
                SetExecResult("REJECTED", null, "index-arg-invalid");
                return;
            }

            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null)
            {
                ParsekLog.Warn(Tag, "enterwatchmode no-flight-instance");
                SetExecResult("ERROR", null, "no-flight-instance");
                return;
            }

            // [ERS-exempt] - see the file-header note (row indices).
            IReadOnlyList<Recording> committed = PlaybackRows.All;
            int count = committed != null ? committed.Count : 0;
            if (!string.IsNullOrEmpty(recArg))
            {
                requestedIndex = GhostPlaybackLogic.FindRecordingIndexById(committed, recArg);
                if (requestedIndex < 0)
                {
                    ParsekLog.Warn(Tag,
                        $"enterwatchmode rejected reason={TestCommandFarWatch.RecMissingReason} rec={recArg} rows={count}");
                    SetExecResult("REJECTED", null, TestCommandFarWatch.RecMissingReason);
                    return;
                }
            }

            int index;
            if (requestedIndex >= 0)
            {
                if (requestedIndex >= count)
                {
                    ParsekLog.Warn(Tag,
                        $"enterwatchmode rejected reason=index-out-of-range index={requestedIndex} committed={count}");
                    SetExecResult("REJECTED", null, "index-out-of-range");
                    return;
                }
                index = requestedIndex;
            }
            else
            {
                RecordingTree scope = string.IsNullOrEmpty(treeArg)
                    ? null
                    : FindCommittedTreeById(treeArg);
                if (!string.IsNullOrEmpty(treeArg) && scope == null)
                {
                    ParsekLog.Warn(Tag,
                        $"enterwatchmode rejected reason=unknown-tree tree={treeArg}");
                    SetExecResult("REJECTED", null, "unknown-tree");
                    return;
                }

                var candidates = new List<TestCommandEnterWatchMode.WatchCandidate>(count);
                for (int i = 0; i < count; i++)
                {
                    Recording rec = committed[i];
                    bool inScope = scope == null || TestCommandEnterWatchMode.RowIsOfTree(rec, scope);
                    // The three engine probes are sampled ONLY for in-scope entries:
                    // each is a live ghost-state read, and an out-of-scope entry's
                    // answer can never change the selection.
                    candidates.Add(new TestCommandEnterWatchMode.WatchCandidate
                    {
                        Index = i,
                        InScope = inScope,
                        HasActiveGhost = inScope && flight.HasActiveGhost(i),
                        OnSameBody = inScope && flight.IsGhostOnSameBody(i),
                        WithinVisualRange = inScope && flight.IsGhostWithinVisualRange(i),
                    });
                }

                index = TestCommandEnterWatchMode.ResolveAutoWatchIndex(candidates);
                if (index < 0)
                {
                    // WATCH-ENTRY-REFUSED-INSIDE-QUOTED-RANGE: name the refusing conjunct.
                    // `no-watchable-ghost` is the failure of the CONJUNCTION and by itself
                    // says nothing about which of the three terms said no - the finding cost
                    // two documentation passes and a wrong mechanism claim for exactly that
                    // reason. Reporting only; the decision above is untouched.
                    ParsekLog.Warn(Tag,
                        $"enterwatchmode rejected reason=no-watchable-ghost committed={count} tree={treeArg ?? "(any)"} " +
                        $"candidates={TestCommandEnterWatchMode.DescribeWatchCandidates(candidates)}");
                    SetExecResult("REJECTED", null, "no-watchable-ghost");
                    return;
                }
            }

            string recId = index >= 0 && index < count && committed[index] != null
                ? (committed[index].RecordingId ?? string.Empty)
                : string.Empty;

            // (a) Idempotent short-circuit. EnterWatchMode is a TOGGLE, so calling it
            // on the already-watched index would EXIT watch mode. Single-phase OK.
            if (flight.IsWatchingGhost && flight.WatchedRecordingIndex == index)
            {
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "enterwatchmode already-watching: index={0} recId={1}", index, recId));
                ApplyWatchCameraFraming(cameraFraming, index);
                SetExecResult("OK",
                    TestCommandEnterWatchMode.BuildCompletePayload(index, recId), null);
                return;
            }

            // A Mission Rewatch's far watch lets this verb in for the framing above alone.
            if (flight.IsFarWatchRunningForWatch)
            {
                ParsekLog.Warn(Tag, string.Format(CultureInfo.InvariantCulture,
                    "enterwatchmode rejected reason={0} index={1} watched={2}",
                    TestCommandFarWatch.FarWatchActiveReason, index, flight.WatchedRecordingIndex));
                SetExecResult("REJECTED", null, TestCommandFarWatch.FarWatchActiveReason);
                return;
            }

            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "enterwatchmode initiated: index={0} recId={1} tree={2} auto={3}",
                index, recId, treeArg ?? string.Empty, Bool(requestedIndex < 0)));

            // Today's near-watch entry, never the far-watch routing of the W buttons: the seam
            // has its own FarWatch verb, and this verb's lanes (W1) pin the 200 km guard.
            flight.EnterNearWatch(index);

            watchTargetIndex = index;
            watchTargetRecordingId = recId;
            watchCameraFraming = cameraFraming;
            // Same short settle window the jump verbs use: watch entry runs a camera
            // session start whose read-back can trail the call by a frame.
            watchSettleFramesRemaining = TestCommandTimeJump.SettleFrames;
            SetExecResult(PendingVerdict, null, null);
        }

        private void TryCompleteEnterWatchMode(double now)
        {
            double elapsed = now - completionStartedAt;
            double budget = DeferralBudget.BudgetSeconds("EnterWatchMode");
            if (watchSettleFramesRemaining > 0)
                watchSettleFramesRemaining--;

            ParsekFlight flight = ParsekFlight.Instance;
            // The observed read-back pair (the same one the in-game watch-mode
            // RuntimeTests assert): watching AND watching THIS recording.
            bool watchingTarget = flight != null
                && flight.IsWatchingGhost
                && flight.WatchedRecordingIndex == watchTargetIndex;

            WatchEntryCompletionDecision decision =
                TestCommandEnterWatchMode.DecideWatchCompletion(
                    elapsed, watchingTarget, watchSettleFramesRemaining, budget);
            if (decision == WatchEntryCompletionDecision.StillWaiting)
                return;

            string id = completionId; long seq = completionSeq; string verb = completionVerb;
            int index = watchTargetIndex;
            string recId = watchTargetRecordingId;
            TestCommandEnterWatchMode.CameraFraming cameraFraming = watchCameraFraming;
            ClearTwoPhase();

            if (decision == WatchEntryCompletionDecision.CompleteOk)
            {
                ApplyWatchCameraFraming(cameraFraming, index);
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "enterwatchmode complete: index={0} recId={1}", index, recId ?? string.Empty));
                EmitExecutedTerminal(id, seq, verb, "OK",
                    TestCommandEnterWatchMode.BuildCompletePayload(index, recId), null,
                    dequeueHead: true);
            }
            else // WatchTimeout
            {
                TestCommandDiagnostics.Timeout(id, verb, elapsed, "watch-not-entered");
                // The refusal class is NOT re-derived here: WatchModeController's
                // distance / body / resolve guards log their own Info lines at the
                // moment they refuse, and a second derivation could disagree with the
                // one that actually happened. The terminal names the timeout and the
                // target; the log names the cause.
                ParsekLog.Error(Tag, string.Format(CultureInfo.InvariantCulture,
                    "enterwatchmode timeout elapsed={0}s index={1} recId={2} " +
                    "(watch entry refused; see the CameraFollow guard lines for the reason)",
                    elapsed.ToString("F1", CultureInfo.InvariantCulture), index,
                    recId ?? string.Empty));
                EmitExecutedTerminal(id, seq, verb, "ERROR", null, "watch-not-entered",
                    dequeueHead: true);
            }
        }

        // Applies the optional `distance` / `pitch` / `heading` args to the flight camera after
        // watch entry has transferred the previous camera framing (or on an already-watching
        // call, so a lane can re-frame the camera mid-flight). The watch controller captures the
        // live camera state when it rebuilds the ghost, so the framing holds across a chain
        // segment hand-off. Pitch and heading are degrees here; FlightCamera wants radians.
        private static void ApplyWatchCameraFraming(TestCommandEnterWatchMode.CameraFraming framing, int index)
        {
            if (!framing.Any)
                return;
            FlightCamera camera = FlightCamera.fetch;
            if (camera == null)
            {
                ParsekLog.Warn(Tag, string.Format(CultureInfo.InvariantCulture,
                    "enterwatchmode camera framing skipped: no FlightCamera index={0}", index));
                return;
            }
            SetFlightCamera(camera, framing);
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "enterwatchmode camera framing set: index={0} distance={1} pitchDeg={2} headingDeg={3}",
                index,
                camera.Distance.ToString("F1", CultureInfo.InvariantCulture),
                (camera.camPitch * UnityEngine.Mathf.Rad2Deg).ToString("F1", CultureInfo.InvariantCulture),
                (camera.camHdg * UnityEngine.Mathf.Rad2Deg).ToString("F1", CultureInfo.InvariantCulture)));
        }

        // The camera glides to the distance over the next frames.
        private static void SetFlightCamera(FlightCamera camera, TestCommandEnterWatchMode.CameraFraming framing)
        {
            if (framing.Distance > 0f)
                camera.SetDistance(framing.Distance);
            if (!float.IsNaN(framing.PitchDegrees))
                camera.camPitch = framing.PitchDegrees * UnityEngine.Mathf.Deg2Rad;
            if (!float.IsNaN(framing.HeadingDegrees))
                camera.camHdg = framing.HeadingDegrees * UnityEngine.Mathf.Deg2Rad;
        }

        // Committed-tree lookup by id for the optional `tree` scope filter. Null when
        // no committed tree carries that id (the caller turns that into a typed
        // REJECTED rather than silently widening the search to every recording).
        private static RecordingTree FindCommittedTreeById(string treeId)
        {
            IReadOnlyList<RecordingTree> trees = RecordingStore.CommittedTrees;
            if (trees == null || string.IsNullOrEmpty(treeId))
                return null;
            for (int i = 0; i < trees.Count; i++)
                if (trees[i] != null && trees[i].Id == treeId)
                    return trees[i];
            return null;
        }
    }

    /// <summary>The two-phase EnterWatchMode completion outcome.</summary>
    internal enum WatchEntryCompletionDecision
    {
        /// <summary>Watch entry is not yet observable, or the settle window has not
        /// drained.</summary>
        StillWaiting,

        /// <summary>The read-back confirms the target is watched AND the settle
        /// window drained: terminal OK.</summary>
        CompleteOk,

        /// <summary>Budget expired without the read-back ever confirming: terminal
        /// ERROR (msg=watch-not-entered). This is the REAL failure mode, not a
        /// defensive one - EnterWatchMode is void and refuses silently.</summary>
        WatchTimeout,
    }

    /// <summary>
    /// Pure decision half of the EnterWatchMode verb (headlessly testable; the
    /// applier above owns the Unity / engine reads only).
    /// </summary>
    internal static class TestCommandEnterWatchMode
    {
        /// <summary>One committed recording as the auto-selector sees it: its
        /// committed-list index, whether the optional tree scope admits it, and the
        /// three live watchability probes.</summary>
        internal struct WatchCandidate
        {
            public int Index;
            public bool InScope;
            public bool HasActiveGhost;
            public bool OnSameBody;
            public bool WithinVisualRange;
        }

        /// <summary>Whether a playback row shows a recording of <paramref name="tree"/>: its own, or a
        /// further ship's of one (<see cref="PlaybackRows"/>, id <c>&lt;recording id&gt;#ship&lt;n&gt;</c>).</summary>
        internal static bool RowIsOfTree(Recording row, RecordingTree tree)
        {
            return row != null && !string.IsNullOrEmpty(row.RecordingId)
                && tree != null && tree.Recordings != null
                && tree.Recordings.ContainsKey(ShipRowId.Recorded(row.RecordingId));
        }

        /// <summary>
        /// Parses the optional <c>distance=&lt;metres&gt;</c> arg: absent is OK (no change,
        /// <paramref name="distance"/> = -1); present must be a finite invariant-culture
        /// number in [<see cref="MinWatchCameraDistance"/>, <see cref="MaxWatchCameraDistance"/>].
        /// </summary>
        internal static bool TryParseDistanceArg(string raw, out float distance)
        {
            distance = -1f;
            if (string.IsNullOrEmpty(raw))
                return true;
            if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
                return false;
            if (float.IsNaN(parsed) || float.IsInfinity(parsed)
                || parsed < MinWatchCameraDistance || parsed > MaxWatchCameraDistance)
                return false;
            distance = parsed;
            return true;
        }

        internal const float MinWatchCameraDistance = 1f;
        internal const float MaxWatchCameraDistance = 100000f;

        /// <summary>The optional camera framing args; NaN pitch / heading and a non-positive
        /// distance mean "leave as the watch entry set it".</summary>
        internal struct CameraFraming
        {
            public float Distance;
            public float PitchDegrees;
            public float HeadingDegrees;
            public bool Any => Distance > 0f || !float.IsNaN(PitchDegrees) || !float.IsNaN(HeadingDegrees);
        }

        /// <summary>
        /// Parses the optional <c>pitch=</c> / <c>heading=</c> args (degrees, finite,
        /// pitch in [-89, 89], heading in [-360, 360]); absent leaves NaN.
        /// </summary>
        internal static bool TryParseAngleArg(string raw, float limit, out float degrees)
        {
            degrees = float.NaN;
            if (string.IsNullOrEmpty(raw))
                return true;
            if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
                return false;
            if (float.IsNaN(parsed) || float.IsInfinity(parsed) || parsed < -limit || parsed > limit)
                return false;
            degrees = parsed;
            return true;
        }

        internal const float MaxWatchCameraPitchDegrees = 89f;
        internal const float MaxWatchCameraHeadingDegrees = 360f;

        /// <summary>Parses all three framing args; returns null or the refusal reason.</summary>
        internal static string TryParseCameraFraming(
            string distanceRaw, string pitchRaw, string headingRaw, out CameraFraming framing)
        {
            framing = new CameraFraming { Distance = -1f, PitchDegrees = float.NaN, HeadingDegrees = float.NaN };
            if (!TryParseDistanceArg(distanceRaw, out float distance))
                return "distance-arg-invalid";
            if (!TryParseAngleArg(pitchRaw, MaxWatchCameraPitchDegrees, out float pitch))
                return "pitch-arg-invalid";
            if (!TryParseAngleArg(headingRaw, MaxWatchCameraHeadingDegrees, out float heading))
                return "heading-arg-invalid";
            framing.Distance = distance;
            framing.PitchDegrees = pitch;
            framing.HeadingDegrees = heading;
            return null;
        }

        /// <summary>
        /// Optional non-negative committed index. Absent (null / empty) parses as
        /// <c>-1</c>, the AUTO-SELECT sentinel, and returns true. A present value must
        /// be a non-negative InvariantCulture integer; a negative, fractional, or
        /// unparseable value is the REJECTED path (a locale comma or a "3.0" fails:
        /// the wire token is an integer index, not a number to coerce).
        /// </summary>
        internal static bool TryParseIndexArg(string raw, out int index)
        {
            index = -1;
            if (string.IsNullOrEmpty(raw))
                return true;
            if (!int.TryParse(raw, System.Globalization.NumberStyles.None,
                    CultureInfo.InvariantCulture, out int parsed))
                return false;
            if (parsed < 0)
                return false;
            index = parsed;
            return true;
        }

        /// <summary>
        /// The product auto-select: the FIRST in-scope candidate satisfying all three
        /// watchability probes, mirroring
        /// <c>MissionsWindowUI.ResolveMissionWatchTarget</c>'s conjunction and its
        /// first-match-wins order (ascending committed index). Returns -1 when nothing
        /// is watchable - a REJECTED, never a "watch something else" fallback: picking
        /// a different vessel than the one the scope names would certify the wrong
        /// thing.
        /// </summary>
        internal static int ResolveAutoWatchIndex(IReadOnlyList<WatchCandidate> candidates)
        {
            if (candidates == null)
                return -1;
            for (int i = 0; i < candidates.Count; i++)
            {
                WatchCandidate c = candidates[i];
                if (c.InScope && c.HasActiveGhost && c.OnSameBody && c.WithinVisualRange)
                    return c.Index;
            }
            return -1;
        }

        /// <summary>
        /// The per-candidate conjunction triple, rendered for the REJECTED branch.
        ///
        /// <para>WATCH-ENTRY-REFUSED-INSIDE-QUOTED-RANGE named this the discriminating
        /// experiment: the auto-selector already computes all three terms per candidate and
        /// used to throw them away, so a refusal logged only <c>reason=no-watchable-ghost</c>
        /// and named no term. This is REPORTING ONLY - it changes no decision - and it makes
        /// the refusing conjunct readable straight off any future log instead of requiring a
        /// code reading plus an archived-log cross-check.</para>
        ///
        /// <para>Out-of-scope candidates render as <c>scope=F</c> with no triple: the applier
        /// deliberately does not sample the three live ghost-state probes for them, so
        /// printing their default <c>false</c>s would invent a measurement.</para>
        /// </summary>
        internal static string DescribeWatchCandidates(IReadOnlyList<WatchCandidate> candidates)
        {
            if (candidates == null || candidates.Count == 0)
                return "(none)";

            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < candidates.Count; i++)
            {
                WatchCandidate c = candidates[i];
                if (sb.Length > 0)
                    sb.Append(',');
                sb.Append('[').Append(c.Index.ToString(CultureInfo.InvariantCulture));
                if (!c.InScope)
                {
                    sb.Append(" scope=F]");
                    continue;
                }
                sb.Append(" ghost=").Append(c.HasActiveGhost ? 'T' : 'F')
                  .Append(" body=").Append(c.OnSameBody ? 'T' : 'F')
                  .Append(" range=").Append(c.WithinVisualRange ? 'T' : 'F')
                  .Append(']');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Decide the two-phase watch-entry completion. Unlike the jump verbs there is
        /// no tolerance question - the read-back is a boolean identity
        /// (<c>IsWatchingGhost &amp;&amp; WatchedRecordingIndex == target</c>) - but
        /// the settle window is kept for the same reason: the camera session start can
        /// trail the call by a frame, and completing on the first true read-back would
        /// answer before the watch has actually taken. The budget expiry is the REAL
        /// failure mode (a silent refusal by a distance / body / resolve guard), not a
        /// defensive catch-all.
        /// </summary>
        internal static WatchEntryCompletionDecision DecideWatchCompletion(
            double elapsedSeconds, bool watchingTarget, int settleFramesRemaining,
            double budgetSeconds)
        {
            if (watchingTarget && settleFramesRemaining <= 0)
                return WatchEntryCompletionDecision.CompleteOk;
            if (elapsedSeconds >= budgetSeconds)
                return WatchEntryCompletionDecision.WatchTimeout;
            return WatchEntryCompletionDecision.StillWaiting;
        }

        /// <summary>Terminal completion payload: the watched committed index, its
        /// recording id (the stable handle a spec pins), and the flat
        /// <c>watching=true</c> claim the verdict stands behind.</summary>
        internal static List<KeyValuePair<string, string>> BuildCompletePayload(
            int index, string recId)
            => new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>(
                    "index", index.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<string, string>("recId", recId ?? string.Empty),
                new KeyValuePair<string, string>("watching", "true"),
            };
    }
}
