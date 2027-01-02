using System.Collections.Generic;
using System.Globalization;
using Parsek.Logistics;

namespace Parsek
{
    /// <summary>
    /// Decision returned by <see cref="RouteHarvestCapture.EvaluateTransition"/>
    /// for one harvest-activity poll.
    /// </summary>
    internal enum HarvestActivityTransition
    {
        None = 0,
        Open = 1,
        Close = 2,
    }

    /// <summary>
    /// What the plausibility bound knows about one converter module, read off
    /// the live part by the recorder
    /// (<see cref="RouteHarvestCapture.ComputePlausibleRates"/>).
    /// </summary>
    internal enum HarvestConverterKind
    {
        /// <summary>A converter the bound does not model: the window is unbounded.</summary>
        Unmodeled = 0,
        /// <summary>A surface or ocean drill: rate = abundance x efficiency x multiplier.</summary>
        Drill = 1,
        /// <summary>A recipe converter (ISRU, fuel cell): rate = output ratio x multiplier.</summary>
        Recipe = 2,
        /// <summary>A converter that produces no resource (the science lab).</summary>
        NoResourceOutput = 3,
        /// <summary>
        /// An asteroid or comet drill with a rock of its kind aboard: per rock resource,
        /// rate = abundance x efficiency x multiplier (<see cref="HarvestConverterRate.Outputs"/>
        /// holds resource name -> abundance).
        /// </summary>
        SpaceObjectDrill = 4,
    }

    /// <summary>One converter's inputs to the plausibility bound.</summary>
    internal struct HarvestConverterRate
    {
        public HarvestConverterKind Kind;
        /// <summary>Drill: the harvested resource name.</summary>
        public string ResourceName;
        /// <summary>Drill / SpaceObjectDrill: the module's Efficiency field.</summary>
        public double Efficiency;
        /// <summary>Drill: the resource abundance at the vessel's location (0..1).</summary>
        public double Abundance;
        /// <summary>
        /// Recipe: output resource name to units/s at full efficiency. SpaceObjectDrill:
        /// rock resource name to its abundance.
        /// </summary>
        public List<KeyValuePair<string, double>> Outputs;
        /// <summary>
        /// The module's efficiency multiplier without its heat throttle (which
        /// only ever lowers the rate): EfficiencyBonus x crew bonus.
        /// </summary>
        public double Multiplier;
    }

    /// <summary>
    /// One resource whose recorded harvest exceeded what the drills could
    /// produce (HARVEST-ROUTE-PLAUSIBILITY-CAP): <see cref="Recorded"/> is the
    /// witnessed gain, <see cref="Cap"/> the plausible amount credited instead.
    /// </summary>
    internal struct HarvestCapEntry
    {
        public string Resource;
        public double Recorded;
        public double Cap;
    }

    /// <summary>
    /// Pure / static harvest-window lifecycle (M2 / plan D4), sibling of
    /// <see cref="RouteProofCapture"/>. A window opens when the recorded
    /// transport's converter set (any <c>BaseConverter</c>-derived module)
    /// becomes ACTIVE and closes when it becomes IDLE - threshold crossings of
    /// player actions, inherently debounced, never per-frame data. The
    /// recorder (<see cref="FlightRecorder"/>) owns the converter cache, the
    /// live-vessel manifest extraction at transitions, and all log emission;
    /// everything here is directly unit-testable.
    ///
    /// At most ONE window is open at a time per recording leg. Special
    /// transitions:
    /// - recording start with converters already active -> open with
    ///   <see cref="RouteHarvestWindow.OpenedAtRecordingStart"/> (the stock
    ///   load-time catch-up burst lands inside the open window, plan D5);
    /// - recording stop -> close with
    ///   <see cref="RouteHarvestWindow.ClosedAtRecordingStop"/>;
    /// - rails entry with converters active and no window open -> open at the
    ///   rails boundary (warp production stays witnessed, plan D4 warp rule);
    /// - a close performed by an abandoned chain-boundary stop is UNWOUND by
    ///   <see cref="ReopenWindow"/> (the #287 terminal-event precedent).
    /// </summary>
    internal static class RouteHarvestCapture
    {
        /// <summary>
        /// Threshold-crossing decision for the per-frame poll. Pure.
        /// </summary>
        internal static HarvestActivityTransition EvaluateTransition(
            bool anyConverterActive,
            bool windowOpen)
        {
            if (anyConverterActive && !windowOpen)
                return HarvestActivityTransition.Open;
            if (!anyConverterActive && windowOpen)
                return HarvestActivityTransition.Close;
            return HarvestActivityTransition.None;
        }

