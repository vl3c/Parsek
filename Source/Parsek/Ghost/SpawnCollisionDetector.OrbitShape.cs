using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>One of a part's drag cubes: the box of its rendered model in the state the cube is named after.</summary>
    internal struct PartCube
    {
        public string Name;
        public Vector3 Center;
        public Vector3 Size;
        /// <summary>A live part's share of this state; 0 is a state it is not in.</summary>
        public float Weight;
    }

    // The shape of a ship that an orbit puts into the world, with what is open on it open.
    internal static partial class SpawnCollisionDetector
    {
        /// <summary>
        /// Air kept around the real parts of a ship its orbit places, when it becomes real. Smaller than
        /// what the click of a warp to it leaves (<see cref="SpawnRoomCheck.ShapeMarginMeters"/>), so the
        /// small drift in between never moves the ship.
        /// </summary>
        internal const float OrbitShapeMarginMeters = 1f;

        // Stock's names for the two cubes of a deployed panel that follows the Sun
        // (ModuleDeployablePart.GetDragCubeNames): the second is turned by 90 degrees.
        private const string PanelCubeA = "EXTENDED_A";
        private const string PanelCubeB = "EXTENDED_B";

        private static readonly Dictionary<string, List<PartCube>> prefabCubesByPartName =
            new Dictionary<string, List<PartCube>>(StringComparer.Ordinal);

        /// <summary>
        /// The shape of a VESSEL node about its centre of mass, where an orbit holds a ship. As
        /// <see cref="ReadStandingShape"/>, but a part is as large as it is in the state the node saved:
        /// a panel, an antenna, a radiator, a bay door or a leg is open when it was open. A panel that
        /// follows the Sun takes the room of a whole turn. Null without a readable part.
        /// </summary>
        internal static StandingShape ReadOrbitShape(
            ConfigNode vesselSnapshot, Func<string, List<PartCube>> cubesOf = null)
        {
            StandingShape shape = ReadShape(vesselSnapshot, part =>
                BoxOfCubes(ShownCubes(part, (cubesOf ?? PrefabCubes)(part.GetValue("name")))));
            if (shape == null)
                return null;
            foreach (ConfigNode part in vesselSnapshot.GetNodes("PART"))
                if (TryReadFairingShell(part, out ShapeBox shell))
                    shape.Boxes.Add(shell);
            Vector3 centreOfMass = ReadCentreOfMass(vesselSnapshot);
            shape.Reach = 0f;
            for (int i = 0; i < shape.Boxes.Count; i++)
            {
                ShapeBox box = shape.Boxes[i];
                box.Center -= centreOfMass;
                shape.Boxes[i] = box;
                shape.Reach = Math.Max(shape.Reach, box.Center.magnitude + box.HalfExtents.magnitude);
            }
            return shape;
        }

        /// <summary>The snapshot's <c>CoM</c> in the root part's axes; zero when it has none.</summary>
        private static Vector3 ReadCentreOfMass(ConfigNode vesselSnapshot)
            => vesselSnapshot != null
                && GhostVisualBuilder.TryParseVector3(vesselSnapshot.GetValue("CoM"), out Vector3 centreOfMass)
                && !float.IsNaN(centreOfMass.sqrMagnitude) && !float.IsInfinity(centreOfMass.sqrMagnitude)
                ? centreOfMass
                : Vector3.zero;

        /// <summary>
        /// The cubes of the states a PART node may be in, by what stock's own modules save: a deployable's
        /// <c>deployState</c> (a broken panel is gone, as stock weighs it), a parachute's
        /// <c>persistentState</c>, an animated part's <c>animTime</c> (stock: cube A at 1, B at 0). A state
        /// the node does not tell keeps all its cubes. Pure.
        /// </summary>
        internal static List<PartCube> ShownCubes(ConfigNode part, List<PartCube> cubes)
        {
            if (cubes == null || cubes.Count < 2 || part == null)
                return cubes;
            var absent = new HashSet<string>(StringComparer.Ordinal);
            string animatedAbsent = null;
            int animated = 0;
            foreach (ConfigNode module in part.GetNodes("MODULE"))
            {
                string name = module.GetValue("name");
                string deploy = module.GetValue("deployState")?.Trim();
                if (deploy == "RETRACTED" || deploy == "BROKEN")
                {
                    absent.Add(PanelCubeA);
                    absent.Add(PanelCubeB);
                }
                string chute = name == "ModuleParachute" ? module.GetValue("persistentState")?.Trim() : null;
                if (chute != null && chute != "SEMIDEPLOYED" && chute != "DEPLOYED")
                {
                    absent.Add("SEMIDEPLOYED");
                    absent.Add("DEPLOYED");
                }
                // A ladder names its cubes A and B too.
                if (name == "RetractableLadder")
                    animated++;
                if (name == "ModuleAnimateGeneric")
                {
                    animated++;
                    if (float.TryParse(module.GetValue("animTime"), System.Globalization.NumberStyles.Float, IC, out float at))
                        animatedAbsent = at <= 0.001f ? "A" : at >= 0.999f ? "B" : null;
                }
            }
            if (animated == 1 && animatedAbsent != null)
                absent.Add(animatedAbsent);
            List<PartCube> shown = cubes.FindAll(c => c.Name == null || !absent.Contains(c.Name));
            return shown.Count > 0 ? shown : cubes;
        }

        /// <summary>A live part's cubes in the state it is in now, by stock's own weights. Pure.</summary>
        internal static List<PartCube> ShownCubes(List<PartCube> cubes)
        {
            if (cubes == null)
                return null;
            bool panelOpen = cubes.Exists(c => c.Weight > 0f && IsPanelCube(c.Name));
            List<PartCube> shown = cubes.FindAll(c => c.Weight > 0f || (panelOpen && IsPanelCube(c.Name)));
            return shown.Count > 0 ? shown : cubes;
        }

        private static bool IsPanelCube(string name) => name == PanelCubeA || name == PanelCubeB;

        /// <summary>
        /// The box in the part's axes that holds all these cubes, and the whole turn of a panel that has
        /// both its cubes. Not found without a usable one. Pure.
        /// </summary>
        internal static GhostPlaybackLogic.GhostSplashBox BoxOfCubes(List<PartCube> cubes)
        {
            bool any = false;
            Vector3 min = Vector3.zero, max = Vector3.zero;
            PartCube? a = null, b = null;
            for (int i = 0; cubes != null && i < cubes.Count; i++)
            {
                PartCube cube = cubes[i];
                float finite = cube.Center.sqrMagnitude;
                if (!GhostPlaybackLogic.IsUsableSplashBoxSize(cube.Size) || float.IsNaN(finite) || float.IsInfinity(finite))
                    continue;
                if (cube.Name == PanelCubeA) a = cube;
                if (cube.Name == PanelCubeB) b = cube;
                Include(cube.Center, cube.Size * 0.5f, ref any, ref min, ref max);
            }
            if (a.HasValue && b.HasValue)
                IncludePanelTurn(a.Value, b.Value, ref any, ref min, ref max);
            return new GhostPlaybackLogic.GhostSplashBox { center = (min + max) * 0.5f, size = max - min, found = any };
        }

        private static void Include(Vector3 center, Vector3 half, ref bool any, ref Vector3 min, ref Vector3 max)
        {
            min = any ? Vector3.Min(min, center - half) : center - half;
            max = any ? Vector3.Max(max, center + half) : center + half;
            any = true;
        }

        /// <summary>
        /// The room of a panel's whole turn. Its two cubes are a quarter turn apart, so the turn runs
        /// about the axis along which they agree, through one of the two points a quarter turn can
        /// have brought one centre to the other about (both are taken: the cubes do not tell the sense).
        /// </summary>
        private static void IncludePanelTurn(
            PartCube a, PartCube b, ref bool any, ref Vector3 min, ref Vector3 max)
        {
            int axis = 0;
            float best = float.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                float change = Math.Abs(a.Size[i] - b.Size[i]) + Math.Abs(a.Center[i] - b.Center[i]);
                if (change < best)
                {
                    best = change;
                    axis = i;
                }
            }
            int u = (axis + 1) % 3, v = (axis + 2) % 3;
            float du = (b.Center[u] - a.Center[u]) * 0.5f, dv = (b.Center[v] - a.Center[v]) * 0.5f;
            for (int sense = -1; sense <= 1; sense += 2)
            {
                Vector3 pivot = (a.Center + b.Center) * 0.5f;
                pivot[u] -= sense * dv;
                pivot[v] += sense * du;
                float radius = Math.Max(FarthestCorner(a, pivot, u, v), FarthestCorner(b, pivot, u, v));
                Vector3 half = Vector3.zero;
                half[axis] = Math.Max(a.Size[axis], b.Size[axis]) * 0.5f;
                half[u] = radius;
                half[v] = radius;
                Include(pivot, half, ref any, ref min, ref max);
            }
        }

        private static float FarthestCorner(PartCube cube, Vector3 pivot, int u, int v)
        {
            float du = Math.Abs(cube.Center[u] - pivot[u]) + cube.Size[u] * 0.5f;
            float dv = Math.Abs(cube.Center[v] - pivot[v]) + cube.Size[v] * 0.5f;
            return (float)Math.Sqrt(du * du + dv * dv);
        }

        /// <summary>A fairing's closed shell, which its part's cube does not show; false once it was jettisoned.</summary>
        private static bool TryReadFairingShell(ConfigNode part, out ShapeBox shell)
        {
            shell = default;
            ConfigNode module = GhostVisualBuilder.FindModuleNode(part, "ModuleProceduralFairing", 0);
            if (module == null || module.GetValue("fsm") == "st_flight_deployed"
                || !TryParsePartPosition(part, out Vector3 position))
                return false;
            List<(float h, float r)> sections = GhostVisualBuilder.ParseFairingSections(module);
            if (sections.Count < 2)
                return false;
            float radius = 0f;
            foreach ((float _, float r) in sections)
                radius = Math.Max(radius, r);
            float low = sections[0].h, high = sections[sections.Count - 1].h;
            Quaternion rotation = ReadPartRotation(part);
            shell = new ShapeBox
            {
                Center = position + TrajectoryMath.PureRotateVector(rotation, new Vector3(0f, (low + high) * 0.5f, 0f)),
                HalfExtents = new Vector3(radius, (high - low) * 0.5f, radius),
                Rotation = rotation,
            };
            return true;
        }

        /// <summary>A prefab's drag cubes, read once per part name; null when it has none.</summary>
        private static List<PartCube> PrefabCubes(string partName)
        {
            string key = partName ?? string.Empty;
            if (prefabCubesByPartName.TryGetValue(key, out List<PartCube> cached))
                return cached;
            List<PartCube> cubes = null;
            try
            {
                cubes = ReadPrefabCubes(partName);
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited(Tag, "prefab-cubes-failed-" + key,
                    $"Drag cubes of '{key}' threw {ex.GetType().Name}: {ex.Message}; the default part size is used", 30.0);
            }
            prefabCubesByPartName[key] = cubes;
            return cubes;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<PartCube> ReadPrefabCubes(string partName)
            => string.IsNullOrEmpty(partName)
                ? null
                : ReadCubes(PartLoader.getPartInfoByName(partName)?.partPrefab?.DragCubes);

        private static List<PartCube> ReadCubes(DragCubeList list)
        {
            if (list == null || list.None || list.Cubes == null || list.Cubes.Count == 0)
                return null;
            var cubes = new List<PartCube>(list.Cubes.Count);
            foreach (DragCube cube in list.Cubes)
                if (cube != null)
                    cubes.Add(new PartCube { Name = cube.Name, Center = cube.Center, Size = cube.Size, Weight = cube.Weight });
            return cubes;
        }
    }
}
