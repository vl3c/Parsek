using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Parsek.Patches;

namespace Parsek
{
    /// <summary>
    /// The one converter policy for a Parsek time jump (todo
    /// TIMEJUMP-CONVERTER-POLICY-DIFFERS-BY-JUMP-KIND, TA-6): a jump is not production time
    /// (logistics design, "a Parsek jump is not production time"), whichever entry point made it
    /// (<see cref="TimeJumpManager.ExecuteForwardJump"/> or <see cref="TimeJumpManager.ExecuteJump"/>)
    /// and whether the vessel is loaded or not.
    ///
    /// <para>Stock <c>BaseConverter</c> (ISRU, drills, fuel cells, the science lab's
    /// <c>ModuleScienceConverter</c>) catches up <c>now - lastUpdateTime</c> in slices of
    /// <c>ResourceUtilities.GetMaxDeltaTime()</c> until the gap is closed (decompiled
    /// <c>BaseConverter.GetDeltaTime</c>), and an unloaded vessel keeps its timestamp in the
    /// module snapshot (<c>OnSave</c> writes <c>lastUpdateTime</c>), so it catches up everything
    /// the next time it loads. The policy shifts the timestamp forward by the jump delta: the
    /// jumped span is removed, and any catch-up the vessel already owed from before the jump
    /// (an unloaded miner left running) is kept. A zero timestamp is stock's "never ran"
    /// sentinel (stock resets it to now without catching up) and is left alone.</para>
    ///
    /// <para>A vessel that does not exist during the jump and spawns after it (a recording whose
    /// end the jump crossed) arrives with its end snapshot (owner ruling 2026-10-17): every jumped
    /// span since the last load is remembered, and the spawn removes from each snapshot converter
    /// clock the part of those spans that lies after the clock, so stock catches up only time that
    /// really passed.</para>
    ///
    /// <para>The same two rules hold for the clock Background Resource Processing keeps per ship
    /// (<see cref="BackgroundResourceBridge"/>), and the first rule for the one clock Wild Blue's mods
    /// keep for all unloaded ships (<see cref="ModScenarioTypes"/>).</para>
    ///
    /// <para>A mod whose labs or converters keep a clock of their own beside or instead of stock's
    /// has a row in <see cref="ModClockKey"/>, and that clock moves the same way.</para>
    /// </summary>
    internal static class ConverterJumpPolicy
    {
        private const string Tag = "TimeJump";
        internal const string TimestampKey = "lastUpdateTime";
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        internal enum ShiftOutcome
        {
            Shifted,
            NeverRan,
            NoJump,
            NoValue,
            Unparseable
        }

        /// <summary>
        /// Pure: the converter timestamp after a jump from <paramref name="preJumpUT"/> to
        /// <paramref name="postJumpUT"/>. Shifted by the delta and clamped to the post-jump UT
        /// (a timestamp already ahead of the clock never moves further ahead).
        /// </summary>
        internal static ShiftOutcome ComputeShiftedTimestamp(
            double oldTime, double preJumpUT, double postJumpUT, out double newTime)
        {
            newTime = oldTime;
            if (Math.Abs(oldTime) < 1e-9)
                return ShiftOutcome.NeverRan;

            double delta = postJumpUT - preJumpUT;
            if (!(delta > 0.0) || double.IsNaN(oldTime) || double.IsInfinity(oldTime))
                return ShiftOutcome.NoJump;

            newTime = Math.Min(oldTime + delta, postJumpUT);
            return ShiftOutcome.Shifted;
        }