        /// <summary>
        /// Rails gate for the per-frame poll (plan D4). The poll reads a LIVE
        /// resource manifest at its transitions, so it may only run on an
        /// UNPACKED frame: a packed vessel's resource state is whatever the
        /// last stock catch-up left, and a window opened or closed there
        /// brackets an interval nothing witnessed. The vessel's own
        /// <c>packed</c> flag is the authoritative rails state for this gate -
        /// the recorder's <c>isOnRails</c> bookkeeping is NOT a substitute,
        /// because a LANDED / SPLASHED / PRELAUNCH (or below-atmosphere) vessel
        /// packs without it ever being set.
        /// </summary>
        internal static bool ShouldRunHarvestPoll(bool vesselPacked)
        {
            return !vesselPacked;
        }

        /// <summary>
        /// Funnel-consume rule (plan D4 warp rule): the rails-exit pending flag
        /// is consumed ONLY by a poll that actually emits a transition. A
        /// no-transition poll must leave it armed - otherwise the first
        /// steady-state frame after the rails exit burns the label and the
        /// close that the warp-period toggle earned is attributed
        /// <c>trigger=toggle</c> instead of <c>trigger=rails-exit</c>.
        /// </summary>
        internal static bool ShouldConsumeRailsExitFunnel(HarvestActivityTransition transition)
        {
            return transition != HarvestActivityTransition.None;
        }

        /// <summary>
        /// How long after the rails boundary a transition may still be labelled
        /// <c>trigger=rails-exit</c>, in GAME seconds. The funnel flag deliberately
        /// survives no-transition polls (so a close landing a few frames after unpack
        /// still reads as the boundary's), but left unbounded it would equally label a
        /// player toggle minutes later - asserting a causal link to a warp exit that is
        /// not there. A few seconds covers the settle-and-close a real rails exit
        /// produces and excludes anything a player did afterwards.
        /// </summary>
        internal const double RailsExitLabelMaxAgeSeconds = 5.0;

        /// <summary>
        /// Whether an armed rails-exit label still describes the transition being
        /// emitted. False when nothing is armed, when the arm carries no UT (NaN -
        /// never stamped), when the clock ran backwards past the arm (a quickload or
        /// rewind moved UT), or when more than
        /// <see cref="RailsExitLabelMaxAgeSeconds"/> of game time has elapsed.
        /// </summary>
        internal static bool IsRailsExitLabelStillValid(
            bool railsExitPending, double armedUT, double nowUT)
        {
            if (!railsExitPending) return false;
            if (double.IsNaN(armedUT) || double.IsNaN(nowUT)) return false;
            double age = nowUT - armedUT;
            if (age < 0.0) return false;
            return age <= RailsExitLabelMaxAgeSeconds;
        }

        /// <summary>
        /// Rails-entry re-baseline rule (plan D4 warp rule): with a window
        /// already open, production continues inside it (no action); with
        /// converters active and NO window open (activation raced the poll),
        /// a window must open AT the rails boundary so warp-period production
        /// is witnessed.
        /// </summary>
        internal static bool ShouldOpenWindowAtRailsEntry(
            bool anyConverterActive,
            bool windowOpen)
        {
            return anyConverterActive && !windowOpen;
        }

        /// <summary>
        /// Whether an open harvest window must be marked as produced under stock's
        /// Infinite propellant or Infinite electricity cheat
        /// (CHEAT-INFINITE-PROPELLANT-SUPPLY-ROUTE). Decompiled KSP 1.12.5:
        /// <c>ResourceConverter.ProcessRecipe</c> (every <c>BaseConverter</c>'s, drills
        /// included) skips its whole input-availability check under
        /// <c>CheatOptions.InfinitePropellant</c> and skips ElectricCharge under
        /// <c>InfiniteElectricity</c>, so a converter or drill produces at full rate
        /// from inputs that are not there; a route must not repeat that output. The
        /// mark is sticky: once set it stays for the window.
        /// </summary>
        internal static bool ShouldMarkFreeInputsCheat(
            bool windowOpen, bool alreadyMarked, bool infinitePropellant, bool infiniteElectricity)
        {
            return windowOpen && !alreadyMarked && (infinitePropellant || infiniteElectricity);
        }

