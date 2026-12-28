using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>How a <see cref="ModPoseRow"/>'s module writes the transform it moves.</summary>
    internal enum ModPoseKind
    {
        /// <summary>The whole local rotation from Euler angles: another transform's rest angles
        /// (<see cref="ModPoseRow.restField"/>, none = zero) plus the angle about the axis.</summary>
        Euler,
        /// <summary>The angle about the axis on top of the transform's own rest.</summary>
        Turn,
        /// <summary>From one named transform's place to another's.</summary>
        Slide,
        /// <summary>The angle about the axis of the transform's parent, before the transform's own rest.</summary>
        TurnInParent,
        /// <summary>A clip the module stops where the target says; the clip is
        /// <see cref="ModPoseRow.transformField"/>.</summary>
        Clip,
        /// <summary>No pose: how fast the <see cref="Clip"/> before it runs. Its target is that speed.</summary>
        ClipSpeed,
    }

    /// <summary>
    /// One transform a mod module moves by code, without a clip: to a target it keeps, at a rate of its own.
    /// The target is what is recorded (<see cref="PartEventType.ModulePoseSet"/>); the motion there is the
    /// ghost's, from this row. The target 0 is the rest and has no entry anywhere.
    /// </summary>
    internal sealed class ModPoseRow
    {
        internal ModPoseKind kind;
        /// <summary>The target: the same name live and saved. Signed degrees, or for a Slide a bool.</summary>
        internal string targetField;
        /// <summary>The saved bool without which the target is 0. Null for none.</summary>
        internal string whileFlag;
        /// <summary>The config field naming the moved transform. A module that leaves it empty has no such pose.</summary>
        internal string transformField;

        /// <summary>Euler: the config field naming the transform whose rest angles the angle is added to.</summary>
        internal string restField;
        /// <summary>The config field with the turning axis. Null for X.</summary>
        internal string axisField;
        /// <summary>The angle written for a target of one degree.</summary>
        internal float sign = 1f;

        /// <summary>The config field with the least and the greatest angle the module turns to. Null for none.</summary>
        internal string rangeField;
        /// <summary>The config field with the most degrees the module adds to a target that is not 0 while it
        /// steers. The steering is not recorded, the ghost's comes from its own turning. Null for none.</summary>
        internal string steerField;

        /// <summary>Clip: the config fields with the target and with the speed that mean all of it, both 100
        /// for a module whose <see cref="unitsFlag"/> is off.</summary>
        internal string fullField, fullSpeedField;
        internal string unitsFlag;

        /// <summary>Slide: the config fields naming the two ends.</summary>
        internal string fromField, toField;
        /// <summary>Slide: the config bool with which the rotation goes along.</summary>
        internal string turnsFlag;

        /// <summary>The saved bool of a part standing on the left: the angle turns round, and a Slide
        /// moves the other three transforms when the model has the first of them. Null for none.</summary>
        internal string leftFlag;
        /// <summary>The saved bool that says <see cref="leftFlag"/> was worked out; until then the part's own
        /// place on the vessel says it.</summary>
        internal string leftKnownFlag;
        /// <summary>The config bool without which a part never counts as standing on the left.</summary>
        internal string leftGate;
        internal string leftTransformField, leftFromField, leftToField;

        /// <summary>Target units per second: <see cref="rate"/> times the config field.</summary>
        internal float rate = 1f;
        internal string rateField;

        /// <summary>How long a new target must stand before it counts. The event keeps the moment it began.</summary>
        internal double settleSeconds;
        /// <summary>The least time between two events of a target a slider or an axis key moves in small
        /// steps. The last one is always written.</summary>
        internal double spacingSeconds;
        /// <summary>The config bool of a module that sets this target by itself, from the speed.</summary>
        internal string automaticFlag;
        /// <summary>The live bool of a module that moves nothing in this install.</summary>
        internal string offFlag;
    }

    /// <summary>One recorded pose of a covered module on a live vessel.</summary>
    internal sealed class ModPartPoseEntry
    {
        /// <summary>The pose's place among all poses of the part: the event's moduleIndex.</summary>
        internal int ordinal;
        internal ModPoseRow row;
        internal ModPartMember target;
        /// <summary><see cref="ModPoseRow.whileFlag"/>'s member; null for none.</summary>
        internal ModPartMember whileOn;
        /// <summary>A target not yet held for <see cref="ModPoseRow.settleSeconds"/>, or held back by
        /// <see cref="ModPoseRow.spacingSeconds"/>, and since when; NaN for none.</summary>
        internal float pendingTarget;
        internal double pendingSinceUT = double.NaN;
        internal double lastWrittenUT = double.NaN;
    }

    /// <summary>The recorder's side of <see cref="ModPoseRow"/>, called by <see cref="ModPartModulePoll"/>.</summary>
    internal static class ModPartPoses
    {
        internal const float TargetEpsilon = 1e-3f;

        /// <summary>The first ordinal of a module's poses. Counted over the module names alone, so the live
        /// part, its prefab and its saved PART node number them the same whatever their config says.</summary>
        internal static int FirstOrdinal(IList<string> moduleNames, int moduleIndex)
        {
            int ordinal = 0;
            for (int m = 0; m < moduleIndex; m++)
                if (ModPartModuleTable.TryGetRow(moduleNames[m], ModPartStateFamily.Pose, out ModPartModuleRow row))
                    ordinal += row.poses.Length;
            return ordinal;
        }

        /// <summary>Whether the module has the row's pose at all: its config names the transform.</summary>
        internal static bool HasPose(ModPoseRow pose, object module)
            => !string.IsNullOrEmpty(ModPartMember.ReadText(module, pose.transformField));

        internal static bool ReadFlag(object module, string field)
            => field != null && string.Equals(
                ModPartMember.ReadText(module, field), "True", StringComparison.OrdinalIgnoreCase);

        /// <summary>The module's poses the recorder watches; null for none, with the name of a target member
        /// the module lacks in <paramref name="failure"/>.</summary>
        internal static List<ModPartPoseEntry> BuildEntries(object module, ModPartModuleRow row, out string failure)
        {
            failure = null;
            List<ModPartPoseEntry> entries = null;
            for (int i = 0; row.poses != null && i < row.poses.Length; i++)
            {
                ModPoseRow pose = row.poses[i];
                if (!HasPose(pose, module) || ReadFlag(module, pose.offFlag)) continue;
                ModPartMember target = ModPartMember.Resolve(module, pose.targetField);
                ModPartMember whileOn = ModPartMember.Resolve(module, pose.whileFlag);
                if (target == null || (pose.whileFlag != null && whileOn == null))
                {
                    failure = target == null ? pose.targetField : pose.whileFlag;
                    continue;
                }
                if (entries == null) entries = new List<ModPartPoseEntry>();
                entries.Add(new ModPartPoseEntry { ordinal = i, row = pose, target = target, whileOn = whileOn });
            }
            return entries;
        }

        /// <summary>Pure: a target from its live or saved text; null when it is neither a number nor a bool.</summary>
        internal static float? ParseTarget(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            if (bool.TryParse(raw.Trim(), out bool on)) return on ? 1f : 0f;
            return float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
                && !float.IsNaN(number) && !float.IsInfinity(number) ? number : (float?)null;
        }

        /// <summary>The target of a live module now; null when it cannot be read.</summary>
        internal static float? Read(ModPartPoseEntry entry, object module)
            => ReadTarget(entry.row, entry.target.ReadText(module), entry.whileOn?.ReadText(module));

        /// <summary>Pure: a row's target from the live or saved texts of its two members.</summary>
        internal static float? ReadTarget(ModPoseRow row, string raw, string whileRaw)
        {
            if (row.whileFlag == null) return ParseTarget(raw);
            float? on = ParseTarget(whileRaw);
            return on == 0f ? 0f : on.HasValue ? ParseTarget(raw) : null;
        }

        /// <summary>Stores a target; the rest is the absence of one.</summary>
        internal static void SetTarget(Dictionary<ulong, float> targets, ulong key, float target)
        {
            if (Math.Abs(target) < TargetEpsilon) targets.Remove(key);
            else targets[key] = target;
        }

        /// <summary>
        /// Pure over the entry and the targets: the event one reading writes, if any. A target that flips
        /// and flips back within <see cref="ModPoseRow.settleSeconds"/> writes none, and one that stands is
        /// dated at the moment it was first seen, which the recorders' stable sort by UT puts in its place.
        /// One held back by <see cref="ModPoseRow.spacingSeconds"/> is dated when it is written.
        /// </summary>
        internal static PartEvent? CheckTarget(
            ModPartPoseEntry entry, float? read, uint pid, string partName, Dictionary<ulong, float> targets, double ut)
        {
            if (targets == null || !read.HasValue) return null;
            ulong key = FlightRecorder.EncodeEngineKey(pid, entry.ordinal);
            targets.TryGetValue(key, out float last);
            if (Math.Abs(read.Value - last) < TargetEpsilon)
            {
                entry.pendingSinceUT = double.NaN;
                return null;
            }
            if (entry.row.settleSeconds <= 0.0)
            {
                // A clock that went back (a load) holds nothing back.
                double since = ut - entry.lastWrittenUT;
                if (!(since >= 0.0 && since < entry.row.spacingSeconds))
                {
                    entry.pendingSinceUT = double.NaN;
                    return Write(entry, read.Value, pid, partName, targets, ut);
                }
                entry.pendingTarget = read.Value;
                entry.pendingSinceUT = ut;
                return null;
            }
            if (double.IsNaN(entry.pendingSinceUT) || entry.pendingTarget != read.Value)
            {
                entry.pendingTarget = read.Value;
                entry.pendingSinceUT = ut;
            }
            return ut - entry.pendingSinceUT < entry.row.settleSeconds
                ? null : TakePending(entry, pid, partName, targets);
        }

        /// <summary>The event of a target still waiting, dated where it began; null when none waits.</summary>
        internal static PartEvent? TakePending(
            ModPartPoseEntry entry, uint pid, string partName, Dictionary<ulong, float> targets)
        {
            if (targets == null || double.IsNaN(entry.pendingSinceUT)) return null;
            double since = entry.pendingSinceUT;
            entry.pendingSinceUT = double.NaN;
            return Write(entry, entry.pendingTarget, pid, partName, targets, since);
        }

        private static PartEvent Write(ModPartPoseEntry entry, float target, uint pid, string partName,
            Dictionary<ulong, float> targets, double ut)
        {
            SetTarget(targets, FlightRecorder.EncodeEngineKey(pid, entry.ordinal), target);
            entry.lastWrittenUT = ut;
            return new PartEvent
            {
                ut = ut, partPersistentId = pid, eventType = PartEventType.ModulePoseSet, partName = partName,
                value = target, moduleIndex = entry.ordinal,
            };
        }

        /// <summary>Takes every pose of the module as it stands into the targets, with no event; how many
        /// are away from their rest.</summary>
        internal static int Seed(ModPartModuleEntry e, uint pid, Dictionary<ulong, float> targets)
        {
            int away = 0;
            for (int i = 0; targets != null && e.poses != null && i < e.poses.Count; i++)
            {
                float? target = Read(e.poses[i], e.module);
                if (!target.HasValue) continue;
                SetTarget(targets, FlightRecorder.EncodeEngineKey(pid, e.poses[i].ordinal), target.Value);
                if (Math.Abs(target.Value) >= TargetEpsilon) away++;
            }
            return away;
        }

        /// <summary>Test seam: replaces the part-prefab lookup of <see cref="IsAutomaticEvent"/>.</summary>
        internal static Func<string, int, bool> AutomaticPoseForTesting;

        /// <summary>
        /// Whether the event is a pose its module moves by itself from the ship's speed and attitude, so it
        /// says nothing of the player. Read from the part prefab; a part that is not installed answers false.
        /// </summary>
        internal static bool IsAutomaticEvent(PartEvent evt)
        {
            if (evt.eventType != PartEventType.ModulePoseSet || string.IsNullOrEmpty(evt.partName)) return false;
            if (AutomaticPoseForTesting != null) return AutomaticPoseForTesting(evt.partName, evt.moduleIndex);
            try
            {
                return ReadPrefabAutomatic(evt.partName, evt.moduleIndex);
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited("Recorder", "mod-pose-automatic-" + evt.partName,
                    $"Mod pose of '{evt.partName}': no part prefab to read ({ex.GetType().Name})", 60.0);
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadPrefabAutomatic(string partName, int ordinal)
        {
            Part prefab = PartLoader.getPartInfoByName(partName)?.partPrefab;
            return prefab != null && prefab.Modules != null
                && IsAutomatic(ModPartModulePoll.ModuleNames(prefab), m => prefab.Modules[m], ordinal);
        }

        /// <summary>Pure over the modules: whether the pose of that ordinal is one its module moves by itself.</summary>
        internal static bool IsAutomatic(IList<string> moduleNames, Func<int, object> moduleAt, int ordinal)
        {
            for (int m = 0; m < moduleNames.Count; m++)
            {
                if (!ModPartModuleTable.TryGetRow(moduleNames[m], ModPartStateFamily.Pose, out ModPartModuleRow row))
                    continue;
                int slot = ordinal - FirstOrdinal(moduleNames, m);
                if (slot >= 0 && slot < row.poses.Length)
                    return ReadFlag(moduleAt(m), row.poses[slot].automaticFlag);
            }
            return false;
        }
    }
}
