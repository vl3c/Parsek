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
        /// <summary>Objects in sight from a level of their own on (<see cref="ModPoseRow.showModule"/>).</summary>
        ShowFrom,
        /// <summary>The angle about the axis of the transform's parent, before the transform's own rest.</summary>
        TurnInParent,
        /// <summary>A clip the module stops where the target says; the clip is
        /// <see cref="ModPoseRow.transformField"/>.</summary>
        LimitClip,
        /// <summary>No pose: how fast the <see cref="LimitClip"/> before it runs. Its target is that speed.</summary>
        ClipSpeed,
        /// <summary>The target in metres along the axis, in the transform's own frame, from where it rests.</summary>
        Shift,
        /// <summary>A held clip, blended half and half with the clip of another pose of the row
        /// (<see cref="ModPoseRow.partner"/>) over the same transforms.</summary>
        ClipPair,
        /// <summary>A KerBalloons balloon with its rope and cap. The target is <see cref="KerBalloonModule"/>'s
        /// state, read from several flags; <see cref="ModPoseRow.targetField"/> names the main one.</summary>
        Balloon,
        /// <summary>The robot arm of a lab, which three clips move between four places. The target is
        /// <see cref="MepLabArm"/>'s place, read from the clip that runs or from the module's state.</summary>
        LabArm,
        /// <summary>A dish or telescope that follows its target in the sky about its own Y axis. The module
        /// keeps no angle of its own that could be recorded: it is read from the transform
        /// (<see cref="TrackingDish"/>).</summary>
        Dish,
        /// <summary>The gas bubble a supercavitator makes around a fast submarine, with the jets at its nose.
        /// The target is <see cref="SupercavityModule"/>'s, read from two modules.</summary>
        Bubble,
        /// <summary>Of several groups of objects only the one the target counts is shown.</summary>
        Show,
        /// <summary>The place on its texture that a label shows, by the text of the target.</summary>
        Label,
        /// <summary>A clip held at the target, 0 to 1, while the part's own deploy clip is out.</summary>
        Clip,
        /// <summary>The model's particle emitters run while the target is not 0.</summary>
        Emit,
        /// <summary>The particles of one of the part's EFFECTS groups, at the target as their power; the config
        /// field <see cref="ModPoseRow.transformField"/> names the group.</summary>
        Effect,
    }

    /// <summary>
    /// One transform a mod module moves by code, without a clip: to a target it keeps, at a rate of its own.
    /// The target is what is recorded (<see cref="PartEventType.ModulePoseSet"/>); the motion there is the
    /// ghost's, from this row. The target 0 is the rest and has no entry anywhere.
    /// </summary>
    internal sealed class ModPoseRow
    {
        internal ModPoseKind kind;
        /// <summary>The target: the same name live and saved. Signed degrees, or for a Slide a bool. One the
        /// module does not save is read live only: a recording then starts with it as an event.</summary>
        internal string targetField;
        /// <summary>The config field naming the moved transform. A module that leaves it empty has no such
        /// pose. Null for a ShowFrom.</summary>
        internal string transformField;

        /// <summary>Euler: the config field naming the transform whose rest angles the angle is added to. Dish:
        /// the one naming the transform the module measures its limits from.</summary>
        internal string restField;
        /// <summary>Dish: the config field with a limit, -1 for none. Without one the angle counts from the
        /// transform's own rest.</summary>
        internal string limitField;
        /// <summary>The config field with the turning axis. Null for X, or for Y with <see cref="aboutY"/>.</summary>
        internal string axisField;
        internal bool aboutY;
        /// <summary>The angle written for a target of one degree.</summary>
        internal float sign = 1f;
        /// <summary>Turn: a config number that multiplies <see cref="sign"/>. Null for none.</summary>
        internal string shareField;
        /// <summary>Turn: the angle turns round on a transform whose X points against the part's.</summary>
        internal bool roundWhenXPointsBack;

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

        /// <summary>ShowFrom: the part's other module, one for each object, and two of ITS config fields: the
        /// object's name and the level from which on it is in sight.</summary>
        internal string showModule, showObject, showFrom;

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

        /// <summary>The saved number of the farthest target, for a module that goes that far in
        /// <see cref="reachSecondsField"/> seconds; <see cref="rate"/> then counts only when the seconds
        /// cannot be read. Null for a module with a rate.</summary>
        internal string reachField;
        internal string reachSecondsField;
        /// <summary>The saved bool with which the seconds are <see cref="otherReachSecondsField"/>.</summary>
        internal string otherReachFlag, otherReachSecondsField;

        /// <summary>The saved number of degrees the player's steering turns the transform on top of the
        /// target; the ghost makes that motion up from its own turning, as for a stock surface. Null for none.</summary>
        internal string steerRangeField;
        /// <summary>The saved shares of <see cref="steerRangeField"/> for pitch, yaw and roll; 0 ignores one.</summary>
        internal string steerPitchField, steerYawField, steerRollField;

        /// <summary>How long a new target must stand before it counts. The event keeps the moment it began.</summary>
        internal double settleSeconds;
        /// <summary>The least time between two events of a target a slider or an axis key moves in small
        /// steps. The last one is always written.</summary>
        internal double spacingSeconds;
        /// <summary>The config bool of a module that sets this target by itself, from the speed.</summary>
        internal string automaticFlag;
        /// <summary>The field with where the transform stands now; saved, and what a loaded module starts
        /// from. The live target does not count while <see cref="movingField"/> reads <see cref="standingText"/>: a
        /// stopped motion leaves its target behind. A recording starts at this place, and the target follows
        /// as its first event. Null for a module that keeps none.</summary>
        internal string standField;
        internal string movingField, standingText;
        /// <summary>The angle counts from 0 to 360 and the module goes round either way. The event then
        /// says which: the target itself for up, the target less 360 for down
        /// (<see cref="ModPartPoses.TurnsUp"/>).</summary>
        internal bool round;
        /// <summary>Round: the config fields with the ends the module may not pass, -1 for none.</summary>
        internal string roundMinField, roundMaxField;
        /// <summary>The module always moves this pose by itself, never at the player's word.</summary>
        internal bool automatic;
        /// <summary>The live bool of a module that moves nothing in this install.</summary>
        internal string offFlag;

        /// <summary>A module that works its unsaved target out in its first physics tick: while both live
        /// bools are on, a recording's start has the module work it out (<see cref="unsetMethods"/>, no
        /// arguments, nothing moves), or it would start with 0 and take the first tick for a press.</summary>
        internal string unsetFlag, unsetGate;
        internal string[] unsetMethods;

        /// <summary>LabArm: the key the module saves <see cref="targetField"/> under.</summary>
        internal string savedKey;

        /// <summary>ClipPair: the clip, and the place in the row of the pose it is blended with.</summary>
        internal string clipName;
        internal int partner;
        /// <summary>ClipPair: the module holds the clip at (rest + target) / this many frames.</summary>
        internal int clipFrames;
        /// <summary>The member read live instead of <see cref="targetField"/>: where the pose stands now, for a
        /// module that works out a new target every frame.</summary>
        internal string liveField;
        /// <summary>What the fields read at the pose's rest; the recorded target counts from it.</summary>
        internal float restValue;
        /// <summary>The bool, live and saved, without which the pose is at its rest whatever its fields say.</summary>
        internal string onlyWhileFlag;
        /// <summary>The live bool while which the pose is at its rest.</summary>
        internal string busyFlag;
        /// <summary>The saved text whose start says the module goes back to the saved target after a load;
        /// with another text it starts from its rest.</summary>
        internal string savedStateField, savedStateStart;
        /// <summary>A pose that is read while it moves: a change of this much counts at once, a smaller one
        /// once it stood for <see cref="settleSeconds"/>. 0 for a pose read as a target.</summary>
        internal float step;
        /// <summary>Target units per second on the way to the rest; 0 when it is the same as out.</summary>
        internal float backRate;

        /// <summary>Show: <see cref="transformField"/> lists one group, which a set target shows. Else each name
        /// of the list is a group and the target counts them from 0; a target past the last shows none.</summary>
        internal bool oneGroup;
        /// <summary>Show: ';' stands between two groups, ',' between two names of one.</summary>
        internal bool semicolonGroups;
        /// <summary>Show: the module takes the first object of each name, and a group it finds no object of
        /// does not count.</summary>
        internal bool firstMatch;
        /// <summary>Show of one group: the config fields naming what shows while the target is 0, and more
        /// that shows with a set one.</summary>
        internal string restObjectsField, moreObjectsField;
        /// <summary>Label: the config field whose value the part's label modules repeat.</summary>
        internal string groupField;
        /// <summary>Clip: the config field with the place the clip stands at until the part first deploys.</summary>
        internal string foldedField;

        /// <summary>The text of the target that counts as 1, for a module that keeps a word; any other is 0.</summary>
        internal string onText;

        /// <summary>The target is a word, not a number or a bool.</summary>
        internal bool ReadsText => kind == ModPoseKind.Label || onText != null;

        /// <summary>A Show, Label, Clip, Emit or Effect: its target is a choice of the player's that is not a turn or a
        /// slide of one transform.</summary>
        internal bool IsChoice => kind >= ModPoseKind.Show;

        /// <summary>Pure: this pose's target from its live or saved text; null when it says none.</summary>
        internal float? ReadTarget(string raw)
            => !ReadsText ? ParseTarget(raw)
                : string.IsNullOrEmpty(raw) ? (float?)null
                : onText == null ? TextCode(raw.Trim()) : raw.Trim() == onText ? 1f : 0f;

        /// <summary>Pure: a target from its live or saved text; null when it is neither a number nor a bool.</summary>
        internal static float? ParseTarget(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            if (bool.TryParse(raw.Trim(), out bool on)) return on ? 1f : 0f;
            return float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
                && !float.IsNaN(number) && !float.IsInfinity(number) ? number : (float?)null;
        }

        /// <summary>
        /// Pure: a text as a number an event can carry: its 24-bit FNV-1a hash, which a float holds exactly,
        /// never 0. The ghost compares it with the codes of the texts it knows, so no list has to be found
        /// again by its order.
        /// </summary>
        internal static float TextCode(string text)
        {
            uint hash = 2166136261u;
            unchecked
            {
                foreach (char c in text) hash = (hash ^ c) * 16777619u;
            }
            uint code = (hash >> 24) ^ (hash & 0xFFFFFFu);
            return code == 0u ? 1f : code;
        }
    }

    /// <summary>What one label module moves: the objects, the texture and its offset by the code of the choice.</summary>
    internal sealed class ModPoseLabelRule
    {
        internal List<string> names;
        internal string property;
        internal readonly Dictionary<float, Vector2> offsets = new Dictionary<float, Vector2>();
    }

    /// <summary>One recorded pose of a covered module on a live vessel.</summary>
    internal sealed class ModPartPoseEntry
    {
        /// <summary>The pose's place among all poses of the part: the event's moduleIndex.</summary>
        internal int ordinal;
        internal ModPoseRow row;
        internal ModPartMember target;
        /// <summary>A balloon's state, read from several members (<see cref="KerBalloonModule.BindState"/>), or
        /// an arm's place (<see cref="MepLabArm.BindPlace"/>), a bubble's size, or a dish's angle
        /// (<see cref="TrackingDish.BindAngle"/>); null for every other pose.</summary>
        internal Func<float?> readState;
        /// <summary><see cref="ModPoseRow.onlyWhileFlag"/> and <see cref="ModPoseRow.busyFlag"/>; null for none.</summary>
        internal ModPartMember onlyWhile, busy;
        /// <summary><see cref="ModPoseRow.standField"/> and <see cref="ModPoseRow.movingField"/>; null for none.</summary>
        internal ModPartMember stand, moving;
        /// <summary>Where it stood at the last reading; NaN when that is not read.</summary>
        internal float standing = float.NaN;
        internal float roundMin = -1f, roundMax = -1f;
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

        /// <summary>Whether the module has the row's pose at all: its config names the transform. A clip
        /// pair and a lab's arm are the module's own.</summary>
        internal static bool HasPose(ModPoseRow pose, object module)
            => pose.kind == ModPoseKind.ClipPair || pose.kind == ModPoseKind.LabArm || pose.kind == ModPoseKind.ShowFrom
                || !string.IsNullOrEmpty(ModPartMember.ReadText(module, pose.transformField));

        internal static bool ReadFlag(object module, string field)
            => field != null && IsTrue(ModPartMember.ReadText(module, field));

        /// <summary>The recorded value of the pose now; null when it cannot be read.</summary>
        internal static float? Read(ModPartPoseEntry pose, object module)
        {
            if (pose.readState != null) return pose.readState();
            if (pose.onlyWhile != null && !IsTrue(pose.onlyWhile.ReadText(module))
                || pose.busy != null && IsTrue(pose.busy.ReadText(module))) return 0f;
            if (pose.stand != null)
            {
                float? standing = ReadTarget(pose.stand, module);
                pose.standing = standing ?? float.NaN;
                if (standing.HasValue && pose.moving?.ReadText(module) == pose.row.standingText) return standing;
            }
            return pose.row.ReadsText ? pose.row.ReadTarget(pose.target.ReadText(module))
                : ReadTarget(pose.target, module) - pose.row.restValue;
        }

        /// <summary><see cref="ModPoseRow.ParseTarget"/>, which stands on the row so the row needs no recorder.</summary>
        internal static float? ParseTarget(string raw) => ModPoseRow.ParseTarget(raw);

        /// <summary>Pure: an angle in [0, 360).</summary>
        internal static double Round(double angle)
        {
            double turned = angle % 360.0;
            if (turned < 0.0) turned += 360.0;
            return turned < 360.0 ? turned : 0.0;
        }

        /// <summary>Pure: how far apart two values of the pose are.</summary>
        internal static double Apart(ModPoseRow row, double a, double b)
        {
            if (!row.round) return Math.Abs(a - b);
            double turned = Round(a - b);
            return Math.Min(turned, 360.0 - turned);
        }

        /// <summary>Pure: which way a module with two ends goes round (<c>WBIRotationController.SetRotation</c>,
        /// KerbalActuators 1.9.0): up to a target below its upper end, down to one above it and up to its
        /// lower end, and else the short way.</summary>
        internal static bool TurnsUp(float from, float to, float min, float max)
        {
            if ((min != -1f || max != -1f) && to > from)
            {
                if (to <= max) return true;
                if (to <= min) return false;
            }
            return Round(to - from) <= 180.0;
        }

        /// <summary>Pure over the entry: the event's value for a new target. A module already there by the time
        /// it is read went there from the last target.</summary>
        internal static float EventValue(ModPartPoseEntry entry, float last, float target)
        {
            if (!entry.row.round) return target;
            float to = (float)Round(target);
            float from = float.IsNaN(entry.standing) || Apart(entry.row, entry.standing, to) < 0.1
                ? last : entry.standing;
            return TurnsUp((float)Round(from), to, entry.roundMin, entry.roundMax) ? to : to - 360f;
        }

        internal static bool IsTrue(string raw) => string.Equals(raw, "True", StringComparison.OrdinalIgnoreCase);

        /// <summary>Pure: the recorded value of a saved module's pose, as the module takes it up again after a
        /// load. Null when it saves none.</summary>
        internal static float? ReadSaved(ModPoseRow pose, ConfigNode module)
        {
            if (pose.kind == ModPoseKind.Balloon) return KerBalloonModule.StateInNode(module);
            if (pose.kind == ModPoseKind.LabArm) return MepLabArm.Place(module.GetValue(pose.savedKey), null);
            float? target = pose.ReadTarget(module.GetValue(pose.standField ?? pose.targetField));
            if (!target.HasValue) return null;
            if (pose.onlyWhileFlag != null && !IsTrue(module.GetValue(pose.onlyWhileFlag)?.Trim())) return 0f;
            string state = pose.savedStateField == null ? null : module.GetValue(pose.savedStateField) ?? string.Empty;
            return state != null && !state.StartsWith(pose.savedStateStart, StringComparison.Ordinal)
                ? 0f : target - pose.restValue;
        }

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
                string field = pose.liveField ?? pose.targetField;
                ModPartMember target = ModPartMember.Resolve(module, field);
                ModPartMember onlyWhile = ModPartMember.Resolve(module, pose.onlyWhileFlag);
                if (target == null || (pose.onlyWhileFlag != null && onlyWhile == null))
                {
                    failure = target == null ? field : pose.onlyWhileFlag;
                    continue;
                }
                Func<float?> readState = null;
                if (pose.kind == ModPoseKind.Balloon
                    && (readState = KerBalloonModule.BindState(module, out failure)) == null) continue;
                if (pose.kind == ModPoseKind.LabArm) readState = MepLabArm.BindPlace(module, target);
                if (pose.kind == ModPoseKind.Bubble) readState = SupercavityModule.BindState(module, () => ReadTarget(target, module));
                if (pose.kind == ModPoseKind.Dish && (readState = TrackingDish.BindAngle(module, pose.transformField,
                        pose.restField, pose.limitField)) == null)
                {
                    failure = pose.transformField;
                    continue;
                }
                if (entries == null) entries = new List<ModPartPoseEntry>();
                entries.Add(new ModPartPoseEntry
                {
                    ordinal = i, row = pose, target = target, readState = readState,
                    onlyWhile = onlyWhile,
                    busy = ModPartMember.Resolve(module, pose.busyFlag),
                    stand = ModPartMember.Resolve(module, pose.standField),
                    moving = ModPartMember.Resolve(module, pose.movingField),
                    roundMin = ReadEnd(module, pose.roundMinField), roundMax = ReadEnd(module, pose.roundMaxField),
                });
            }
            return entries;
        }

        private static float ReadEnd(object module, string field)
            => field != null && ModPartMember.TryReadFloat(module, field, out float end) ? end : -1f;

        /// <summary>Pure over the module: a Show's groups by the target that shows them.</summary>
        internal static List<List<string>> ModuleGroups(ModPoseRow pose, object module)
        {
            List<List<string>> groups = GroupNames(pose, ModPartMember.ReadText(module, pose.transformField));
            if (pose.restObjectsField != null)
                groups[0].AddRange(SplitNames(ModPartMember.ReadText(module, pose.restObjectsField)));
            if (pose.moreObjectsField != null)
                groups[1].AddRange(SplitNames(ModPartMember.ReadText(module, pose.moreObjectsField)));
            return groups;
        }

        /// <summary>Pure: the groups of one list.</summary>
        internal static List<List<string>> GroupNames(ModPoseRow pose, string list)
        {
            if (pose.oneGroup)
                return new List<List<string>>
                {
                    new List<string>(), SplitNames(pose.semicolonGroups ? list?.Replace(';', ',') : list),
                };
            if (pose.semicolonGroups)
                return new List<string>((list ?? string.Empty).Split(';')).ConvertAll(SplitNames);
            return SplitNames(list).ConvertAll(name => new List<string> { name });
        }

        // The mod trims each name and keeps an empty one's place.
        private static List<string> SplitNames(string list)
            => new List<string>(Array.ConvertAll((list ?? string.Empty).Split(','), name => name.Trim()));

        /// <summary>Pure: what the part's label modules of a contents group move, from the part config.</summary>
        internal static List<ModPoseLabelRule> LabelRules(ConfigNode partConfig, string group)
        {
            var rules = new List<ModPoseLabelRule>();
            foreach (ConfigNode module in partConfig != null ? partConfig.GetNodes("MODULE") : new ConfigNode[0])
            {
                if (module.GetValue("name") != ModPartModuleTable.KerbetrotterTextureShift
                    || (module.GetValue("setupGroup") ?? string.Empty) != group) continue;
                var rule = new ModPoseLabelRule
                {
                    names = SplitNames(module.GetValue("transformNames")), property = module.GetValue("textureName")?.Trim(),
                };
                foreach (ConfigNode setup in module.GetNodes("SETUP"))
                {
                    string id = setup.GetValue("ID");
                    string[] offset = (setup.GetValue("Offset") ?? string.Empty).Split(',');
                    if (string.IsNullOrEmpty(id)) continue;
                    float? x = ParseTarget(offset[0]), y = offset.Length > 1 ? ParseTarget(offset[1]) : null;
                    rule.offsets[ModPoseRow.TextCode(id.Trim())] = new Vector2(x ?? 0f, y ?? 0f);
                }
                if (!string.IsNullOrEmpty(rule.property)) rules.Add(rule);
            }
            return rules;
        }

        /// <summary>Pure over the snapshot: whether the part's own deploy clip is not fully out.</summary>
        internal static bool IsDeployFolded(ConfigNode partNode)
        {
            ConfigNode deploy = partNode == null ? null
                : Array.Find(partNode.GetNodes("MODULE"), m => m.GetValue("name") == "ModuleAnimateGeneric");
            return deploy != null && !(ParseTarget(deploy.GetValue("animTime")) >= 0.999f);
        }

        /// <summary>One poll of one pose of a live module: the event it writes, if any.</summary>
        internal static PartEvent? PollTarget(
            ModPartPoseEntry entry, object module, uint pid, string partName, Dictionary<ulong, float> targets, double ut)
        {
            PartEvent? evt = CheckTarget(entry, Read(entry, module), pid, partName, targets, ut);
            return evt.HasValue && entry.row.kind == ModPoseKind.Balloon
                ? KerBalloonModule.WithDeflateShare(evt.Value, module, KerBalloonModule.LivePressure) : evt;
        }

        /// <summary>The live target; null when unread. A number is taken as it is: a plane has many of these
        /// modules and each is read in every physics frame.</summary>
        internal static float? ReadTarget(ModPartMember member, object module)
        {
            object raw = member?.ReadValue(module);
            if (raw is double d) return float.IsNaN((float)d) || float.IsInfinity((float)d) ? (float?)null : (float)d;
            if (raw is float f) return float.IsNaN(f) || float.IsInfinity(f) ? (float?)null : f;
            return raw is bool on ? (on ? 1f : 0f) : ParseTarget(member?.ReadText(module));
        }

        /// <summary>Stores a target; the rest is the absence of one.</summary>
        internal static void SetTarget(Dictionary<ulong, float> targets, ulong key, float target)
        {
            if (Math.Abs(target) < TargetEpsilon) targets.Remove(key);
            else targets[key] = target;
        }

        /// <summary>
        /// Pure over the entry and the targets: the event one reading writes, if any. A pose read while it
        /// moves writes one each <see cref="ModPoseRow.step"/>, and where it comes to stand. A target that flips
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
            if (Apart(entry.row, read.Value, last) < TargetEpsilon)
            {
                entry.pendingSinceUT = double.NaN;
                return null;
            }
            if (entry.row.settleSeconds <= 0.0
                || entry.row.step > 0f && Apart(entry.row, read.Value, last) >= entry.row.step)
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
            ulong key = FlightRecorder.EncodeEngineKey(pid, entry.ordinal);
            targets.TryGetValue(key, out float last);
            SetTarget(targets, key, target);
            entry.lastWrittenUT = ut;
            return new PartEvent
            {
                ut = ut, partPersistentId = pid, eventType = PartEventType.ModulePoseSet, partName = partName,
                value = EventValue(entry, last, target), moduleIndex = entry.ordinal,
            };
        }

        /// <summary>Takes every pose of the module as it stands into the targets, with no event; how many
        /// are away from their rest.</summary>
        internal static int Seed(ModPartModuleEntry e, uint pid, Dictionary<ulong, float> targets)
        {
            int away = 0;
            for (int i = 0; targets != null && e.poses != null && i < e.poses.Count; i++)
            {
                ModPoseRow row = e.poses[i].row;
                if (ReadFlag(e.module, row.unsetFlag) && ReadFlag(e.module, row.unsetGate))
                    foreach (string method in row.unsetMethods) ModPartMember.Call(e.module, method);
                // The arm's saved state lags the clip that runs, so the seed is the state, as in the start
                // snapshot, and the first poll writes where the clip goes.
                float? target = row.kind == ModPoseKind.LabArm
                    ? MepLabArm.Place(e.poses[i].target.ReadText(e.module), null) : Read(e.poses[i], e.module);
                // Where the start snapshot has the ghost stand (ReadSaved): the first poll writes the way on.
                if (!float.IsNaN(e.poses[i].standing)) target = e.poses[i].standing;
                if (!target.HasValue) continue;
                SetTarget(targets, FlightRecorder.EncodeEngineKey(pid, e.poses[i].ordinal), target.Value);
                if (Math.Abs(target.Value) >= TargetEpsilon) away++;
            }
            return away;
        }

        /// <summary>Test seam: replaces the part-prefab lookup of <see cref="IsAutomaticEvent"/>.</summary>
        internal static Func<string, int, bool> AutomaticPoseForTesting;

        /// <summary>
        /// Whether the event is a pose its module moves by itself, from the ship's speed and attitude or from
        /// where the other docking port is, or a clip that follows how full the tank is, so it says nothing of
        /// the player. Read from the part prefab; a part that is not installed answers false.
        /// </summary>
        internal static bool IsAutomaticEvent(PartEvent evt)
        {
            bool clip = evt.eventType == PartEventType.ModuleClipPlayed;
            if ((!clip && evt.eventType != PartEventType.ModulePoseSet) || string.IsNullOrEmpty(evt.partName)) return false;
            if (AutomaticPoseForTesting != null) return AutomaticPoseForTesting(evt.partName, evt.moduleIndex);
            try
            {
                return ReadPrefabAutomatic(evt.partName, evt.moduleIndex, clip);
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited("Recorder", "mod-pose-automatic-" + evt.partName,
                    $"Mod pose of '{evt.partName}': no part prefab to read ({ex.GetType().Name})", 60.0);
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadPrefabAutomatic(string partName, int ordinal, bool clip)
        {
            Part prefab = PartLoader.getPartInfoByName(partName)?.partPrefab;
            if (prefab == null || prefab.Modules == null) return false;
            List<string> names = ModPartModulePoll.ModuleNames(prefab);
            return clip ? ModPartModulePoll.IsFillClip(names, FlightRecorder.StockPosesDeploy(prefab), ordinal)
                : IsAutomatic(names, m => prefab.Modules[m], ordinal);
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
                    return row.poses[slot].automatic || ReadFlag(moduleAt(m), row.poses[slot].automaticFlag);
            }
            return false;
        }
    }
}