        /// <summary>Stable token naming which input cheat(s) are on, for the log.</summary>
        internal static string FormatFreeInputsCheats(bool infinitePropellant, bool infiniteElectricity)
        {
            if (infinitePropellant && infiniteElectricity) return "InfinitePropellant+InfiniteElectricity";
            if (infinitePropellant) return "InfinitePropellant";
            if (infiniteElectricity) return "InfiniteElectricity";
            return "none";
        }

        internal static string WindowIdAt(double ut) => "harvest-" + ut.ToString("R", CultureInfo.InvariantCulture);

        internal static RouteHarvestWindow OpenWindow(
            double ut,
            Dictionary<string, ResourceAmount> startTransportResources,
            string bodyName,
            double latitude,
            double longitude,
            double altitude,
            int situationAtOpen,
            List<string> activeConverters,
            bool atRecordingStart)
        {
            return new RouteHarvestWindow
            {
                WindowId = WindowIdAt(ut),
                StartUT = ut,
                OpenedAtRecordingStart = atRecordingStart,
                StartTransportResources = startTransportResources,
                ActiveConverters = activeConverters,
                BodyName = bodyName,
                Latitude = latitude,
                Longitude = longitude,
                Altitude = altitude,
                SituationAtOpen = situationAtOpen
            };
        }

        internal static void CloseWindow(
            RouteHarvestWindow window,
            double ut,
            Dictionary<string, ResourceAmount> endTransportResources,
            bool atRecordingStop)
        {
            if (window == null)
                return;

            window.EndUT = ut;
            window.EndTransportResources = endTransportResources;
            window.ClosedAtRecordingStop = atRecordingStop;
        }

        /// <summary>
        /// Unwinds a close performed by an abandoned chain-boundary stop
        /// (plan D4 stop/false-alarm rule, mirroring the #287
        /// RemoveLastEmittedTerminals unwind): clears the end UT, the
        /// close-at-stop flag, and the end manifest so subsequent drilling
        /// stays accounted inside the same window.
        /// </summary>
        internal static void ReopenWindow(RouteHarvestWindow window)
        {
            if (window == null)
                return;

            window.EndUT = double.NaN;
            window.EndTransportResources = null;
            window.ClosedAtRecordingStop = false;
        }

        /// <summary>
        /// The harvested manifest of one window: per-resource POSITIVE delta
        /// (end minus start), routable names only - always-ignored
        /// (EC/IntakeAir) and undefined names are excluded here because this
        /// is an ADMISSION-direction output (plan D2; an undefined-name
        /// positive gain still counts as UNACCOUNTED in the Phase 4 gain
        /// check, which reads the raw window manifests, not this helper).
        /// Returns an empty dictionary (never null) for an open window or a
        /// window with no positive routable deltas - an activated-but-stalled
        /// drill nets 0 harmlessly.
        /// </summary>
        internal static Dictionary<string, double> ComputeWindowHarvestedManifest(
            RouteHarvestWindow window)
        {
            var harvested = new Dictionary<string, double>();
            if (window == null || window.EndTransportResources == null)
                return harvested;

            foreach (KeyValuePair<string, ResourceAmount> kvp in window.EndTransportResources)
            {
                if (!ResourceTransferability.IsRoutableResource(kvp.Key, out _))
                    continue;

                double startAmount = 0.0;
                if (window.StartTransportResources != null
                    && window.StartTransportResources.TryGetValue(kvp.Key, out ResourceAmount startRa))
                {
                    startAmount = startRa.amount;
                }

                double delta = kvp.Value.amount - startAmount;
                if (delta > 0.0)
                    harvested[kvp.Key] = delta;
            }

            return harvested;
        }