        /// <summary>
        /// The saved work clock a mod's own module keeps, or null: the module's class name, and the
        /// name of the persistent field (the same on the live module and in the save) that holds the
        /// UT up to which it has worked. 0 must mean "not working", which the policy leaves alone.
        /// One row per class; a subclass needs its own. A module that is also a stock
        /// <c>BaseConverter</c> has both clocks moved.
        /// </summary>
        internal static string ModClockKey(string moduleName)
        {
            switch (moduleName)
            {
                // Orbital Material Science (NEOS): Lab.OnStart works off now - last_active, a double
                // kept as text, "0" while the lab rests.
                case "MPL_Module":
                case "MSL_Module":
                case "MEP_Module":
                case "Kemini_Module":
                case "KEES_Lab":
                    return "last_active";
                // Wild Blue (WBIResources, WBIScience, WildBlueTools, Pathfinder, WildBlueCore): runs every cycle that
                // fits in now - cycleStartTime at once, a double set when the converter starts.
                case "WBIOmniConverter":
                case "WBIResourceConverter":
                case "WBIBasicScienceLab":
                case "WBIExperimentLab":
                case "GeoSurveyCamera":
                case "WBIModuleGreenhouse":
                case "WBIGreenhouse":
                case "WBIBreakableResourceConverter":
                case "WBIPowerGenerator":
                case "WBIModuleResourceConverterExtended":
                    return WildBlueCompat.ClockField;
                default:
                    return null;
            }
        }

        /// <summary>Scenario classes of a mod that run the converters of all unloaded ships off one
        /// clock (Wild Blue, once an hour).</summary>
        internal static readonly string[] ModScenarioTypes =
        {
            "WBIResources.WBIOmniScenario", "WildBlueIndustries.WBIOmniManager",
        };

        /// <summary>After a Parsek time jump: the jumped span is no production time for ships out of
        /// range either.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ShiftModScenarios(double preJumpUT, double postJumpUT)
        {
            if (ScenarioRunner.Instance != null)
                ShiftModScenarios(ScenarioRunner.GetLoadedModules(), preJumpUT, postJumpUT);
        }

        /// <summary><see cref="ModScenarioTypes"/> among the running scenarios; how many clocks
        /// moved.</summary>
        internal static int ShiftModScenarios(IEnumerable<object> scenarios, double preJumpUT, double postJumpUT)
        {
            int moved = 0;
            foreach (object scenario in scenarios ?? new object[0])
            {
                if (scenario == null || Array.IndexOf(ModScenarioTypes, scenario.GetType().FullName) < 0)
                    continue;
                ShiftOutcome outcome = ShiftLoadedModClock(scenario, WildBlueCompat.ClockField,
                    preJumpUT, postJumpUT, out double oldTime, out double newTime);
                if (outcome == ShiftOutcome.Shifted)
                    moved++;
                ParsekLog.Info(Tag, string.Format(ic,
                    "Clock of unloaded ships over a time jump: {0} {1} old={2:F1} new={3:F1}",
                    scenario.GetType().Name, outcome, oldTime, newTime));
            }
            return moved;
        }

        /// <summary>
        /// Pure over a ConfigNode: shifts one clock value (stock's <c>lastUpdateTime</c>, or the
        /// <paramref name="key"/> of a mod's own clock) of an unloaded module's snapshot
        /// (<c>ProtoPartModuleSnapshot.moduleValues</c>).
        /// </summary>
        internal static ShiftOutcome ShiftModuleSnapshot(
            ConfigNode moduleValues, double preJumpUT, double postJumpUT,
            out double oldTime, out double newTime, string key = TimestampKey)
        {
            oldTime = 0.0;
            newTime = 0.0;
            if (moduleValues == null || !moduleValues.HasValue(key))
                return ShiftOutcome.NoValue;

            string raw = moduleValues.GetValue(key);
            if (!double.TryParse(raw, NumberStyles.Float, ic, out oldTime))
                return ShiftOutcome.Unparseable;

            ShiftOutcome outcome = ComputeShiftedTimestamp(oldTime, preJumpUT, postJumpUT, out newTime);
            if (outcome == ShiftOutcome.Shifted)
                moduleValues.SetValue(key, newTime.ToString("R", ic));
            return outcome;
        }

        /// <summary>Per-jump tallies of clocks (a mod's converter can have two), logged as one summary line.</summary>
        internal struct JumpTally
        {
            internal int LoadedShifted;
            internal int UnloadedShifted;
            internal int NeverRan;
            internal int Unreadable;
            internal int UnloadedVessels;

            internal void Count(ShiftOutcome outcome, bool loaded)
            {
                switch (outcome)
                {
                    case ShiftOutcome.Shifted:
                        if (loaded) LoadedShifted++; else UnloadedShifted++;
                        break;
                    case ShiftOutcome.NeverRan:
                        NeverRan++;
                        break;
                    case ShiftOutcome.NoValue:
                    case ShiftOutcome.Unparseable:
                        Unreadable++;
                        break;
                }
            }
        }

