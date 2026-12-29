using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>One stop of a <see cref="RouteTrimPreview"/>.</summary>
    internal sealed class RouteTrimPreviewStop
    {
        public string Name;
        public RouteEndpoint Endpoint;
        public double DockUT;
        public Dictionary<string, double> Delivery;
        public List<InventoryPayloadItem> InventoryDelivery;
        public Dictionary<string, double> Pickup;
        public List<InventoryPayloadItem> InventoryPickup;
    }

    /// <summary>What a trim choice would build (<see cref="RouteTrimService.Preview"/>).</summary>
    internal sealed class RouteTrimPreview
    {
        public RouteTrimChoice Choice;
        public bool Eligible;

        /// <summary><see cref="RouteTrimRefusals"/> token when not eligible.</summary>
        public string Refusal;

        /// <summary>The analysis or builder reason behind <see cref="RouteTrimRefusals.NotEligible"/>.</summary>
        public string RefusalDetail;

        /// <summary>The short player sentence for the refusal.</summary>
        public string Sentence;

        public string OriginName;
        public string DestinationName;
        public List<RouteTrimPreviewStop> Stops = new List<RouteTrimPreviewStop>();
        /// <summary>How long one run plays: the recorded run less the docked time its loop
        /// leaves out.</summary>
        public double TransitSeconds;
        public double SpanStartUT;
        public double SpanEndUT;

        /// <summary>The time between two runs, on the average and at the longest; NaN when not known
        /// (<see cref="RouteTrimService.FillRunGaps"/>).</summary>
        public double RunGapSeconds = double.NaN;
        public double LongestRunGapSeconds = double.NaN;

        /// <summary>The run has to meet a station and no launch that does was found yet.</summary>
        public bool NoLaunchFound;

        /// <summary>The docked time the loop leaves out. Null when it is not known what the loop
        /// does with the docked time.</summary>
        public List<RouteStayCut> LeftOut;

        /// <summary>The docked stays longer than the pause that the loop plays as recorded,
        /// because it cannot leave them out. Null with <see cref="LeftOut"/>.</summary>
        public List<RouteDockedStay> KeptStays;

        /// <summary>Per resource, what the Default run delivers that this one does not.</summary>
        public Dictionary<string, double> NoLongerDelivered = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>Per stored-part name, how many copies the Default run delivers that this one does not.</summary>
        public Dictionary<string, int> NoLongerDeliveredParts = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>The route the builder made (never stored). Null when not eligible.</summary>
        internal Route Scratch;

        /// <summary>The analysis the scratch route was built from.</summary>
        internal RouteAnalysisResult Analysis;
    }

    /// <summary>The result of <see cref="RouteTrimService.Apply"/>.</summary>
    internal sealed class RouteTrimApplyOutcome
    {
        public bool Applied;
        public string Refusal;
        public string RefusalDetail;
        public string Sentence;
        public RouteTrimPreview Preview;
        public int AdoptionsKept;
        public int AdoptionsDropped;
    }

    /// <summary>What <see cref="RouteTrimService.Apply"/> reads besides the route.</summary>
    internal sealed class RouteTrimApplyContext
    {
        public RecordingTree Tree;
        public bool IsDormant;

        /// <summary><see cref="RouteStore.DescribeSourceState(Route, List{string}, List{string})"/>'s answer.</summary>
        public string SourceState = RouteStore.SourceStateNone;

        public double CurrentUT;
        public Game.Modes Mode = Game.Modes.SANDBOX;

        /// <summary>Names an endpoint for the history row; null = its place.</summary>
        public Func<RouteEndpoint, string> EndpointName;

        /// <summary>Receives the Trimmed event; null = <see cref="RouteEventLog.Add"/>.</summary>
        public Action<RouteEvent> EventEmitter;
    }

    internal static partial class RouteTrimService
    {
        private const string ScratchId = "trim-scratch";
        private const double DeltaEpsilon = 1e-6;

        // ---------------------------------------------------------------------
        // Preview
        // ---------------------------------------------------------------------

        /// <summary>
        /// What <paramref name="choice"/> would build on <paramref name="tree"/>: the analysis
        /// and <see cref="RouteBuilder.BuildRoute"/> into a scratch route, never stored, and
        /// for a trimmed choice the dry build of its loop unit
        /// (<see cref="LoopUnitRefusal"/>; plan 3, T3). The
        /// interval is <paramref name="cadenceMultiplier"/> times the new span, so the scratch
        /// keeps that N. In Quiet mode (the Trim window, once per checkbox change) the
        /// builder's lines are suppressed and the analysis logs rate-limited.
        /// <paramref name="storedWhole"/>: the route it is asked for repeats the whole flight
        /// already, so the whole flight is previewed also when its last stop only gives.
        /// </summary>
        internal static RouteTrimPreview Preview(
            RecordingTree tree,
            RouteTrimChoice choice,
            int cadenceMultiplier = 1,
            Func<RouteEndpoint, string> endpointName = null,
            RouteAnalysisLogMode logMode = RouteAnalysisLogMode.Quiet,
            Game.Modes mode = Game.Modes.SANDBOX,
            bool storedWhole = false)
        {
            var preview = new RouteTrimPreview { Choice = choice };
            if (tree == null)
                return Refused(preview, RouteTrimRefusals.SourceMissing, null);

            RouteAnalysisResult defaultAnalysis = RouteAnalysisEngine.AnalyzeTree(tree, logMode, storedWhole: storedWhole);
            bool isDefault = RouteTrimChoice.IsDefaultChoice(choice);
            RouteAnalysisResult analysis = isDefault
                ? defaultAnalysis
                : RouteAnalysisEngine.AnalyzeTree(tree, logMode, choice);
            if (analysis == null || !analysis.IsEligible)
            {
                Refused(preview, RouteTrimRefusals.NotEligible, RefusalOf(analysis));
                // A refusal the whole flight can have too is said the way the list of refused
                // missions says it.
                if (analysis != null && string.IsNullOrEmpty(analysis.TrimRefusalReason))
                    preview.Sentence = RouteCreationFormatters.FormatRejectMessage(analysis.Status, analysis.RejectDetail);
                return preview;
            }

            RouteBuilder.RouteBuildOutcome built = BuildScratch(
                analysis, tree, isDefault ? null : choice, cadenceMultiplier, logMode, mode);
            if (built.Route == null)
                return Refused(preview, RouteTrimRefusals.NotEligible, built.RejectReason);
            string loopRefusal = isDefault ? null : LoopUnitRefusal(tree, built.Route, choice);
            if (loopRefusal != null)
                return Refused(preview, RouteTrimRefusals.NotEligible, loopRefusal);

            Func<RouteEndpoint, string> resolver = endpointName ?? RouteCreationFormatters.EndpointNameOrPlace;
            Func<RouteEndpoint, string> name = ep => NameOrPlace(resolver, ep);
            Route scratch = built.Route;
            preview.Eligible = true;
            preview.Scratch = scratch;
            preview.Analysis = analysis;
            FillDockedStays(preview, scratch);
            preview.SpanStartUT = scratch.DispatchWindowEpochUT;
            preview.SpanEndUT = scratch.RecordedDockUT;
            preview.OriginName = OriginName(analysis, tree, name);
            List<RouteAnalysisStop> stops = RouteBuilder.ResolveAnalysisStops(analysis);
            for (int i = 0; i < scratch.Stops.Count; i++)
            {
                RouteStop stop = scratch.Stops[i];
                preview.Stops.Add(new RouteTrimPreviewStop
                {
                    Name = name(stop.Endpoint),
                    Endpoint = stop.Endpoint,
                    DockUT = i < stops.Count ? stops[i].DockUT : double.NaN,
                    Delivery = stop.DeliveryManifest,
                    InventoryDelivery = stop.InventoryDeliveryManifest,
                    Pickup = stop.PickupManifest,
                    InventoryPickup = stop.InventoryPickupManifest
                });
            }
            preview.DestinationName = preview.Stops.Count > 0 ? preview.Stops[preview.Stops.Count - 1].Name : "-";
            RouteAnalysisResult run = RecordedRunOf(tree, defaultAnalysis);
            if (run != null)
                FillNoLongerDelivered(preview, RouteBuilder.ResolveAnalysisStops(run), scratch.Stops);
            return preview;
        }

        /// <summary>
        /// The run length of <paramref name="preview"/> and what its loop does with each docked
        /// stay, by the same plan and the same dry loop build the stored route switches on
        /// (<see cref="RouteStaySwitch.TryResolveRunLength"/>). A run that touches an orbiting
        /// station or depot is timed to it and gets no build, which would leave this scratch route's
        /// station reading in the session: what its schedule will take is read off the plan
        /// (<see cref="TimedRunTakesCuts"/>).
        /// </summary>
        private static void FillDockedStays(RouteTrimPreview preview, Route scratch)
        {
            preview.TransitSeconds = scratch.TransitDuration;
            double runLength;
            bool known;
            using (ParsekLog.SuppressScope())
            {
                if (TouchesOrbit(scratch))
                {
                    RouteBackingMission.BuildMission(scratch, 0.0);
                    known = scratch.StayCutPlan != null;
                    runLength = known && TimedRunTakesCuts(scratch, scratch.StayCutPlan)
                        ? scratch.TransitDuration - scratch.StayCutPlan.CutSeconds
                        : double.NaN;
                }
                else
                {
                    known = RouteStaySwitch.TryResolveRunLength(scratch, 0.0, out runLength);
                }
            }
            RouteStayCutPlan plan = scratch.StayCutPlan;
            if (!known || plan == null)
                return;
            bool cut = !double.IsNaN(runLength);
            if (cut)
                preview.TransitSeconds = runLength;
            preview.LeftOut = new List<RouteStayCut>();
            preview.KeptStays = new List<RouteDockedStay>();
            if (cut)
                preview.LeftOut.AddRange(plan.Cuts);
            else
                preview.KeptStays.AddRange(plan.CutStays);
            for (int i = 0; i < plan.Kept.Count; i++)
            {
                RouteKeptStay kept = plan.Kept[i];
                if (kept.Stay.StaySeconds > RouteStayCuts.GroundPauseSecondsPerStop
                    && !string.Equals(kept.Reason, RouteStayCuts.KeptShort, StringComparison.Ordinal))
                    preview.KeptStays.Add(kept.Stay);
            }
        }

        /// <summary>
        /// How far apart the runs of <paramref name="preview"/>'s route would be, were it switched on at
        /// <paramref name="currentUT"/>: the launches of the loop unit the route itself would build
        /// (<see cref="RouteOrchestrator.ResolveLoopUnit"/>). A whole build, so asked for by the window
        /// that shows it, once per change of the ticks. The scratch route is left as it was and the
        /// station readings of the build are dropped.
        /// </summary>
        internal static void FillRunGaps(RouteTrimPreview preview, double currentUT)
        {
            if (preview == null || !preview.Eligible || preview.Scratch == null
                || !RouteLadderChain.IsUsableUT(currentUT))
                return;
            Route scratch = preview.Scratch;
            string missionId = RouteBackingMission.MissionIdFor(scratch);
            double runLength = scratch.RunLengthSeconds, interval = scratch.DispatchInterval, anchor = scratch.LoopAnchorUT;
            double shipsFrom = scratch.ShipsFromUT, rulesFrom = scratch.LoopRules107FromUT;
            StationLoopCancel.ForgetTrialBuild(missionId);
            GhostPlaybackLogic.LoopUnit? unit;
            try
            {
                using (ParsekLog.SuppressScope())
                {
                    // The run it settles on, and the anchor RouteOrchestrator.RestartLoopObservation sets.
                    scratch.RunLengthSeconds = preview.TransitSeconds < scratch.TransitDuration
                        ? preview.TransitSeconds : double.NaN;
                    scratch.DispatchInterval = RouteCadence.DeriveDispatchInterval(scratch.CadenceMultiplier, scratch.RunSeconds);
                    scratch.LoopAnchorUT = scratch.LoopRules107FromUT = currentUT;
                    scratch.ShipsFromUT = double.NaN;
                    unit = RouteOrchestrator.ResolveLoopUnit(scratch, currentUT);
                    if (unit.HasValue && RouteOrchestrator.StartsWithFurtherShips(unit.Value))
                    {
                        scratch.ShipsFromUT = currentUT;
                        unit = RouteOrchestrator.ResolveLoopUnit(scratch, currentUT);
                    }
                }
            }
            finally
            {
                scratch.ShipsFromUT = shipsFrom;
                scratch.RunLengthSeconds = runLength;
                scratch.DispatchInterval = interval;
                scratch.LoopAnchorUT = anchor;
                scratch.LoopRules107FromUT = rulesFrom;
                StationLoopCancel.ForgetTrialBuild(missionId);
            }
            if (unit.HasValue && !RouteOrchestrator.TryGetRunGaps(unit.Value, scratch.CadenceMultiplier,
                    out preview.RunGapSeconds, out preview.LongestRunGapSeconds))
                preview.NoLaunchFound = unit.Value.Launches.IsListed
                    && double.IsNaN(unit.Value.Launches.NextLaunchUT(currentUT));
            ParsekLog.Info(Tag, $"Trim run gaps: tree={RouteIds.Short(scratch.BackingMissionTreeId)} " +
                $"{RouteTrimChoice.Describe(preview.Choice)} " +
                (unit.HasValue
                    ? $"basis={RouteLoopClock.DeriveWindowBasis(unit.Value)} typical={preview.RunGapSeconds.ToString("F0", IC)}s " +
                      $"longest={preview.LongestRunGapSeconds.ToString("F0", IC)}s noLaunchFound={(preview.NoLaunchFound ? "1" : "0")}"
                    : "no loop unit") +
                $" at ut={currentUT.ToString("F0", IC)}");
        }

        /// <summary>
        /// Seconds one run of the route <paramref name="choice"/> would build on
        /// <paramref name="tree"/> takes to play, the docked time its loop leaves out taken off:
        /// what the Create Route window shows for the same ticks. NaN when no route is built.
        /// </summary>
        internal static double FlownRunSeconds(RecordingTree tree, RouteTrimChoice choice)
        {
            RouteTrimPreview preview = Preview(tree, choice);
            return preview.Eligible ? preview.TransitSeconds : double.NaN;
        }

        // A run that starts on the ground and meets an orbiting station runs on a relaunch schedule,
        // which takes the planned cuts. A start in orbit rides the station ladder and a stop outside
        // the start body and its moons is re-aimed; both keep the recorded wait.
        internal static bool TimedRunTakesCuts(Route route, RouteStayCutPlan plan)
        {
            if (plan.Cuts.Count == 0 || !(route.TransitDuration - plan.CutSeconds > 0.0)
                || !(route.IsKscOrigin || route.Origin.IsSurface))
                return false;
            IBodyInfo bodies = RouteOrchestrator.LoopUnitBodyInfoForTesting ?? FlightGlobalsBodyInfo.Instance;
            string home = plan.LeadCuts > 0 ? plan.CutStays[0].BodyName : route.Origin.BodyName;
            for (int i = 0; route.Stops != null && i < route.Stops.Count; i++)
            {
                string body = route.Stops[i]?.Endpoint.BodyName;
                if (string.IsNullOrEmpty(home) || string.IsNullOrEmpty(body)
                    || (body != home && bodies.ReferenceBodyName(body) != home))
                    return false;
            }
            return true;
        }

        private static bool TouchesOrbit(Route route)
        {
            if (!route.IsKscOrigin && !route.IsHarvestOrigin && !route.Origin.IsSurface)
                return true;
            for (int i = 0; route.Stops != null && i < route.Stops.Count; i++)
                if (route.Stops[i] != null && !route.Stops[i].Endpoint.IsSurface)
                    return true;
            return false;
        }

        private static RouteBuilder.RouteBuildOutcome BuildScratch(
            RouteAnalysisResult analysis, RecordingTree tree, RouteTrimChoice trim,
            int cadenceMultiplier, RouteAnalysisLogMode logMode, Game.Modes mode)
        {
            double span = RouteAnalysisEngine.ResolveRunSpanSeconds(analysis, tree);
            int n = Route.ClampCadenceMultiplier(cadenceMultiplier);
            double interval = span > 0.0 && !double.IsNaN(span) && !double.IsInfinity(span) ? n * span : 1.0;
            var inputs = new RouteBuilder.RouteCreationInputs { Name = ScratchId, DispatchIntervalSeconds = interval };
            IDisposable quiet = logMode == RouteAnalysisLogMode.Quiet ? ParsekLog.SuppressScope() : null;
            try
            {
                return RouteBuilder.BuildRoute(analysis, tree, inputs, mode,
                    idFactory: () => ScratchId,
                    initialStatus: RouteStatus.Paused,
                    allowIntervalBelowTransit: true,
                    trim: trim);
            }
            finally
            {
                quiet?.Dispose();
            }
        }

        private static RouteTrimPreview Refused(RouteTrimPreview preview, string token, string detail)
        {
            preview.Eligible = false;
            preview.Refusal = token;
            preview.RefusalDetail = detail;
            string sentence = detail != null ? RouteTrimRefusals.Sentence(detail) : RouteTrimRefusals.Sentence(token);
            preview.Sentence = sentence;
            return preview;
        }

        /// <summary>The resolver's name for a stop, or its place when the resolver has no
        /// name for it, as the window's rows name it.</summary>
        internal static string NameOrPlace(Func<RouteEndpoint, string> resolver, RouteEndpoint endpoint)
        {
            string resolved = resolver != null ? resolver(endpoint) : null;
            return string.IsNullOrEmpty(resolved) ? RouteCreationFormatters.FormatEndpointPlace(endpoint) : resolved;
        }

        private static string OriginName(RouteAnalysisResult analysis, RecordingTree tree, Func<RouteEndpoint, string> name)
        {
            if (analysis.IsMidTreeDockedOrigin && analysis.OriginConnectionWindow?.EndpointAtDock != null)
                return name(analysis.OriginConnectionWindow.EndpointAtDock.Value);
            return RouteCreationFormatters.FormatOriginName(
                RouteCreationFormatters.ResolveOriginIdentity(analysis, tree), withLaunchSite: false, unknown: "-");
        }

        private static void FillNoLongerDelivered(
            RouteTrimPreview preview, List<RouteAnalysisStop> defaultStops, List<RouteStop> trimmedStops)
        {
            var before = new Dictionary<string, double>(StringComparer.Ordinal);
            var beforeParts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < defaultStops.Count; i++)
            {
                AddAmounts(before, defaultStops[i].ResourceDeliveryManifest, 1.0);
                AddParts(beforeParts, defaultStops[i].InventoryDeliveryManifest, 1);
            }
            for (int i = 0; i < trimmedStops.Count; i++)
            {
                AddAmounts(before, trimmedStops[i].DeliveryManifest, -1.0);
                AddParts(beforeParts, trimmedStops[i].InventoryDeliveryManifest, -1);
            }
            foreach (KeyValuePair<string, double> kv in before)
                if (kv.Value > DeltaEpsilon)
                    preview.NoLongerDelivered[kv.Key] = kv.Value;
            foreach (KeyValuePair<string, int> kv in beforeParts)
                if (kv.Value > 0)
                    preview.NoLongerDeliveredParts[kv.Key] = kv.Value;
        }

        private static void AddAmounts(Dictionary<string, double> into, Dictionary<string, double> amounts, double sign)
        {
            if (amounts == null)
                return;
            foreach (KeyValuePair<string, double> kv in amounts)
            {
                into.TryGetValue(kv.Key, out double have);
                into[kv.Key] = have + sign * kv.Value;
            }
        }

        private static void AddParts(Dictionary<string, int> into, List<InventoryPayloadItem> items, int sign)
        {
            if (items == null)
                return;
            for (int i = 0; i < items.Count; i++)
            {
                string key = items[i]?.PartName ?? items[i]?.IdentityHash;
                if (string.IsNullOrEmpty(key))
                    continue;
                into.TryGetValue(key, out int have);
                into[key] = have + sign * items[i].Quantity;
            }
        }

        // ---------------------------------------------------------------------
        // Apply
        // ---------------------------------------------------------------------

        /// <summary>
        /// Trims a stored route to <paramref name="choice"/> (null = the Default run): the
        /// production entry. Resolves the source tree, whether the route is dormant and its
        /// source state, then <see cref="Apply(Route, RouteTrimChoice, RouteTrimApplyContext)"/>.
        /// After a trim, drops any cargo escrow the route still held (none between runs).
        /// </summary>
        internal static RouteTrimApplyOutcome Apply(
            Route route, RouteTrimChoice choice, double currentUT, Game.Modes mode,
            Func<RouteEndpoint, string> endpointName = null)
        {
            RouteTrimApplyContext ctx = LiveContext(route, currentUT, mode, endpointName);
            RouteTrimApplyOutcome outcome = Apply(route, choice, ctx);
            if (outcome.Applied)
                RouteStore.DropRouteEscrow(route.Id);
            return outcome;
        }

        /// <summary>
        /// The apply context of a stored route from the live stores: its source tree,
        /// whether it is dormant and its source state. What the production
        /// <see cref="Apply(Route, RouteTrimChoice, double, Game.Modes, Func{RouteEndpoint, string})"/>
        /// and <see cref="LiveApplyGate"/> read.
        /// </summary>
        internal static RouteTrimApplyContext LiveContext(
            Route route, double currentUT, Game.Modes mode, Func<RouteEndpoint, string> endpointName)
        {
            bool dormant = false;
            if (route != null)
            {
                IReadOnlyList<Route> dormantRoutes = RouteStore.DormantRoutes;
                for (int i = 0; dormantRoutes != null && i < dormantRoutes.Count; i++)
                    if (ReferenceEquals(dormantRoutes[i], route)
                        || string.Equals(dormantRoutes[i]?.Id, route.Id, StringComparison.Ordinal))
                        dormant = true;
            }
            return new RouteTrimApplyContext
            {
                Tree = route != null ? RouteTreeGuard.FindCommittedTree(route.BackingMissionTreeId) : null,
                IsDormant = dormant,
                SourceState = route != null ? RouteStore.DescribeSourceState(route, null, null) : null,
                CurrentUT = currentUT,
                Mode = mode,
                EndpointName = endpointName
            };
        }

        /// <summary>
        /// <see cref="ApplyGate"/> for a stored route against the live stores: the standing
        /// reason the Trim... button greys with and the Trim window closes on, or null. The
        /// cheap route-state checks run first; the tree and source lookups only for a route
        /// that passes them.
        /// </summary>
        internal static string LiveApplyGate(Route route)
        {
            string early = ApplyGate(route, null);
            if (early != RouteTrimRefusals.SourceMissing)
                return early;
            return ApplyGate(route, LiveContext(route, 0.0, Game.Modes.SANDBOX, null));
        }

        /// <summary>
        /// The apply core. Refused, with the route untouched, unless the route is Paused
        /// with no Send or Pause armed, no run under way, not dormant, its source tree
        /// present and its sources current, the choice eligible, and (when linked) its
        /// origin and last stop unchanged. Otherwise the scratch route is built completely
        /// first, then its Definition fields are copied, the Identity and Runtime fields are
        /// kept, the caches are reset, endpoint adoptions are kept for endpoints that remain
        /// and dropped for those that leave, the last hold is cleared (it names the old
        /// definition), and one Trimmed event is written.
        /// </summary>
        internal static RouteTrimApplyOutcome Apply(Route route, RouteTrimChoice choice, RouteTrimApplyContext ctx)
        {
            ctx = ctx ?? new RouteTrimApplyContext();
            string gate = ApplyGate(route, ctx);
            if (gate != null)
                return RefuseApply(route, choice, gate, null, null);

            RouteTrimChoice before = CurrentChoice(route);
            RouteTrimPreview preview = Preview(ctx.Tree, choice, route.CadenceMultiplier,
                ctx.EndpointName, RouteAnalysisLogMode.Diagnostic, ctx.Mode, storedWhole: before == null);
            if (!preview.Eligible)
                return RefuseApply(route, choice, preview.Refusal, preview.RefusalDetail, preview);

            Route scratch = preview.Scratch;
            if (!string.IsNullOrEmpty(route.LinkedRouteId) && MovesLinkEnds(route, scratch))
                return RefuseApply(route, choice, RouteTrimRefusals.BreaksLink, null, preview);

            double oldSpanStart = route.DispatchWindowEpochUT;
            double oldSpanEnd = route.RecordedDockUT;
            int oldStops = route.Stops != null ? route.Stops.Count : 0;

            // Runs a restart dropped cannot go on over other stops: they count as skipped, so that no run gets their ids.
            route.SkippedCycles += route.DroppedRunIds?.Count ?? 0;
            int cargoSettingsKept = CarryOverCargoSettings(route, scratch);
            CopyDefinition(scratch, route);
            ResetCaches(route);
            RouteStaySwitch.SwitchIdle(route, ctx.CurrentUT, "trim");
            FilterAdoptions(route, out int kept, out int dropped);
            // The last hold names the old definition's endpoints and cargo; the next tick
            // records the new definition's own hold, if any.
            string holdCleared = route.LastHoldKind != RouteDispatchEvaluator.EligibilityFailureKind.None
                ? route.LastHoldKind + ":" + (route.LastHoldDetail ?? "<none>")
                : "none";
            route.ClearHold("trim-applied");

            ParsekLog.Info(Tag, $"Trim applied: route={RouteIds.Short(route.Id)} " +
                $"old=[{RouteTrimChoice.Describe(before)}] new=[{RouteTrimChoice.Describe(CurrentChoice(route))}] " +
                $"oldSpan={oldSpanStart.ToString("R", IC)}..{oldSpanEnd.ToString("R", IC)} " +
                $"newSpan={route.DispatchWindowEpochUT.ToString("R", IC)}..{route.RecordedDockUT.ToString("R", IC)} " +
                $"transit={route.RunSeconds.ToString("R", IC)} interval={route.DispatchInterval.ToString("R", IC)} " +
                $"cadence={route.CadenceMultiplier.ToString(IC)} stops={oldStops.ToString(IC)}->{route.Stops.Count.ToString(IC)} " +
                $"adoptionsKept={kept.ToString(IC)} adoptionsDropped={dropped.ToString(IC)} " +
                $"holdCleared={holdCleared} status={route.Status} " +
                $"cargoSettingsKept={cargoSettingsKept.ToString(IC)}");

            EmitTrimmedEvent(route, preview, ctx);
            return new RouteTrimApplyOutcome
            {
                Applied = true,
                Preview = preview,
                AdoptionsKept = kept,
                AdoptionsDropped = dropped
            };
        }

        /// <summary>The first standing reason <paramref name="route"/> cannot be trimmed
        /// now, or null. The Trim button greys with it (Step D). Pure over the context.</summary>
        internal static string ApplyGate(Route route, RouteTrimApplyContext ctx)
        {
            if (route == null)
                return RouteTrimRefusals.RouteMissing;
            if (route.Status != RouteStatus.Paused || route.SendOnceArmed || route.PauseAfterCurrentCycle)
                return RouteTrimRefusals.RouteNotPaused;
            if (RouteOrchestrator.IsRunUnderWay(route))
                return RouteTrimRefusals.RunInFlight;
            if (ctx != null && ctx.IsDormant)
                return RouteTrimRefusals.RouteDormant;
            if (ctx == null || ctx.Tree == null
                || !string.Equals(ctx.SourceState, RouteStore.SourceStateNone, StringComparison.Ordinal))
                return RouteTrimRefusals.SourceMissing;
            return null;
        }

        private static RouteTrimApplyOutcome RefuseApply(
            Route route, RouteTrimChoice choice, string token, string detail, RouteTrimPreview preview)
        {
            ParsekLog.Info(Tag, $"Trim refused: route={RouteIds.Short(route?.Id)} reason={token} " +
                $"detail={detail ?? "<none>"} {RouteTrimChoice.Describe(choice)} " +
                $"status={(route != null ? route.Status.ToString() : "<null>")}");
            return new RouteTrimApplyOutcome
            {
                Refusal = token,
                RefusalDetail = detail,
                Sentence = detail != null ? RouteTrimRefusals.Sentence(detail) : RouteTrimRefusals.Sentence(token),
                Preview = preview
            };
        }

        /// <summary>
        /// True when the trim would move a linked route's origin or its last stop. A
        /// round-trip pair alternates between the two ends, so the player unlinks first.
        /// </summary>
        internal static bool MovesLinkEnds(Route current, Route trimmed)
        {
            if (current.IsKscOrigin != trimmed.IsKscOrigin || current.IsHarvestOrigin != trimmed.IsHarvestOrigin)
                return true;
            if (!current.IsKscOrigin && !current.IsHarvestOrigin
                && !RouteAnalysisEngine.IsSameEndpointVessel(current.Origin, trimmed.Origin))
                return true;
            RouteStop a = current.Stops != null && current.Stops.Count > 0 ? current.Stops[current.Stops.Count - 1] : null;
            RouteStop b = trimmed.Stops != null && trimmed.Stops.Count > 0 ? trimmed.Stops[trimmed.Stops.Count - 1] : null;
            if (a == null || b == null)
                return a != b;
            return !RouteAnalysisEngine.IsSameEndpointVessel(a.Endpoint, b.Endpoint);
        }

        /// <summary>Copies every Definition field of <paramref name="from"/> onto
        /// <paramref name="to"/> (the classification gate test checks this list).</summary>
        private static void CopyDefinition(Route from, Route to)
        {
            to.RecordingIds = from.RecordingIds;
            to.SourceRefs = from.SourceRefs;
            to.Origin = from.Origin;
            to.Stops = from.Stops;
            to.IsKscOrigin = from.IsKscOrigin;
            to.OriginSiteName = from.OriginSiteName;
            to.IsHarvestOrigin = from.IsHarvestOrigin;
            to.HarvestCaps = from.HarvestCaps;
            to.CostManifest = from.CostManifest;
            to.InventoryCostManifest = from.InventoryCostManifest;
            to.TransitDuration = from.TransitDuration;
            to.RunLengthSeconds = from.RunLengthSeconds;
            to.DispatchInterval = from.DispatchInterval;
            to.DispatchWindowEpochUT = from.DispatchWindowEpochUT;
            to.DispatchWindowPeriod = from.DispatchWindowPeriod;
            to.NextDispatchUT = from.NextDispatchUT;
            to.CurrentCycleStartUT = from.CurrentCycleStartUT;
            to.NextEligibilityCheckUT = from.NextEligibilityCheckUT;
            to.CurrentSegmentIndex = from.CurrentSegmentIndex;
            to.PendingDeliveryUT = from.PendingDeliveryUT;
            to.PendingStopIndex = from.PendingStopIndex;
            to.FlyingRunId = from.FlyingRunId;
            to.BackingMissionTreeId = from.BackingMissionTreeId;
            to.ExcludedIntervalKeys = from.ExcludedIntervalKeys;
            to.RecordedDockUT = from.RecordedDockUT;
            to.LastUsedUndockUT = from.LastUsedUndockUT;
            to.RecordedOriginUndockUT = from.RecordedOriginUndockUT;
            to.SpanStartFloorUT = from.SpanStartFloorUT;
            to.StartKind = from.StartKind;
            to.StartWindowId = from.StartWindowId;
            to.EndWindowId = from.EndWindowId;
            to.DockMemberRecordingId = from.DockMemberRecordingId;
            to.LoopAnchorUT = from.LoopAnchorUT;
            to.LastObservedLoopCycleIndex = from.LastObservedLoopCycleIndex;
            to.WindowAnchorCycleIndex = from.WindowAnchorCycleIndex;
            to.ReaimWindowBasisEngaged = from.ReaimWindowBasisEngaged;
            to.CursorSeedPending = from.CursorSeedPending;
            to.CursorSeedFromUT = from.CursorSeedFromUT;
            to.CopyLaunchChecksFrom(from);
            to.BackingCadenceSeconds = from.BackingCadenceSeconds;
            to.BackingPhaseAnchorUT = from.BackingPhaseAnchorUT;
            to.BackingLaunches = from.BackingLaunches;
            to.CountedLaunch = from.CountedLaunch;
            to.CountedLaunchUT = from.CountedLaunchUT;
            to.CountedDock = from.CountedDock;
            to.CountedUntilUT = from.CountedUntilUT;
            to.TrueWindowsFromUT = from.TrueWindowsFromUT;
            to.LoopRules107FromUT = from.LoopRules107FromUT;
            to.ShipsFromUT = from.ShipsFromUT;
            to.OpenRuns = from.OpenRuns;
            to.DroppedRunIds = from.DroppedRunIds;
            to.RunsTodaysTiming = from.RunsTodaysTiming;
            to.CopyLadderBaseFrom(from);
        }

        /// <summary>Resets the route's own derived caches (the auto-exclude set, the
        /// middle-stop render trim, the docked stay cuts and the loop unit with its keys) so the next read
        /// rebuilds them from the new definition.</summary>
        private static void ResetCaches(Route route)
        {
            route.AutoExcludedNewIntervalKeys = null;
            route.AutoExcludeTopologySignature = null;
            route.IntermediateStopRenderCache = null;
            route.IntermediateStopRenderSignature = null;
            RouteBackingMission.ClearStayCutPlan(route);
            route.StaySwitch = null;
            route.CachedLoopUnit = null;
            route.LoopUnitBuilderSignature = null;
            route.LoopUnitTopologySignature = null;
            route.LoopUnitStationReadingsEpoch = 0;
            route.LoopUnitInputsInPlace = null;
            route.BaseReadings = null;
            route.PendingCirclingFuel = null;
            route.PendingRoomClaims = null;
            route.JudgesLaunch = false;
        }

        /// <summary>Keeps the adopted part sets of endpoints the trimmed route still has
        /// (its vessel origin, any stop) and drops the rest.</summary>
        private static void FilterAdoptions(Route route, out int kept, out int dropped)
        {
            kept = 0;
            dropped = 0;
            List<RouteEndpointAdoptedParts> entries = route.AdoptedEndpointParts;
            if (entries == null || entries.Count == 0)
                return;
            var remaining = new List<RouteEndpointAdoptedParts>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                if (EndpointRemains(route, entries[i]))
                {
                    remaining.Add(entries[i]);
                    kept++;
                }
                else
                {
                    dropped++;
                }
            }
            route.AdoptedEndpointParts = remaining.Count > 0 ? remaining : null;
        }

        private static bool EndpointRemains(Route route, RouteEndpointAdoptedParts entry)
        {
            if (!route.IsKscOrigin && !route.IsHarvestOrigin
                && RouteEndpointPartAdoption.BindingMatches(entry, route.Origin))
                return true;
            for (int i = 0; route.Stops != null && i < route.Stops.Count; i++)
                if (route.Stops[i] != null && RouteEndpointPartAdoption.BindingMatches(entry, route.Stops[i].Endpoint))
                    return true;
            return false;
        }

        private static void EmitTrimmedEvent(Route route, RouteTrimPreview preview, RouteTrimApplyContext ctx)
        {
            if (ctx.CurrentUT <= 0.0)
            {
                ParsekLog.Warn(Tag, $"Trim applied: route={RouteIds.Short(route.Id)} Trimmed event SKIPPED - " +
                    "live UT unresolved (the row would carry a bogus timeline position)");
                return;
            }
            var e = new RouteEvent
            {
                Type = RouteEventType.RouteTrimmed,
                UT = ctx.CurrentUT,
                RouteId = route.Id,
                RouteStopIndex = -1,
                RouteEndpointReason = RouteTrimChoice.Describe(CurrentChoice(route)),
                RouteTrimFrom = preview.OriginName,
                RouteTrimTo = preview.DestinationName
            };
            if (ctx.EventEmitter != null)
                ctx.EventEmitter(e);
            else
                RouteEventLog.Add(e);
        }

        /// <summary>
        /// Gives the stops of <paramref name="to"/>, a trimmed copy of <paramref name="from"/> with
        /// new stops, the settings of the stop each one was: the one with the same recorded dock,
        /// else the first unused one at the same vessel. Returns how many stops got settings.
        /// </summary>
        internal static int CarryOverCargoSettings(Route from, Route to)
        {
            if (from?.Stops == null || to?.Stops == null)
                return 0;
            var used = new HashSet<RouteStop>();
            var matched = new RouteStop[to.Stops.Count];
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < to.Stops.Count; i++)
                {
                    RouteStop stop = to.Stops[i];
                    if (stop == null || matched[i] != null)
                        continue;
                    matched[i] = from.Stops.Find(old => old != null && !used.Contains(old)
                        && (pass == 0
                            ? DockUT(to, stop) >= 0.0
                                && Math.Abs(DockUT(from, old) - DockUT(to, stop)) < DockMatchSeconds
                            : RouteAnalysisEngine.IsSameEndpointVessel(old.Endpoint, stop.Endpoint)));
                    if (matched[i] != null)
                        used.Add(matched[i]);
                }
            }
            int carried = 0;
            for (int i = 0; i < matched.Length; i++)
            {
                if (matched[i]?.CargoSettings == null)
                    continue;
                to.Stops[i].CargoSettings = matched[i].CargoSettings;
                carried++;
            }
            return carried;
        }

        private const double DockMatchSeconds = 1e-3;

        // A one-stop route keeps its dock on the route, not on the stop.
        private static double DockUT(Route route, RouteStop stop) =>
            stop.RecordedDockUT >= 0.0 ? stop.RecordedDockUT : route.RecordedDockUT;
    }
}