        /// <summary>
        /// The input a converter window turned into route cargo (owner ruling
        /// 2026-12-19, "Charge the converted input"): per resource the window's
        /// <see cref="RouteHarvestWindow.ConverterInputs"/> names (the inputs of the
        /// converters that make a routable output), what the transport ended the
        /// window with less of, when the window made route cargo
        /// (<see cref="ComputeWindowHarvestedManifest"/> is not empty). A converter
        /// that makes no route cargo (a fuel cell, whose output is ElectricCharge)
        /// is not in that list, so the propellant it burns beside a drill is the
        /// transport's own running cost, like transit fuel, and is never charged; a
        /// window that made no route cargo converts nothing. ElectricCharge and
        /// IntakeAir are never inputs (not routable). A window with no
        /// <see cref="RouteHarvestWindow.ConverterInputs"/> (recorded before the
        /// list existed) charges nothing: its converters' inputs are unknown
        /// (<see cref="IsConvertedInputUnknown"/>). With <paramref name="plausible"/>
        /// the losses are scaled by the window's plausible share of what it made
        /// (<see cref="PlausibleShare"/>), so the input of a catch-up burst whose
        /// output the route does not credit every run is not charged every run either.
        /// Empty (never null) for an open window. Pure.
        /// </summary>
        internal static Dictionary<string, double> ComputeWindowConvertedInputs(
            RouteHarvestWindow window, bool plausible)
        {
            if (window == null || window.EndTransportResources == null)
                return new Dictionary<string, double>(System.StringComparer.Ordinal);
            Dictionary<string, double> made = ComputeWindowHarvestedManifest(window);
            double share = plausible ? PlausibleShare(made, ComputeWindowPlausibleHarvest(window)) : 1.0;
            return ComputeConvertedInputs(
                window.StartTransportResources, window.EndTransportResources, made, share,
                window.ConverterInputs);
        }

        /// <summary>
        /// True when a closed window made route cargo but carries no
        /// <see cref="RouteHarvestWindow.ConverterInputs"/> (recorded before the list
        /// existed), so <see cref="ComputeWindowConvertedInputs"/> cannot tell its
        /// converters' inputs from other losses and charges nothing. Pure.
        /// </summary>
        internal static bool IsConvertedInputUnknown(RouteHarvestWindow window)
        {
            return window != null && window.ConverterInputs == null
                && window.EndTransportResources != null
                && ComputeWindowHarvestedManifest(window).Count > 0;
        }

        /// <summary>
        /// The share of <paramref name="made"/> the plausibility bound credits:
        /// the plausible total over the witnessed total, summed over the routable
        /// outputs, in [0, 1]; 0 when nothing was made. Pure.
        /// </summary>
        internal static double PlausibleShare(
            Dictionary<string, double> made, Dictionary<string, double> plausible)
        {
            double witnessed = 0.0;
            double credited = 0.0;
            if (made != null)
            {
                foreach (KeyValuePair<string, double> kvp in made)
                {
                    if (!(kvp.Value > 0.0))
                        continue;
                    witnessed += kvp.Value;
                    double p = 0.0;
                    if (plausible != null && plausible.TryGetValue(kvp.Key, out double v) && v > 0.0)
                        p = System.Math.Min(v, kvp.Value);
                    credited += p;
                }
            }
            if (!(witnessed > 0.0))
                return 0.0;
            return System.Math.Max(0.0, System.Math.Min(1.0, credited / witnessed));
        }

