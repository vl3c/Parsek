using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// What of a watched ship only the player changes, read at the baseline of the post-switch watch.
    /// </summary>
    internal sealed class ShipActPicture
    {
        /// <summary>The levers and axes of the ship (<see cref="WaitingFlightShipActs.ReadControls"/>).</summary>
        public float[] Controls = new float[0];
        /// <summary>Engines that are lit or ran dry, their own throttle sliders, open drain valves.</summary>
        public HashSet<string> Switches = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Which converters of a part run, by part (<see cref="ConverterSet.Read"/>).</summary>
        public Dictionary<uint, int> Converters = new Dictionary<uint, int>();
        public Dictionary<string, ProtoCrewMember> Crew = new Dictionary<string, ProtoCrewMember>(StringComparer.Ordinal);
        public int PartCount;
        /// <summary>The player moved a lever or an axis since the baseline.</summary>
        public bool ControlsUsed;
        /// <summary>The player pumped a resource from one part to another since the baseline.</summary>
        public bool FuelPumped;
        /// <summary>The player switched a converter or opened a valve since the baseline.</summary>
        public bool Switched;
    }

    /// <summary>
    /// The stricter first change of a ship while a crashed flight waits (design 5.4 game rule 11).
    /// A first change saves that flight and takes it out of Revert's reach, so there only what the
    /// player did counts. Every fact here is one a running base, a mod part, crash debris or drag
    /// cannot make: a lever or axis moved, an engine lit, a converter or valve switched by hand, fuel
    /// pumped through the part window, a kerbal taken aboard or out. A change of the ship's totals, its
    /// place or its orbit counts only together with one of them.
    /// </summary>
    internal static class WaitingFlightShipActs
    {
        private const float ControlEpsilon = 0.01f;
        // ReadControls puts the axes that spring back first, then the throttle and the brakes.
        internal const int FirstLever = 11;

        // ---------------------------------------------------------------- pure

        /// <summary>
        /// A lever stands elsewhere than at the baseline, or an axis was pushed. Compared, not read as
        /// zero: a ship is handed over with its throttle and trim where it had them. An axis that goes
        /// back to neutral is a key let go, perhaps one still held from the ship that crashed; it is no
        /// act, and the baseline takes it so that the next push counts.
        /// </summary>
        internal static bool ControlsMoved(float[] baseline, float[] now)
        {
            bool moved = false;
            for (int i = 0; i < now.Length && i < baseline.Length; i++)
            {
                if (Math.Abs(now[i] - baseline[i]) <= ControlEpsilon)
                    continue;
                if (i >= FirstLever || Math.Abs(now[i]) > ControlEpsilon)
                    moved = true;
                else
                    baseline[i] = now[i];
            }
            return moved;
        }

        /// <summary>
        /// Pure: somebody switched a converter of the part. The known set is brought up to date, so a
        /// drill that stops for want of ore is taken over and does not hide or make a later switch.
        /// </summary>
        internal static bool ConverterSwitched(
            Dictionary<uint, int> known, uint partPid, int running, int byThemselves)
        {
            known.TryGetValue(partPid, out int before);
            known[partPid] = running;
            return before != running && !ConverterSet.AllSwitchedThemselves(before, running, byThemselves);
        }

        /// <summary>
        /// Pure: an engine was lit, shut down or given another throttle of its own, or a valve opened.
        /// A valve that closes does not count: it closes by itself on an empty tank. <paramref name="onlyOn"/> leaves the shut-down
        /// out, for a caller in the middle of a break that took an engine off the ship.
        /// </summary>
        internal static bool SwitchesThrown(HashSet<string> before, HashSet<string> now, bool onlyOn = false)
        {
            foreach (string token in now)
                if (!before.Contains(token))
                    return true;
            if (onlyOn)
                return false;
            foreach (string token in before)
                if (token.StartsWith(EngineToken, StringComparison.Ordinal) && !now.Contains(token))
                    return true;
            return false;
        }

        /// <summary>
        /// Pure: a kerbal came aboard, or one left alive. A kerbal who died aboard, or whose trade
        /// a life-support mod changed, is nobody's doing.
        /// </summary>
        internal static bool CrewMoved(
            Dictionary<string, ProtoCrewMember> before, Dictionary<string, ProtoCrewMember> now)
        {
            foreach (string name in now.Keys)
                if (!before.ContainsKey(name))
                    return true;
            foreach (KeyValuePair<string, ProtoCrewMember> member in before)
                if (!now.ContainsKey(member.Key) && member.Value != null
                    && member.Value.rosterStatus != ProtoCrewMember.RosterStatus.Dead
                    && member.Value.rosterStatus != ProtoCrewMember.RosterStatus.Missing)
                    return true;
            return false;
        }

        // ---------------------------------------------------------------- the ship's parts

        private const string EngineToken = "engine:";
        private const string ValveToken = "valve:";
        private const string SliderToken = "slider:";

        /// <summary>An engine out of fuel still counts as lit: stock shuts some down by itself then
        /// (decompiled <c>ModuleEngines.Flameout</c>).</summary>
        internal static HashSet<string> ReadSwitches(Vessel v)
        {
            var on = new HashSet<string>(StringComparer.Ordinal);
            for (int p = 0; v?.parts != null && p < v.parts.Count; p++)
            {
                PartModuleList modules = v.parts[p]?.Modules;
                for (int m = 0; modules != null && m < modules.Count; m++)
                {
                    string token = null;
                    if (modules[m] is ModuleEngines engine)
                        token = engine.EngineIgnited || engine.flameout ? EngineToken : null;
                    else if (modules[m] is ModuleResourceDrain valve)
                        token = valve.IsDraining ? ValveToken : null;
                    string place = v.parts[p].persistentId.ToString(CultureInfo.InvariantCulture)
                        + ":" + m.ToString(CultureInfo.InvariantCulture);
                    if (token != null)
                        on.Add(token + place);
                    if (modules[m] is ModuleEngines own && own.independentThrottle)
                        on.Add(SliderToken + place + ":" + own.independentThrottlePercentage.ToString(
                            "F0", CultureInfo.InvariantCulture));
                }
            }
            return on;
        }

        private static Dictionary<uint, int> ReadConverters(Vessel v)
        {
            var running = new Dictionary<uint, int>();
            for (int p = 0; v?.parts != null && p < v.parts.Count; p++)
                if (v.parts[p] != null)
                    running[v.parts[p].persistentId] = ConverterSet.Read(v.parts[p]);
            return running;
        }

        private static Dictionary<string, ProtoCrewMember> ReadCrew(Vessel v)
        {
            var aboard = new Dictionary<string, ProtoCrewMember>(StringComparer.Ordinal);
            for (int p = 0; v?.parts != null && p < v.parts.Count; p++)
            {
                List<ProtoCrewMember> crew = v.parts[p]?.protoModuleCrew;
                for (int c = 0; crew != null && c < crew.Count; c++)
                    if (crew[c] != null)
                        aboard[crew[c].name] = crew[c];
            }
            return aboard;
        }

        internal static ShipActPicture Take(Vessel v, float[] controls) => new ShipActPicture
        {
            Controls = controls,
            Switches = ReadSwitches(v),
            Converters = ReadConverters(v),
            Crew = ReadCrew(v),
            PartCount = v?.parts?.Count ?? 0,
        };

        /// <summary>After a part was torn off: the ship as it is now. What the player did stays noted.</summary>
        internal static ShipActPicture TakeAgain(Vessel v, ShipActPicture before)
        {
            ShipActPicture now = Take(v, before.Controls);
            now.ControlsUsed = before.ControlsUsed;
            now.FuelPumped = before.FuelPumped;
            now.Switched = before.Switched;
            return now;
        }

        internal static bool CrewMoved(Vessel v, ShipActPicture picture) => CrewMoved(picture.Crew, ReadCrew(v));

        /// <summary>
        /// The change of the ship's resources is the player's: he switched a converter or a valve, or
        /// pumped. The amounts themselves say nothing, because a fuel cell, a drill, life support or
        /// boiloff moves them too, each mod in its own way.
        /// </summary>
        internal static bool ResourcesMovedByPlayer(Vessel v, ShipActPicture picture)
        {
            for (int p = 0; v?.parts != null && p < v.parts.Count; p++)
                if (v.parts[p] != null && ConverterSwitched(
                        picture.Converters, v.parts[p].persistentId,
                        ConverterSet.Read(v.parts[p]), ConverterSet.ReadSwitchedByThemselves(v.parts[p])))
                    picture.Switched = true;
            return picture.Switched || picture.FuelPumped || SwitchesThrown(picture.Switches, ReadSwitches(v));
        }

        /// <summary>A panel, antenna or radiator that debris or the wind broke is taken out of the
        /// baseline: nobody folded it.</summary>
        internal static void ForgetBrokenDeployables(Vessel v, ICollection<string> baselineTokens)
        {
            for (int p = 0; baselineTokens != null && v?.parts != null && p < v.parts.Count; p++)
            {
                PartModuleList modules = v.parts[p]?.Modules;
                for (int m = 0; modules != null && m < modules.Count; m++)
                {
                    if (!(modules[m] is ModuleDeployablePart deployable)
                        || deployable.deployState != ModuleDeployablePart.DeployState.BROKEN)
                        continue;
                    string token = "deployable:" + v.parts[p].persistentId.ToString(CultureInfo.InvariantCulture);
                    baselineTokens.Remove(token + ":" + m.ToString(CultureInfo.InvariantCulture));
                    if (ReferenceEquals(v.parts[p].FindModuleImplementing<ModuleDeployablePart>(), deployable))
                        baselineTokens.Remove(token);
                }
            }
        }

        // ---------------------------------------------------------------- live KSP

        /// <summary>
        /// The player's stick and the ship's controls, the brakes among them (a rover let go on a
        /// slope rolls). With SAS on, the ship's own turn axes carry SAS's corrections and are left out.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static float[] ReadControls(Vessel v, bool sasEnabled)
        {
            FlightCtrlState stick = FlightInputHandler.state;
            FlightCtrlState ship = v.ctrlState;
            bool turn = ship != null && !sasEnabled;
            return new[]
            {
                stick?.pitch ?? 0f, stick?.yaw ?? 0f, stick?.roll ?? 0f,
                turn ? ship.pitch : 0f, turn ? ship.yaw : 0f, turn ? ship.roll : 0f,
                ship?.X ?? 0f, ship?.Y ?? 0f, ship?.Z ?? 0f,
                ship?.wheelThrottle ?? 0f, ship?.wheelSteer ?? 0f,
                ship?.mainThrottle ?? 0f,
                v.ActionGroups != null && v.ActionGroups[KSPActionGroup.Brakes] ? 1f : 0f,
            };
        }

        /// <summary>A resource transfer of the part window runs on this ship (stock's In / Out
        /// buttons). The sum over the ship stays the same, so nothing else shows it.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsPumpingFuel(Vessel v)
        {
            List<UIPartActionWindow> windows = UIPartActionController.Instance != null
                ? UIPartActionController.Instance.windows : null;
            for (int w = 0; windows != null && w < windows.Count; w++)
            {
                if (windows[w] == null || windows[w].part == null || windows[w].part.vessel != v)
                    continue;
                List<UIPartActionItem> items = windows[w].ListItems;
                for (int i = 0; items != null && i < items.Count; i++)
                    if (items[i] is UIPartActionResourceTransfer transfer
                        && transfer.State != UIPartActionResourceTransfer.FlowState.None)
                        return true;
            }
            return false;
        }

        /// <summary>A kerbal walks and flies past the ship controls, so his every move counts, except
        /// while he is knocked over.</summary>
        internal static bool IsKerbalKnockedOver(Vessel v)
        {
            KerbalEVA kerbal = v != null && v.isEVA && v.rootPart != null
                ? v.rootPart.FindModuleImplementing<KerbalEVA>() : null;
            return kerbal != null && kerbal.isRagdoll;
        }
    }
}
