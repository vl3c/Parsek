using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>One live module of <see cref="ModPartModuleTable"/> on a recorded vessel, its
    /// state members resolved once.</summary>
    internal sealed class ModPartModuleEntry
    {
        internal Part part;
        internal PartModule module;
        internal int moduleIndex;
        internal ModPartModuleRow row;
        internal ModPartMember state;
        internal ModPartMember present;
        internal ModPartMember spin;

        /// <summary>The module's state now.</summary>
        internal ModPartStateRead ReadState()
        {
            if (state == null) return ModPartStateRead.Unreadable;
            return row.WithPresence(row.Classify(state.ReadText(module)),
                present != null ? present.ReadText(module) : null);
        }

        /// <summary>Whether the part's spin parts are commanded to turn; null when not readable.</summary>
        internal bool? ReadSpinning()
        {
            string raw = spin?.ReadText(module);
            return raw != null && bool.TryParse(raw, out bool on) ? on : (bool?)null;
        }
    }

    /// <summary>The tracking containers the table's modules write: the caller's own instances, one
    /// per event family.</summary>
    internal struct ModPartStateSets
    {
        internal HashSet<ulong> deployed;
        internal HashSet<uint> jettisonedShrouds;
        internal HashSet<uint> lightsOn;
        internal HashSet<uint> spinningParts;
        internal Dictionary<ulong, HeatLevel> heatLevels;

        internal static ModPartStateSets From(PartTrackingSets sets) => new ModPartStateSets
        {
            deployed = sets.deployedAnimateGenericModules,
            jettisonedShrouds = sets.jettisonedShrouds,
            lightsOn = sets.lightsOn,
            spinningParts = sets.spinningParts,
            heatLevels = sets.animateHeatLevels,
        };
    }

    /// <summary>
    /// The live side of <see cref="ModPartModuleTable"/>, shared by the active and the background
    /// recorder: which modules of a vessel the table covers (cached where the recorders cache
    /// engines, so a vessel without one pays a null check per poll), the poll, and the start seeds.
    /// A row writes into the tracking set its event family already has, so seeds, rails-span
    /// diffs, promotion and the terminal rules come from that family; only the spin has a set of
    /// its own (<see cref="PartTrackingSets.spinningParts"/>).
    /// </summary>
    internal static class ModPartModulePoll
    {
        /// <summary>
        /// Every covered module on the vessel, or null when there is none (always null on a stock
        /// install). A module whose state cannot be read is left out with one line.
        /// </summary>
        internal static List<ModPartModuleEntry> Cache(Vessel v, string logTag)
        {
            if (v == null || v.parts == null) return null;
            List<ModPartModuleEntry> result = null;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null || !HasTableModule(p)) continue;
                CollectPart(p, logTag, ref result);
            }
            if (result != null)
                ParsekLog.VerboseRateLimited(logTag, "mod-part-modules-cached-" + v.persistentId,
                    $"Mod part modules cached: vessel pid={v.persistentId} modules={result.Count} " +
                    $"[{Describe(result)}]", 5.0);
            return result;
        }

        private static bool HasTableModule(Part p)
        {
            for (int m = 0; p.Modules != null && m < p.Modules.Count; m++)
                if (p.Modules[m] != null && ModPartModuleTable.TryGetRow(p.Modules[m].moduleName, out _))
                    return true;
            return false;
        }

        private static void CollectPart(Part p, string logTag, ref List<ModPartModuleEntry> result)
        {
            List<string> names = ModuleNames(p);
            bool stockDeploy = FlightRecorder.HasDedicatedAnimateHandler(p);
            bool spinFound = false;
            for (int m = 0; m < p.Modules.Count; m++)
            {
                PartModule module = p.Modules[m];
                if (module == null || !ModPartModuleTable.TryGetOwningRow(names, m, stockDeploy, out ModPartModuleRow row))
                    continue;
                ModPartModuleEntry entry = BuildEntry(module, row, out string failure);
                if (entry == null)
                {
                    ParsekLog.WarnRateLimited(logTag, "mod-part-module-unreadable-" + row.moduleName,
                        $"Mod part module {row.moduleName} on '{p.partInfo?.name ?? "unknown"}' " +
                        $"pid={p.persistentId} has no {failure} (a version with another shape?); " +
                        "its state is not recorded", 60.0);
                    continue;
                }
                entry.part = p;
                entry.module = module;
                entry.moduleIndex = m;
                // The spin is one state per part, so one module reports it.
                if (spinFound) entry.spin = null;
                spinFound |= entry.spin != null;
                if (result == null) result = new List<ModPartModuleEntry>();
                result.Add(entry);
            }
        }

        /// <summary>The part's module names in order; an empty name stands for a missing module.</summary>
        internal static List<string> ModuleNames(Part p)
        {
            var names = new List<string>();
            if (p == null || p.Modules == null) return names;
            for (int m = 0; m < p.Modules.Count; m++)
                names.Add(p.Modules[m] != null ? p.Modules[m].moduleName ?? string.Empty : string.Empty);
            return names;
        }

        /// <summary>
        /// Resolves a row's members on a live module (any object, for tests); null with the missing
        /// member's name when the state cannot be read. A missing spin or presence member only
        /// drops that half.
        /// </summary>
        internal static ModPartModuleEntry BuildEntry(object module, ModPartModuleRow row, out string failure)
        {
            failure = null;
            var entry = new ModPartModuleEntry { row = row };
            if (row.family == ModPartStateFamily.HeatGlow)
            {
                if (module is IScalarModule) return entry;
                failure = "scalar";
                return null;
            }
            entry.state = ModPartMember.Resolve(module, row.stateField);
            if (entry.state == null)
            {
                failure = row.stateField;
                return null;
            }
            entry.present = ModPartMember.Resolve(module, row.presentField);
            entry.spin = ModPartMember.Resolve(module, row.spinField);
            return entry;
        }

        private static string Describe(List<ModPartModuleEntry> entries)
        {
            var parts = new List<string>();
            for (int i = 0; i < entries.Count && i < 12; i++)
                parts.Add($"{entries[i].part.partInfo?.name ?? "unknown"}:{entries[i].row.moduleName}");
            if (entries.Count > 12) parts.Add("...");
            return string.Join(", ", parts.ToArray());
        }

        /// <summary>
        /// Whether a covered deploy module poses the part, so its standalone ModuleAnimateGeneric
        /// is not recorded as a second deploy. A null list (stock) answers at once.
        /// </summary>
        internal static bool OwnsDeploy(List<ModPartModuleEntry> cached, Part p)
        {
            if (cached == null) return false;
            for (int i = 0; i < cached.Count; i++)
                if (cached[i].row.family == ModPartStateFamily.Deploy && ReferenceEquals(cached[i].part, p))
                    return true;
            return false;
        }

        /// <summary>The <see cref="OwnsDeploy(List{ModPartModuleEntry}, Part)"/> answer for a part
        /// read outside a poll (seeds, promotion): walks the part's modules.</summary>
        internal static bool OwnsDeploy(Part p) => FindDeployEntries(p) != null;

        /// <summary>The part's covered deploy modules, each with whether its state is at an end now;
        /// null when it has none.</summary>
        internal static List<KeyValuePair<int, bool>> ReadDeployModules(Part p)
        {
            List<ModPartModuleEntry> entries = FindDeployEntries(p);
            if (entries == null) return null;
            var result = new List<KeyValuePair<int, bool>>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                ModPartStateRead read = entries[i].ReadState();
                result.Add(new KeyValuePair<int, bool>(
                    entries[i].moduleIndex, read == ModPartStateRead.On || read == ModPartStateRead.Off));
            }
            return result;
        }

        internal static bool HasSpinModule(Part p)
        {
            List<ModPartModuleEntry> entries = FindDeployEntries(p);
            for (int i = 0; entries != null && i < entries.Count; i++)
                if (entries[i].spin != null) return true;
            return false;
        }

        private static List<ModPartModuleEntry> FindDeployEntries(Part p)
        {
            if (p == null || !HasTableModule(p)) return null;
            List<ModPartModuleEntry> entries = null;
            CollectPart(p, "Recorder", ref entries);
            entries?.RemoveAll(e => e.row.family != ModPartStateFamily.Deploy);
            return entries != null && entries.Count > 0 ? entries : null;
        }

        /// <summary>One poll of every cached module of the recorded vessel.</summary>
        internal static void Poll(
            Vessel v, List<ModPartModuleEntry> cached, ModPartStateSets sets, double ut, PartPollSink sink)
        {
            if (cached == null || v == null) return;
            for (int i = 0; i < cached.Count; i++)
            {
                ModPartModuleEntry e = cached[i];
                if (e.part == null || e.module == null) continue;
                ulong key = FlightRecorder.EncodeEngineKey(e.part.persistentId, e.moduleIndex);
                if (!sink.ShouldPollCachedModule(e.part, e.module, v, key, "mod-part-module")) continue;
                string partName = e.part.partInfo?.name ?? "unknown";

                PartEvent? evt = e.row.family == ModPartStateFamily.HeatGlow
                    ? CheckGlow(e, key, partName, sets, ut)
                    : CheckState(e.row, e.ReadState(), e.part.persistentId, e.moduleIndex, partName, sets, ut);
                Append(evt, e, sink);

                bool? spinning = e.ReadSpinning();
                if (spinning.HasValue)
                    Append(CheckSpinTransition(e.part.persistentId, partName, spinning.Value,
                        sets.spinningParts, ut), e, sink);
            }
        }

        private static PartEvent? CheckGlow(
            ModPartModuleEntry e, ulong key, string partName, ModPartStateSets sets, double ut)
        {
            if (!TryReadGlow(e.module, out float glow)) return null;
            return FlightRecorder.CheckAnimateHeatTransition(
                key, e.part.persistentId, partName, glow, sets.heatLevels, ut, e.moduleIndex);
        }

        /// <summary>The module's 0..1 glow through stock's IScalarModule; false when it is not a number.</summary>
        internal static bool TryReadGlow(object module, out float glow)
        {
            glow = 0f;
            var scalar = module as IScalarModule;
            if (scalar == null) return false;
            float raw = scalar.GetScalar;
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return false;
            glow = Math.Min(Math.Max(raw, 0f), 1f);
            return true;
        }

        private static void Append(PartEvent? evt, ModPartModuleEntry e, PartPollSink sink)
        {
            if (!evt.HasValue) return;
            sink.Events.Add(evt.Value);
            ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                $"pid={evt.Value.partPersistentId} midx={evt.Value.moduleIndex}{sink.LabelSuffix(e.row.moduleName)}");
        }

        /// <summary>
        /// Pure over the tracking sets: the event one reading writes, if any. No opinion and an
        /// unreadable state leave the last state standing.
        /// </summary>
        internal static PartEvent? CheckState(
            ModPartModuleRow row, ModPartStateRead read, uint pid, int moduleIndex, string partName,
            ModPartStateSets sets, double ut)
        {
            if (read != ModPartStateRead.On && read != ModPartStateRead.Off) return null;
            bool on = read == ModPartStateRead.On;
            switch (row.family)
            {
                case ModPartStateFamily.Deploy:
                    return FlightRecorder.CheckAnimationGroupTransition(
                        FlightRecorder.EncodeEngineKey(pid, moduleIndex), pid, partName, on,
                        sets.deployed, ut, moduleIndex);
                case ModPartStateFamily.Shroud:
                    // One way, like every shroud: the event says the panels are gone.
                    if (!on || !sets.jettisonedShrouds.Add(pid)) return null;
                    return Event(PartEventType.ShroudJettisoned, pid, partName, 0f, ut);
                case ModPartStateFamily.Light:
                    if (on ? !sets.lightsOn.Add(pid) : !sets.lightsOn.Remove(pid)) return null;
                    return Event(on ? PartEventType.LightOn : PartEventType.LightOff, pid, partName, 0f, ut);
                default:
                    return null;
            }
        }

        /// <summary>
        /// Pure: the spin's start or stop. Value 1 says the recorder saw the change, so playback
        /// ramps from it; a seed carries 0 (<see cref="PartEventType.ModuleSpinStarted"/>).
        /// </summary>
        internal static PartEvent? CheckSpinTransition(
            uint pid, string partName, bool spinning, HashSet<uint> spinningParts, double ut)
        {
            if (spinningParts == null) return null;
            if (spinning ? !spinningParts.Add(pid) : !spinningParts.Remove(pid)) return null;
            return Event(spinning ? PartEventType.ModuleSpinStarted : PartEventType.ModuleSpinStopped,
                pid, partName, 1f, ut);
        }

        private static PartEvent Event(PartEventType type, uint pid, string partName, float value, double ut)
            => new PartEvent { ut = ut, partPersistentId = pid, eventType = type, partName = partName, value = value };

        /// <summary>Primes the tracking sets with the state of every covered module of one part, so
        /// the first poll writes only a change and the seed events show the rest.</summary>
        internal static void SeedPart(Part p, PartTrackingSets tracking, string logTag)
        {
            if (p == null || tracking == null || !HasTableModule(p)) return;
            ModPartStateSets sets = ModPartStateSets.From(tracking);
            List<ModPartModuleEntry> entries = null;
            CollectPart(p, logTag, ref entries);
            if (entries == null) return;
            string partName = p.partInfo?.name ?? "unknown";
            for (int i = 0; i < entries.Count; i++)
            {
                ModPartModuleEntry e = entries[i];
                PartEvent? seeded = null;
                if (e.row.family != ModPartStateFamily.HeatGlow)
                    seeded = CheckState(e.row, e.ReadState(), p.persistentId, e.moduleIndex, partName, sets, 0.0);
                else if (TryReadGlow(e.module, out float glow))
                    seeded = FlightRecorder.CheckAnimateHeatTransition(
                        FlightRecorder.EncodeEngineKey(p.persistentId, e.moduleIndex), p.persistentId, partName,
                        glow, sets.heatLevels, 0.0, e.moduleIndex);
                PartEvent? spin = e.ReadSpinning() == true
                    ? CheckSpinTransition(p.persistentId, partName, true, sets.spinningParts, 0.0) : null;
                if (seeded.HasValue || spin.HasValue)
                    ParsekLog.Verbose(logTag,
                        $"Seeded mod part module: '{partName}' pid={p.persistentId} " +
                        $"midx={e.moduleIndex.ToString(CultureInfo.InvariantCulture)} module={e.row.moduleName} " +
                        $"state={(seeded.HasValue ? seeded.Value.eventType.ToString() : "rest")} spinning={spin.HasValue}");
            }
        }

        /// <summary>Whether a covered module of the part owns the family (no unreadable check).</summary>
        internal static bool OwnsFamily(Part p, ModPartStateFamily family)
        {
            if (p == null || !HasTableModule(p)) return false;
            List<string> names = ModuleNames(p);
            for (int m = 0; m < names.Count; m++)
                if (ModPartModuleTable.TryGetOwningRow(names, m, false, out ModPartModuleRow row) && row.family == family)
                    return true;
            return false;
        }
    }
}
