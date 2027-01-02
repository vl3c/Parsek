using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>The parts of a ship while its flight is read: which are still there, and which wheels, engines and parachutes work.</summary>
    internal sealed class FlightCraft
    {
        /// <summary>Less solid fuel than in any booster: a motor that pushes a stage away.</summary>
        private const double SmallestBooster = 20;
        private const string EscapeTower = "LaunchEscapeSystem";
        /// <summary>Fewer wheels carry no ship; a landing gear alone may touch the ground first.</summary>
        private const int WheelsToRoll = 2;

        private sealed class CraftPart
        {
            internal bool IsGone;
            internal bool IsClamp;
            internal bool IsBooster;
            internal bool IsWheel;
            internal bool IsWheelUp;
            /// <summary>Null for none: most parts have none or one, and a craft has hundreds.</summary>
            internal List<CraftPart> Children;
        }

        private readonly List<CraftPart> noParts = new List<CraftPart>(0);
        private readonly Dictionary<uint, CraftPart> parts = new Dictionary<uint, CraftPart>();
        private readonly Dictionary<ulong, CraftPart> burning = new Dictionary<ulong, CraftPart>();
        private readonly HashSet<uint> canopies = new HashSet<uint>();
        private readonly Recording rec;
        private readonly int kerbalsAtStart;

        internal FlightCraft(Recording rec)
        {
            this.rec = rec;
            ConfigNode craft = rec.GhostVisualSnapshot ?? rec.VesselSnapshot;
            var inOrder = new List<CraftPart>();
            var parentOf = new List<int>();
            int seated = 0;
            for (int n = 0; n < (craft?.nodes.Count ?? 0); n++)
            {
                ConfigNode node = craft.nodes[n];
                if (node.name != "PART")
                    continue;
                CraftPart part = Make(node);
                inOrder.Add(part);
                for (int v = 0; v < node.values.Count; v++)
                    seated += node.values[v].name == "crew" ? 1 : 0;
                int parent;
                parentOf.Add(int.TryParse(node.GetValue("parent"), NumberStyles.Integer, CultureInfo.InvariantCulture, out parent) ? parent : -1);
                uint id;
                if (uint.TryParse(node.GetValue("persistentId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                    parts[id] = part;
            }
            for (int i = 0; i < inOrder.Count; i++)
            {
                int parent = parentOf[i];
                if (parent == i || parent < 0 || parent >= inOrder.Count)
                    continue;
                inOrder[parent].Children = inOrder[parent].Children ?? new List<CraftPart>(1);
                inOrder[parent].Children.Add(inOrder[i]);
            }
            kerbalsAtStart = rec.StartCrew != null ? Sum(rec.StartCrew) : seated;
            IsKerbal = !string.IsNullOrEmpty(rec.EvaCrewName);
        }

        private static int Sum(Dictionary<string, int> crew)
        {
            int all = 0;
            foreach (int of in crew.Values)
                all += of;
            return all;
        }

        private static CraftPart Make(ConfigNode node)
        {
            string name = PartName(node.GetValue("name"));
            var part = new CraftPart { IsClamp = IsClampName(name) };
            bool isEngine = false;
            for (int i = 0; i < node.nodes.Count; i++)
            {
                ConfigNode module = node.nodes[i];
                switch (module.name == "MODULE" ? module.GetValue("name") : null)
                {
                    case "LaunchClamp":
                        part.IsClamp = true;
                        break;
                    case "ModuleEngines":
                    case "ModuleEnginesFX":
                        isEngine = true;
                        break;
                    // A landing leg has neither.
                    case "ModuleWheelBrakes":
                    case "ModuleWheelMotor":
                    case "ModuleWheelMotorSteering":
                    case "KSPWheelBase":
                        part.IsWheel = true;
                        break;
                    case "ModuleWheelDeployment":
                        part.IsWheelUp = module.GetValue("stateString") != null && module.GetValue("stateString") != "Deployed";
                        break;
                }
            }
            for (int i = 0; i < node.nodes.Count && isEngine; i++)
            {
                ConfigNode resource = node.nodes[i];
                double most;
                if (resource.name == "RESOURCE" && name != EscapeTower && resource.GetValue("name") == "SolidFuel"
                    && double.TryParse(resource.GetValue("maxAmount"), NumberStyles.Float, CultureInfo.InvariantCulture, out most))
                    part.IsBooster = most >= SmallestBooster;
            }
            return part;
        }

        private static string PartName(string raw) => UncountedParts.NameOf(raw) ?? "";

        private static bool IsClampName(string name) => name.StartsWith("launchClamp", StringComparison.OrdinalIgnoreCase);

        internal readonly bool IsKerbal;

        /// <summary>Engines that burn now; no RCS and no jetpack.</summary>
        internal int Burning => burning.Count;
        internal int BurningBoosters { get; private set; }
        internal bool HasCanopy => canopies.Count > 0;

        /// <summary>It stands on wheels that are down.</summary>
        internal bool HasWheelsDown { get; private set; }
        private bool isWheelsCounted;

        /// <summary>A part with no row in the craft is no clamp, unless it is called one.</summary>
        internal bool IsClamp(PartEvent happened)
        {
            CraftPart part;
            return parts.TryGetValue(happened.partPersistentId, out part) && part.IsClamp || IsClampName(happened.partName ?? "");
        }

        /// <summary>What is left of it; 1 at least, for a craft that was not saved.</summary>
        internal int PartsLeft()
        {
            int left = 0;
            foreach (CraftPart part in parts.Values)
                left += part.IsGone || part.IsClamp ? 0 : 1;
            return Math.Max(1, left);
        }

        /// <summary>To be asked once before the first event.</summary>
        internal void CountWheels()
        {
            int down = 0;
            foreach (CraftPart part in parts.Values)
                down += part.IsWheel && !part.IsWheelUp && !part.IsGone ? 1 : 0;
            HasWheelsDown = down >= WheelsToRoll;
            isWheelsCounted = true;
        }

        internal void Apply(PartEvent happened)
        {
            CraftPart part;
            parts.TryGetValue(happened.partPersistentId, out part);
            ulong engine = (ulong)happened.partPersistentId << 8 | (uint)happened.moduleIndex;
            switch (happened.eventType)
            {
                case PartEventType.Decoupled:
                case PartEventType.Destroyed:
                    if (part != null)
                        Remove(part);
                    Forget(happened.partPersistentId);
                    break;
                case PartEventType.EngineIgnited:
                    burning[engine] = part;
                    break;
                case PartEventType.EngineThrottle:
                    if (happened.value > 0)
                        burning[engine] = part;
                    else
                        burning.Remove(engine);
                    break;
                case PartEventType.EngineShutdown:
                    burning.Remove(engine);
                    break;
                case PartEventType.ParachuteDeployed:
                case PartEventType.ParachuteSemiDeployed:
                    canopies.Add(happened.partPersistentId);
                    break;
                case PartEventType.ParachuteCut:
                case PartEventType.ParachuteDestroyed:
                case PartEventType.ParachuteRepacked:
                    canopies.Remove(happened.partPersistentId);
                    break;
                case PartEventType.GearDeployed:
                case PartEventType.GearRetracted:
                    if (part != null)
                        part.IsWheelUp = happened.eventType == PartEventType.GearRetracted;
                    break;
                default:
                    return;
            }
            BurningBoosters = 0;
            foreach (CraftPart burns in burning.Values)
                BurningBoosters += burns != null && burns.IsBooster ? 1 : 0;
            if (isWheelsCounted)
                CountWheels();
        }

        private void Remove(CraftPart gone)
        {
            var open = new Stack<CraftPart>();
            open.Push(gone);
            while (open.Count > 0)
            {
                CraftPart part = open.Pop();
                if (part.IsGone)
                    continue;
                part.IsGone = true;
                foreach (CraftPart child in part.Children ?? noParts)
                    open.Push(child);
            }
        }

        private void Forget(uint partId)
        {
            canopies.RemoveWhere(id => id == partId || IsGone(id));
            var stopped = new List<ulong>();
            foreach (KeyValuePair<ulong, CraftPart> engine in burning)
            {
                if (engine.Key >> 8 == partId || engine.Value != null && engine.Value.IsGone)
                    stopped.Add(engine.Key);
            }
            foreach (ulong engine in stopped)
                burning.Remove(engine);
        }

        private bool IsGone(uint id)
        {
            CraftPart part;
            return parts.TryGetValue(id, out part) && part.IsGone;
        }

        /// <summary>Kerbals aboard at a date.</summary>
        internal int KerbalsAt(double ut)
        {
            if (IsKerbal)
                return 1;
            int at = CrewSeatingList.IndexAt(rec.CrewSeatings, ut);
            return at >= 0 ? rec.CrewSeatings[at].Seats.Count : kerbalsAtStart;
        }
    }
}
