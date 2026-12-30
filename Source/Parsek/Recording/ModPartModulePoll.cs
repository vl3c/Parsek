using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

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
        internal ModPartMember broken;
        internal ModPartMember veto;
        /// <summary>A named shroud's panels on the live model; null for every other row.</summary>
        internal Transform[] panels;
        /// <summary>Deploy rows: the clip the module poses the part with, and the second one with it.</summary>
        internal string deployClip;
        internal string secondClip;
        /// <summary>The module's recorded clips (<see cref="ModPartModuleRow.clips"/>), or null.</summary>
        internal List<ModPartClipEntry> clips;
        /// <summary>Pose rows: the transforms the module moves (<see cref="ModPartModuleRow.poses"/>).</summary>
        internal List<ModPartPoseEntry> poses;
        /// <summary>The part's other modules playing this module's deploy clip, each with its state
        /// member; null for none (<see cref="ModPartModuleRow.SharedClipState"/>).</summary>
        internal List<KeyValuePair<PartModule, ModPartMember>> sharers;
        /// <summary>The clip's playing speed, for a shared clip and a
        /// <see cref="ModPartModuleRow.clipSpeedIsState"/> row; null, or a null answer, when it cannot be read.</summary>
        internal Func<float?> sharedClipSpeed;
        /// <summary><see cref="ModPartModuleRow.clipStartsState"/> rows: whether the clip runs now.</summary>
        internal Func<bool> deployClipPlaying;

        /// <summary>The live modules whose <see cref="deployClipPlaying"/> was seen running, which stays. Kept
        /// with the module and not with this entry, because a staging and a change of recorder read the
        /// part's modules again; a module loaded anew, its model back at rest, is not in it.</summary>
        private static readonly ConditionalWeakTable<object, object> StartedClips =
            new ConditionalWeakTable<object, object>();

        private bool ClipStarted()
        {
            if (module == null) return false;
            if (StartedClips.TryGetValue(module, out _)) return true;
            if (deployClipPlaying?.Invoke() != true) return false;
            StartedClips.Add(module, module.moduleName ?? string.Empty);
            return true;
        }

        /// <summary>The module's state now. A broken part has no opinion of its deploy state.</summary>
        internal ModPartStateRead ReadState()
        {
            if (state == null) return ModPartStateRead.Unreadable;
            if (ReadBroken() == true) return ModPartStateRead.NoOpinion;
            if (row.clipStartsState && ClipStarted())
                return ModPartStateRead.On;
            if (sharers != null)
            {
                bool any = row.Classify(state.ReadText(module)) == ModPartStateRead.On;
                for (int i = 0; !any && i < sharers.Count; i++)
                    any = row.Classify(sharers[i].Value.ReadText(sharers[i].Key)) == ModPartStateRead.On;
                return ModPartModuleRow.SharedClipState(any, sharedClipSpeed?.Invoke());
            }
            if (row.clipSpeedIsState)
                return ModPartModuleRow.SentClipState(row.Classify(state.ReadText(module)), sharedClipSpeed?.Invoke());
            ModPartStateRead read = row.WithVeto(row.WithPresence(row.Classify(state.ReadText(module)),
                present != null ? present.ReadText(module) : null), veto?.ReadText(module));
            return read == ModPartStateRead.On && panels != null && AnyPanelKept(part, panels)
                ? ModPartStateRead.Off : read;
        }

        /// <summary>The state a recording that starts now begins with
        /// (<see cref="ModPartModuleRow.stateLagsClip"/>).</summary>
        internal ModPartStateRead ReadSeedState()
            => row.stateLagsClip && state != null ? row.Classify(state.ReadText(module)) : ReadState();

        /// <summary>Whether one of the panels is still in sight on the part. The module unparents a
        /// panel it throws and switches off the ones of a part that starts without them.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool AnyPanelKept(Part p, Transform[] panels)
        {
            for (int i = 0; panels != null && i < panels.Length; i++)
                if (panels[i] != null && panels[i].gameObject.activeSelf && panels[i].IsChildOf(p.transform)) return true;
            return false;
        }

        /// <summary>Whether one of the module's clips is this one.</summary>
        internal bool Plays(string clip)
        {
            if (string.IsNullOrEmpty(clip)) return false;
            bool plays = clip == deployClip || clip == secondClip;
            for (int c = 0; !plays && clips != null && c < clips.Count; c++) plays = clips[c].clipName == clip;
            return plays;
        }

        /// <summary>Whether the part's spin parts are commanded to turn; null when not readable.</summary>
        internal bool? ReadSpinning() => ModPartModuleRow.ReadsTurning(spin?.ReadText(module));

        /// <summary>Whether the part is broken; null for a module that cannot break.</summary>
        internal bool? ReadBroken() => row.ReadsBroken(broken?.ReadText(module));
    }

    /// <summary>One recorded clip of a covered module: its row, slot and members, resolved once.</summary>
    internal sealed class ModPartClipEntry
    {
        internal int slot;
        internal ModClipRow row;
        internal string clipName;
        /// <summary>Held clips: the level or flag member, and the level that means the clip's end.</summary>
        internal ModPartMember level;
        internal float limit = 1f;
        /// <summary>Held clips with a flag: the level of a set flag, from the part's own percent.</summary>
        internal ModPartMember flagPercent;
        /// <summary>PlayOnce clips: the model's animations holding the clip, and whether it played at
        /// the last poll.</summary>
        internal Animation[] animations;
        internal bool playing;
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
        internal HashSet<uint> brokenDeployables;
        internal Dictionary<ulong, float> clipLevels;
        internal Dictionary<ulong, float> poseTargets;
        internal Dictionary<ulong, float> lamps;

        internal static ModPartStateSets From(PartTrackingSets sets) => new ModPartStateSets
        {
            deployed = sets.deployedAnimateGenericModules,
            jettisonedShrouds = sets.jettisonedShrouds,
            lightsOn = sets.lightsOn,
            spinningParts = sets.spinningParts,
            heatLevels = sets.animateHeatLevels,
            brokenDeployables = sets.brokenDeployables,
            clipLevels = sets.modClipLevels,
            poseTargets = sets.modPoseTargets,
            lamps = sets.modLamps,
        };
    }

    /// <summary>
    /// The live side of <see cref="ModPartModuleTable"/>, shared by the active and the background
    /// recorder: which modules of a vessel the table covers (cached where the recorders cache
    /// engines, so a vessel without one pays a null check per poll), the poll, and the start seeds.
    /// A row writes into the tracking set its event family already has, so seeds, rails-span
    /// diffs, promotion and the terminal rules come from that family; only the spin, the held
    /// clips, the poses and the lamps have containers of their own (<see cref="PartTrackingSets.spinningParts"/>,
    /// <see cref="PartTrackingSets.modClipLevels"/>, <see cref="PartTrackingSets.modPoseTargets"/>,
    /// <see cref="PartTrackingSets.modLamps"/>).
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
                if (p.Modules[m] != null && ModPartModuleTable.Covers(p.Modules[m].moduleName, p.partInfo?.name))
                    return true;
            return false;
        }

        private static void CollectPart(Part p, string logTag, ref List<ModPartModuleEntry> result)
        {
            List<string> names = ModuleNames(p);
            List<string> deployClips = DeployClips(p, names);
            bool stockDeploy = FlightRecorder.StockPosesDeploy(p);
            bool spinFound = false;
            int stockLamp = ModPartLamps.StockLampIndex(p);
            for (int m = 0; m < p.Modules.Count; m++)
            {
                PartModule module = p.Modules[m];
                if (module == null) continue;
                ModPartModuleRow[] rows = ModPartModuleTable.RowsOf(names[m]);
                for (int r = 0; r < rows.Length; r++)
                {
                    if (!ModPartModuleTable.TryGetOwningRow(
                        names, m, rows[r].family, stockDeploy, out ModPartModuleRow row, deployClips)) continue;
                    if (row.clipSpeedIsState && IsOneWay(row, module)) continue;
                    if (row.family == ModPartStateFamily.Lamp && (m == stockLamp || !row.IsLampOf(p.partInfo?.name))) continue;
                    ModPartModuleEntry entry = BuildEntry(module, row, out string failure);
                    if (entry == null)
                    {
                        ParsekLog.WarnRateLimited(logTag, "mod-part-module-unreadable-" + row.moduleName,
                            $"Mod part module {row.moduleName} on '{p.partInfo?.name ?? "unknown"}' " +
                            $"pid={p.persistentId} has no {failure} (a version with another shape?); " +
                            "its state is not recorded", 60.0);
                        continue;
                    }
                    // A module whose config names no transform moves nothing.
                    if (row.family == ModPartStateFamily.Pose && entry.poses == null) continue;
                    int firstPose = ModPartPoses.FirstOrdinal(names, m);
                    for (int i = 0; entry.poses != null && i < entry.poses.Count; i++)
                        entry.poses[i].ordinal += firstPose;
                    entry.part = p;
                    entry.module = module;
                    entry.moduleIndex = m;
                    if (row.family == ModPartStateFamily.Deploy)
                    {
                        entry.deployClip = deployClips[m];
                        entry.secondClip = ResolveSecondClip(row, module);
                    }
                    // The spin is one state per part, so one module reports it.
                    if (spinFound) entry.spin = null;
                    spinFound |= entry.spin != null;
                    if (entry.clips != null && ClipHolder(names, stockDeploy) != m)
                    {
                        ParsekLog.VerboseRateLimited(logTag, "mod-part-clips-second-module-" + p.persistentId + "-" + m,
                            $"Mod part clips of {row.moduleName} on '{p.partInfo?.name ?? "unknown"}' " +
                            $"pid={p.persistentId} midx={m.ToString(CultureInfo.InvariantCulture)} not recorded: " +
                            "an earlier deploy module of the part holds the clip slots", 60.0);
                        entry.clips = null;
                    }
                    if (row.transformField != null) entry.panels = FindPanels(p, module, row);
                    BindClipAnimations(p, entry.clips);
                    if (row.clipStartsState) entry.deployClipPlaying = BindClipPlaying(p, entry.deployClip);
                    BindSharers(p, names, entry, logTag);
                    if (result == null) result = new List<ModPartModuleEntry>();
                    result.Add(entry);
                }
            }
        }

        /// <summary>
        /// Pure: the module whose <see cref="ModPartModuleRow.clips"/> are the part's, or -1. A
        /// <see cref="PartEventType.ModuleClipPlayed"/> event carries the part and the slot but no
        /// module, so one module per part records clips: the first deploy module that has any, else the
        /// one that has nothing but a level. The ghost builder takes its clips from the same one.
        /// </summary>
        internal static int ClipHolder(IList<string> moduleNames, bool stockDeploy)
        {
            for (int i = 0; i < moduleNames.Count; i++)
                if (ModPartModuleTable.TryGetOwningRow(
                        moduleNames, i, ModPartStateFamily.Deploy, stockDeploy, out ModPartModuleRow row)
                    && row.clips != null) return i;
            for (int i = 0; i < moduleNames.Count; i++)
                if (ModPartModuleTable.TryGetOwningRow(moduleNames, i, ModPartStateFamily.Level, stockDeploy, out _)) return i;
            return -1;
        }

        /// <summary>Pure: whether the part's clip of that slot follows how full its tanks are.</summary>
        internal static bool IsFillClip(IList<string> moduleNames, bool stockDeploy, int slot)
        {
            int holder = ClipHolder(moduleNames, stockDeploy);
            return holder >= 0
                && ModPartModuleTable.TryGetRow(moduleNames[holder], ModPartStateFamily.Level, out ModPartModuleRow row)
                && slot >= 0 && slot < row.clips.Length && row.clips[slot].fillLevel;
        }

        /// <summary>The transforms the named shroud's config names, on the live model; null for a
        /// part without one.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Transform[] FindPanels(Part p, PartModule module, ModPartModuleRow row)
            => p.partTransform != null ? p.FindModelTransforms(ModPartMember.ReadText(module, row.transformField)) : null;

        /// <summary>Marks, in a snapshot of the live vessel, the named shrouds flagged as jettisoned
        /// whose panel is still on (<see cref="ModPartModuleRow.PanelKeptKey"/>). Never throws.</summary>
        internal static void StampKeptPanels(Vessel v, ConfigNode vesselNode)
        {
            for (int i = 0; v != null && v.parts != null && i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null || !HasTableModule(p)) continue;
                try
                {
                    List<string> names = ModuleNames(p);
                    for (int m = 0; m < names.Count; m++)
                    {
                        ModPartModuleRow row = Array.Find(ModPartModuleTable.RowsOf(names[m]), r => r.transformField != null);
                        if (row == null || row.Classify(ModPartMember.ReadText(p.Modules[m], row.stateField)) != ModPartStateRead.On
                            || !ModPartModuleEntry.AnyPanelKept(p, FindPanels(p, p.Modules[m], row))) continue;
                        bool stamped = ApplyPanelStamp(vesselNode, p.persistentId, m, names[m]);
                        ParsekLog.Verbose("Snapshot", $"Named shroud still on: '{p.partInfo?.name ?? "unknown"}' " +
                            $"pid={p.persistentId} midx={m.ToString(CultureInfo.InvariantCulture)} module={names[m]} " +
                            $"says jettisoned, its panel is in sight, stamped={stamped}");
                    }
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn("Snapshot", $"Named shroud stamp failed for part pid={p.persistentId}: " +
                        $"{ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        /// <summary>Pure: writes the stamp on the part's MODULE at the index; false when the snapshot
        /// has no such module.</summary>
        internal static bool ApplyPanelStamp(ConfigNode vesselNode, uint partPid, int moduleIndex, string moduleName)
        {
            string pid = partPid.ToString(CultureInfo.InvariantCulture);
            ConfigNode part = vesselNode == null ? null
                : Array.Find(vesselNode.GetNodes("PART"), n => n.GetValue("persistentId")?.Trim() == pid);
            ConfigNode[] modules = part?.GetNodes("MODULE");
            if (modules == null || moduleIndex >= modules.Length || modules[moduleIndex].GetValue("name") != moduleName)
                return false;
            modules[moduleIndex].SetValue(ModPartModuleRow.PanelKeptKey, "True", true);
            return true;
        }

        /// <summary>
        /// Gives the owner of a clip several start-marked modules play the others' state members.
        /// One that names another clip (it owns a row itself), or whose state cannot be read, is left
        /// out with a line.
        /// </summary>
        private static void BindSharers(Part p, List<string> names, ModPartModuleEntry entry, string logTag)
        {
            if (!entry.row.startMarked || entry.row.ownClip)
            {
                if (entry.row.clipSpeedIsState) entry.sharedClipSpeed = BindClipSpeed(p, entry.deployClip);
                return;
            }
            string clip = entry.deployClip;
            int left = 0;
            for (int m = entry.moduleIndex + 1; m < names.Count; m++)
            {
                if (!ModPartModuleTable.SharesDeployClip(names[m])
                    || !ModPartModuleTable.TryGetRow(names[m], ModPartStateFamily.Deploy, out ModPartModuleRow row))
                    continue;
                PartModule module = p.Modules[m];
                ModPartMember state = ModPartMember.Resolve(module, row.stateField);
                if (state == null
                    || !string.Equals(clip, DeployClipOf(row, module), StringComparison.Ordinal))
                {
                    left++;
                    continue;
                }
                if (entry.sharers == null) entry.sharers = new List<KeyValuePair<PartModule, ModPartMember>>();
                entry.sharers.Add(new KeyValuePair<PartModule, ModPartMember>(module, state));
            }
            if (entry.sharers != null) entry.sharedClipSpeed = BindClipSpeed(p, clip);
            if (entry.sharers == null && left == 0) return;
            ParsekLog.VerboseRateLimited(logTag, "mod-part-module-shared-clip-" + p.persistentId,
                $"Mod part clip '{clip}' on '{p.partInfo?.name ?? "unknown"}' pid={p.persistentId} is " +
                $"midx={entry.moduleIndex}'s: shared with {entry.sharers?.Count ?? 0} module(s), {left} left out, " +
                $"speed={(entry.sharedClipSpeed != null ? "read" : "not readable")}", 60.0);
        }

        /// <summary>A reader of the clip's playing speed on the live model; null when the model has none.</summary>
        private static Func<float?> BindClipSpeed(Part p, string clip)
        {
            try
            {
                AnimationState state = FindClipState(p, clip);
                if (state == null) return null;
                return () => ReadClipSpeed(state);
            }
            catch (Exception ex)
            {
                // The flags still answer; a part without a model must not stop the recorder.
                ParsekLog.VerboseRateLimited("Recorder", "mod-part-clip-speed-" + clip,
                    $"Mod part clip '{clip}': no animation to read ({ex.GetType().Name})", 60.0);
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static AnimationState FindClipState(Part p, string clip)
        {
            Animation[] animations = p.FindModelAnimators(clip);
            return animations != null && animations.Length > 0 && animations[0] != null ? animations[0][clip] : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float? ReadClipSpeed(AnimationState state) => state != null ? state.speed : (float?)null;

        /// <summary>
        /// Finds the animations of the play-once clips and notes which play already, so a clip
        /// running when the recording (or a re-read after a staging) starts writes no event.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BindClipAnimations(Part p, List<ModPartClipEntry> clips)
        {
            for (int c = 0; clips != null && c < clips.Count; c++)
            {
                if (clips[c].row.kind != ModClipKind.PlayOnce) continue;
                clips[c].animations = p.FindModelAnimators(clips[c].clipName);
                clips[c].playing = IsClipPlaying(clips[c]);
            }
        }

        /// <summary>A reader of whether the clip runs on the live model; null when the model has none.</summary>
        private static Func<bool> BindClipPlaying(Part p, string clip)
        {
            if (string.IsNullOrEmpty(clip)) return null;
            var entries = new List<ModPartClipEntry>
            {
                new ModPartClipEntry { clipName = clip, row = new ModClipRow { kind = ModClipKind.PlayOnce } },
            };
            try
            {
                BindClipAnimations(p, entries);
            }
            catch (Exception ex)
            {
                // The flag still answers; a part without a model must not stop the recorder.
                ParsekLog.VerboseRateLimited("Recorder", "mod-part-clip-playing-" + clip,
                    $"Mod part clip '{clip}': no animation to read ({ex.GetType().Name})", 60.0);
                return null;
            }
            return () => IsClipPlaying(entries[0]);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsClipPlaying(ModPartClipEntry clip)
        {
            for (int a = 0; clip.animations != null && a < clip.animations.Length; a++)
                if (clip.animations[a] != null && clip.animations[a].IsPlaying(clip.clipName)) return true;
            return false;
        }

        /// <summary>The clip a deploy row plays: the module's own config field, else the row's name.</summary>
        internal static string DeployClipOf(ModPartModuleRow row, object module)
        {
            string fromField = row.clipField != null ? ModPartMember.ReadText(module, row.clipField) : null;
            return string.IsNullOrEmpty(fromField) ? row.clipName : fromField;
        }

        /// <summary>The deploy clip of each module of the part; null for a module without a Deploy row.</summary>
        internal static List<string> DeployClips(Part p, List<string> names)
        {
            var clips = new List<string>(names.Count);
            for (int m = 0; m < names.Count; m++)
                clips.Add(ModPartModuleTable.TryGetRow(names[m], ModPartStateFamily.Deploy, out ModPartModuleRow row)
                    ? DeployClipOf(row, p.Modules[m]) : null);
            return clips;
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
        /// member's name when the state cannot be read. A missing spin, presence, break or clip
        /// member only drops that half.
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
            if (row.family == ModPartStateFamily.Pose)
            {
                entry.poses = ModPartPoses.BuildEntries(module, row, out failure);
                return failure == null || entry.poses != null ? entry : null;
            }
            if (row.family == ModPartStateFamily.Level)
            {
                entry.clips = BuildClipEntries(module, row);
                failure = entry.clips == null ? row.clips[0].clipField : null;
                return entry.clips != null ? entry : null;
            }
            entry.state = ModPartMember.Resolve(module, row.stateField);
            if (entry.state == null && !row.clipsOnly)
            {
                failure = row.stateField;
                return null;
            }
            entry.present = ModPartMember.Resolve(module, row.presentField);
            entry.spin = ModPartMember.Resolve(module, row.spinField);
            entry.broken = ModPartMember.Resolve(module, row.brokenField);
            entry.veto = ModPartMember.Resolve(module, row.vetoField);
            entry.clips = BuildClipEntries(module, row);
            return entry;
        }

        /// <summary>The row's clips the recorder watches on this module: those its config names, less
        /// the ones that follow the deploy events and a one-way clip on a module that deploys.</summary>
        private static List<ModPartClipEntry> BuildClipEntries(object module, ModPartModuleRow row)
        {
            List<ModPartClipEntry> clips = null;
            for (int c = 0; row.clips != null && c < row.clips.Length; c++)
            {
                ModClipRow clip = row.clips[c];
                if (clip.kind == ModClipKind.DeployLoop
                    || !TryResolveClip(row, clip, module, out string clipName)) continue;
                var entry = new ModPartClipEntry { slot = c, row = clip, clipName = clipName };
                if (clip.kind == ModClipKind.Held && !clip.fillLevel)
                {
                    entry.level = ModPartMember.Resolve(module, clip.flagField ?? clip.levelField);
                    if (entry.level == null) continue;
                    entry.limit = ResolveClipLimit(module, clip);
                    entry.flagPercent = ModPartMember.Resolve(module, clip.flagPercentField);
                }
                if (clips == null) clips = new List<ModPartClipEntry>();
                clips.Add(entry);
            }
            return clips;
        }

        /// <summary>Whether the module has the row's clip at all, and its name. The recorder and the
        /// ghost builder both ask here, so a slot means one clip on both sides.</summary>
        internal static bool TryResolveClip(ModPartModuleRow row, ModClipRow clip, object module, out string clipName)
        {
            clipName = clip.clipField != null ? ModPartMember.ReadText(module, clip.clipField) : clip.clipName;
            if (clip.clipSuffix != null && !string.IsNullOrEmpty(clipName)) clipName += clip.clipSuffix;
            return !string.IsNullOrEmpty(clipName) && (!clip.oneWayOnly || IsOneWay(row, module))
                && (clip.flagGate == null || ReadsTrue(module, clip.flagGate));
        }

        private static bool ReadsTrue(object module, string field)
            => string.Equals(ModPartMember.ReadText(module, field), "True", StringComparison.OrdinalIgnoreCase);

        /// <summary>Whether the module has no deploy pose: it only ever plays its clip once, or it is of a
        /// <see cref="ModPartModuleRow.clipSpeedIsState"/> row and names no clip.</summary>
        internal static bool IsOneWay(ModPartModuleRow row, object module)
            => (row.oneWayField != null && ReadsTrue(module, row.oneWayField))
                || (row.clipSpeedIsState && string.IsNullOrEmpty(DeployClipOf(row, module)));

        /// <summary>The second clip the module's deploy plays with its first
        /// (<see cref="ModPartModuleRow.secondClipField"/>); null for none.</summary>
        internal static string ResolveSecondClip(ModPartModuleRow row, object module)
        {
            if (row.secondClipField == null
                || (row.secondClipFlag != null && !ReadsTrue(module, row.secondClipFlag))) return null;
            string clip = ModPartMember.ReadText(module, row.secondClipField);
            return string.IsNullOrEmpty(clip) ? null : clip;
        }

        /// <summary>The level that means a held clip's end; the row's own when the module names none.</summary>
        internal static float ResolveClipLimit(object module, ModClipRow clip)
            => clip.limitField != null && ModPartMember.TryReadFloat(module, clip.limitField, out float limit)
                && limit > 0f ? limit : clip.limit;

        /// <summary>A held clip's level now, 0 to 1; null when not readable.</summary>
        private static float? ReadClipLevel(ModPartClipEntry clip, object module)
            => clip.row.fillLevel ? ReadFillLevel(module as PartModule) : ResolveClipLevel(clip.level?.ReadText(module), clip.row.flagField != null, clip.limit,
                clip.row.levelStart, ResolvePercent(clip.flagPercent?.ReadText(module)));

        /// <summary>How full the module's part is: all its resources together, as the module adds them.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float? ReadFillLevel(PartModule module)
        {
            Part p = module != null ? module.part : null;
            if (p == null || p.Resources == null) return null;
            double amount = 0.0, most = 0.0;
            for (int i = 0; i < p.Resources.Count; i++)
            {
                amount += p.Resources[i].amount;
                most += p.Resources[i].maxAmount;
            }
            return FillLevel(amount, most);
        }

        /// <summary>Pure: the share of a tank, 0 to 1; null for one that holds nothing at all.</summary>
        internal static float? FillLevel(double amount, double most)
            => most > 0.0 && !double.IsNaN(amount) ? (float)Math.Min(Math.Max(amount / most, 0.0), 1.0) : (float?)null;

        /// <summary>Pure: a held clip's level, 0 to 1, from its member's text; null when unreadable.</summary>
        internal static float? ResolveClipLevel(
            string raw, bool isFlag, float limit, float levelStart = 0f, float flagLevel = 1f)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            if (isFlag) return bool.TryParse(raw, out bool on) ? (on ? flagLevel : 0f) : (float?)null;
            if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
                || float.IsNaN(number) || !(limit > 0f)) return null;
            return Math.Min(Math.Max((number - levelStart) / limit, 0f), 1f);
        }

        /// <summary>Pure: a saved percent as a share of the clip; the whole clip when there is none.</summary>
        internal static float ResolvePercent(string raw)
            => float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float percent)
                && !float.IsNaN(percent) ? Math.Min(Math.Max(percent * 0.01f, 0f), 1f) : 1f;

        private static string Describe(List<ModPartModuleEntry> entries)
        {
            var parts = new List<string>();
            for (int i = 0; i < entries.Count && i < 12; i++)
                parts.Add($"{entries[i].part.partInfo?.name ?? "unknown"}:{entries[i].row.moduleName}");
            if (entries.Count > 12) parts.Add("...");
            return string.Join(", ", parts.ToArray());
        }

        /// <summary>
        /// Whether a covered deploy module poses the part, so its stock ModuleDeployablePart, which
        /// then has no clip, records no state. A null list (stock) answers at once.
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
        internal static bool OwnsDeploy(Part p) => FindEntries(p, ModPartStateFamily.Deploy) != null;

        /// <summary>
        /// Whether a covered deploy module of the part plays this clip, so a ModuleAnimateGeneric that
        /// names it too is not recorded as a second deploy. One with a clip of its own (a launch
        /// tower's lean beside its release, a lamp) is.
        /// </summary>
        internal static bool OwnsClip(List<ModPartModuleEntry> cached, Part p, string clip)
        {
            for (int i = 0; cached != null && i < cached.Count; i++)
                if (cached[i].row.family == ModPartStateFamily.Deploy && ReferenceEquals(cached[i].part, p)
                    && cached[i].Plays(clip)) return true;
            return false;
        }

        /// <summary>The <see cref="OwnsClip(List{ModPartModuleEntry}, Part, string)"/> answer for a
        /// part read outside a poll, or a prefab.</summary>
        internal static bool OwnsClip(Part p, string clip) => OwnsClip(FindEntries(p, ModPartStateFamily.Deploy), p, clip);

        /// <summary>Whether the part's covered modules pose it although it has a stock deploy
        /// handler (<see cref="FlightRecorder.StockPosesDeploy"/>), whose saved state then says nothing.</summary>
        internal static bool PosesInStockPlace(Part p)
            => OwnsFamily(p, ModPartStateFamily.Deploy) && FlightRecorder.HasDedicatedAnimateHandler(p)
                && !FlightRecorder.StockPosesDeploy(p);

        /// <summary>The part's covered deploy modules, each with whether its state is at an end now;
        /// null when it has none.</summary>
        internal static List<KeyValuePair<int, bool>> ReadDeployModules(Part p)
        {
            List<ModPartModuleEntry> entries = FindEntries(p, ModPartStateFamily.Deploy);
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

        /// <summary>The part's covered deploy modules, live or on a prefab; null when it has none.</summary>
        internal static List<ModPartModuleEntry> DeployModules(Part p) => FindEntries(p, ModPartStateFamily.Deploy);

        internal static bool HasSpinModule(Part p)
        {
            if (OwnsFamily(p, ModPartStateFamily.Spin)) return true;
            List<ModPartModuleEntry> entries = FindEntries(p, ModPartStateFamily.Deploy);
            for (int i = 0; entries != null && i < entries.Count; i++)
                if (entries[i].spin != null) return true;
            return false;
        }

        internal static bool HasBreakModule(Part p)
        {
            List<ModPartModuleEntry> entries = FindEntries(p, ModPartStateFamily.Deploy);
            for (int i = 0; entries != null && i < entries.Count; i++)
                if (entries[i].broken != null) return true;
            return false;
        }

        /// <summary>The slot and limit of each held clip of the part whose level the module saves; null
        /// for none. At most one module of the part has clips (<see cref="ClipHolder"/>).</summary>
        internal static List<KeyValuePair<int, float>> SavedClipLimits(Part p)
        {
            List<ModPartModuleEntry> entries = FindEntries(p, ModPartStateFamily.Deploy)
                ?? FindEntries(p, ModPartStateFamily.Level);
            List<ModPartClipEntry> clips = null;
            for (int i = 0; entries != null && clips == null && i < entries.Count; i++)
                clips = entries[i].clips;
            List<KeyValuePair<int, float>> result = null;
            for (int c = 0; clips != null && c < clips.Count; c++)
            {
                if (clips[c].row.levelField == null && !clips[c].row.fillLevel) continue;
                if (result == null) result = new List<KeyValuePair<int, float>>();
                result.Add(new KeyValuePair<int, float>(clips[c].slot, clips[c].limit));
            }
            return result;
        }

        /// <summary>The numbers of the part's lamps beside its stock one; null for none.</summary>
        internal static List<int> LampNumbers(Part p)
        {
            if (p == null || !HasTableModule(p)) return null;
            List<ModPartModuleEntry> entries = null;
            CollectPart(p, "Recorder", ref entries);
            entries?.RemoveAll(e => e.row.family != ModPartStateFamily.Lamp);
            return entries != null && entries.Count > 0
                ? entries.ConvertAll(e => ModPartLamps.Number(e.moduleIndex)) : null;
        }

        /// <summary>The ordinals of the part's recorded poses; null for none.</summary>
        internal static List<int> PoseOrdinals(Part p)
        {
            if (p == null || !HasTableModule(p)) return null;
            List<ModPartModuleEntry> entries = null;
            CollectPart(p, "Recorder", ref entries);
            List<int> result = null;
            for (int e = 0; entries != null && e < entries.Count; e++)
                for (int i = 0; entries[e].poses != null && i < entries[e].poses.Count; i++)
                {
                    if (result == null) result = new List<int>();
                    result.Add(entries[e].poses[i].ordinal);
                }
            return result;
        }

        private static List<ModPartModuleEntry> FindEntries(Part p, ModPartStateFamily family)
        {
            if (p == null || !HasTableModule(p)) return null;
            List<ModPartModuleEntry> entries = null;
            CollectPart(p, "Recorder", ref entries);
            entries?.RemoveAll(e => e.row.family != family);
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

                Append(CheckBroken(e, partName, sets, ut), e, sink);
                PartEvent? evt = e.row.family == ModPartStateFamily.HeatGlow
                    ? CheckGlow(e, key, partName, sets, ut)
                    : e.row.family == ModPartStateFamily.Lamp ? ModPartLamps.Check(e, partName, sets.lamps, ut)
                    : CheckState(e.row, e.ReadState(), e.part.persistentId, e.moduleIndex, partName, sets, ut);
                Append(evt, e, sink);

                bool? spinning = e.ReadSpinning();
                if (spinning.HasValue)
                    Append(CheckSpinTransition(e.part.persistentId, partName, spinning.Value,
                        sets.spinningParts, ut), e, sink);
                for (int c = 0; e.clips != null && c < e.clips.Count; c++)
                    Append(PollClip(e.clips[c], e.module, e.part.persistentId, partName, sets, ut), e, sink);
                for (int n = 0; e.poses != null && n < e.poses.Count; n++)
                    Append(ModPartPoses.PollTarget(
                        e.poses[n], e.module, e.part.persistentId, partName, sets.poseTargets, ut), e, sink);
            }
        }

        /// <summary>
        /// Writes every pose target still waiting (<see cref="ModPoseRow.settleSeconds"/>,
        /// <see cref="ModPoseRow.spacingSeconds"/>), dated where it was seen. For the hand-over to the background recorder, which takes the live target as known.
        /// </summary>
        internal static void WritePendingPoses(
            List<ModPartModuleEntry> cached, Dictionary<ulong, float> poseTargets, PartPollSink sink)
        {
            for (int m = 0; cached != null && m < cached.Count; m++)
            {
                ModPartModuleEntry e = cached[m];
                for (int n = 0; e.poses != null && e.part != null && n < e.poses.Count; n++)
                    Append(ModPartPoses.TakePending(e.poses[n], e.part.persistentId,
                        e.part.partInfo?.name ?? "unknown", poseTargets), e, sink);
            }
        }

        private static PartEvent? CheckBroken(
            ModPartModuleEntry e, string partName, ModPartStateSets sets, double ut)
        {
            bool? broken = e.ReadBroken();
            if (!broken.HasValue) return null;
            return CheckBrokenTransition(e.part.persistentId, e.moduleIndex, partName, broken.Value,
                !broken.Value && e.ReadState() == ModPartStateRead.On, sets, ut);
        }

        /// <summary>
        /// Pure: the part broke or was repaired, by stock panels' own rules
        /// (<see cref="FlightRecorder.CheckDeployableBrokenTransition"/>): the break drops the deploy
        /// state silently and the repair writes DeployableRetracted. A part repaired while it stands
        /// deployed, which a stock panel cannot, writes only the DeployableExtended the state poll
        /// that follows gives it.
        /// </summary>
        internal static PartEvent? CheckBrokenTransition(
            uint pid, int moduleIndex, string partName, bool broken, bool deployed, ModPartStateSets sets, double ut)
        {
            if (sets.brokenDeployables == null) return null;
            PartEvent? evt = FlightRecorder.CheckDeployableBrokenTransition(
                pid, partName, broken, sets.brokenDeployables, null, ut);
            if (broken) sets.deployed?.Remove(FlightRecorder.EncodeEngineKey(pid, moduleIndex));
            return !broken && deployed ? null : evt;
        }

        internal static PartEvent? PollClip(
            ModPartClipEntry clip, object module, uint pid, string partName, ModPartStateSets sets, double ut,
            bool seed = false)
        {
            if (clip.row.kind == ModClipKind.PlayOnce)
                return CheckClipStart(clip, IsClipPlaying(clip), pid, partName, ut);
            float? level = ReadClipLevel(clip, module);
            if (clip.row.runsToEnd && level.HasValue && sets.clipLevels != null
                && sets.clipLevels.TryGetValue(FlightRecorder.EncodeEngineKey(pid, clip.slot), out float last)
                && ModClipEvents.IsRunning(last) && ModClipEvents.IsRunning(level.Value)) return null;
            return level.HasValue
                ? CheckClipLevel(pid, clip.slot, partName, level.Value, sets.clipLevels, ut,
                    clip.row.fillLevel && !seed ? ModClipEvents.FillStep : ModClipEvents.LevelEpsilon) : null;
        }

        /// <summary>Pure over the entry: a play-once clip started. One event per run, at its start.</summary>
        internal static PartEvent? CheckClipStart(
            ModPartClipEntry clip, bool playing, uint pid, string partName, double ut)
        {
            bool started = playing && !clip.playing;
            clip.playing = playing;
            if (!started) return null;
            PartEvent evt = Event(PartEventType.ModuleClipPlayed, pid, partName, ModClipEvents.PlayedOnce, ut);
            evt.moduleIndex = clip.slot;
            return evt;
        }

        /// <summary>Pure over the levels: a held clip was sent to another level. Rest (0) is no entry. A
        /// level that runs counts by <paramref name="step"/>, and at both its ends.</summary>
        internal static PartEvent? CheckClipLevel(
            uint pid, int slot, string partName, float level, Dictionary<ulong, float> clipLevels, double ut,
            float step = ModClipEvents.LevelEpsilon)
        {
            if (clipLevels == null) return null;
            ulong key = FlightRecorder.EncodeEngineKey(pid, slot);
            clipLevels.TryGetValue(key, out float last);
            float moved = Math.Abs(level - last);
            bool atEnd = level < ModClipEvents.LevelEpsilon || level > 1f - ModClipEvents.LevelEpsilon;
            if (moved < ModClipEvents.LevelEpsilon || (moved < step && !atEnd)) return null;
            ModClipEvents.SetLevel(clipLevels, key, level);
            PartEvent evt = Event(PartEventType.ModuleClipPlayed, pid, partName, level, ut);
            evt.moduleIndex = slot;
            return evt;
        }

        private static PartEvent? CheckGlow(
            ModPartModuleEntry e, ulong key, string partName, ModPartStateSets sets, double ut)
        {
            if (!TryReadGlow(e.module, out float glow)) return null;
            return FlightRecorder.CheckAnimateHeatTransition(
                key, e.part.persistentId, partName, glow, sets.heatLevels, ut, e.moduleIndex);
        }

        /// <summary>The module's 0..1 glow through stock's IScalarModule; false when it is not a number.
        /// The getter is the mod's code and the poll runs before the trajectory sample, so an
        /// exception here would cost the recording that frame's position.</summary>
        internal static bool TryReadGlow(object module, out float glow)
        {
            glow = 0f;
            var scalar = module as IScalarModule;
            if (scalar == null) return false;
            float raw;
            try
            {
                raw = scalar.GetScalar;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("Recorder", "mod-part-glow-threw-" + module.GetType().Name,
                    $"Mod part module {module.GetType().Name} threw when its glow was read " +
                    $"({ex.GetType().Name}: {ex.Message}); its glow keeps its last state", 60.0);
                return false;
            }
            if (float.IsNaN(raw) || float.IsInfinity(raw)) return false;
            glow = Math.Min(Math.Max(raw, 0f), 1f);
            return true;
        }

        private static void Append(PartEvent? evt, ModPartModuleEntry e, PartPollSink sink)
        {
            if (!evt.HasValue) return;
            sink.Events.Add(evt.Value);
            ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                $"pid={evt.Value.partPersistentId} midx={evt.Value.moduleIndex} " +
                $"value={evt.Value.value.ToString("0.##", CultureInfo.InvariantCulture)}{sink.LabelSuffix(e.row.moduleName)}");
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
                case ModPartStateFamily.Spin:
                    return CheckSpinTransition(pid, partName, on, sets.spinningParts, ut);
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
                CheckBroken(e, partName, sets, 0.0);
                int heldClips = 0;
                for (int c = 0; e.clips != null && c < e.clips.Count; c++)
                    if (e.clips[c].row.kind == ModClipKind.Held
                        && PollClip(e.clips[c], e.module, p.persistentId, partName, sets, 0.0, seed: true).HasValue) heldClips++;
                if (e.row.family == ModPartStateFamily.Lamp)
                    seeded = ModPartLamps.Check(e, partName, sets.lamps, 0.0);
                else if (e.row.family != ModPartStateFamily.HeatGlow)
                    seeded = CheckState(e.row, e.ReadSeedState(), p.persistentId, e.moduleIndex, partName, sets, 0.0);
                else if (TryReadGlow(e.module, out float glow))
                    seeded = FlightRecorder.CheckAnimateHeatTransition(
                        FlightRecorder.EncodeEngineKey(p.persistentId, e.moduleIndex), p.persistentId, partName,
                        glow, sets.heatLevels, 0.0, e.moduleIndex);
                PartEvent? spin = e.ReadSpinning() == true
                    ? CheckSpinTransition(p.persistentId, partName, true, sets.spinningParts, 0.0) : null;
                int poses = ModPartPoses.Seed(e, p.persistentId, sets.poseTargets);
                if (seeded.HasValue || spin.HasValue || heldClips > 0 || poses > 0)
                    ParsekLog.Verbose(logTag,
                        $"Seeded mod part module: '{partName}' pid={p.persistentId} " +
                        $"midx={e.moduleIndex.ToString(CultureInfo.InvariantCulture)} module={e.row.moduleName} " +
                        $"state={(seeded.HasValue ? seeded.Value.eventType.ToString() : "rest")} spinning={spin.HasValue} " +
                        $"heldClips={heldClips.ToString(CultureInfo.InvariantCulture)}" +
                        (poses > 0 ? $" poses={poses.ToString(CultureInfo.InvariantCulture)}" : ""));
            }
        }

        /// <summary>Whether a covered module of the part owns the family (no unreadable check).</summary>
        internal static bool OwnsFamily(Part p, ModPartStateFamily family)
        {
            if (p == null || !HasTableModule(p)) return false;
            List<string> names = ModuleNames(p);
            for (int m = 0; m < names.Count; m++)
                if (ModPartModuleTable.TryGetOwningRow(names, m, family, false, out _))
                    return true;
            return false;
        }
    }

    /// <summary>What a <see cref="PartEventType.ModuleClipPlayed"/> value means.</summary>
    internal static class ModClipEvents
    {
        /// <summary>The clip plays through once from its start. A split's seed carries 1 instead: the
        /// clip stands at its end and does not play again.</summary>
        internal const float PlayedOnce = -1f;
        internal const float LevelEpsilon = 1e-3f;
        /// <summary>A tank's fill counts in twentieths: 20 events for a tank flown dry.</summary>
        internal const float FillStep = 0.05f;

        internal static bool IsHeldLevel(float value) => value >= 0f;

        /// <summary>Whether a <see cref="ModClipRow.runsToEnd"/> clip is on its way at this level.</summary>
        internal static bool IsRunning(float level) => level >= LevelEpsilon && level < 1f;

        /// <summary>Stores a held level; rest is the absence of one.</summary>
        internal static void SetLevel(Dictionary<ulong, float> levels, ulong key, float level)
        {
            if (level < LevelEpsilon) levels.Remove(key);
            else levels[key] = level;
        }
    }
}
