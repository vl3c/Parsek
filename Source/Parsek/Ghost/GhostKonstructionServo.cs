using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>A transform the Konstruction servos of one part move. Two servos may share one (a
    /// crane's mast pivot), so each keeps its own way here and the pose is put together from all.</summary>
    internal sealed class KonstructionServoTransform
    {
        public Transform t;
        public Vector3 restPos;
        public Quaternion restRot;
        /// <summary>The scale of everything above the transform in its part: the mod slides in metres.</summary>
        public float parentScale = 1f;
        public readonly List<KonstructionServoWay> ways = new List<KonstructionServoWay>();
    }

    /// <summary>How far one servo has moved one transform.</summary>
    internal sealed class KonstructionServoWay
    {
        public bool turns;
        public Vector3 perUnit;
        public float value;
    }

    /// <summary>The ghost side of one <see cref="KonstructionServo"/>: the transforms it moves, and beside
    /// each its own way among that transform's.</summary>
    internal sealed class KonstructionServoGhostInfo
    {
        public readonly List<KonstructionServoTransform> moved = new List<KonstructionServoTransform>();
        public readonly List<KonstructionServoWay> ways = new List<KonstructionServoWay>();
    }

    internal static partial class GhostVisualBuilder
    {
        private static RoboticGhostInfo TryBuildKonstructionServoInfo(
            Part prefab, PartModule module, int moduleIndex, uint persistentId, string partName,
            Transform modelRoot, Transform modelNode, Dictionary<Transform, Transform> cloneMap,
            Dictionary<Transform, KonstructionServoTransform> shared)
        {
            TryGetModuleStringField(module, KonstructionServo.ConfigField, out string config);
            TryGetModuleStringField(module, KonstructionServo.ModeField, out string mode);
            bool turns = KonstructionServo.Turns(mode);
            List<KonstructionServoMove> moves = KonstructionServo.ParseConfig(config);
            var servo = new KonstructionServoGhostInfo();
            string missing = null;
            for (int i = 0; moves != null && i < moves.Count; i++)
            {
                Transform t = ResolveGhostTransformForPrefabTransform(
                    prefab.FindModelTransform(moves[i].transform), modelRoot, modelNode, cloneMap);
                if (t == null)
                {
                    missing = (missing == null ? "" : missing + ",") + moves[i].transform;
                    continue;
                }
                if (!shared.TryGetValue(t, out KonstructionServoTransform moved))
                    shared[t] = moved = new KonstructionServoTransform
                    {
                        t = t, restPos = t.localPosition, restRot = t.localRotation,
                        parentScale = CaptureInfernalMeshHalf(t, modelNode.parent).parentScale,
                    };
                var way = new KonstructionServoWay { turns = turns, perUnit = moves[i].perUnit };
                moved.ways.Add(way);
                servo.moved.Add(moved);
                servo.ways.Add(way);
            }
            ParsekLog.VerboseRateLimited("GhostVisual", $"konstruction-servo-{partName}-{moduleIndex}",
                string.Format(CultureInfo.InvariantCulture,
                    "    Konstruction servo '{0}' pid={1} midx={2}: {3} {4} transform(s), missing={5}",
                    partName, persistentId, moduleIndex, turns ? "turns" : "slides", servo.ways.Count,
                    moves == null ? "config" : missing ?? "none"), 60.0);
            if (servo.ways.Count == 0) return null;
            return new RoboticGhostInfo
            {
                partPersistentId = persistentId,
                moduleIndex = moduleIndex,
                moduleName = module.moduleName,
                servoTransform = servo.moved[0].t,
                stowedPos = servo.moved[0].restPos,
                stowedRot = servo.moved[0].restRot,
                visualMode = turns ? RoboticVisualMode.Rotational : RoboticVisualMode.Linear,
                konstructionServo = servo,
            };
        }
    }

    internal static partial class GhostPlaybackLogic
    {
        /// <summary>Stands every transform of one servo at its value, with what the part's other servos
        /// did to it: turned and slid from the model's rest, as the mod does when the ship loads.</summary>
        private static void PoseKonstructionServo(KonstructionServoGhostInfo servo, float value)
        {
            for (int i = 0; i < servo.ways.Count; i++)
            {
                servo.ways[i].value = value;
                KonstructionServoTransform moved = servo.moved[i];
                if (moved.t == null) continue;
                Quaternion turned = moved.restRot;
                Vector3 slid = Vector3.zero;
                for (int w = 0; w < moved.ways.Count; w++)
                {
                    Vector3 way = moved.ways[w].perUnit * moved.ways[w].value;
                    if (moved.ways[w].turns) turned *= Quaternion.Euler(way);
                    else slid += way;
                }
                moved.t.localRotation = turned;
                moved.t.localPosition = moved.restPos + turned * slid / moved.parentScale;
            }
        }
    }
}
