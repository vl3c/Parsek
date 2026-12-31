using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>One wheel of a KSPWheelBase: its collider and what the module's physics takes from it.</summary>
    internal sealed class KspWheelColliderSpec
    {
        public string colliderName;
        public int duplicateIndex;
        public float radius;
        public float travel;
        public float loadShare;
    }

    /// <summary>One submodule's transform, bound to a wheel of a base module.</summary>
    internal struct KspWheelPieceSpec
    {
        public string transformName;
        public int baseIndex;
        public int wheelIndex;
        public Vector3 axis;
    }

    internal struct KspWheelSteerSpec
    {
        public KspWheelPieceSpec piece;
        public float maxDegrees;
        /// <summary>The player's own setting, 0 to 1.</summary>
        public float limit;
    }

    internal struct KspWheelStrutSpec
    {
        public KspWheelPieceSpec piece;
        public float offset;
        /// <summary>The other wheels whose travel is averaged into this one's. Null for none.</summary>
        public int[] secondaryWheels;
        public float retractedPosition;
        public float deployStart;
        public float deployEnd;
    }

    /// <summary>One transform a player's slider moves: its change at 100 percent, times the slider.</summary>
    internal struct KspWheelSliderSpec
    {
        public string transformName;
        public Vector3 position;
        public Vector3 eulerAngles;
        public Vector3 scale;
        /// <summary>The slider also follows the leg's deployment.</summary>
        public bool followsDeploy;
    }

    /// <summary>A track's belt (KSPWheelTracks): a texture that runs over one skinned mesh.</summary>
    internal struct KspWheelBeltSpec
    {
        public KspWheelPieceSpec piece;
        /// <summary>Which of the part's skinned meshes.</summary>
        public int meshIndex;
        /// <summary>The metres of belt one texture covers, negative for one that runs the other way.</summary>
        public float length;
        /// <summary>1 or -1: the side the tread's pattern points to.</summary>
        public int direction;
    }

    /// <summary>
    /// A clip the wheels play while the part stands on them (KSPWheelAnimation): Critter Crawler's walking
    /// legs. It runs with the mean speed of all wheels of its base, the way its own wheel turns.
    /// </summary>
    internal struct KspWheelDriveClipSpec
    {
        public KspWheelPieceSpec piece;
        public string clipName;
        /// <summary>The seconds of clip one metre of ground plays, negative for one that runs the other way.</summary>
        public float clipSecondsPerMeter;
        /// <summary>The clip starts over at its end; one that does not runs back.</summary>
        public bool wraps;
    }

    /// <summary>
    /// An adjustable landing gear (KSPWheelAdjustableGear): the names of what it moves and the build's
    /// settings. Its whole pose is a function of one number, 0 folded to 1 out.
    /// </summary>
    internal sealed class KspWheelGearSpec
    {
        public string strutName, targetArmName, targetName, targetRotatorName, wheelContainerName, wheelMeshName;
        public string rearDoorFlipName, rearDoorName, rightDoorName, leftDoorName;
        public bool allowFlip, sideMode, flipped;
        public float strutFoldedAngle, wheelFoldedAngle, bogeyFoldedAngle;
        public float strutAngle, wheelAngle;
        /// <summary>How far the strut is drawn out, in metres.</summary>
        public float extension;
    }

    /// <summary>The angles, in degrees, a landing gear stands at.</summary>
    internal struct KspWheelGearPose
    {
        /// <summary>The fold of the strut, of the wheel about it and of the bogey.</summary>
        public float strutFold, wheelFold, bogeyFold;
        public float strutAngle, wheelAngle;
        public float sideDoors, rearDoor;
        /// <summary>0 to 1: how far the strut and its suspension reach out.</summary>
        public float reach;
    }

    /// <summary>
    /// What the KSPWheel modules of one part say, read from the part config and the saved part. KSPWheel
    /// is the wheel library Kerbal Foundries is built on and other packs use, so everything here goes by
    /// module name and by the fields the library itself reads (KSPWheel.dll, decompiled). Pure: no Unity
    /// call and no mod type.
    /// </summary>
    internal sealed class KspWheelSpec
    {
        internal const string RotationModuleName = "KSPWheelRotation";
        internal const string SteeringModuleName = "KSPWheelSteering";
        internal const string SuspensionModuleName = "KSPWheelSuspension";
        internal const string SliderModuleName = "KSPWheelAdjustableDeployment";
        internal const string TracksModuleName = "KSPWheelTracks";
        internal const string ConstraintsModuleName = "KSPWheelConstraints";
        internal const string DriveClipModuleName = "KSPWheelAnimation";

        /// <summary>The wheels of each KSPWheelBase, in module order.</summary>
        internal readonly List<List<KspWheelColliderSpec>> bases = new List<List<KspWheelColliderSpec>>();
        internal readonly List<float> springRatings = new List<float>();
        internal readonly List<KspWheelPieceSpec> rollers = new List<KspWheelPieceSpec>();
        internal readonly List<KspWheelSteerSpec> steers = new List<KspWheelSteerSpec>();
        internal readonly List<KspWheelStrutSpec> struts = new List<KspWheelStrutSpec>();
        internal readonly List<KspWheelSliderSpec> sliders = new List<KspWheelSliderSpec>();
        internal readonly List<KspWheelBeltSpec> belts = new List<KspWheelBeltSpec>();
        internal readonly List<KspWheelDriveClipSpec> driveClips = new List<KspWheelDriveClipSpec>();
        private readonly List<float> topSpeeds = new List<float>();
        /// <summary>The part folds: its state is on the base module, its clip on this one.</summary>
        internal bool folds;
        internal string foldClip;
        internal float foldSpeed = 1f;
        internal bool foldInverted;
        /// <summary>Set for a landing gear, which folds by its own pose and has no clip.</summary>
        internal KspWheelGearSpec gear;
        private float gearSteering;

        internal static bool HasBase(ConfigNode partConfig)
            => GhostPartScale.FindModule(partConfig, KspWheelModule.BaseModuleName) != null;

        /// <summary>The wheel a piece belongs to; null when the config names one that is not there.</summary>
        internal KspWheelColliderSpec WheelOf(KspWheelPieceSpec piece)
            => piece.baseIndex >= 0 && piece.baseIndex < bases.Count
                && piece.wheelIndex >= 0 && piece.wheelIndex < bases[piece.baseIndex].Count
                ? bases[piece.baseIndex][piece.wheelIndex] : null;

        /// <summary>Null for a part without a KSPWheelBase.</summary>
        internal static KspWheelSpec Parse(ConfigNode partConfig, ConfigNode savedPart)
        {
            ConfigNode[] modules = partConfig?.GetNodes("MODULE");
            if (modules == null || !HasBase(partConfig)) return null;
            var spec = new KspWheelSpec();
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int m = 0; m < modules.Length; m++)
            {
                ConfigNode module = modules[m];
                string name = module.GetValue("name") ?? string.Empty;
                seen.TryGetValue(name, out int occurrence);
                seen[name] = occurrence + 1;
                ConfigNode saved = ProceduralPartShape.SavedModule(savedPart, name, occurrence);
                switch (name)
                {
                    case KspWheelModule.BaseModuleName:
                        spec.bases.Add(ReadWheels(module));
                        spec.springRatings.Add(Number(saved, "springRating", Number(module, "springRating", 0.5f)));
                        spec.topSpeeds.Add(TopSpeed(module, spec.bases[spec.bases.Count - 1]));
                        break;
                    case RotationModuleName:
                        spec.rollers.Add(ReadPiece(module, "wheelMeshName", string.Empty, "rotationAxis", Vector3.left));
                        break;
                    case SteeringModuleName:
                        spec.steers.Add(ReadSteer(module, saved));
                        break;
                    case SuspensionModuleName:
                        spec.struts.Add(ReadStrut(module));
                        break;
                    case SliderModuleName:
                        AddSliders(spec.sliders, module, saved);
                        break;
                    case KspWheelModule.DeploymentModuleName:
                        spec.folds = true;
                        spec.foldClip = module.GetValue("animationName")?.Trim();
                        spec.foldSpeed = Number(module, "animationSpeed", 1f);
                        spec.foldInverted = Flag(module, "invertAnimation");
                        break;
                    case TracksModuleName:
                        spec.belts.Add(new KspWheelBeltSpec
                        {
                            piece = ReadPiece(module, string.Empty, string.Empty, string.Empty, Vector3.zero),
                            meshIndex = (int)Number(module, "smrIndex", 0f),
                            length = Number(module, "trackLength", 10f),
                            direction = (int)Number(module, "trackDir", 1f) * (Flag(saved, "invertTrackTexture") ? -1 : 1),
                        });
                        break;
                    case DriveClipModuleName:
                        spec.driveClips.Add(new KspWheelDriveClipSpec
                        {
                            piece = ReadPiece(module, string.Empty, string.Empty, string.Empty, Vector3.zero),
                            clipName = module.GetValue("animationName")?.Trim(),
                            clipSecondsPerMeter = Number(module, "animationSpeed", 1f) * (Flag(module, "invertAnimation") ? -1f : 1f),
                            wraps = module.GetValue("wrap") == null || Flag(module, "wrap"),
                        });
                        break;
                    case KspWheelModule.GearModuleName:
                        spec.folds = true;
                        spec.foldSpeed = Number(module, "animationSpeed", 0.25f);
                        spec.gear = ReadGear(module, saved);
                        spec.gearSteering = Number(module, "maxSteeringAngle", 25f);
                        spec.rollers.Add(ReadPiece(module, "wheelMeshName", string.Empty, "", Vector3.right));
                        break;
                }
            }
            // The config's speed is the clip's own at the base's top speed.
            for (int i = 0; i < spec.driveClips.Count; i++)
            {
                KspWheelDriveClipSpec clip = spec.driveClips[i];
                if (spec.WheelOf(clip.piece) == null) continue;
                clip.clipSecondsPerMeter /= spec.topSpeeds[clip.piece.baseIndex];
                spec.driveClips[i] = clip;
            }
            // A gear sets the steering module's limit itself: none with its wheel tilted.
            for (int i = 0; spec.gear != null && i < spec.steers.Count; i++)
            {
                KspWheelSteerSpec steer = spec.steers[i];
                float own = Math.Abs(spec.gear.wheelAngle) < 0.25f ? spec.gearSteering : 0f;
                steer.maxDegrees = own * steer.limit;
                spec.steers[i] = steer;
            }
            return spec;
        }

        /// <summary>The base's top speed in metres per second: without one of its own, that of its largest
        /// wheel at 400 turns a minute (<c>KSPWheelBase.OnStart</c>).</summary>
        private static float TopSpeed(ConfigNode module, List<KspWheelColliderSpec> wheels)
        {
            float speed = Number(module, "maxSpeed", 0f);
            if (speed > 0f) return speed;
            float radius = 0f;
            foreach (KspWheelColliderSpec wheel in wheels) radius = Math.Max(radius, wheel.radius);
            return radius > 0f ? radius * 400f * (float)Math.PI * 2f / 60f : 1f;
        }

        private static List<KspWheelColliderSpec> ReadWheels(ConfigNode module)
        {
            var wheels = new List<KspWheelColliderSpec>();
            foreach (ConfigNode wheel in module.GetNodes("WHEEL"))
                wheels.Add(new KspWheelColliderSpec
                {
                    colliderName = wheel.GetValue("colliderName")?.Trim() ?? "WheelCollider",
                    duplicateIndex = (int)Number(wheel, "indexInDuplicates", 0f),
                    radius = Number(wheel, "radius", 0.25f),
                    travel = Number(wheel, "travel", 0.25f),
                    loadShare = Number(wheel, "load", 1f),
                });
            if (wheels.Count == 0)
                wheels.Add(new KspWheelColliderSpec
                {
                    colliderName = module.GetValue("wheelColliderName")?.Trim() ?? "WheelCollider",
                    duplicateIndex = (int)Number(module, "indexInDuplicates", 0f),
                    radius = Number(module, "wheelRadius", 0.25f),
                    travel = Number(module, "suspensionTravel", 0.25f),
                    loadShare = 1f,
                });
            return wheels;
        }

        private static KspWheelPieceSpec ReadPiece(
            ConfigNode module, string nameKey, string defaultName, string axisKey, Vector3 defaultAxis)
            => new KspWheelPieceSpec
            {
                transformName = module.GetValue(nameKey)?.Trim() ?? defaultName,
                baseIndex = (int)Number(module, "baseModuleIndex", 0f),
                wheelIndex = (int)Number(module, "wheelIndex", 0f),
                axis = Vector(module, axisKey, defaultAxis),
            };

        /// <summary>The most a wheel turns: 0 with its steering locked. The player's own low-speed limit
        /// scales it; the limit at speed only ever narrows a turn the recorded path already shows.</summary>
        private static KspWheelSteerSpec ReadSteer(ConfigNode module, ConfigNode saved)
        {
            float limit = Flag(saved, "steeringLocked") ? 0f : Number(saved, "steeringLimit", 1f);
            return new KspWheelSteerSpec
            {
                piece = ReadPiece(module, "steeringName", string.Empty, "steeringAxis", Vector3.up),
                limit = limit,
                maxDegrees = Math.Abs(Number(module, "maxSteeringAngle", 0f)) * limit,
            };
        }

        private static KspWheelGearSpec ReadGear(ConfigNode module, ConfigNode saved)
        {
            string Name(string key) => module.GetValue(key)?.Trim() ?? string.Empty;
            float Setting(string key) => Number(saved, key, Number(module, key, 0f));
            return new KspWheelGearSpec
            {
                strutName = Name("suspensionContainer1Name"), targetArmName = Name("suspensionContainer2Name"),
                targetName = Name("suspensionTargetName"), targetRotatorName = Name("suspensionRotatorName"),
                wheelContainerName = Name("wheelContainerName"), wheelMeshName = Name("wheelMeshName"),
                rearDoorFlipName = Name("rearDoorFlipName"), rearDoorName = Name("rearDoorName"),
                rightDoorName = Name("rightDoorName"), leftDoorName = Name("leftDoorName"),
                allowFlip = Flag(module, "allowFlip"), sideMode = Flag(module, "sideMode"),
                flipped = Flag(saved, "isFlipped"),
                strutFoldedAngle = Number(module, "mainStrutRetractedAngle", 90f),
                wheelFoldedAngle = Number(module, "secStrutRetractedAngle", 90f),
                bogeyFoldedAngle = Number(module, "wheelBogeyRetractedAngle", 0f),
                strutAngle = Setting("strutRotation"), wheelAngle = Setting("wheelRotation"),
                extension = Setting("strutExtension") * Number(module, "maxExtension", 0.5f),
            };
        }

        /// <summary>
        /// Pure: how a landing gear stands at <paramref name="time"/>, 0 folded to 1 out
        /// (<c>KSPWheelAdjustableGear.updateAnimation</c>): the doors open, the strut swings out, the wheel
        /// turns about it, then the strut reaches out and takes the build's angles while the side doors
        /// close.
        /// </summary>
        internal static KspWheelGearPose GearPoseAt(KspWheelGearSpec gear, float time)
        {
            float folded = 1f - Ramp(time, 0.15f, 0.4f), turned = 1f - Ramp(time, 0.4f, 0.6f);
            float reach = Ramp(time, 0.6f, 0.85f), open = Ramp(time, 0f, 0.15f);
            float mirror = gear.flipped && !gear.sideMode ? -1f : 1f;
            return new KspWheelGearPose
            {
                strutFold = folded * gear.strutFoldedAngle,
                wheelFold = turned * gear.wheelFoldedAngle * mirror,
                bogeyFold = turned * gear.bogeyFoldedAngle * mirror,
                strutAngle = reach * gear.strutAngle * mirror,
                wheelAngle = reach * gear.wheelAngle * (gear.flipped && gear.sideMode ? -1f : 1f),
                sideDoors = 90f * (open - reach),
                rearDoor = 90f * open + (gear.allowFlip ? reach * Math.Max(0f, -gear.strutAngle) : 0f),
                reach = reach,
            };
        }

        private static float Ramp(float time, float from, float to)
            => time <= from ? 0f : time >= to ? 1f : (time - from) / (to - from);

        private static KspWheelStrutSpec ReadStrut(ConfigNode module)
        {
            string secondary = module.GetValue("secondaryWheels");
            var others = new List<int>();
            foreach (string index in (secondary ?? string.Empty).Split(','))
                if (int.TryParse(index.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int wheel))
                    others.Add(wheel);
            return new KspWheelStrutSpec
            {
                piece = ReadPiece(module, "suspensionName", "suspension", "suspensionAxis", Vector3.up),
                offset = Number(module, "suspensionOffset", 0f),
                secondaryWheels = others.Count > 0 ? others.ToArray() : null,
                retractedPosition = Number(module, "retractedPosition", 1f),
                deployStart = Number(module, "deployStart", 0.5f),
                deployEnd = Number(module, "deployEnd", 0.7f),
            };
        }

        /// <summary>A slider at 0 moves nothing, so its transforms are left out.</summary>
        private static void AddSliders(List<KspWheelSliderSpec> sliders, ConfigNode module, ConfigNode saved)
        {
            float value = Number(saved, "ControlValue", Number(module, "ControlValue", 0f));
            if (value == 0f) return;
            foreach (ConfigNode moved in module.GetNodes("TRANSFORM"))
                sliders.Add(new KspWheelSliderSpec
                {
                    transformName = moved.GetValue("transformName")?.Trim() ?? string.Empty,
                    position = Vector(moved, "localPosition", Vector3.zero) * value,
                    eulerAngles = Vector(moved, "localRotation", Vector3.zero) * value,
                    scale = Vector(moved, "localScale", Vector3.zero) * value,
                    followsDeploy = Flag(module, "useDeployModule"),
                });
        }

        /// <summary>
        /// Pure: how far a resting wheel is pressed in, as a share of its travel. The library sizes every
        /// spring to its craft (<c>KSPWheelBase.updateSuspension</c>: craft mass / travel * loadShare *
        /// springRating * gravity), so mass and gravity drop out, and wheels standing on one floor all
        /// take the same share: 1 over the sum of loadShare * springRating.
        /// </summary>
        internal static float RestingCompression(float springSum)
            => springSum > 1f ? 1f / springSum : springSum > 0f ? 1f : 0f;

        /// <summary>
        /// Pure: how far down its axis a suspension stands, in metres
        /// (<c>KSPWheelSuspension.preWheelFrameUpdate</c>). <paramref name="deployFraction"/> is 1 for a
        /// part that does not fold.
        /// </summary>
        internal static float StrutLength(float travel, float offset, float retractedPosition, float deployStart,
            float deployEnd, bool deployed, bool broken, float deployFraction, float compression)
        {
            if (broken) return offset;
            float down = 1f - compression;
            if (!deployed && deployFraction < deployEnd)
                down = deployFraction < deployStart ? retractedPosition
                    : retractedPosition + (down - retractedPosition)
                        * (deployFraction - deployStart) / (deployEnd - deployStart);
            return travel * down + offset;
        }

        /// <summary>
        /// Pure: where a belt's texture stands after <paramref name="meters"/> of ground
        /// (<c>KSPWheelTracks.preWheelFrameUpdate</c>), kept within one texture.
        /// </summary>
        internal static float NextBeltOffset(float offset, float meters, float length, int direction)
        {
            if (length == 0f) return offset;
            double next = offset - (double)meters * direction / length;
            return (float)(next - Math.Floor(next));
        }

        /// <summary>
        /// Pure: where a drive clip stands after <paramref name="meters"/> of ground, in clip lengths. Kept
        /// within one round, which is two lengths for a clip that runs back.
        /// </summary>
        internal static float NextDrivePhase(float phase, float meters, float clipsPerMeter, bool wraps)
        {
            double round = wraps ? 1.0 : 2.0;
            double next = (phase + (double)meters * clipsPerMeter) / round;
            next = (next - Math.Floor(next)) * round;
            return double.IsNaN(next) ? phase : (float)next;
        }

        /// <summary>Pure: the clip's position, 0 to 1, at a phase of its round.</summary>
        internal static float DriveClipPosition(float phase, bool wraps)
            => wraps ? (phase >= 1f ? 0f : phase) : phase > 1f ? 2f - phase : phase;

        private static float Number(ConfigNode node, string key, float missing)
            => float.TryParse(node?.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                && !float.IsNaN(value) && !float.IsInfinity(value) ? value : missing;

        private static bool Flag(ConfigNode node, string key)
            => bool.TryParse(node?.GetValue(key)?.Trim(), out bool value) && value;

        internal static Vector3 Vector(ConfigNode node, string key, Vector3 missing)
        {
            string[] parts = node?.GetValue(key)?.Split(',');
            if (parts == null || parts.Length != 3) return missing;
            var value = new float[3];
            for (int i = 0; i < 3; i++)
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value[i]))
                    return missing;
            return new Vector3(value[0], value[1], value[2]);
        }
    }
}
