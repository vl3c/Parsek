using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The saved state of one module that can move a collider under a standing ship: which part of
    /// the noted ship, which module of that part, and its keys as the module saves them.
    /// </summary>
    internal sealed class StandingPartPose
    {
        /// <summary>The part's place in the ship's part list. A respawn gives every part a new id
        /// and keeps the order, so the place and the name are what stays.</summary>
        internal int partIndex;
        internal string partName;
        internal string moduleName;
        /// <summary>Which module of that name on the part, from 0.</summary>
        internal int nth;
        internal readonly List<KeyValuePair<string, string>> values = new List<KeyValuePair<string, string>>();
    }

    /// <summary>
    /// One real ship that stood at a recorded ship when its flight ended (todo
    /// SHIP-STANDING-ON-A-SHIP-MOVED-OFF). It travels inside the end place
    /// (<see cref="SurfacePosition.standingShips"/>), so whatever copies, moves or clears that place
    /// does the same to the note. Never changed after the capture: copies share the instance.
    /// </summary>
    internal sealed class StandingShipNote
    {
        /// <summary>The ship's launch Guid ("N"), the identity it is found again by.</summary>
        internal string guid;
        /// <summary>For the log only: craft-baked, so it identifies nothing.</summary>
        internal uint persistentId;
        internal string body;
        internal double latitude;
        internal double longitude;
        internal double altitude;
        /// <summary>The ship's surface-relative rotation.</summary>
        internal Quaternion rotation;
        /// <summary>The recorded ship touched it. False: it only stood near.</summary>
        internal bool touching;
        /// <summary>The modules between the touched parts and the root that move colliders.</summary>
        internal readonly List<StandingPartPose> pose = new List<StandingPartPose>();
    }

    /// <summary>Saves and loads the notes, under the end place's node. No note writes nothing.</summary>
    internal static class StandingShipNotes
    {
        internal const string NodeName = "SHIP_AT_END";
        internal const string PoseNodeName = "POSE";
        private const string ValuesNodeName = "VALUES";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        internal static void SaveInto(ConfigNode place, IList<StandingShipNote> notes)
        {
            for (int i = 0; notes != null && i < notes.Count; i++)
            {
                StandingShipNote note = notes[i];
                ConfigNode node = place.AddNode(NodeName);
                node.AddValue("guid", note.guid ?? "");
                node.AddValue("pid", note.persistentId.ToString(IC));
                node.AddValue("body", note.body ?? "");
                node.AddValue("lat", note.latitude.ToString("R", IC));
                node.AddValue("lon", note.longitude.ToString("R", IC));
                node.AddValue("alt", note.altitude.ToString("R", IC));
                node.AddValue("rotX", note.rotation.x.ToString("R", IC));
                node.AddValue("rotY", note.rotation.y.ToString("R", IC));
                node.AddValue("rotZ", note.rotation.z.ToString("R", IC));
                node.AddValue("rotW", note.rotation.w.ToString("R", IC));
                node.AddValue("touching", note.touching.ToString());
                foreach (StandingPartPose p in note.pose)
                {
                    ConfigNode poseNode = node.AddNode(PoseNodeName);
                    poseNode.AddValue("part", p.partIndex.ToString(IC));
                    poseNode.AddValue("partName", p.partName ?? "");
                    poseNode.AddValue("module", p.moduleName ?? "");
                    poseNode.AddValue("nth", p.nth.ToString(IC));
                    // Apart, since a mod's key may bear one of the names above.
                    ConfigNode values = poseNode.AddNode(ValuesNodeName);
                    foreach (KeyValuePair<string, string> v in p.values)
                        values.AddValue(v.Key, v.Value);
                }
            }
        }

        /// <summary>
        /// The notes under an end place; null for none. All or nothing: a node that cannot be read
        /// drops every note, since a missing neighbour or pose would read as "nothing moved".
        /// </summary>
        internal static List<StandingShipNote> LoadFrom(ConfigNode place)
        {
            ConfigNode[] nodes = place.GetNodes(NodeName);
            if (nodes.Length == 0) return null;
            var notes = new List<StandingShipNote>(nodes.Length);
            foreach (ConfigNode node in nodes)
            {
                StandingShipNote note = LoadOne(node);
                if (note == null)
                {
                    ParsekLog.Warn("SpawnCollision",
                        $"Notes of the ships at a recording's end dropped: one of {nodes.Length.ToString(IC)} cannot be read " +
                        $"(guid='{node.GetValue("guid") ?? "<none>"}')");
                    return null;
                }
                notes.Add(note);
            }
            return notes;
        }

        private static StandingShipNote LoadOne(ConfigNode node)
        {
            var note = new StandingShipNote { guid = node.GetValue("guid"), body = node.GetValue("body") };
            uint.TryParse(node.GetValue("pid"), NumberStyles.Integer, IC, out note.persistentId);
            if (string.IsNullOrEmpty(note.guid) || string.IsNullOrEmpty(note.body)
                || !TryDouble(node, "lat", out note.latitude) || !TryDouble(node, "lon", out note.longitude)
                || !TryDouble(node, "alt", out note.altitude)
                || !TryDouble(node, "rotX", out double x) || !TryDouble(node, "rotY", out double y)
                || !TryDouble(node, "rotZ", out double z) || !TryDouble(node, "rotW", out double w)
                || !bool.TryParse(node.GetValue("touching"), out note.touching))
                return null;
            note.rotation = new Quaternion((float)x, (float)y, (float)z, (float)w);
            foreach (ConfigNode poseNode in node.GetNodes(PoseNodeName))
            {
                var pose = new StandingPartPose
                {
                    partName = poseNode.GetValue("partName"), moduleName = poseNode.GetValue("module"),
                };
                ConfigNode values = poseNode.GetNode(ValuesNodeName);
                if (!int.TryParse(poseNode.GetValue("part"), NumberStyles.Integer, IC, out pose.partIndex)
                    || !int.TryParse(poseNode.GetValue("nth"), NumberStyles.Integer, IC, out pose.nth)
                    || values == null)
                    return null;
                foreach (ConfigNode.Value v in values.values)
                    pose.values.Add(new KeyValuePair<string, string>(v.name, v.value));
                note.pose.Add(pose);
            }
            return note;
        }

        private static bool TryDouble(ConfigNode node, string key, out double value)
            => double.TryParse(node.GetValue(key), NumberStyles.Float, IC, out value)
                && !double.IsNaN(value) && !double.IsInfinity(value);
    }

    /// <summary>
    /// Which saved keys of a module say where its colliders stand, and whether two readings of
    /// them say the same. Both sides are read as saved text (a loaded module is saved into a
    /// node, an unloaded one has it), so there is one form to compare.
    /// </summary>
    internal static class StandingShipPose
    {
        /// <summary>Stands for a key the module did not save: it matches nothing.</summary>
        internal const string Unreadable = "?";

        /// <summary>How far two numbers may lie apart: a part at rest settles a little, a loaded
        /// joint gives. The larger of a fixed step (2 cm of a piston, 2 % of a clip, about 2
        /// degrees in a quaternion) and 1 % of the value (a mod's percent or degrees).</summary>
        internal const double NumberTolerance = 0.02;
        internal const double RelativeNumberTolerance = 0.01;

        private static readonly string[] ServoKeys = { "servoTransformPosition", "servoTransformRotation" };
        private static readonly string[] AnimateKeys = { "animTime" };
        private static readonly string[] DeployableKeys = { "deployState" };
        private static readonly string[] DockingPortKeys = { "targetAngle" };

        /// <summary>
        /// The keys of a live module that move colliders; null for a module that moves none: stock
        /// robotics, clip and deployable modules with their subclasses, the turning head of a
        /// docking port, and the deploy, shroud and pose rows of <see cref="ModPartModuleTable"/>.
        /// </summary>
        internal static List<string> KeysOf(object module, string moduleName, IList<string> partModuleNames)
        {
            List<string> keys = null;
            if (module is Expansions.Serenity.BaseServo) Add(ref keys, ServoKeys);
            else if (module is ModuleAnimateGeneric) Add(ref keys, AnimateKeys);
            else if (module is ModuleDeployablePart) Add(ref keys, DeployableKeys);
            else if (module is ModuleDockingNode) Add(ref keys, DockingPortKeys);
            foreach (ModPartModuleRow row in ModPartModuleTable.RowsOf(moduleName))
            {
                if (!row.AppliesTo(partModuleNames)) continue;
                if (row.family == ModPartStateFamily.Deploy || row.family == ModPartStateFamily.Shroud)
                    Add(ref keys, row.SavedStateKey, row.limitField);
                for (int i = 0; row.family == ModPartStateFamily.Pose && i < row.poses.Length; i++)
                {
                    ModPoseRow pose = row.poses[i];
                    if (pose.kind == ModPoseKind.ClipSpeed || pose.kind == ModPoseKind.Label || pose.kind == ModPoseKind.Emit
                        || pose.kind == ModPoseKind.Effect || pose.kind == ModPoseKind.Bubble
                        || pose.kind == ModPoseKind.Dish || !ModPartPoses.HasPose(pose, module) || ModPartPoses.ReadFlag(module, pose.offFlag))
                        continue;
                    // A stopped joint keeps an old target: where it stands counts.
                    Add(ref keys, pose.savedKey ?? pose.standField ?? pose.targetField, pose.onlyWhileFlag);
                }
            }
            return keys;
        }

        private static void Add(ref List<string> keys, params string[] names)
        {
            foreach (string name in names)
            {
                if (string.IsNullOrEmpty(name)) continue;
                if (keys == null) keys = new List<string>();
                if (!keys.Contains(name)) keys.Add(name);
            }
        }

        /// <summary>Pure: whether the module's saved node still says what was noted. A null node (the
        /// part or the module is not there) and a key that cannot be read do not.</summary>
        internal static bool Matches(StandingPartPose noted, ConfigNode savedModule)
        {
            if (noted == null || savedModule == null) return false;
            foreach (KeyValuePair<string, string> v in noted.values)
                if (!SameValue(v.Value, savedModule.GetValue(v.Key))) return false;
            return true;
        }

        /// <summary>
        /// Pure: two saved values are the same: numbers and lists of numbers within the tolerance,
        /// other text exactly but for its case. Four numbers are a quaternion, whose negative is the same turn.
        /// </summary>
        internal static bool SameValue(string noted, string now)
        {
            if (string.IsNullOrEmpty(noted) || string.IsNullOrEmpty(now)
                || noted == Unreadable || now == Unreadable) return false;
            double[] a = Numbers(noted), b = Numbers(now);
            if (a == null || b == null)
                return string.Equals(noted.Trim(), now.Trim(), StringComparison.OrdinalIgnoreCase);
            return a.Length == b.Length && (Near(a, b, 1.0) || (a.Length == 4 && Near(a, b, -1.0)));
        }

        private static bool Near(double[] a, double[] b, double sign)
        {
            for (int i = 0; i < a.Length; i++)
                if (!(Math.Abs(a[i] - sign * b[i]) <= Math.Max(NumberTolerance,
                        RelativeNumberTolerance * Math.Max(Math.Abs(a[i]), Math.Abs(b[i])))))
                    return false;
            return true;
        }

        // Null when any of the comma-separated pieces is no finite number.
        private static double[] Numbers(string text)
        {
            string[] pieces = text.Trim().TrimStart('(').TrimEnd(')').Split(',');
            var numbers = new double[pieces.Length];
            for (int i = 0; i < pieces.Length; i++)
                if (!double.TryParse(pieces[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])
                    || double.IsNaN(numbers[i]) || double.IsInfinity(numbers[i]))
                    return null;
            return numbers;
        }
    }
}
