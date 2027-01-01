using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Parsek.Patches;

namespace Parsek
{
    /// <summary>
    /// Drills, refineries, labs and other converters over a Parsek time jump (owner ruling
    /// 2026-12-29, "Like stock time warp"; flight recorder design 15.7). A jump is working time for
    /// every ship that was there before it, loaded or not, whichever entry point made it. A ship put
    /// back in the jump, or after it, arrives with the tanks and the clocks its recording ended with
    /// and catches nothing of the jump up (owner ruling 2026-10-17).
    ///
    /// <para><b>There before the jump.</b> Nothing to do for stock: <c>BaseConverter</c> (ISRU,
    /// drills, fuel cells, the science lab's <c>ModuleScienceConverter</c>) works through
    /// <c>now - lastUpdateTime</c> in slices of <c>ResourceUtilities.GetMaxDeltaTime()</c> until the
    /// gap is closed (decompiled <c>BaseConverter.GetDeltaTime</c>), a loaded one on its next fixed
    /// updates and an unloaded one when it loads. The same holds for Wild Blue's part clocks and for
    /// Background Resource Processing, which works through the changes of its rates that are overdue.
    /// Four mods need help, see <see cref="Apply"/>, and so do the drills of a ship put back a moment
    /// ago (<see cref="SpawnedHarvesterRestore.CarryThroughJump"/>).</para>
    ///
    /// <para><b>Put back.</b> Every jumped span since the last load is remembered, and the spawn
    /// removes from each clock of the snapshot the part of those spans that lies after it and after
    /// the recording's end (<see cref="ApplyToSpawnSnapshot"/>): stock's clock, the clocks a mod
    /// keeps (<see cref="ModClockKey"/>) and the one of <see cref="BackgroundResourceBridge"/>. A
    /// zero clock is stock's "never ran" and is left alone.</para>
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
            NoJump
        }

        /// <summary>Orbital Material Science: the clock of its labs, and the seconds of work a lab still
        /// owes, which it does on its next fixed update.</summary>
        internal const string LabClockKey = "last_active";
        internal const string LabOwedField = "owed_time";

        /// <summary>
        /// The saved work clock a mod's own module keeps, or null: the module's class name, and the
        /// name of the persistent field (the same on the live module and in the save) that holds the
        /// UT up to which it has worked. 0 must mean "not working", which the policy leaves alone.
        /// One row per class; a subclass needs its own. A module that is also a stock
        /// <c>BaseConverter</c> has both clocks moved when its ship is put back after a jump.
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
                    return LabClockKey;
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

        /// <summary>
        /// A mod's scenario that runs the converters of all unloaded ships off one clock, once an hour
        /// (Wild Blue). Not named: the older <c>WildBlueIndustries.WBIOmniManager</c>, which takes
        /// every pass for one hour of work whatever its clock says.
        /// </summary>
        internal const string ModScenarioType = "WBIResources.WBIOmniScenario";
        internal const string ModScenarioWorkMethod = "FixedUpdate";

        /// <summary>
        /// Runs <see cref="ModScenarioType"/> at the new clock, so it works the jump off for the ships
        /// that are there now. Left to its own next fixed update it would count a ship that the jump
        /// puts back before then as well, for the same span. Returns how many ran.
        /// </summary>
        internal static int RunModScenarios(IEnumerable<object> scenarios)
        {
            int ran = 0;
            foreach (object scenario in scenarios ?? new object[0])
            {
                if (scenario == null || scenario.GetType().FullName != ModScenarioType)
                    continue;
                MethodInfo work = scenario.GetType().GetMethod(ModScenarioWorkMethod,
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, Type.EmptyTypes, null);
                if (work == null)
                    continue;
                try
                {
                    work.Invoke(scenario, null);
                    ran++;
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, "Unloaded ships' work over a time jump: " + scenario.GetType().Name
                        + " threw " + (ex.InnerException ?? ex).GetType().Name + ": " + (ex.InnerException ?? ex).Message);
                }
            }
            return ran;
        }

        /// <summary>
        /// A loaded Orbital Material Science lab counts fixed updates, not the clock
        /// (<c>Lab.OnFixedUpdate</c>: <c>fixedDeltaTime + owed_time</c>), so it would not notice a
        /// jump: it gets the seconds as work it owes, the way its own <c>OnStart</c> does for the
        /// time it was unloaded. True when the lab was at work.
        /// </summary>
        internal static bool OweJumpToLoadedLab(object module, double seconds)
        {
            if (module == null || !(seconds > 0.0) || ModClockKey(module.GetType().Name) != LabClockKey)
                return false;
            FieldInfo clock = AccessTools.Field(module.GetType(), LabClockKey);
            FieldInfo owed = AccessTools.Field(module.GetType(), LabOwedField);
            if (clock == null || owed == null || owed.FieldType != typeof(double)
                || !double.TryParse(clock.GetValue(module) as string, NumberStyles.Float, ic, out double lastActive)
                || !(lastActive > 0.0))
                return false;
            owed.SetValue(module, (double)owed.GetValue(module) + seconds);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int OweJumpToLoadedLabs(double seconds)
        {
            int labs = 0;
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            for (int vi = 0; loaded != null && vi < loaded.Count; vi++)
            {
                Vessel v = loaded[vi];
                if (v == null || v.parts == null || GhostMapPresence.IsGhostMapVessel(v.persistentId)) continue;
                for (int pi = 0; pi < v.parts.Count; pi++)
                {
                    Part p = v.parts[pi];
                    if (p == null || p.Modules == null) continue;
                    for (int m = 0; m < p.Modules.Count; m++)
                        if (OweJumpToLoadedLab(p.Modules[m], seconds)) labs++;
                }
            }
            return labs;
        }

        /// <summary>Background Resource Processing: the jump's production goes into the tanks of the
        /// unloaded ships before a route or a load comes to them (<see cref="BackgroundResourceBridge"/>).
        /// Returns how many ships had something to work up.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int SettleUnloadedShips()
        {
            int ships = 0;
            List<Vessel> unloaded = FlightGlobals.VesselsUnloaded;
            for (int i = 0; unloaded != null && i < unloaded.Count; i++)
                if (BackgroundResourceBridge.Settle(unloaded[i], "time jump")) ships++;
            return ships;
        }

        /// <summary>SpaceDust's gas scoops, which have no clock: the jump is gathered now
        /// (<see cref="GasScoops.WorkThroughJump"/>). Returns how many worked.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int RunGasScoops(double seconds)
        {
            int scoops = 0;
            List<Vessel> vessels = FlightGlobals.Vessels;
            for (int i = 0; vessels != null && i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v != null && !GhostMapPresence.IsGhostMapVessel(v.persistentId))
                    scoops += GasScoops.WorkThroughJump(v, seconds);
            }
            return scoops;
        }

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
        /// Runtime: called by every jump entry point right after the clock moves. Moves no clock of a
        /// ship that is there (class summary); remembers the span for the ships put back later, and
        /// passes the jump on to the mods that would not notice it, would share it out wrongly, or are
        /// not done with it when the next route or load comes to a ship.
        /// </summary>
        internal static void Apply(double preJumpUT, double postJumpUT, string jumpKind)
        {
            NoteJumpedSpan(preJumpUT, postJumpUT);
            SpawnedHarvesterRestore.CarryThroughJump();
            int labs = OweJumpToLoadedLabs(postJumpUT - preJumpUT);
            int modScenarios = ScenarioRunner.Instance != null
                ? RunModScenarios(ScenarioRunner.GetLoadedModules()) : 0;
            int backgroundShips = BackgroundResourceBridge.Available ? SettleUnloadedShips() : 0;
            int gasScoops = RunGasScoops(postJumpUT - preJumpUT);
            ParsekLog.Info(Tag,
                string.Format(ic,
                    "Converter jump policy ({0}): pre={1:F1} post={2:F1} working time for every ship here, " +
                    "loadedModLabs={3} modScenarios={4} spans={5} backgroundShips={6} gasScoops={7}",
                    jumpKind ?? "?", preJumpUT, postJumpUT, labs, modScenarios, jumpedSpans.Count, backgroundShips,
                    gasScoops));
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
        /// (<see cref="ModClockKey"/>). Only what was jumped after <paramref name="recordedUntil"/>
        /// counts: a jump inside the recording was working time for the ship. Returns the number of
        /// modules shifted and the largest amount of time removed.
        /// </summary>
        internal static int ShiftSpawnSnapshotModules(
            ConfigNode vesselNode, IList<KeyValuePair<double, double>> spans, double currentUT,
            double recordedUntil, Func<string, bool> isConverterModule, out double maxRemoved)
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
                        ? ShiftSpawnSnapshotClock(module, TimestampKey, spans, currentUT, recordedUntil) : 0.0;
                    string modKey = ModClockKey(name);
                    if (modKey != null)
                        removed = Math.Max(removed,
                            ShiftSpawnSnapshotClock(module, modKey, spans, currentUT,
                                Math.Max(workedUntil, recordedUntil)));
                    if (!(removed > 0.0))
                        continue;
                    maxRemoved = Math.Max(maxRemoved, removed);
                    shifted++;
                }
            }
            return shifted;
        }

        /// <summary>Pure: moves one clock of a spawning module; returns the time removed, 0 when it stays.
        /// Only what was jumped after <paramref name="workedUntil"/> counts, so a clock that marks when a
        /// cycle began, older than the module's last work, keeps its progress, and so does the catch-up
        /// a ship out of range still owed when its recording ended.</summary>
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
        /// <paramref name="source"/> is the recording the ship comes from, null for one a rewind held
        /// back. Not for a ship that was in the world until now (<c>stayedInWorld</c> on
        /// <see cref="VesselSpawner.RespawnVessel"/>).
        /// </summary>
        internal static void ApplyToSpawnSnapshot(ConfigNode spawnNode, string context, Recording source)
        {
            if (spawnNode == null || jumpedSpans.Count == 0)
                return;
            double now = Planetarium.GetUniversalTime();
            int stale = jumpedSpans.RemoveAll(s => s.Value > now + 1e-6);
            if (stale > 0)
                ParsekLog.Verbose(Tag,
                    string.Format(ic, "Converter jumped spans dropped behind the clock: count={0} ut={1:F1}",
                        stale, now));
            double recordedUntil = source != null ? source.EndUT : 0.0;
            int shifted = ShiftSpawnSnapshotModules(
                spawnNode, jumpedSpans, now, recordedUntil, IsConverterModuleName, out double maxRemoved);
            if (shifted > 0)
                ParsekLog.Info(Tag,
                    string.Format(ic,
                        "Converter jump policy (spawn): {0} vessel={1} modules={2} removed={3:F1} spans={4} ut={5:F1}",
                        context ?? "?", spawnNode.GetValue("name") ?? "?", shifted, maxRemoved,
                        jumpedSpans.Count, now));
            double background = BackgroundResourceBridge.ShiftSpawnState(spawnNode,
                clock => ComputeSpawnSnapshotTimestamp(Math.Max(clock, recordedUntil), jumpedSpans, now,
                        out double shiftedClock) == ShiftOutcome.Shifted
                    ? shiftedClock - Math.Max(clock, recordedUntil) : 0.0);
            if (background > 0.0)
                ParsekLog.Info(Tag,
                    string.Format(ic, "Background production clock shifted (spawn): {0} vessel={1} removed={2:F1} ut={3:F1}",
                        context ?? "?", spawnNode.GetValue("name") ?? "?", background, now));
        }
    }
}
