namespace Parsek.Logistics
{
    /// <summary>
    /// Pure cadence-stepper math for the Logistics window's dispatch-cadence
    /// control (plan Phase 6 task 3). Extracted so the stepper logic
    /// (clamp + recompute <c>DispatchInterval = N * span</c>) is unit-testable
    /// without spinning up IMGUI. The window's detail stepper calls
    /// <see cref="StepMultiplier"/> for the new <c>N</c> and
    /// <see cref="ApplyMultiplier"/> to recompute the route's interval, then
    /// persists through the existing deferred-mutation pattern. M1 adds
    /// <see cref="ParseAndSnapInterval"/> so the details' Runs every field can
    /// snap a typed target time to the nearest whole run-multiple.
    /// </summary>
    internal static class RouteCadence
    {
        /// <summary>
        /// Parses a player-typed target dispatch interval and snaps it UP to the
        /// nearest whole multiple of <paramref name="span"/> (the route's natural run
        /// duration, <see cref="Route.RunSeconds"/>). The text is read by
        /// <see cref="TryParseDurationText"/>: the window's own game-time form
        /// ("4m 42s", "1y 3d 2h"), or one number with an optional trailing unit
        /// (<c>s</c>, <c>m</c>/<c>min</c>, <c>h</c>, <c>d</c>, <c>y</c>; a day and a year
        /// follow the game's calendar, <see cref="ParsekTimeFormat.SecsPerDay"/>:
        /// 21600 s on the Kerbin calendar, 86400 s on the Earth calendar, a mod's own
        /// day under a calendar mod); a plain
        /// number is read as seconds. So "4m 42s", "30m", "2 h",
        /// "1d", "90s", and "1800" are all accepted:
        /// <c>N = ceil(target / span)</c>, floored at 1 via
        /// <see cref="Route.ClampCadenceMultiplier"/>. CEIL (not round) is the
        /// contract: a typed time always snaps up to the next full run-multiple
        /// so the route is never asked to dispatch faster than the run allows
        /// (the <c>DispatchInterval &gt;= span</c> invariant). The caller feeds the
        /// resulting <paramref name="multiplier"/> into
        /// <see cref="ApplyMultiplier"/>, which recomputes the interval and
        /// rebases the loop clock.
        ///
        /// Returns <c>false</c> (and sets <paramref name="multiplier"/> to 0) on a
        /// rejected parse so the caller never calls <see cref="ApplyMultiplier"/>
        /// with a bogus value: <see cref="ApplyMultiplier"/> would silently clamp 0
        /// up to 1 and wrongly reset an already-raised cadence. Rejects when:
        /// the text is null / empty / whitespace, is not a duration
        /// <see cref="TryParseDurationText"/> reads, totals NaN / Infinity / a non-positive
        /// value, or when <paramref name="span"/> itself is non-positive /
        /// non-finite (cannot snap). InvariantCulture is mandatory so comma-locale
        /// systems do not misparse the typed seconds.
        /// </summary>
        /// <param name="text">The raw text typed into the Runs every field.</param>
        /// <param name="span">The route's natural run duration in seconds
        /// (<see cref="Route.RunSeconds"/>).</param>
        /// <param name="multiplier">The snapped cadence multiplier on success; 0 on
        /// reject.</param>
        /// <returns><c>true</c> when the parse succeeded and a valid multiplier was
        /// produced; <c>false</c> on any reject.</returns>
        internal static bool ParseAndSnapInterval(string text, double span, out int multiplier)
        {
            multiplier = 0;

            if (string.IsNullOrEmpty(text) || string.IsNullOrWhiteSpace(text))
            {
                ParsekLog.Verbose("Route",
                    "RouteCadence.ParseAndSnapInterval text=<empty> -> reject (null/blank)");
                return false;
            }

            if (double.IsNaN(span) || double.IsInfinity(span) || span <= 0.0)
            {
                ParsekLog.Verbose("Route",
                    $"RouteCadence.ParseAndSnapInterval text='{text.Trim()}' span={FormatR(span)} " +
                    "-> reject (non-positive/non-finite span)");
                return false;
            }

            // Accept the window's displayed game-time form ("4m 42s", "1y 3d 2h") and a
            // single number with an optional trailing unit ("30m", "2 h", "1d", "90s", "14.0m",
            // or a plain number = seconds). "d" and "y" follow the player's calendar
            // (ParsekTimeFormat: 6 h days / 426 d years on Kerbin, 24 h / 365 d on Earth, or
            // a calendar mod's own); the result is seconds, so the route stores no unit.
            double target;
            if (!TryParseDurationText(text, out target))
            {
                ParsekLog.Verbose("Route",
                    $"RouteCadence.ParseAndSnapInterval text='{text.Trim()}' span={FormatR(span)} " +
                    "-> reject (unparseable/non-positive/non-finite target)");
                return false;
            }

            // Past int range the cast wraps, and the floor clamp would turn "very rarely" into 1x.
            double runs = System.Math.Ceiling(target / span);
            if (runs > int.MaxValue)
            {
                ParsekLog.Verbose("Route",
                    $"RouteCadence.ParseAndSnapInterval text='{text.Trim()}' target={FormatR(target)} " +
                    $"span={FormatR(span)} -> reject (too many runs)");
                return false;
            }

            int n = Route.ClampCadenceMultiplier((int)runs);
            multiplier = n;
            ParsekLog.Verbose("Route",
                $"RouteCadence.ParseAndSnapInterval text='{text.Trim()}' target={FormatR(target)} " +
                $"span={FormatR(span)} -> N={n.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
            return true;
        }

        /// <summary>
        /// Reads a typed duration into seconds: either a single number with an optional
        /// trailing unit (<c>s</c>, <c>m</c>/<c>min</c>, <c>h</c>, <c>d</c>, <c>y</c>; a plain
        /// number is seconds), or several space-separated parts that each carry a unit, the
        /// house game-time form <see cref="ParsekTimeFormat.FormatDurationFull"/> writes
        /// ("1y 3d 2h 4m 5s"). A day and a year follow the player's calendar. False on
        /// anything else, or when the total is not a positive finite number. Pure.
        /// </summary>
        internal static bool TryParseDurationText(string text, out double seconds)
        {
            seconds = 0.0;
            if (string.IsNullOrWhiteSpace(text))
                return false;
            string[] words = text.Trim().Split(
                new[] { ' ', '\t' }, System.StringSplitOptions.RemoveEmptyEntries);
            // A number and its unit may be split by a space ("2 h", "1d 20 min"): a bare
            // unit joins the unitless number before it.
            var parts = new System.Collections.Generic.List<string>(words.Length);
            for (int i = 0; i < words.Length; i++)
            {
                if (parts.Count > 0 && UnitFactor(words[i].ToLowerInvariant()) > 0.0
                    && !EndsWithUnit(parts[parts.Count - 1]))
                    parts[parts.Count - 1] += words[i];
                else
                    parts.Add(words[i]);
            }
            string[] tokens = parts.ToArray();

            double total = 0.0;
            for (int i = 0; i < tokens.Length; i++)
            {
                string raw = tokens[i];
                string lower = raw.ToLowerInvariant();
                double factor = 1.0;
                int unitLength = 0;
                if (lower.EndsWith("min")) { factor = UnitFactor("min"); unitLength = 3; }
                else if (lower.Length > 0 && UnitFactor(lower.Substring(lower.Length - 1)) > 0.0)
                {
                    factor = UnitFactor(lower.Substring(lower.Length - 1));
                    unitLength = 1;
                }
                // Only a lone number may leave its unit out (it reads as seconds).
                if (unitLength == 0 && tokens.Length > 1)
                    return false;
                double number;
                if (!double.TryParse(
                        raw.Substring(0, raw.Length - unitLength),
                        System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out number)
                    || double.IsNaN(number) || double.IsInfinity(number) || number < 0.0)
                    return false;
                total += number * factor;
            }
            if (double.IsNaN(total) || double.IsInfinity(total) || total <= 0.0)
                return false;
            seconds = total;
            return true;
        }

        private static bool EndsWithUnit(string token)
        {
            string lower = token.ToLowerInvariant();
            return lower.EndsWith("min")
                || (lower.Length > 0 && UnitFactor(lower.Substring(lower.Length - 1)) > 0.0);
        }

        private static double UnitFactor(string unit)
        {
            switch (unit)
            {
                case "s": return 1.0;
                case "m": return ParsekTimeFormat.SecsPerMinute;
                case "min": return ParsekTimeFormat.SecsPerMinute;
                case "h": return ParsekTimeFormat.SecsPerHour;
                case "d": return ParsekTimeFormat.SecsPerDay;
                case "y": return ParsekTimeFormat.SecsPerYear;
                default: return 0.0;
            }
        }

        /// <summary>
        /// Steps a cadence multiplier by <paramref name="delta"/> (+1 / -1 from
        /// the stepper buttons), clamped to the floor (<c>&gt;= 1</c>). The floor
        /// is the minimum loop time: the route cannot dispatch faster than the run
        /// allows, so a <c>-</c> click at <c>N == 1</c> is a no-op.
        /// </summary>
        internal static int StepMultiplier(int currentN, int delta)
        {
            return Route.ClampCadenceMultiplier(currentN + delta);
        }

        /// <summary>
        /// The derived dispatch interval for a v0 same-body route:
        /// <c>N * RunSeconds</c> (the run). <paramref name="multiplier"/> is
        /// clamped to the floor first. Returns <paramref name="transitDuration"/>
        /// (the <c>N == 1</c> floor) when the span is non-positive / non-finite so
        /// the caller never derives a zero / NaN interval.
        /// </summary>
        internal static double DeriveDispatchInterval(int multiplier, double transitDuration)
        {
            int n = Route.ClampCadenceMultiplier(multiplier);
            if (double.IsNaN(transitDuration) || double.IsInfinity(transitDuration) || transitDuration <= 0.0)
                return transitDuration;
            return n * transitDuration;
        }

        /// <summary>
        /// Production entry: applies a new cadence multiplier, resolving the
        /// live UT defensively (mirrors <c>RouteOrchestrator.TryPause</c>) so
        /// the M5 windowed-basis rebase can compute the current dock cycle. A
        /// throw / pre-flight UT falls back to the flat -1 rebase inside the
        /// UT-injected overload (safe: production in-flight never throws here,
        /// and a windowed route cannot be cadence-edited outside a live scene).
        /// </summary>
        internal static bool ApplyMultiplier(Route route, int newMultiplier)
        {
            double ut = -1.0;
            try
            {
                ut = Planetarium.GetUniversalTime();
            }
            catch (System.Exception ex)
            {
                ParsekLog.Verbose("Route",
                    $"RouteCadence.ApplyMultiplier: live UT resolution threw {ex.GetType().Name}: " +
                    $"{ex.Message}; applying with the flat rebase");
            }
            return ApplyMultiplier(route, newMultiplier, ut);
        }

        /// <summary>
        /// Applies a new cadence multiplier to <paramref name="route"/>: clamps
        /// <c>N &gt;= 1</c>, sets <see cref="Route.CadenceMultiplier"/>, and
        /// recomputes <see cref="Route.DispatchInterval"/> = <c>N * RunSeconds</c>
        /// so the two stay in lock-step (Phase 4's loop clock reads
        /// <see cref="Route.DispatchInterval"/> unchanged). No-op (logs + returns
        /// false) when <paramref name="route"/> is null or the new value equals the
        /// current one. Info-logs the change so cadence edits are greppable.
        ///
        /// <para><b>M5 (D3 / review C4) windowed-basis rebase.</b> Under the
        /// <c>ReaimWindows</c> basis the historical reset-to--1 would make the
        /// already-delivered CURRENT window owed again under a FRESH
        /// <c>cycle-{C+S}</c> id the ELS <c>(RouteId, cycleId, stopIndex)</c>
        /// backstop cannot suppress - a duplicate delivery for a window whose
        /// ghost does not re-fly, with the next real window a synodic period
        /// away. So for a windowed route this re-baselines
        /// <see cref="Route.LastObservedLoopCycleIndex"/> to the CURRENT dock
        /// cycle index instead (per-stop cursors snapped against each stop's own
        /// dock phase), while the modulo anchor still resets to -1 at all rebase
        /// sites - the first crossing after the rebase re-anchors and delivers.
        /// A re-aim build discards the interval, so the units before and after
        /// index windows identically and the pre-mutation basis probe is safe.</para>
        ///
        /// <para><b>A flat clock and a zero-drift list</b> count launches the interval spaces, so
        /// they start over at the launch of the run under way (<see cref="RouteIntervalSwitch"/>):
        /// its ship flies on and no dock is paid twice. While that cannot be done the route keeps
        /// its interval beside the new N and the tick asks again.</para>
        ///
        /// <para><b>A paused route with no run to finish</b> takes the interval at once, whatever
        /// timing it was on: Activate and Send start its clock over. So does a call with no live
        /// time, which resets the cursors to -1 and asks for a seed.</para>
        ///
        /// <para><b>A station ladder is not rebased.</b> Its cursors count the launches of its
        /// chain, which the interval only spaces, so they and the chain base stay: a run under way
        /// keeps its launch and nothing delivered is owed again. The announced launch was spaced by
        /// the old interval and is forgotten once the chain has a base, and the next build searches
        /// for it from its own clock (<c>MissionRelaunchSchedule.LadderEarliest</c>). Starting the
        /// chain over from the kept loop anchor would put launches in the past.</para>
        ///
        /// <para><b>A paused route is looked at again at once</b>, not at the next tick: its row reads
        /// the launches of the last look, so it would name the old time between two runs until
        /// then.</para>
        /// </summary>
        internal static bool ApplyMultiplier(Route route, int newMultiplier, double currentUT)
        {
            if (!ChangeMultiplier(route, newMultiplier, currentUT))
                return false;
            if (route.Status == RouteStatus.Paused && currentUT > 0.0)
                RouteStaySwitch.SwitchIdle(route, currentUT, "cadence");
            return true;
        }

        private static bool ChangeMultiplier(Route route, int newMultiplier, double currentUT)
        {
            if (route == null)
            {
                ParsekLog.Verbose("Route", "RouteCadence.ApplyMultiplier: null route, ignored");
                return false;
            }

            int clamped = Route.ClampCadenceMultiplier(newMultiplier);
            if (clamped == route.CadenceMultiplier)
            {
                ParsekLog.Verbose("Route",
                    $"RouteCadence.ApplyMultiplier: route {ShortId(route.Id)} N unchanged={clamped} — no-op");
                return false;
            }
            // The next tick looks at a paused route again where `ApplyMultiplier` could not (a run still on its way).
            if (route.StaySwitch != null)
                route.StaySwitch.IdleChecked = false;

            // M5 (review C4): probe the window basis + loop state BEFORE mutating
            // the interval (the resolved unit is signature-cached and cheap; for
            // a ReaimWindows unit DispatchInterval is dead input, so the
            // pre-mutation unit indexes windows identically to the post-mutation
            // one). Only a resolvable ReaimWindows clock takes the windowed
            // rebase; an idle route and a call without a live UT take the -1 reset below.
            bool windowedRebase = false;
            bool handingOver = false;
            bool idle = route.Status == RouteStatus.Paused && !RouteOrchestrator.IsRunUnderWay(route);
            double windowedUT = 0.0;
            // Before the first launch of a started route no window has passed, so all of them are owed from here on.
            double owedFromUT = double.NaN;
            GhostPlaybackLogic.LoopUnit windowedUnit = default(GhostPlaybackLogic.LoopUnit);
            if (currentUT > 0.0 && route.IsLoopRoute)
            {
                GhostPlaybackLogic.LoopUnit? unitOpt =
                    RouteOrchestrator.ResolveLoopUnit(route, currentUT);
                MissionRelaunchSchedule ladder = unitOpt?.Launches?.StationLadder;
                bool windows = unitOpt.HasValue
                    && RouteLoopClock.DeriveWindowBasis(unitOpt.Value) == RouteWindowBasis.ReaimWindows;
                if (!idle && !windows && unitOpt?.EarlierRun != null)
                {
                    // The cursors still count the clock the run under way was started on, whose interval stays
                    // as it is until RouteOrchestrator.SettleHandOver; the chain has no launch of its own yet.
                    ParsekLog.Info("Route",
                        $"RouteCadence: route {ShortId(route.Id)} cadence {route.CadenceMultiplier}x->{clamped}x " +
                        $"from the timing hand-over on, interval {FormatR(route.DispatchInterval)} kept until " +
                        $"ut={FormatR(unitOpt.Value.EarlierRun.UntilUT)}");
                    route.CadenceMultiplier = clamped;
                    return true;
                }
                if (ladder != null && unitOpt.Value.EarlierRun == null)
                {
                    int laddersOldN = route.CadenceMultiplier;
                    route.CadenceMultiplier = clamped;
                    MoveLadderInterval(route, ladder, currentUT, laddersOldN);
                    return true;
                }
                if (!windows && !idle)
                {
                    ParsekLog.Info("Route",
                        $"RouteCadence: route {ShortId(route.Id)} cadence {route.CadenceMultiplier}x->{clamped}x " +
                        $"at ut={FormatR(currentUT)}, interval {FormatR(route.DispatchInterval)}");
                    route.CadenceMultiplier = clamped;
                    RouteIntervalSwitch.TryMove(route, currentUT);
                    return true;
                }
                if (windows)
                {
                    windowedUnit = RouteOrchestrator.CursorClock(unitOpt.Value, currentUT, out double clockUT);
                    windowedRebase = RouteLoopClock.TryGetRouteLoopState(
                        windowedUnit, clockUT, out _, out _, out _);
                    windowedUT = clockUT;
                    handingOver = windowedRebase && !idle && unitOpt.Value.EarlierRun != null;
                    if (!windowedRebase && !idle)
                        owedFromUT = currentUT;
                }
            }

            int oldN = route.CadenceMultiplier;
            double oldInterval = route.DispatchInterval;
            route.CadenceMultiplier = clamped;
            // The run under way at a timing hand-over keeps the interval it was started with: that can be its
            // clock (a flight from a moon). RouteOrchestrator.SettleHandOver sets the new one.
            if (!handingOver)
                route.DispatchInterval = DeriveDispatchInterval(clamped, route.RunSeconds);

            long prevObserved = route.LastObservedLoopCycleIndex;
            if (windowedRebase)
            {
                // M5 (D3 / review C4): re-baseline to the CURRENT dock cycle
                // index - the already-delivered window stays consumed, the next
                // window still fires (and re-anchors via D3 adoption).
                long dockCycle = RouteLoopClock.DockCycleIndexAt(windowedUnit, route.RecordedDockUT, windowedUT);
                // Between two docks of a run that was not flown (every Nth window) all its stops are done: a
                // later one still owed would start a run there, with nothing aboard.
                long doneCycle = -1L;
                if (route.Stops != null && route.Stops.Count > 1 && !RouteOrchestrator.IsLoopCycleUnderWay(route))
                    doneCycle = RouteOrchestrator.NewestPassedCycleDockIndex(route, windowedUnit, windowedUT, out _);
                dockCycle = System.Math.Max(dockCycle, doneCycle);
                int stopsSnapped = 0;
                // The runs under way keep their numbers, and the stops they have ahead.
                RouteOrchestrator.RunShift runs = RouteOrchestrator.RunsBeforeShift(route);
                route.LastObservedLoopCycleIndex = dockCycle;
                for (int i = 0; route.Stops != null && i < route.Stops.Count; i++)
                {
                    RouteStop s = route.Stops[i];
                    if (s == null) continue;
                    double stopDockUT = s.RecordedDockUT >= 0.0
                        ? s.RecordedDockUT : route.RecordedDockUT;
                    s.LastFiredCycleIndex = System.Math.Max(
                        RouteLoopClock.DockCycleIndexAt(windowedUnit, stopDockUT, windowedUT), doneCycle);
                    stopsSnapped++;
                }
                RouteOrchestrator.KeepRuns(route, runs);
                long prevAnchor = route.WindowAnchorCycleIndex;
                route.WindowAnchorCycleIndex = -1;
                // The snapped cursors count the windowed unit's clock, never a ladder chain.
                route.ClearLadderBase();
                // The snapped cursors count the unit's current clock (W1 landings PR M).
                if (!handingOver)
                    RouteOrchestrator.StampCursorClock(route, windowedUnit);
                // Warp catch-up (plan-route-warp-catch-up.md 4.2, kind 2): the anchor is
                // kept and the cursors re-baselined, so the time before owes no backlog.
                RouteOrchestrator.MarkCursorSeedPending(route, "cadence-change-windowed", currentUT);

                ParsekLog.Info("Route",
                    $"RouteCadence: route {ShortId(route.Id)} cadence {oldN}x->{clamped}x " +
                    $"interval {FormatR(oldInterval)}->{FormatR(route.DispatchInterval)} " +
                    $"span={FormatR(route.RunSeconds)} WINDOWED rebase (ReaimWindows): " +
                    $"lastObservedLoopCycleIndex {prevObserved.ToString(System.Globalization.CultureInfo.InvariantCulture)}->" +
                    $"{route.LastObservedLoopCycleIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)} " +
                    $"(current dock cycle; no duplicate delivery of the delivered window) " +
                    $"anchor {prevAnchor.ToString(System.Globalization.CultureInfo.InvariantCulture)}->-1 " +
                    $"stopsSnapped={stopsSnapped.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
                return true;
            }

            // The cursors count launches the interval spaces, and no unit says which: they start over
            // (Activate and Send restart an idle route's clock; the seed below serves the rest).
            RouteOrchestrator.DropOpenRuns(route);
            route.LastObservedLoopCycleIndex = -1;
            // The reset cursors count no clock (W1 landings PR M).
            route.ClearBackingClock();
            route.ClearLadderBase();

            RouteOrchestrator.ResetStopFireState(route);

            // M5 (D3): the modulo anchor resets alongside the cursor at every
            // rebase site (a no-op for the flat routes that dominate this path).
            route.WindowAnchorCycleIndex = -1;

            // Warp catch-up (plan-route-warp-catch-up.md 4.2, kind 2): the loop anchor is
            // kept, so a cursor of -1 would read every cycle since it as owed. The seed asks
            // for the newest crossing only (the -1 reset's first-observation result).
            if (route.IsLoopRoute)
                RouteOrchestrator.MarkCursorSeedPending(route, "cadence-change", owedFromUT);

            ParsekLog.Info("Route",
                $"RouteCadence: route {ShortId(route.Id)} cadence {oldN}x->{clamped}x " +
                $"interval {FormatR(oldInterval)}->{FormatR(route.DispatchInterval)} " +
                $"span={FormatR(route.RunSeconds)} " +
                $"lastObservedLoopCycleIndex {prevObserved.ToString(System.Globalization.CultureInfo.InvariantCulture)}->-1 (rebase)");
            return true;
        }

        // The chain is recorded first, so a launch since the last tick is in the base.
        internal static void MoveLadderInterval(
            Route route, MissionRelaunchSchedule ladder, double currentUT, int oldN = 0)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            RouteOrchestrator.RecordLadderBase(route, ladder, currentUT);
            int multiplier = route.CadenceMultiplier;
            if (oldN <= 0)
                oldN = multiplier;
            double oldInterval = route.DispatchInterval;
            route.DispatchInterval = DeriveDispatchInterval(multiplier, route.RunSeconds);
            string announced = RouteLadderChain.Format(
                route.LadderNextCycle, route.LadderNextRung, route.LadderNextLaps, route.LadderNextUT);
            if (route.HasLadderBase)
                route.ClearLadderNext();
            ParsekLog.Info("Route",
                $"RouteCadence: route {ShortId(route.Id)} cadence {oldN.ToString(ic)}x->{multiplier.ToString(ic)}x " +
                $"interval {FormatR(oldInterval)}->{FormatR(route.DispatchInterval)} " +
                $"span={FormatR(route.RunSeconds)} station ladder kept at ut={FormatR(currentUT)}: base " +
                $"{RouteLadderChain.Format(route.LadderBaseCycle, route.LadderBaseRung, route.LadderBaseLaps, route.LadderBaseUT)} " +
                $"lastObservedLoopCycleIndex={route.LastObservedLoopCycleIndex.ToString(ic)} " +
                $"announced [{announced}] {(route.HasLadderNext ? "kept" : "searched again")}");
        }

        private static string ShortId(string id)
        {
            return RouteIds.Short(id);
        }

        private static string FormatR(double v)
        {
            return v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