        /// <summary>
        /// Per routable resource named in <paramref name="inputNames"/>,
        /// <c>(start - end) x share</c> where the transport lost it between
        /// <paramref name="start"/> and <paramref name="end"/>; empty when
        /// <paramref name="made"/> holds no route cargo, the share is not positive or
        /// <paramref name="inputNames"/> is null or empty (no converter that makes
        /// route cargo takes a routable input, or the inputs are unknown). Shared by a
        /// harvest window and a bridged boundary. Pure.
        /// </summary>
        internal static Dictionary<string, double> ComputeConvertedInputs(
            Dictionary<string, ResourceAmount> start,
            Dictionary<string, ResourceAmount> end,
            Dictionary<string, double> made,
            double share,
            ICollection<string> inputNames)
        {
            var inputs = new Dictionary<string, double>(System.StringComparer.Ordinal);
            if (start == null || made == null || made.Count == 0 || !(share > 0.0)
                || inputNames == null || inputNames.Count == 0)
                return inputs;
            foreach (KeyValuePair<string, ResourceAmount> kvp in start)
            {
                if (!inputNames.Contains(kvp.Key))
                    continue;
                if (!ResourceTransferability.IsRoutableResource(kvp.Key, out _))
                    continue;
                double endAmount = 0.0;
                if (end != null && end.TryGetValue(kvp.Key, out ResourceAmount endRa))
                    endAmount = endRa.amount;
                double loss = (kvp.Value.amount - endAmount) * share;
                if (loss > 1e-9)
                    inputs[kvp.Key] = loss;
            }
            return inputs;
        }

        /// <summary>
        /// Margin over drill rate x duration (owner ruling 2026-10-06, "with a
        /// margin"): covers what the bound does not model - efficiency modifiers
        /// other mods add, a rover moving onto richer ground inside one window,
        /// crew changes between the samples. A catch-up burst is hours of
        /// production landing in seconds, so it stays far outside the margin.
        /// </summary>
        internal const double PlausibilityMargin = 1.5;

        /// <summary>
        /// Folds one converter's declared flow into <paramref name="names"/>, the
        /// input resource names of the converters that make a routable output (owner
        /// ruling 2026-12-19, "Charge the converted input"): <paramref name="inputs"/>
        /// count unless <paramref name="outputs"/> is not empty and none of it is
        /// routable (a fuel cell, LiquidFuel + Oxidizer into ElectricCharge; the
        /// science lab declares none and its only input, ElectricCharge, is not
        /// routable anyway). A converter that declares no output (an asteroid or comet
        /// drill, whose output is the rock's resource; a modded module) is read as
        /// making route cargo, so its inputs count. The recorder folds the transport's
        /// whole converter set, active or idle, like <see cref="ComputePlausibleRates"/>:
        /// an idle converter consumes nothing, and a refinery switched on and off
        /// inside one window must still be seen. <paramref name="names"/> stays
        /// distinct and in ordinal order. Returns false when the converter was left
        /// out for making no routable output. Pure.
        /// </summary>
        internal static bool AddConverterInputNames(
            List<string> names, IList<string> inputs, IList<string> outputs)
        {
            if (outputs != null && outputs.Count > 0 && !AnyRoutable(outputs))
                return false;
            if (names == null || inputs == null)
                return true;
            for (int n = 0; n < inputs.Count; n++)
            {
                string name = inputs[n];
                if (!string.IsNullOrEmpty(name) && !names.Contains(name))
                    names.Add(name);
            }
            names.Sort(System.StringComparer.Ordinal);
            return true;
        }

        /// <summary>
        /// The union of two <see cref="RouteHarvestWindow.ConverterInputs"/> samples,
        /// ordinal order. A null side (a sample that failed, or a window recorded
        /// before the list existed) adds nothing; null only when both are null. Pure.
        /// </summary>
        internal static List<string> MergeConverterInputs(List<string> a, List<string> b)
        {
            if (a == null && b == null)
                return null;
            var merged = new List<string>();
            if (a != null)
                for (int i = 0; i < a.Count; i++)
                    if (!string.IsNullOrEmpty(a[i]) && !merged.Contains(a[i]))
                        merged.Add(a[i]);
            if (b != null)
                for (int i = 0; i < b.Count; i++)
                    if (!string.IsNullOrEmpty(b[i]) && !merged.Contains(b[i]))
                        merged.Add(b[i]);
            merged.Sort(System.StringComparer.Ordinal);
            return merged;
        }

