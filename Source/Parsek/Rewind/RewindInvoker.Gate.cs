using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // The invoke gate: CanInvoke and its evaluation, the future-rewind-point test and its clock read, the decision log line, the invokable-scene test and the cached precondition types (part loader).
    internal static partial class RewindInvoker
    {
        /// <summary>The player text when a separation's point or slot no longer exists.</summary>
        internal const string SeparationGoneReason =
            "This separation can no longer be flown again.";

        /// <summary>
        /// Returns <c>true</c> if the Rewind button for <paramref name="rp"/>
        /// should be enabled. Checks five preconditions per §6.3 / §7.22:
        /// <list type="bullet">
        ///   <item><description>Scene is FLIGHT / SPACECENTER / TRACKSTATION — not a scene transition (§7.22)</description></item>
        ///   <item><description>RP is not Corrupted</description></item>
        ///   <item><description>Quicksave file exists on disk (§7.34)</description></item>
        ///   <item><description>No other re-fly session is active (§7.5)</description></item>
        ///   <item><description>Deep-parse precondition passes — every PART node in the quicksave resolves via <see cref="PartLoader.getPartInfoByName"/> (§7.29)</description></item>
        /// </list>
        /// The deep-parse result is cached per RP in <see cref="PreconditionCache"/>
        /// (a pass until the file changes or the scene unloads, a failure for 60 s)
        /// so repeated UI draws do not re-parse the .sfs.
        /// </summary>
        internal static bool CanInvoke(RewindPoint rp, out string reason)
            => CanInvoke(rp, null, out reason);

        /// <summary>
        /// <see cref="CanInvoke(RewindPoint, out string)"/> for one slot of the rewind
        /// point. With <paramref name="selected"/> set it also re-checks the design
        /// section 2.12 Rule 1 value gate (precondition 7, design section 6.8): a slot
        /// whose retire set holds a sealing row is refused with
        /// <c>recordingAction:Type:ActionId</c>, so a ledger that changed after the
        /// Unfinished Flights row was drawn cannot slip through.
        /// </summary>
        internal static bool CanInvoke(RewindPoint rp, ChildSlot selected, out string reason)
        {
            bool canInvoke = EvaluateCanInvoke(rp, selected, out reason);
            LogCanInvokeDecision(rp, canInvoke, reason);
            return canInvoke;
        }

        private static bool EvaluateCanInvoke(RewindPoint rp, ChildSlot selected, out string reason)
        {
            if (rp == null)
            {
                reason = SeparationGoneReason;
                return false;
            }

            if (CameraDroneIdentity.Exists)
            {
                reason = CameraDroneIdentity.BlockedHoverText;
                return false;
            }

            // §7.22: reject during scene transitions. A scene reload is already
            // in flight, so firing another LoadGame on top of it would either
            // stomp state or deadlock Unity's loader.
            if (!IsInvokableScene(HighLogic.LoadedScene))
            {
                reason = "Scene transition in progress - please wait";
                return false;
            }

            // Context-level guard: another invocation is already mid-flight
            // (pre-load phase captured, post-load hasn't consumed yet).
            if (RewindInvokeContext.Pending)
            {
                reason = "Another Re-Fly is starting.";
                return false;
            }

            if (rp.Corrupted)
            {
                reason = "The save for this separation is damaged.";
                return false;
            }

            // Operator ruling 2026-09-23: an RP survives a plain rewind, but one that
            // lies in the player's future cannot be re-flown until the clock reaches it.
            double nowUT = ResolveNowUTForCanInvoke();
            if (IsRewindPointInFuture(rp.UT, nowUT))
            {
                reason = FutureRewindPointReason;
                return false;
            }

            // Owner ruling 7 (2026-12-18): a rewind point dated before the latest reinstall
            // is never re-flown, like a point from before a first install.
            if (RewindLauncher.IsBeforeLatestReinstall(rp.UT, "re-fly rp=" + (rp.RewindPointId ?? "(none)")))
            {
                reason = UninstallGapTakeover.BeforeReinstallReason;
                return false;
            }

            if (string.IsNullOrEmpty(rp.QuicksaveFilename))
            {
                reason = "There is no save for this separation.";
                return false;
            }

            // The stored file is <rpId>.sfs.gz (compressed) or <rpId>.sfs; the record keeps the
            // logical .sfs name either way (design-recorder-format-step.md 8.6.2).
            string abs = ResolveStoredQuicksavePath(rp);
            if (string.IsNullOrEmpty(abs))
            {
                reason = $"Quicksave file missing on disk: {rp.QuicksaveFilename}";
                return false;
            }

            var scenario = ParsekScenario.Instance;
            if (!object.ReferenceEquals(null, scenario) && scenario.ActiveReFlySessionMarker != null)
            {
                reason = "Another Re-Fly is running. Merge or discard it first.";
                return false;
            }

            // Owner rulings Q17 and 2026-12-27: a Re-Fly that starts inside the part of the flight
            // a supply route uses would change the route's source (design 4.7), so it is refused
            // while the route exists. That part ends at the last undock the route uses.
            if (SlotChangesRouteSource(rp, selected, RecordingStore.CommittedTrees,
                    Logistics.RouteStore.CommittedRoutes, Logistics.RouteStore.DormantRoutes,
                    out string routeTreeId, out string routeSourceId))
            {
                LogRouteSourceRefusal(rp, selected, routeTreeId, routeSourceId);
                reason = RouteSourceReFlyReason;
                return false;
            }

            string sealingSummary;
            if (SlotRetireSetHoldsSealingRow(rp, selected, out sealingSummary))
            {
                reason = UnfinishedFlightClassifier.RecordingActionReasonPrefix + sealingSummary;
                return false;
            }

            // A slot a later mission sealed is never re-flown, whichever entry point asks.
            // Checked after the value gate so a slot the value gate sealed keeps naming its
            // earning (LAB-10, RF-L1, RF-9, RF-20, RW-6 pin that reason).
            if (SlotIsSealed(rp, selected, out reason))
                return false;

            // Deep-parse PartLoader precondition (cached per RP).
            if (!PreconditionCache.IsValid(rp, abs))
            {
                // Stamped before the read, so a file that changes while it is read is read again.
                QuicksaveFileStamp stamp = QuicksaveFileStamp.Read(abs);
                var result = PartLoaderPrecondition.Check(rp, abs);
                result.File = stamp;
                PreconditionCache.Store(rp, result);
            }

            var cached = PreconditionCache.Get(rp);
            if (cached.HasValue && !cached.Value.Passed)
            {
                reason = cached.Value.Reason ?? "Deep-parse precondition failed";
                return false;
            }

            reason = null;
            return true;
        }

        /// <summary>
        /// The refusal the Fly button's tooltip shows (the Unfinished Flights row and the
        /// timeline row) for a separation inside the part of a flight a supply route uses, and
        /// the message a stale confirm click gets from <see cref="StartInvoke"/>.
        /// </summary>
        internal const string RouteSourceReFlyReason =
            "A supply route is built from this flight - delete the route to re-fly it";

        /// <summary>A rewind point and the undock it was made for share one time; the slack
        /// covers a text round trip.</summary>
        private const double SameInstantSeconds = 1e-3;

        /// <summary>
        /// True when a Re-Fly of the selected slot would change the part of its flight a
        /// committed or dormant supply route uses: the rewind point lies before the last undock
        /// the route uses (<see cref="Logistics.RouteLastUndock"/>), or one of the route's
        /// recordings of the slot's own vessel goes on past it, so the merge would cut it. When
        /// the undock is not known the whole flight counts as used. A slot after the undock is
        /// free (owner ruling 2026-12-27, which narrows Q17). With no slot every slot of
        /// <paramref name="rp"/> is checked. Names the tree and the first source recording. A
        /// slot whose origin is in no committed tree is not refused here. Pure over its inputs.
        /// </summary>
        internal static bool SlotChangesRouteSource(
            RewindPoint rp, ChildSlot selected, IReadOnlyList<RecordingTree> committedTrees,
            IReadOnlyList<Logistics.Route> committedRoutes, IReadOnlyList<Logistics.Route> dormantRoutes,
            out string treeId, out string sourceRecordingId)
        {
            treeId = null;
            sourceRecordingId = null;
            if (rp == null || committedTrees == null)
                return false;
            int slots = selected != null ? 1 : rp.ChildSlots?.Count ?? 0;
            for (int i = 0; i < slots; i++)
            {
                string origin = (selected ?? rp.ChildSlots[i])?.OriginChildRecordingId;
                RecordingTree tree = FindTreeHolding(committedTrees, origin);
                if (tree == null)
                    continue;
                if (AnyRouteUses(committedRoutes, tree, tree.Recordings[origin], rp.UT, out sourceRecordingId)
                    || AnyRouteUses(dormantRoutes, tree, tree.Recordings[origin], rp.UT, out sourceRecordingId))
                {
                    treeId = tree.Id;
                    return true;
                }
            }
            return false;
        }

        private static RecordingTree FindTreeHolding(IReadOnlyList<RecordingTree> trees, string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return null;
            for (int t = 0; t < trees.Count; t++)
                if (trees[t]?.Recordings != null && trees[t].Recordings.ContainsKey(recordingId))
                    return trees[t];
            return null;
        }

        private static bool AnyRouteUses(
            IReadOnlyList<Logistics.Route> routes, RecordingTree tree, Recording origin, double rewindUT,
            out string sourceRecordingId)
        {
            sourceRecordingId = null;
            for (int r = 0; routes != null && r < routes.Count; r++)
            {
                List<Logistics.RouteSourceRef> refs = routes[r]?.SourceRefs;
                if (refs == null)
                    continue;
                double lastUndockUT = double.NaN;
                bool resolved = false;
                for (int s = 0; s < refs.Count; s++)
                {
                    string id = refs[s]?.RecordingId;
                    if (string.IsNullOrEmpty(id) || !tree.Recordings.TryGetValue(id, out Recording source))
                        continue;
                    if (!resolved)
                    {
                        lastUndockUT = Logistics.RouteLastUndock.Of(routes[r], tree);
                        resolved = true;
                    }
                    if (!(rewindUT >= lastUndockUT - SameInstantSeconds)
                        || (source != null && source.EndUT > rewindUT + SameInstantSeconds
                            && IsSlotVesselRow(source, origin)))
                    {
                        sourceRecordingId = id;
                        return true;
                    }
                }
            }
            return false;
        }

        // By the recording, its chain or its pid. A pid shared by another launch of one craft
        // only refuses more.
        private static bool IsSlotVesselRow(Recording source, Recording origin)
        {
            return origin == null
                || string.Equals(source.RecordingId, origin.RecordingId, StringComparison.Ordinal)
                || (!string.IsNullOrEmpty(source.ChainId)
                    && string.Equals(source.ChainId, origin.ChainId, StringComparison.Ordinal))
                || (source.VesselPersistentId != 0u && source.VesselPersistentId == origin.VesselPersistentId);
        }

        private static void LogRouteSourceRefusal(
            RewindPoint rp, ChildSlot selected, string treeId, string sourceRecordingId)
        {
            string rpId = rp?.RewindPointId ?? "<no-id>";
            string slot = selected != null
                ? selected.SlotIndex.ToString(CultureInfo.InvariantCulture)
                : "all";
            // CanInvoke runs on every draw of every Fly button: rate-limited per slot.
            ParsekLog.VerboseRateLimited(InvokeTag,
                "caninvoke-route-source|" + rpId + "|" + slot,
                $"CanInvoke: refused rp={rpId} slot={slot} tree={treeId} " +
                $"routeSourceRec={sourceRecordingId} reason=route-source");
        }

        /// <summary>
        /// Precondition 8 (design sections 1.8 and 6.8, owner ruling 2026-11-30): a later
        /// committed mission used the selected slot's vessel, or a supply route delivers to it
        /// (<see cref="SlotInteractionSeal"/>), so the slot is sealed. Read on every entry point (the Fly buttons, a stale confirm,
        /// Retry, the test seam). No slot (the rewind-point-only overload) skips the check. The
        /// gate does not also demand an open tip: committed lanes re-fly a closed focus slot
        /// through the seam (S1.5). Logs the refusal per slot, rate-limited (the Fly buttons
        /// read this on every draw).
        /// </summary>
        private static bool SlotIsSealed(RewindPoint rp, ChildSlot selected, out string reason)
        {
            reason = null;
            if (rp == null || selected == null)
                return false;
            SlotInteractionSeal.SealingClaim claim;
            if (!SlotInteractionSeal.IsSlotSealed(rp, selected, null, null, out claim))
                return false;
            var ic = CultureInfo.InvariantCulture;
            string rpId = rp.RewindPointId ?? "<no-id>";
            string slot = selected.SlotIndex.ToString(ic);
            ParsekLog.VerboseRateLimited(InvokeTag,
                "caninvoke-interaction-seal|" + rpId + "|" + slot,
                $"CanInvoke: refused rp={rpId} slot={slot} tree={claim.TreeId ?? "<none>"} " +
                $"route={claim.RouteId ?? "<none>"} kind={claim.Kind} " +
                $"bp={claim.BranchPointId ?? "<none>"} claimUT={claim.UT.ToString("F1", ic)} " +
                $"claimant={claim.ClaimantRecordingId ?? "<none>"} pid={claim.Pid.ToString(ic)} " +
                $"reason={claim.ReasonCode}");
            reason = claim.PlayerReason;
            return true;
        }

        /// <summary>
        /// Precondition 7 (design section 2.12 Rule 1): the selected slot's retire set,
        /// rooted at its current effective tip, holds a sealing row. No slot (the
        /// rewind-point-only overload) skips the check.
        /// </summary>
        private static bool SlotRetireSetHoldsSealingRow(
            RewindPoint rp, ChildSlot selected, out string summary)
        {
            summary = null;
            if (rp == null || selected == null)
                return false;
            Recording tip = SupersedeCommit.ResolveRetireSetTip(null, selected);
            if (tip == null)
            {
                ParsekLog.VerboseRateLimited(InvokeTag,
                    "caninvoke-retire-no-tip|" + (rp.RewindPointId ?? "<no-id>") + "|"
                        + selected.SlotIndex.ToString(CultureInfo.InvariantCulture),
                    $"CanInvoke: value gate skipped rp={rp.RewindPointId ?? "<no-id>"} " +
                    $"slot={selected.SlotIndex.ToString(CultureInfo.InvariantCulture)} " +
                    $"origin={selected.OriginChildRecordingId ?? "<none>"} reason=tip-unresolved");
                return false;
            }
            return SupersedeCommit.RetireSetHoldsSealingRow(tip, rp, selected, out summary);
        }

        /// <summary>
        /// Pure future-RP decision: true when <paramref name="rewindPointUT"/> is later than
        /// <paramref name="nowUT"/> by more than <see cref="RewindPointFutureToleranceSeconds"/>.
        /// Exactly at the RP UT is NOT the future. An unknown clock (NaN, no Planetarium)
        /// cannot place the RP, so the gate stays open rather than blocking every RP; every
        /// invokable scene (FLIGHT / SPACECENTER / TRACKSTATION) has a clock.
        /// </summary>
        internal static bool IsRewindPointInFuture(double rewindPointUT, double nowUT)
        {
            if (double.IsNaN(nowUT) || double.IsNaN(rewindPointUT)
                || double.IsInfinity(nowUT) || double.IsInfinity(rewindPointUT))
                return false;
            return rewindPointUT - nowUT > RewindPointFutureToleranceSeconds;
        }

        /// <summary>
        /// The future-RP gate against the live clock, for a caller that must decide
        /// BEFORE it tears state down (RevertInterceptor.RetryHandler).
        /// </summary>
        internal static bool IsRewindPointInFutureNow(RewindPoint rp, out double nowUT)
        {
            nowUT = ResolveNowUTForCanInvoke();
            return rp != null && IsRewindPointInFuture(rp.UT, nowUT);
        }

        private static double ResolveNowUTForCanInvoke()
        {
            var hook = NowUtProviderForTesting;
            if (hook != null)
                return hook();
            try { return ReadPlanetariumUniversalTimeCore(); }
            catch (Exception) { return double.NaN; }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double ReadPlanetariumUniversalTimeCore()
        {
            if (Planetarium.fetch == null)
                return double.NaN;
            return Planetarium.GetUniversalTime();
        }

        private static void LogCanInvokeDecision(RewindPoint rp, bool canInvoke, string reason)
        {
            string rpId = GetRewindPointIdForLog(rp);
            string normalizedReason = string.IsNullOrEmpty(reason) ? "<none>" : reason;
            string identity = "CanInvoke|" + rpId;
            string stateKey = canInvoke ? "enabled" : "disabled|" + normalizedReason;
            string quicksave = rp == null || string.IsNullOrEmpty(rp.QuicksaveFilename)
                ? "<none>"
                : rp.QuicksaveFilename;
            string absoluteQuicksave = null;
            if (rp != null && !string.IsNullOrEmpty(rp.QuicksaveFilename))
            {
                try { absoluteQuicksave = ResolveAbsoluteQuicksavePath(rp); }
                catch (Exception ex) { absoluteQuicksave = "<resolve-error:" + ex.GetType().Name + ">"; }
            }

            ParsekLog.VerboseOnChange(
                InvokeTag,
                identity,
                stateKey,
                canInvoke
                    ? $"CanInvoke: enabled rp={rpId} scene={SafeLoadedSceneForCanInvokeLog()} " +
                      $"quicksave='{quicksave}' path='{FormatCanInvokePath(absoluteQuicksave)}'"
                    : $"CanInvoke: disabled rp={rpId} reason='{normalizedReason}' " +
                      $"rpUT={FormatUtForCanInvokeLog(rp?.UT)} nowUT={FormatUtForCanInvokeLog(ResolveNowUTForCanInvoke())} " +
                      $"scene={SafeLoadedSceneForCanInvokeLog()} corrupted={FormatNullableBool(rp?.Corrupted)} " +
                      $"quicksave='{quicksave}' path='{FormatCanInvokePath(absoluteQuicksave)}' " +
                      $"pendingInvoke={RewindInvokeContext.Pending} activeSession={FormatActiveSessionForCanInvokeLog()}");
        }

        private static string GetRewindPointIdForLog(RewindPoint rp)
        {
            if (rp == null)
                return "<null>";
            return string.IsNullOrEmpty(rp.RewindPointId) ? "<no-id>" : rp.RewindPointId;
        }

        private static string FormatCanInvokePath(string path)
        {
            return string.IsNullOrEmpty(path) ? "<none>" : path;
        }

        private static string FormatUtForCanInvokeLog(double? ut)
        {
            if (!ut.HasValue) return "<null>";
            return double.IsNaN(ut.Value) ? "<unknown>" : ut.Value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string FormatNullableBool(bool? value)
        {
            return value.HasValue ? value.Value.ToString() : "<null>";
        }

        private static string SafeLoadedSceneForCanInvokeLog()
        {
            try { return HighLogic.LoadedScene.ToString(); }
            catch (Exception ex) { return "<scene-error:" + ex.GetType().Name + ">"; }
        }

        private static string FormatActiveSessionForCanInvokeLog()
        {
            try
            {
                var scenario = ParsekScenario.Instance;
                if (object.ReferenceEquals(null, scenario) || scenario.ActiveReFlySessionMarker == null)
                    return "none";

                string sessionId = scenario.ActiveReFlySessionMarker.SessionId;
                return string.IsNullOrEmpty(sessionId) ? "<no-session>" : sessionId;
            }
            catch (Exception ex)
            {
                return "<session-error:" + ex.GetType().Name + ">";
            }
        }

        /// <summary>§7.22: scenes where Rewind invocation is allowed.</summary>
        private static bool IsInvokableScene(GameScenes scene)
        {
            return scene == GameScenes.FLIGHT
                || scene == GameScenes.SPACECENTER
                || scene == GameScenes.TRACKSTATION;
        }

        // ----------------------------------------------------------------
        // Per-RP precondition cache. Populated by CanInvoke. An answer about the file's content
        // is kept while the stored file is the one that was read; a file that could not be read
        // is asked again after 60 s.
        // ----------------------------------------------------------------

        internal struct PreconditionResult
        {
            public bool Passed;
            public string Reason;
            public DateTime CheckedAtUtc;
            public QuicksaveFileStamp File;
            /// <summary>The file was missing or could not be read, so the refusal says nothing
            /// about its content and expires.</summary>
            public bool NotRead;
        }

        /// <summary>Which stored file a precondition check read: its path, length and last
        /// write time. Unknown (never equal to anything) when the file cannot be read.</summary>
        internal struct QuicksaveFileStamp
        {
            private string path;
            private long length;
            private long writeTicksUtc;

            internal static QuicksaveFileStamp Read(string absolutePath)
            {
                var stamp = new QuicksaveFileStamp();
                if (string.IsNullOrEmpty(absolutePath))
                    return stamp;
                try
                {
                    var info = new FileInfo(absolutePath);
                    if (!info.Exists)
                        return stamp;
                    stamp.length = info.Length;
                    stamp.writeTicksUtc = info.LastWriteTimeUtc.Ticks;
                    stamp.path = absolutePath;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    ParsekLog.VerboseRateLimited(InvokeTag, "quicksave-stamp-unreadable",
                        $"Rewind point file stamp unreadable: {ex.GetType().Name}: {ex.Message}");
                }
                return stamp;
            }

            internal bool IsSameFile(QuicksaveFileStamp other)
            {
                return path != null
                    && string.Equals(path, other.path, StringComparison.Ordinal)
                    && length == other.length
                    && writeTicksUtc == other.writeTicksUtc;
            }
        }

        internal static class PreconditionCache
        {
            private static readonly Dictionary<string, PreconditionResult> cache
                = new Dictionary<string, PreconditionResult>();
            private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(60);

            internal static void InvalidateForTesting()
            {
                cache.Clear();
            }

            /// <summary>
            /// True when the cached answer still stands. Every 60 s a pass or a refusal the
            /// file's content earned (missing parts) is held against the file at
            /// <paramref name="absolutePath"/> and kept, without a read, while path, length and
            /// write time are unchanged (todo REWIND-SAVES-REREAD-EACH-MINUTE: an open window asks
            /// per draw). The check's other input, the loaded parts, changes only with a restart
            /// or a debug database reload. A file that could not be read is always asked again,
            /// and a scene unload drops every answer (<see cref="ClearAll"/>).
            /// </summary>
            internal static bool IsValid(RewindPoint rp, string absolutePath)
            {
                if (rp == null || string.IsNullOrEmpty(rp.RewindPointId)) return false;
                PreconditionResult result;
                if (!cache.TryGetValue(rp.RewindPointId, out result)) return false;
                DateTime now = DateTime.UtcNow;
                if (now - result.CheckedAtUtc < Ttl) return true;
                if (result.NotRead || !result.File.IsSameFile(QuicksaveFileStamp.Read(absolutePath)))
                    return false;
                result.CheckedAtUtc = now;
                cache[rp.RewindPointId] = result;
                ParsekLog.VerboseRateLimited(InvokeTag, "precondition-kept-" + rp.RewindPointId,
                    $"Precondition kept without a read: rp={rp.RewindPointId} file unchanged " +
                    $"passed={result.Passed}", 600.0);
                return true;
            }

            internal static PreconditionResult? Get(RewindPoint rp)
            {
                if (rp == null || string.IsNullOrEmpty(rp.RewindPointId)) return null;
                PreconditionResult result;
                if (cache.TryGetValue(rp.RewindPointId, out result)) return result;
                return null;
            }

            internal static void Store(RewindPoint rp, PreconditionResult result)
            {
                if (rp == null || string.IsNullOrEmpty(rp.RewindPointId)) return;
                cache[rp.RewindPointId] = result;
            }

            /// <summary>
            /// Clears every cached precondition result. Called on scene unload
            /// so the dict does not grow unbounded across long sessions.
            /// </summary>
            internal static void ClearAll()
            {
                int n = cache.Count;
                cache.Clear();
                if (n > 0)
                    ParsekLog.Verbose(InvokeTag,
                        $"PreconditionCache.ClearAll: dropped {n} cached result(s)");
            }
        }

        // ----------------------------------------------------------------
        // Deep-parse PartLoader precondition (§7.29)
        // ----------------------------------------------------------------

        internal static class PartLoaderPrecondition
        {
            // Test seam: when non-null, used instead of PartLoader.getPartInfoByName.
            internal static Func<string, bool> PartExistsOverrideForTesting;

            internal static PreconditionResult Check(RewindPoint rp, string absolutePath)
            {
                var result = new PreconditionResult
                {
                    Passed = true,
                    Reason = null,
                    CheckedAtUtc = DateTime.UtcNow,
                };

                if (rp == null) return result;
                // absolutePath is the STORED file (ResolveStoredQuicksavePath): <rpId>.sfs.gz or
                // <rpId>.sfs.
                if (string.IsNullOrEmpty(absolutePath) || !File.Exists(absolutePath))
                {
                    result.Passed = false;
                    result.NotRead = true;
                    result.Reason = "Quicksave file missing on disk";
                    return result;
                }

                try
                {
                    ConfigNode root;
                    try
                    {
                        root = RewindPointQuicksaveReader.LoadStoredQuicksaveNode(absolutePath);
                    }
                    catch (RewindFileDamagedException damaged)
                    {
                        // A damaged compressed container disables the point as a parse failure
                        // does; the file is kept.
                        result.Passed = false;
                        result.Reason = DamagedQuicksaveReason(damaged.Reason);
                        MarkCorrupted(rp, result.Reason);
                        return result;
                    }
                    if (root == null)
                    {
                        result.Passed = false;
                        result.Reason = "Quicksave file failed to parse";
                        MarkCorrupted(rp, result.Reason);
                        return result;
                    }

                    var missing = new List<string>();
                    CollectMissingParts(root, missing);

                    if (missing.Count > 0)
                    {
                        // A part this install lacks says nothing about the file: the point works
                        // again once the mod is back, so it is refused without the lasting mark
                        // (todo MISSING-MOD-DISABLES-REWIND-POINT); a later check can pass.
                        result.Passed = false;
                        result.Reason = $"Missing parts: {string.Join(", ", missing.ToArray())}";
                        ParsekLog.WarnRateLimited(InvokeTag,
                            "missing-parts|" + rp.RewindPointId + "|" + result.Reason,
                            $"Precondition failed: rp={rp.RewindPointId} reason='{result.Reason}' " +
                            "(not marked Corrupted)");
                    }
                }
                catch (Exception ex) when (RewindPointQuicksaveReader.IsReadEnvironmentFailure(ex))
                {
                    // The stored file could not be read, or its expanded copy could not be
                    // written to the system temp folder (disk full, permissions): nothing about
                    // the point's content is known, so it fails this check without being marked
                    // Corrupted, and the cache's TTL retries it.
                    result.Passed = false;
                    result.NotRead = true;
                    result.Reason = ReadFailedQuicksaveReason(ex.Message);
                    ParsekLog.Warn(InvokeTag,
                        $"Precondition failed: rp={rp.RewindPointId} reason='{result.Reason}' " +
                        $"({ex.GetType().Name}; not marked Corrupted)");
                }
                catch (Exception ex)
                {
                    result.Passed = false;
                    result.Reason = $"Quicksave parse threw: {ex.Message}";
                    MarkCorrupted(rp, result.Reason);
                }

                return result;
            }

            /// <summary>The gate's reason for a quicksave it could not read (not damage).</summary>
            internal static string ReadFailedQuicksaveReason(string message)
                => $"Quicksave file could not be read ({message})";

            /// <summary>
            /// The part names of <paramref name="vesselNode"/> (a saved ship) this install does
            /// not have, each once; true when there is at least one. False for a null node, and
            /// while the game's part list cannot be asked: an answer read from an empty list
            /// would call every ship broken. The list only changes with a game restart.
            /// </summary>
            internal static bool TryFindMissingParts(ConfigNode vesselNode, out List<string> missing)
            {
                missing = null;
                if (vesselNode == null || !IsPartListReady())
                    return false;
                var found = new List<string>();
                CollectMissingParts(vesselNode, found);
                if (found.Count == 0)
                    return false;
                missing = found;
                return true;
            }

            private static bool IsPartListReady()
            {
                if (PartExistsOverrideForTesting != null)
                    return true;
                try
                {
                    return ReadLoadedPartCountCore() > 0;
                }
                catch (Exception)
                {
                    return false; // headless: the part list is a Unity type
                }
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static int ReadLoadedPartCountCore()
            {
                return PartLoader.Instance != null && PartLoader.LoadedPartsList != null
                    ? PartLoader.LoadedPartsList.Count
                    : 0;
            }

            private static void CollectMissingParts(ConfigNode node, List<string> missing)
            {
                if (node == null) return;

                // Walk the whole tree; PART nodes may appear under GAME/FLIGHTSTATE/VESSEL/PART.
                foreach (ConfigNode child in node.GetNodes())
                {
                    if (child == null) continue;
                    if (string.Equals(child.name, "PART", StringComparison.Ordinal))
                    {
                        string partName = child.GetValue("name");
                        if (string.IsNullOrEmpty(partName)) continue;
                        if (!PartExists(partName) && !missing.Contains(partName))
                            missing.Add(partName);
                    }
                    else
                    {
                        CollectMissingParts(child, missing);
                    }
                }
            }

            private static bool PartExists(string partName)
            {
                if (PartExistsOverrideForTesting != null)
                    return PartExistsOverrideForTesting(partName);
                try
                {
                    // Both halves of stock's own test (ProtoVessel.Load): a part whose prefab did
                    // not compile cannot be loaded either.
                    AvailablePart info = PartLoader.getPartInfoByName(partName);
                    return info != null && info.partPrefab != null;
                }
                catch
                {
                    return false;
                }
            }

            /// <summary>The gate's reason for a damaged compressed quicksave (8.6.6).</summary>
            internal static string DamagedQuicksaveReason(string containerReason)
                => $"Quicksave file is damaged ({containerReason})";

            private static void MarkCorrupted(RewindPoint rp, string reason)
            {
                if (rp == null) return;
                rp.Corrupted = true;
                ParsekLog.Warn(InvokeTag,
                    $"Precondition failed: rp={rp.RewindPointId} reason='{reason}' (marked Corrupted)");
            }
        }
    }
}