        /// <summary>
        /// Pure over the snapshots of one unloaded vessel: shifts every module the predicate
        /// classifies as a converter, and every mod clock (<see cref="ModClockKey"/>).
        /// Modules are given as (moduleName, moduleValues) pairs.
        /// </summary>
        internal static void ShiftUnloadedVesselModules(
            IList<KeyValuePair<string, ConfigNode>> modules,
            Func<string, bool> isConverterModule,
            double preJumpUT, double postJumpUT,
            ref JumpTally tally)
        {
            if (modules == null || isConverterModule == null)
                return;
            for (int i = 0; i < modules.Count; i++)
            {
                if (isConverterModule(modules[i].Key))
                    tally.Count(ShiftModuleSnapshot(
                        modules[i].Value, preJumpUT, postJumpUT, out _, out _), loaded: false);
                string modKey = ModClockKey(modules[i].Key);
                if (modKey != null)
                    tally.Count(ShiftModuleSnapshot(
                        modules[i].Value, preJumpUT, postJumpUT, out _, out _, modKey), loaded: false);
            }
        }

        private static readonly FieldInfo lastUpdateTimeField =
            typeof(BaseConverter).GetField(TimestampKey,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private static readonly Dictionary<string, bool> converterModuleNameCache =
            new Dictionary<string, bool>(StringComparer.Ordinal);

        /// <summary>Runtime: is the named PartModule class a stock or modded BaseConverter subclass.</summary>
        internal static bool IsConverterModuleName(string moduleName)
        {
            if (string.IsNullOrEmpty(moduleName))
                return false;
            bool cached;
            if (converterModuleNameCache.TryGetValue(moduleName, out cached))
                return cached;
            Type type = AssemblyLoader.GetClassByName(typeof(PartModule), moduleName);
            bool isConverter = type != null && typeof(BaseConverter).IsAssignableFrom(type);
            converterModuleNameCache[moduleName] = isConverter;
            return isConverter;
        }

        /// <summary>
        /// Runtime: applies the policy to every non-ghost vessel in the scene, the loaded ones
        /// through the live module field and the unloaded ones through their proto snapshots
        /// (which is what the next load and every save read). Called by both jump entry points
        /// right after the clock moves.
        /// </summary>
        internal static void Apply(double preJumpUT, double postJumpUT, string jumpKind)
        {
            NoteJumpedSpan(preJumpUT, postJumpUT);
            var tally = new JumpTally();
            List<Vessel> vessels = FlightGlobals.Vessels != null
                ? new List<Vessel>(FlightGlobals.Vessels)
                : new List<Vessel>();

            for (int vi = 0; vi < vessels.Count; vi++)
            {
                Vessel v = vessels[vi];
                if (v == null) continue;
                if (GhostMapPresence.IsGhostMapVessel(v.persistentId)) continue;

                if (v.loaded)
                    ApplyLoaded(v, preJumpUT, postJumpUT, ref tally);
                else
                    ApplyUnloaded(v, preJumpUT, postJumpUT, ref tally);
            }

            BackgroundResourceBridge.SkipJumpedSpan(
                vessels, GhostMapPresence.IsGhostMapVessel, preJumpUT, postJumpUT, jumpKind);
            ShiftModScenarios(preJumpUT, postJumpUT);

            ParsekLog.Info(Tag,
                string.Format(ic,
                    "Converter jump policy ({0}): pre={1:F1} post={2:F1} loadedShifted={3} " +
                    "unloadedShifted={4} unloadedVessels={5} neverRan={6} unreadable={7}",
                    jumpKind ?? "?", preJumpUT, postJumpUT, tally.LoadedShifted,
                    tally.UnloadedShifted, tally.UnloadedVessels, tally.NeverRan, tally.Unreadable));
        }

        internal const int MaxJumpedSpans = 64;

        private static readonly List<KeyValuePair<double, double>> jumpedSpans =
            new List<KeyValuePair<double, double>>();

        internal static int JumpedSpanCount => jumpedSpans.Count;

        /// <summary>Remembers a jumped span (pre, post) for later spawns; oldest dropped past the cap.</summary>
        internal static void NoteJumpedSpan(double preJumpUT, double postJumpUT)
        {
            if (!(postJumpUT > preJumpUT) || double.IsNaN(preJumpUT) || double.IsInfinity(postJumpUT))
                return;
            jumpedSpans.Add(new KeyValuePair<double, double>(preJumpUT, postJumpUT));
            if (jumpedSpans.Count > MaxJumpedSpans)
                jumpedSpans.RemoveAt(0);
        }

        /// <summary>Forgets every jumped span: a load starts a new timeline.</summary>
        internal static void ClearJumpedSpans(string reason)
        {
            if (jumpedSpans.Count == 0)
                return;
            ParsekLog.Verbose(Tag,
                string.Format(ic, "Converter jumped spans cleared: count={0} reason={1}",
                    jumpedSpans.Count, reason ?? "?"));
            jumpedSpans.Clear();
        }

        internal static void ResetForTesting()
        {
            jumpedSpans.Clear();
        }

        /// <summary>
        /// Pure: the clock a spawning snapshot's converter gets. Adds to
        /// <paramref name="oldTime"/> the part of every jumped span (pre, post] that lies after
        /// it, ignoring spans from a future the clock has gone back behind (post later than
        /// <paramref name="currentUT"/>). Spans never overlap (each jump starts where the clock
        /// is), so the result never passes <paramref name="currentUT"/>.
        /// </summary>
        internal static ShiftOutcome ComputeSpawnSnapshotTimestamp(
            double oldTime, IList<KeyValuePair<double, double>> spans, double currentUT,
            out double newTime)
        {
            newTime = oldTime;
            if (Math.Abs(oldTime) < 1e-9)
                return ShiftOutcome.NeverRan;
            if (double.IsNaN(oldTime) || double.IsInfinity(oldTime) || spans == null)
                return ShiftOutcome.NoJump;

            double removed = 0.0;
            for (int i = 0; i < spans.Count; i++)
            {
                double pre = spans[i].Key;
                double post = spans[i].Value;
                if (post > currentUT + 1e-6 || !(post > oldTime))
                    continue;
                removed += post - Math.Max(pre, oldTime);
            }
            if (!(removed > 0.0))
                return ShiftOutcome.NoJump;
            newTime = oldTime + removed;
            return ShiftOutcome.Shifted;
        }

        /// <summary>
        /// Pure over a spawning VESSEL node: applies <see cref="ComputeSpawnSnapshotTimestamp"/>
        /// to every PART / MODULE the predicate classifies as a converter, and to every mod clock
        /// (<see cref="ModClockKey"/>). Returns the number of
        /// modules shifted and the largest amount of time removed.
        /// </summary>
        internal static int ShiftSpawnSnapshotModules(
            ConfigNode vesselNode, IList<KeyValuePair<double, double>> spans, double currentUT,
            Func<string, bool> isConverterModule, out double maxRemoved)
        {
            maxRemoved = 0.0;
            if (vesselNode == null || spans == null || spans.Count == 0 || isConverterModule == null)
                return 0;
            int shifted = 0;
            ConfigNode[] parts = vesselNode.GetNodes("PART");
            for (int pi = 0; pi < parts.Length; pi++)
            {
                ConfigNode[] modules = parts[pi].GetNodes("MODULE");
                for (int m = 0; m < modules.Length; m++)
                {
                    ConfigNode module = modules[m];
                    string name = module.GetValue("name");
                    // How far the module's work was flown: read before its own clock moves.
                    if (!double.TryParse(module.GetValue(TimestampKey), NumberStyles.Float, ic, out double workedUntil))
                        workedUntil = 0.0;
                    double removed = isConverterModule(name)
                        ? ShiftSpawnSnapshotClock(module, TimestampKey, spans, currentUT, 0.0) : 0.0;
                    string modKey = ModClockKey(name);
                    if (modKey != null)
                        removed = Math.Max(removed,
                            ShiftSpawnSnapshotClock(module, modKey, spans, currentUT, workedUntil));
                    if (!(removed > 0.0))
                        continue;
                    maxRemoved = Math.Max(maxRemoved, removed);
                    shifted++;
                }
            }
            return shifted;
        }

        /// <summary>Pure: moves one clock of a spawning module; returns the time removed, 0 when it stays.
        /// A clock that marks when a cycle began is older than the module's last work
        /// (<paramref name="workedUntil"/>), so only what was jumped after that work counts and the cycle
        /// keeps its progress.</summary>
        private static double ShiftSpawnSnapshotClock(
            ConfigNode module, string key, IList<KeyValuePair<double, double>> spans, double currentUT,
            double workedUntil)
        {
            if (!module.HasValue(key)
                || !double.TryParse(module.GetValue(key), NumberStyles.Float, ic, out double oldTime)
                || Math.Abs(oldTime) < 1e-9)
                return 0.0;
            double from = Math.Max(oldTime, workedUntil);
            if (ComputeSpawnSnapshotTimestamp(from, spans, currentUT, out double newTime) != ShiftOutcome.Shifted)
                return 0.0;
            module.SetValue(key, (oldTime + (newTime - from)).ToString("R", ic));
            return newTime - from;
        }

        /// <summary>
        /// Runtime: applies the jumped spans to a vessel node about to be spawned (a copy, never
        /// the stored snapshot). Spans the clock has gone back behind are dropped first.
        /// </summary>
        internal static void ApplyToSpawnSnapshot(ConfigNode spawnNode, string context)
        {
            if (spawnNode == null || jumpedSpans.Count == 0)
                return;
            double now = Planetarium.GetUniversalTime();
            int stale = jumpedSpans.RemoveAll(s => s.Value > now + 1e-6);
            if (stale > 0)
                ParsekLog.Verbose(Tag,
                    string.Format(ic, "Converter jumped spans dropped behind the clock: count={0} ut={1:F1}",
                        stale, now));
            int shifted = ShiftSpawnSnapshotModules(
                spawnNode, jumpedSpans, now, IsConverterModuleName, out double maxRemoved);
            if (shifted > 0)
                ParsekLog.Info(Tag,
                    string.Format(ic,
                        "Converter jump policy (spawn): {0} vessel={1} modules={2} removed={3:F1} spans={4} ut={5:F1}",
                        context ?? "?", spawnNode.GetValue("name") ?? "?", shifted, maxRemoved,
                        jumpedSpans.Count, now));
            double background = BackgroundResourceBridge.ShiftSpawnState(spawnNode,
                clock => ComputeSpawnSnapshotTimestamp(clock, jumpedSpans, now, out double shiftedClock)
                    == ShiftOutcome.Shifted ? shiftedClock - clock : 0.0);
            if (background > 0.0)
                ParsekLog.Info(Tag,
                    string.Format(ic, "Background production clock shifted (spawn): {0} vessel={1} removed={2:F1} ut={3:F1}",
                        context ?? "?", spawnNode.GetValue("name") ?? "?", background, now));
        }

        /// <summary>True when the stock converter clock field resolved by reflection.</summary>
        internal static bool LoadedTimestampFieldResolved => lastUpdateTimeField != null;

        /// <summary>
        /// Runtime: applies the policy to one live converter module through its protected
        /// clock field. <see cref="ShiftOutcome.Unparseable"/> when the field did not resolve.
        /// </summary>
        internal static ShiftOutcome ShiftLoadedConverter(
            BaseConverter converter, double pre, double post, out double oldTime, out double newTime)
        {
            oldTime = 0.0;
            newTime = 0.0;
            if (converter == null || lastUpdateTimeField == null)
                return ShiftOutcome.Unparseable;
            oldTime = (double)lastUpdateTimeField.GetValue(converter);
            ShiftOutcome outcome = ComputeShiftedTimestamp(oldTime, pre, post, out newTime);
            if (outcome == ShiftOutcome.Shifted)
                lastUpdateTimeField.SetValue(converter, newTime);
            return outcome;
        }

        /// <summary>Runtime: reads one live converter module's clock, NaN when unreadable.</summary>
        internal static double ReadLoadedTimestamp(BaseConverter converter)
        {
            if (converter == null || lastUpdateTimeField == null)
                return double.NaN;
            return (double)lastUpdateTimeField.GetValue(converter);
        }

        /// <summary>Runtime: writes one live converter module's clock; false when unwritable.</summary>
        internal static bool WriteLoadedTimestamp(BaseConverter converter, double value)
        {
            if (converter == null || lastUpdateTimeField == null)
                return false;
            lastUpdateTimeField.SetValue(converter, value);
            return true;
        }

        /// <summary>
        /// Applies the policy to a mod's own clock on a live module, a <c>double</c> field or a
        /// number kept as text. <see cref="ShiftOutcome.NoValue"/> when the class has no such field.
        /// </summary>
        internal static ShiftOutcome ShiftLoadedModClock(
            object module, string fieldName, double pre, double post, out double oldTime, out double newTime)
        {
            oldTime = 0.0;
            newTime = 0.0;
            FieldInfo field = module?.GetType().GetField(fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (field == null)
                return ShiftOutcome.NoValue;
            object raw = field.GetValue(module);
            if (raw is double number)
                oldTime = number;
            else if (!double.TryParse(raw as string, NumberStyles.Float, ic, out oldTime))
                return ShiftOutcome.Unparseable;
            ShiftOutcome outcome = ComputeShiftedTimestamp(oldTime, pre, post, out newTime);
            if (outcome == ShiftOutcome.Shifted)
                field.SetValue(module, raw is double ? (object)newTime : newTime.ToString("R", ic));
            return outcome;
        }

        private static void ApplyLoaded(Vessel v, double pre, double post, ref JumpTally tally)
        {
            if (v.parts == null) return;
            if (lastUpdateTimeField == null)
                tally.Unreadable++;
            for (int pi = 0; pi < v.parts.Count; pi++)
            {
                Part p = v.parts[pi];
                if (p == null || p.Modules == null) continue;
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule module = p.Modules[m];
                    if (module == null) continue;
                    if (lastUpdateTimeField != null && module is BaseConverter converter)
                    {
                        ShiftOutcome outcome = ShiftLoadedConverter(
                            converter, pre, post, out double oldTime, out double newTime);
                        CountLoaded(v, p, module, outcome, oldTime, newTime, ref tally);
                    }
                    string modKey = ModClockKey(module.GetType().Name);
                    if (modKey != null)
                    {
                        ShiftOutcome outcome = ShiftLoadedModClock(
                            module, modKey, pre, post, out double oldTime, out double newTime);
                        CountLoaded(v, p, module, outcome, oldTime, newTime, ref tally);
                    }
                }
            }
        }

        private static void CountLoaded(
            Vessel v, Part p, PartModule module, ShiftOutcome outcome, double oldTime, double newTime,
            ref JumpTally tally)
        {
            if (outcome == ShiftOutcome.Shifted)
            {
                ParsekLog.Verbose(Tag,
                    string.Format(ic,
                        "Converter timestamp shifted (loaded): vessel={0} part={1} module={2} old={3:F1} new={4:F1}",
                        Recording.ResolveLocalizedName(v.vesselName), p.partInfo?.name ?? "?",
                        module.GetType().Name, oldTime, newTime));
            }
            tally.Count(outcome, loaded: true);
        }

        private static void ApplyUnloaded(Vessel v, double pre, double post, ref JumpTally tally)
        {
            ProtoVessel pv = v.protoVessel;
            if (pv == null || pv.protoPartSnapshots == null) return;
            int before = tally.UnloadedShifted;
            var modules = new List<KeyValuePair<string, ConfigNode>>();
            for (int pi = 0; pi < pv.protoPartSnapshots.Count; pi++)
            {
                ProtoPartSnapshot pps = pv.protoPartSnapshots[pi];
                if (pps == null || pps.modules == null) continue;
                for (int m = 0; m < pps.modules.Count; m++)
                {
                    ProtoPartModuleSnapshot mod = pps.modules[m];
                    if (mod == null) continue;
                    modules.Add(new KeyValuePair<string, ConfigNode>(mod.moduleName, mod.moduleValues));
                }
            }
            ShiftUnloadedVesselModules(modules, IsConverterModuleName, pre, post, ref tally);
            int shifted = tally.UnloadedShifted - before;
            if (shifted > 0)
            {
                tally.UnloadedVessels++;
                ParsekLog.Verbose(Tag,
                    string.Format(ic,
                        "Converter timestamps shifted (unloaded): vessel={0} pid={1} modules={2} delta={3:F1}",
                        Recording.ResolveLocalizedName(v.vesselName), v.persistentId, shifted, post - pre));
            }
        }
    }
}