        private static bool AnyRoutable(IList<string> names)
        {
            for (int i = 0; i < names.Count; i++)
            {
                if (!string.IsNullOrEmpty(names[i]) && ResourceTransferability.IsRoutableResource(names[i], out _))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Per-resource plausible production rate (units/s) of a converter set,
        /// summed over EVERY converter whether running or not (any of them can
        /// be switched on inside the window). Null when any converter is
        /// <see cref="HarvestConverterKind.Unmodeled"/> or carries an unusable
        /// figure (NaN, negative, infinite): the bound then does not apply and
        /// the window's harvest is credited uncapped, which is today's behavior.
        /// An empty dictionary is a real answer: nothing here produces a
        /// routable resource. Pure.
        /// </summary>
        internal static Dictionary<string, double> ComputePlausibleRates(
            IList<HarvestConverterRate> converters)
        {
            var rates = new Dictionary<string, double>(System.StringComparer.Ordinal);
            if (converters == null)
                return rates;

            for (int i = 0; i < converters.Count; i++)
            {
                HarvestConverterRate c = converters[i];
                if (!IsUsableFactor(c.Multiplier))
                    return null;
                switch (c.Kind)
                {
                    case HarvestConverterKind.NoResourceOutput:
                        break;
                    case HarvestConverterKind.Drill:
                        if (string.IsNullOrEmpty(c.ResourceName)
                            || !IsUsableFactor(c.Efficiency) || !IsUsableFactor(c.Abundance))
                            return null;
                        AddRate(rates, c.ResourceName, c.Abundance * c.Efficiency * c.Multiplier);
                        break;
                    case HarvestConverterKind.SpaceObjectDrill:
                        if (!IsUsableFactor(c.Efficiency))
                            return null;
                        if (c.Outputs == null)
                            break;
                        for (int o = 0; o < c.Outputs.Count; o++)
                        {
                            KeyValuePair<string, double> rock = c.Outputs[o];
                            if (string.IsNullOrEmpty(rock.Key) || !IsUsableFactor(rock.Value))
                                return null;
                            AddRate(rates, rock.Key, rock.Value * c.Efficiency * c.Multiplier);
                        }
                        break;
                    case HarvestConverterKind.Recipe:
                        if (c.Outputs == null)
                            break;
                        for (int o = 0; o < c.Outputs.Count; o++)
                        {
                            KeyValuePair<string, double> output = c.Outputs[o];
                            if (string.IsNullOrEmpty(output.Key) || !IsUsableFactor(output.Value))
                                return null;
                            AddRate(rates, output.Key, output.Value * c.Multiplier);
                        }
                        break;
                    default:
                        return null;
                }
            }
            return rates;
        }

        /// <summary>
        /// The abundance credited for a rock resource whose persisted abundance is
        /// unreadable (NaN, infinite or negative). Stock writes
        /// <c>abundance = max(0.01, mass share) x purity</c> with purity drawn from the
        /// resource's lowRange..highRange percent (decompiled
        /// <c>ModuleSpaceObjectInfo.SetupSpaceObjectResources</c>), so 1.0 is at or above
        /// any stock value.
        /// </summary>
        internal const double RockAbundanceFallback = 1.0;

        /// <summary>
        /// Builds the plausibility input of an asteroid or comet drill
        /// (ROCK-DRILL-HARVEST-UNCAPPED). Decompiled KSP 1.12.5
        /// <c>ModuleAsteroidDrill.PrepareRecipe</c> (<c>ModuleCometDrill</c> is its twin): per
        /// <c>ModuleAsteroidResource</c> (<c>ModuleCometResource</c>) of the rock it mines,
        /// the output ratio is <c>abundance x Efficiency x GetEfficiencyMultiplier()</c> units/s
        /// (<c>min</c>'d against the rock's remaining minable mass, which only lowers it), and
        /// the drill sets <c>_preCalculateEfficiency</c> so the converter applies no second
        /// multiplier. <paramref name="rockAbundances"/> holds one (resource, abundance) pair
        /// per rock resource module across every rock of the drill's kind aboard (the drill
        /// mines one, so the per-resource maximum is the bound); null means no rock of the
        /// kind is aboard (the drill mines nothing). An unreadable abundance is credited
        /// <see cref="RockAbundanceFallback"/> and counted in <paramref name="substituted"/>.
        /// A nameless resource is dropped (stock cannot mine it). Pure.
        /// </summary>
        internal static HarvestConverterRate BuildSpaceObjectDrillRate(
            double efficiency, double multiplier,
            IList<KeyValuePair<string, double>> rockAbundances, out int substituted)
        {
            substituted = 0;
            var input = new HarvestConverterRate
            {
                Kind = HarvestConverterKind.NoResourceOutput,
                Efficiency = efficiency,
                Multiplier = multiplier
            };
            if (rockAbundances == null)
                return input;

            input.Kind = HarvestConverterKind.SpaceObjectDrill;
            var byResource = new Dictionary<string, double>(System.StringComparer.Ordinal);
            var order = new List<string>();
            for (int i = 0; i < rockAbundances.Count; i++)
            {
                string name = rockAbundances[i].Key;
                if (string.IsNullOrEmpty(name))
                    continue;
                double abundance = rockAbundances[i].Value;
                if (!IsUsableFactor(abundance))
                {
                    abundance = RockAbundanceFallback;
                    substituted++;
                }
                if (byResource.TryGetValue(name, out double existing))
                {
                    if (abundance > existing)
                        byResource[name] = abundance;
                }
                else
                {
                    byResource[name] = abundance;
                    order.Add(name);
                }
            }
            input.Outputs = new List<KeyValuePair<string, double>>(order.Count);
            for (int i = 0; i < order.Count; i++)
                input.Outputs.Add(new KeyValuePair<string, double>(order[i], byResource[order[i]]));
            return input;
        }

        /// <summary>
        /// The log tail for one asteroid / comet drill read
        /// (<see cref="BuildSpaceObjectDrillRate"/>): kind, efficiency, multiplier, the rock
        /// abundances credited, the raw rock module count and the substitution count.
        /// Invariant culture. Pure.
        /// </summary>
        internal static string DescribeSpaceObjectDrillRate(
            HarvestConverterRate rate, IList<KeyValuePair<string, double>> rockAbundances, int substituted)
        {
            var ic = CultureInfo.InvariantCulture;
            string rock = "none";
            if (rate.Outputs != null)
            {
                var parts = new List<string>(rate.Outputs.Count);
                for (int i = 0; i < rate.Outputs.Count; i++)
                    parts.Add((rate.Outputs[i].Key ?? "") + ":" + rate.Outputs[i].Value.ToString("R", ic));
                rock = "[" + string.Join(",", parts.ToArray()) + "]";
            }
            return $"kind={rate.Kind} efficiency={rate.Efficiency.ToString("R", ic)} " +
                $"multiplier={rate.Multiplier.ToString("R", ic)} rock={rock} " +
                $"rockModules={(rockAbundances != null ? rockAbundances.Count : 0).ToString(ic)} " +
                $"substituted={substituted.ToString(ic)}";
        }

        /// <summary>
        /// Combines two rate samples of one window (open and close) by taking the
        /// larger rate per resource, so a crew bonus that rose inside the window
        /// still counts. Null (unbounded) when either sample is null. Pure.
        /// </summary>
        internal static Dictionary<string, double> MergePlausibleRates(
            Dictionary<string, double> a, Dictionary<string, double> b)
        {
            if (a == null || b == null)
                return null;
            var merged = new Dictionary<string, double>(a, System.StringComparer.Ordinal);
            foreach (KeyValuePair<string, double> kvp in b)
            {
                if (!merged.TryGetValue(kvp.Key, out double existing) || kvp.Value > existing)
                    merged[kvp.Key] = kvp.Value;
            }
            return merged;
        }

        /// <summary>
        /// Combines two samples of <see cref="RouteHarvestWindow.UncappedRates"/>: the larger
        /// rate of each resource. A null side (no scoop aboard at that sample) adds nothing. Pure.
        /// </summary>
        internal static Dictionary<string, double> MergeUncappedRates(
            Dictionary<string, double> a, Dictionary<string, double> b)
            => a == null ? b : b == null ? a : MergePlausibleRates(a, b);

        /// <summary>
        /// The most <paramref name="resource"/> the converter set could plausibly
        /// produce over <paramref name="seconds"/>: rate x seconds x
        /// <see cref="PlausibilityMargin"/>. A resource with no rate entry in a
        /// bounded set has no producer, so its limit is 0. Returns
        /// <see cref="double.PositiveInfinity"/> when <paramref name="rates"/> is
        /// null (unbounded). Pure.
        /// </summary>
        internal static double ComputePlausibleLimit(
            Dictionary<string, double> rates, string resource, double seconds)
        {
            if (rates == null)
                return double.PositiveInfinity;
            if (double.IsNaN(seconds) || seconds <= 0.0)
                return 0.0;
            if (resource == null || !rates.TryGetValue(resource, out double rate))
                return 0.0;
            return rate * seconds * PlausibilityMargin;
        }

        /// <summary>
        /// The window's harvested manifest
        /// (<see cref="ComputeWindowHarvestedManifest"/>) with each resource
        /// limited to <see cref="ComputePlausibleLimit"/> over the window's own
        /// duration. A window without <see cref="RouteHarvestWindow.PlausibleRates"/>
        /// returns the uncapped manifest. Pure.
        /// </summary>
        internal static Dictionary<string, double> ComputeWindowPlausibleHarvest(
            RouteHarvestWindow window)
        {
            Dictionary<string, double> harvested = ComputeWindowHarvestedManifest(window);
            if (window == null || window.PlausibleRates == null || harvested.Count == 0)
                return harvested;

            double seconds = window.EndUT - window.StartUT;
            var names = new List<string>(harvested.Keys);
            for (int i = 0; i < names.Count; i++)
            {
                double limit = ComputePlausibleLimit(window.PlausibleRates, names[i], seconds);
                if (harvested[names[i]] > limit)
                    harvested[names[i]] = limit;
            }
            return harvested;
        }

        /// <summary>
        /// The longest physics step a harvest window edge can straddle: the stock
        /// 0.02 s fixed step times 4, the top physics-warp rate. A window opens
        /// and closes only on an unpacked frame (the harvest poll skips packed
        /// frames, and the rails-entry open runs before the vessel packs), so no
        /// rails-warp step ever sits at an edge.
        /// </summary>
        internal const double HarvestEdgeFrameSeconds = 0.08;

        /// <summary>A window has two edges (open and close) that can each straddle one frame.</summary>
        internal const int HarvestWindowEdges = 2;

        /// <summary>
        /// The production a window can miss at its edges (HARVEST-WINDOW-EDGE-FRAME):
        /// the start manifest is read at the harvest poll, which can run after the
        /// converters' first production frame (MINE-5b measured exactly one 0.02 s
        /// frame), and likewise one frame at the close. Per rated routable resource:
        /// <see cref="ComputePlausibleLimit"/> over <see cref="HarvestEdgeFrameSeconds"/>
        /// times <see cref="HarvestWindowEdges"/>. Empty for an open window and for a
        /// window without <see cref="RouteHarvestWindow.PlausibleRates"/>: an
        /// unmodeled converter has no bound on what one frame produces (a catch-up
        /// burst lands in one frame), so it gets no slack. A gas scoop's resource has no
        /// limit there but never comes in a burst (<see cref="GasScoops"/>): its slack is from
        /// the rate in <see cref="RouteHarvestWindow.UncappedRates"/>. Pure.
        /// </summary>
        internal static Dictionary<string, double> ComputeWindowEdgeSlack(RouteHarvestWindow window)
        {
            var slack = new Dictionary<string, double>(System.StringComparer.Ordinal);
            if (window == null || window.EndTransportResources == null)
                return slack;
            AddEdgeSlack(slack, window.PlausibleRates);
            AddEdgeSlack(slack, window.UncappedRates);
            return slack;
        }

        private static void AddEdgeSlack(Dictionary<string, double> slack, Dictionary<string, double> rates)
        {
            if (rates == null)
                return;
            foreach (KeyValuePair<string, double> kvp in rates)
            {
                if (!ResourceTransferability.IsRoutableResource(kvp.Key, out _))
                    continue;
                double perEdge = ComputePlausibleLimit(rates, kvp.Key, HarvestEdgeFrameSeconds);
                if (perEdge > 0.0 && !double.IsInfinity(perEdge) && !double.IsNaN(perEdge))
                    slack[kvp.Key] = perEdge * HarvestWindowEdges;
            }
        }

        private static bool IsUsableFactor(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0.0;
        }

        private static void AddRate(Dictionary<string, double> rates, string name, double rate)
        {
            rates.TryGetValue(name, out double existing);
            rates[name] = existing + rate;
        }
    }
}
