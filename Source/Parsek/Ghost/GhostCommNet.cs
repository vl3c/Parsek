using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Pure core of the ghost CommNet relay and control point (design section 15.6).
    // Nothing in this file calls Unity or live KSP state: the live shell
    // (GhostCommNetManager.cs) resolves prefabs, the roster and positions and feeds
    // plain values in. Every decision here is unit-tested in GhostCommNetTests.

    /// <summary>One antenna that can communicate, in stock iteration order.</summary>
    internal struct GhostAntennaPowerInput
    {
        public double Power;
        public bool IsRelay;
        public bool Combinable;
        public double Exponent;
    }

    /// <summary>
    /// Result of stock's CommNetVessel.UpdateComm antenna combination. Antenna indices
    /// point into the input list (-1 = none) and select the range / science curves.
    /// </summary>
    internal struct GhostCommNetPowers
    {
        public double TransmitPower;
        public double RelayPower;
        public int TransmitAntenna;
        public int RelayAntenna;
        public int ScienceAntenna;
        public bool TransmitCombined;
        public bool RelayCombined;

        public static GhostCommNetPowers None => new GhostCommNetPowers
        {
            TransmitAntenna = -1,
            RelayAntenna = -1,
            ScienceAntenna = -1,
        };

        public bool Equals(GhostCommNetPowers other)
        {
            return TransmitPower == other.TransmitPower
                && RelayPower == other.RelayPower
                && TransmitAntenna == other.TransmitAntenna
                && RelayAntenna == other.RelayAntenna
                && ScienceAntenna == other.ScienceAntenna
                && TransmitCombined == other.TransmitCombined
                && RelayCombined == other.RelayCombined;
        }
    }

    /// <summary>A derived antenna of the recorded vessel (prefab values + snapshot state).</summary>
    internal struct GhostAntennaSpec
    {
        public uint PartPid;
        public string PartName;
        public int ModuleIndex;
        public double Power;
        public bool IsRelay;
        public bool Combinable;
        public double Exponent;
        /// <summary>Stock <c>CanCommUnloaded</c> on the snapshot module.</summary>
        public bool SnapshotCanComm;
        /// <summary>The prefab transmitter is gated on a deploy animation (DeployFxModules).</summary>
        public bool DeployGated;
        /// <summary>A deploy-gated antenna on a part with several deployables: the module index of the
        /// events that move it (<see cref="PartStateSeeder.DeployEventModule"/>); null = every deploy event.</summary>
        public int? DeployEventModule;
        /// <summary>Opaque range curve (a KSP DoubleCurve in the live shell; null in tests).</summary>
        public object RangeCurve;
        public object ScienceCurve;
    }

    internal struct GhostControlPointSpec
    {
        public uint PartPid;
        public int MinimumCrew;
        public bool MultiHop;
        /// <summary>Stock <c>CanControlUnloaded</c> on the snapshot module.</summary>
        public bool CanOperate;
    }

    internal struct GhostCrewSpec
    {
        public uint PartPid;
        public string Name;
        /// <summary>Roster member has FullVesselControlSkill and is not inactive.</summary>
        public bool Qualifies;
        /// <summary>False when the name is not in the roster (never counts).</summary>
        public bool Known;
    }

    internal struct GhostRelayEnablerSpec
    {
        public uint PartPid;
        public bool CanRelay;
    }

    internal struct GhostPartNodeSpec
    {
        public uint Pid;
        public int ParentIndex;
    }

    /// <summary>Everything the timeline needs about one recorded vessel, derived once and cached.</summary>
    internal sealed class GhostCommNetVesselSpec
    {
        public string VesselName = "";
        /// <summary>The snapshot's VESSEL <c>type</c> value (null when absent).</summary>
        public string VesselTypeName;
        /// <summary>Antennas in stock UpdateComm order (parts last-to-first, modules last-to-first).</summary>
        public readonly List<GhostAntennaSpec> Antennas = new List<GhostAntennaSpec>();
        public readonly List<GhostControlPointSpec> ControlPoints = new List<GhostControlPointSpec>();
        public readonly List<GhostCrewSpec> Crew = new List<GhostCrewSpec>();
        public readonly List<GhostRelayEnablerSpec> RelayEnablers = new List<GhostRelayEnablerSpec>();
        /// <summary>Snapshot PART order with parent indices, for decouple subtrees.</summary>
        public readonly List<GhostPartNodeSpec> Parts = new List<GhostPartNodeSpec>();
        /// <summary>The snapshot's root part pid (0 = unknown). A Decoupled event on it is a false
        /// joint break and removes nothing (<see cref="RootPartDecouple"/>).</summary>
        public uint RootPartPid;
        public int PartsMissingPrefab;
        public int ModuleSnapshotsMissing;
        public int UnknownCrew;
        public string SnapshotSource = "";
    }

    /// <summary>The node state at one UT: powers before rangeModifier plus control flags.</summary>
    internal struct GhostCommNetState
    {
        public GhostCommNetPowers Powers;
        public bool IsControlSource;
        public bool IsControlSourceMultiHop;
        public int ActiveAntennas;

        public bool Equals(GhostCommNetState other)
        {
            return Powers.Equals(other.Powers)
                && IsControlSource == other.IsControlSource
                && IsControlSourceMultiHop == other.IsControlSourceMultiHop
                && ActiveAntennas == other.ActiveAntennas;
        }

        /// <summary>A node is worth registering when it can relay, or is a control point that can link at all.</summary>
        public bool HasCapability =>
            Powers.RelayPower > 0.0
            || (IsControlSource && (Powers.RelayPower + Powers.TransmitPower) > 0.0);
    }

    /// <summary>Piecewise-constant node state over a recording's UT range.</summary>
    internal sealed class GhostCommNetTimeline
    {
        // Uts[0] is -infinity; state i holds for Uts[i] <= ut < Uts[i+1].
        internal readonly List<double> Uts = new List<double>();
        internal readonly List<GhostCommNetState> States = new List<GhostCommNetState>();

        internal int Count => States.Count;

        internal bool HasCapability
        {
            get
            {
                for (int i = 0; i < States.Count; i++)
                    if (States[i].HasCapability) return true;
                return false;
            }
        }

        internal int IndexAt(double ut)
        {
            if (States.Count == 0) return -1;
            int lo = 0, hi = Uts.Count - 1, found = 0;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (Uts[mid] <= ut) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return found;
        }

        internal GhostCommNetState Sample(double ut)
        {
            int i = IndexAt(ut);
            return i < 0 ? new GhostCommNetState { Powers = GhostCommNetPowers.None } : States[i];
        }
    }

    internal enum GhostCommNetAvailability
    {
        Available,
        CommNetDisabled,
        NetworkNotReady,
        ForeignNetworkTypes,
    }

    /// <summary>Per-recording inputs of the relay window predicate, gathered by the scene host.</summary>
    internal struct GhostCommNetEligibilityInput
    {
        public bool HasRecordingId;
        public bool IsDebris;
        public bool HasRenderableData;
        public bool SupersededByRelation;
        public bool RewindRetired;
        public bool SessionSuppressed;
        public bool ExternalVesselSuppressed;
        /// <summary>
        /// A real vessel of this recording's launch is in the world and not chain-ghosted, so
        /// its own stock node relays for it (design 15.6, one node per vessel). The visual
        /// ghost of a tree-owned recording still draws (<see cref="ExternalVesselSuppressed"/>
        /// exempts it), but a second CommNet node would count the vessel twice.
        /// </summary>
        public bool RealVesselRelays;
        /// <summary>BUG-B scope gate for the REAL run (the spawn variant, so loop members are gated too).</summary>
        public bool HistoricalNeverReplayed;
        public double ActivationStartUT;
        public double EndUT;
        public bool NeedsSpawn;
        public bool VesselSpawned;
        public bool SpawnAbandoned;
        public bool CannotSpawnSafely;
        public bool IsMidChain;
        public double ChainEndUT;
        public bool ChainSuccessorStarted;
        /// <summary>
        /// The recording's real terminal spawn is owned by a later continuation (an
        /// intermediate ghost-chain link, or a terminal spawn superseded by a continuation),
        /// so the vessel it ended as sits on rails at its end state until that continuation
        /// takes over at <see cref="ContinuationHoldUntilUT"/>.
        /// </summary>
        public bool HasContinuationHold;
        public double ContinuationHoldUntilUT;
    }

    internal struct GhostCommNetEligibility
    {
        public bool Eligible;
        /// <summary>Past EndUT, held at the end position until a spawn or a chain continuation takes over.</summary>
        public bool HoldAtEnd;
        /// <summary>
        /// In the window, and the host already knows the node will be held once EndUT passes
        /// (spawn pending, or a mid-chain segment before its chain's end). Lets the CommNet
        /// hook bridge the EndUT seam before the host's next tick turns it into a hold.
        /// </summary>
        public bool ExpectHoldPastEnd;
        public string Reason;
    }

    /// <summary>Where a node held past its recording's end is placed at the current UT.</summary>
    internal enum GhostCommNetHeldPositionSource
    {
        /// <summary>No sound source: the node is dark while held.</summary>
        None,
        /// <summary>The recorded terminal surface position; body-fixed, so it turns with the body.</summary>
        TerminalSurface,
        /// <summary>The terminal orbit the spawn path would use, propagated to the current UT.</summary>
        TerminalOrbit,
        /// <summary>The recording's own end sample, which is body-fixed (no orbit or anchor at EndUT).</summary>
        RecordedEndBodyFixed,
    }

    /// <summary>What the CommNet pre-update hook does with a node on one rebuild.</summary>
    internal struct GhostCommNetHookSample
    {
        public bool Lit;
        /// <summary>Past EndUT: state from EndUT, position from the held source at the current UT.</summary>
        public bool Held;
        /// <summary>UT the antenna / control state is sampled at.</summary>
        public double StateUT;
        public string DarkReason;
    }

    /// <summary>What the snapshot derivation says about one candidate's vessel.</summary>
    internal enum GhostCommNetCapability
    {
        Capable = 0,
        /// <summary>A vessel type stock CommNet gives no node (debris, flags, EVA...).</summary>
        TypeIgnored = 1,
        /// <summary>No antenna that can relay and no control point.</summary>
        Incapable = 2,
    }

    internal delegate GhostCommNetCapability GhostCommNetCapabilityProbe(int rowIndex, out string vesselTypeName);

    /// <summary>One candidate as the registration resolve sees it: its key, pass inputs and
    /// launch identity (baked pid + launch guid).</summary>
    internal struct GhostCommNetRegistrationRow
    {
        public string Key;
        /// <summary>A chain-ghosted real vessel's despawn snapshot (pass 2).</summary>
        public bool IsChain;
        public bool Eligible;
        public string Reason;
        public uint Pid;
        public string Guid;
    }

    internal struct GhostCommNetRegistrationCounts
    {
        public int Eligible;
        public int TypeIgnored;
        public int Incapable;
        public int Covered;
    }

    internal static class GhostCommNetMath
    {
        internal const string Tag = "GhostCommNet";
        internal const string NodeNamePrefix = "ParsekGhost:";
        internal const string ReasonChainGapHold = "chain-gap-hold";
        internal const string ReasonContinuationGapHold = "continuation-gap-hold";
        internal const string ReasonWindowEnded = "window-ended";
        internal const string ReasonInWindow = "in-window";
        internal const string ReasonRealVesselRelays = "real-vessel-relays";
        /// <summary>UT slack when comparing a recording's end with a takeover UT.</summary>
        internal const double ContinuationTakeoverToleranceSeconds = 1e-3;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// Stock <c>CommNetVessel.UpdateComm</c> antenna combination (KSP 1.12.5), transcribed
        /// verbatim. <paramref name="antennas"/> holds only antennas that can communicate, in
        /// stock iteration order. Stock quirk kept: with no non-relay antenna the combined
        /// relay power is the raw sum of the combinable relays (no exponent weighting).
        /// </summary>
        internal static GhostCommNetPowers ComputeVesselPowers(
            IList<GhostAntennaPowerInput> antennas,
            bool relayEnablerActive,
            double rangeModifier)
        {
            var result = GhostCommNetPowers.None;
            int bestDirect = -1;          // commAntenna2
            int bestRelay = -1;           // commAntenna3
            int bestCombDirect = -1;      // commAntenna4
            int bestCombRelay = -1;       // commAntenna5
            double maxDirect = 0.0;       // num2
            double sumCombDirect = 0.0;   // num3
            double expCombDirect = 0.0;   // num4
            double maxCombDirect = 0.0;   // num5
            double maxRelay = 0.0;        // num6
            double sumCombRelay = 0.0;    // num7
            double expCombRelay = 0.0;    // num8
            double maxCombRelay = 0.0;    // num9

            int count = antennas != null ? antennas.Count : 0;
            for (int i = 0; i < count; i++)
            {
                GhostAntennaPowerInput a = antennas[i];
                double p = a.Power;
                if (!a.IsRelay)
                {
                    if (p > maxDirect)
                    {
                        bestDirect = i;
                        maxDirect = p;
                    }
                    if (!a.Combinable)
                        continue;
                    sumCombDirect += p;
                    expCombDirect += p * a.Exponent;
                    if (bestCombDirect != -1 && !(p > maxCombDirect))
                        continue;
                    bestCombDirect = i;
                    maxCombDirect = p;
                    continue;
                }

                if (p > maxRelay)
                {
                    bestRelay = i;
                    maxRelay = p;
                    if (a.Combinable)
                        bestCombRelay = i;
                }
                if (!a.Combinable)
                    continue;
                sumCombRelay += p;
                expCombRelay += p * a.Exponent;
                if (bestCombRelay != -1 && !(p > maxCombRelay))
                    continue;
                bestCombRelay = i;
                maxCombRelay = p;
            }

            if (bestDirect != -1)
            {
                double total = sumCombDirect + sumCombRelay;
                bool directStronger = maxCombDirect > maxCombRelay;
                if (total > 0.0)
                {
                    double strongest = directStronger ? maxCombDirect : maxCombRelay;
                    if (total != strongest)
                    {
                        double y = (expCombDirect + expCombRelay) / total;
                        total = strongest * Math.Pow(total / strongest, y);
                    }
                    if (sumCombRelay > 0.0 && sumCombRelay != maxCombRelay)
                    {
                        sumCombRelay = maxCombRelay
                            * Math.Pow(sumCombRelay / maxCombRelay, expCombRelay / sumCombRelay);
                    }
                }
                if (sumCombDirect > 0.0 && total > maxDirect)
                {
                    if (bestCombRelay != -1)
                        bestDirect = directStronger ? bestCombDirect : bestCombRelay;
                    else
                        bestDirect = bestCombDirect;
                    result.TransmitCombined = true;
                }
                else
                {
                    total = maxDirect;
                    result.TransmitCombined = false;
                }
                result.TransmitPower = total;
                result.TransmitAntenna = bestDirect;
                result.ScienceAntenna = bestDirect;
            }

            if (bestRelay != -1)
            {
                double relay;
                if (sumCombRelay > maxRelay)
                {
                    relay = sumCombRelay;
                    bestRelay = bestCombRelay;
                    result.RelayCombined = true;
                }
                else
                {
                    relay = maxRelay;
                    result.RelayCombined = false;
                }
                result.RelayPower = relay;
                result.RelayAntenna = bestRelay;
                if (bestDirect == -1 || relay > result.TransmitPower)
                    result.ScienceAntenna = bestRelay;
            }

            if (relayEnablerActive && result.TransmitPower > result.RelayPower)
            {
                result.RelayPower = result.TransmitPower;
                result.RelayCombined = result.TransmitCombined;
                result.RelayAntenna = result.TransmitAntenna;
                result.TransmitPower = 0.0;
            }

            result.TransmitPower *= rangeModifier;
            result.RelayPower *= rangeModifier;
            return result;
        }

        /// <summary>
        /// Stock control-point rule (CommNetVessel.UpdateComm): every operable
        /// ModuleProbeControlPoint makes the vessel a control source when its minimumCrew is 0
        /// or the vessel carries at least minimumCrew qualifying crew; any operable module with
        /// multiHop sets the multi-hop flag, whether or not that module made the vessel a
        /// source (stock sets both flags independently).
        /// </summary>
        internal static void DecideControlPoint(
            IList<GhostControlPointSpec> operableControlPoints,
            int qualifyingCrew,
            out bool isControlSource,
            out bool isControlSourceMultiHop)
        {
            isControlSource = false;
            isControlSourceMultiHop = false;
            int count = operableControlPoints != null ? operableControlPoints.Count : 0;
            for (int i = 0; i < count; i++)
            {
                GhostControlPointSpec cp = operableControlPoints[i];
                if (!cp.CanOperate)
                    continue;
                if (cp.MinimumCrew > 0)
                {
                    if (qualifyingCrew >= cp.MinimumCrew)
                        isControlSource = true;
                }
                else
                {
                    isControlSource = true;
                }
                if (cp.MultiHop)
                    isControlSourceMultiHop = true;
            }
        }

        /// <summary>
        /// Stock's vessel types that get no CommNet node (CommNetVessel.OnStart): Debris,
        /// SpaceObject, Unknown, Flag and DeployedSciencePart. An absent or unparsable type
        /// keeps the node (stock has no such vessel; the recording is still a vessel).
        /// </summary>
        internal static bool VesselTypeGetsNode(string vesselTypeName)
        {
            if (string.IsNullOrEmpty(vesselTypeName))
                return true;
            VesselType type;
            try
            {
                type = (VesselType)Enum.Parse(typeof(VesselType), vesselTypeName.Trim(), true);
            }
            catch (ArgumentException)
            {
                return true;
            }
            if (!Enum.IsDefined(typeof(VesselType), type))
                return true;
            if (type == VesselType.Flag) return false;
            if (type == VesselType.DeployedSciencePart) return false;
            return type > VesselType.Unknown;
        }

        /// <summary>
        /// Stock <c>ProtoPartSnapshot.FindModule(pm, index)</c>: the snapshot module at the
        /// prefab index when its name matches, otherwise the LAST snapshot module with the
        /// prefab module's name; -1 when none.
        /// </summary>
        internal static int ResolveSnapshotModuleIndex(
            IList<string> snapshotModuleNames, int prefabModuleIndex, string prefabModuleName)
        {
            if (snapshotModuleNames == null)
                return -1;
            if (prefabModuleIndex >= 0
                && prefabModuleIndex < snapshotModuleNames.Count
                && snapshotModuleNames[prefabModuleIndex] == prefabModuleName)
                return prefabModuleIndex;
            for (int i = snapshotModuleNames.Count - 1; i >= 0; i--)
            {
                if (snapshotModuleNames[i] == prefabModuleName)
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// Builds the piecewise-constant node state for a recorded vessel. Breakpoints are the
        /// part events that change which antennas / control points / crew exist or can
        /// communicate: DeployableExtended / Retracted / Broken on deploy-gated antennas,
        /// Decoupled (removes the part's subtree, as ghost playback hides it) and Destroyed
        /// (removes the part). Powers are stored before rangeModifier.
        /// </summary>
        internal static GhostCommNetTimeline BuildTimeline(
            GhostCommNetVesselSpec spec, IList<PartEvent> partEvents)
        {
            var timeline = new GhostCommNetTimeline();
            if (spec == null)
                return timeline;

            var relevantPids = new HashSet<uint>();
            var deployGatedPids = new HashSet<uint>();
            for (int i = 0; i < spec.Antennas.Count; i++)
            {
                relevantPids.Add(spec.Antennas[i].PartPid);
                if (spec.Antennas[i].DeployGated)
                    deployGatedPids.Add(spec.Antennas[i].PartPid);
            }
            for (int i = 0; i < spec.ControlPoints.Count; i++)
                relevantPids.Add(spec.ControlPoints[i].PartPid);
            for (int i = 0; i < spec.Crew.Count; i++)
                relevantPids.Add(spec.Crew[i].PartPid);
            for (int i = 0; i < spec.RelayEnablers.Count; i++)
                relevantPids.Add(spec.RelayEnablers[i].PartPid);

            // Decoupling a part removes its whole subtree, so a decouple event on any snapshot
            // part can matter; collect the events that can change state.
            var events = new List<PartEvent>();
            int eventCount = partEvents != null ? partEvents.Count : 0;
            int rootDecoupledSkipped = 0;
            var snapshotPids = new HashSet<uint>();
            for (int i = 0; i < spec.Parts.Count; i++)
                snapshotPids.Add(spec.Parts[i].Pid);
            for (int i = 0; i < eventCount; i++)
            {
                PartEvent e = partEvents[i];
                switch (e.eventType)
                {
                    case PartEventType.DeployableExtended:
                    case PartEventType.DeployableRetracted:
                    case PartEventType.DeployableBroken:
                        if (deployGatedPids.Contains(e.partPersistentId))
                            events.Add(e);
                        break;
                    case PartEventType.Decoupled:
                        if (RootPartDecouple.IsRootPartDecoupled(e, spec.RootPartPid))
                        {
                            rootDecoupledSkipped++;
                            break;
                        }
                        if (snapshotPids.Contains(e.partPersistentId)
                            || relevantPids.Contains(e.partPersistentId))
                            events.Add(e);
                        break;
                    case PartEventType.Destroyed:
                        if (relevantPids.Contains(e.partPersistentId))
                            events.Add(e);
                        break;
                }
            }
            if (rootDecoupledSkipped > 0)
                ParsekLog.Verbose(Tag,
                    $"Timeline for '{spec.VesselName}': skipped {rootDecoupledSkipped.ToString(CultureInfo.InvariantCulture)} " +
                    $"Decoupled event(s) on the root part pid={spec.RootPartPid.ToString(CultureInfo.InvariantCulture)} " +
                    "(reason=root-part: the root cannot separate from its own vessel)");
            // Stable sort by UT (List.Sort is unstable; order by UT then original index).
            var order = new List<int>(events.Count);
            for (int i = 0; i < events.Count; i++) order.Add(i);
            order.Sort((a, b) =>
            {
                int c = events[a].ut.CompareTo(events[b].ut);
                return c != 0 ? c : a.CompareTo(b);
            });
            var sorted = new List<PartEvent>(events.Count);
            for (int i = 0; i < order.Count; i++) sorted.Add(events[order[i]]);

            var childrenByIndex = BuildChildIndex(spec.Parts);

            GhostCommNetState initial = EvaluateStateAt(spec, sorted, double.NegativeInfinity, childrenByIndex);
            timeline.Uts.Add(double.NegativeInfinity);
            timeline.States.Add(initial);
            for (int i = 0; i < sorted.Count; i++)
            {
                double ut = sorted[i].ut;
                if (i + 1 < sorted.Count && sorted[i + 1].ut == ut)
                    continue;
                GhostCommNetState s = EvaluateStateAt(spec, sorted, ut, childrenByIndex);
                if (s.Equals(timeline.States[timeline.States.Count - 1]))
                    continue;
                timeline.Uts.Add(ut);
                timeline.States.Add(s);
            }
            return timeline;
        }

        private static List<int>[] BuildChildIndex(List<GhostPartNodeSpec> parts)
        {
            var children = new List<int>[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                int parent = parts[i].ParentIndex;
                if (parent < 0 || parent >= parts.Count || parent == i)
                    continue;
                if (children[parent] == null) children[parent] = new List<int>();
                children[parent].Add(i);
            }
            return children;
        }

        /// <summary>Pids removed by Decoupled (subtree) / Destroyed (part) events at or before <paramref name="ut"/>.</summary>
        private static HashSet<uint> ComputeRemovedPids(
            GhostCommNetVesselSpec spec, IList<PartEvent> sortedEvents, double ut, List<int>[] children)
        {
            var removed = new HashSet<uint>();
            for (int i = 0; i < sortedEvents.Count; i++)
            {
                PartEvent e = sortedEvents[i];
                if (e.ut > ut) break;
                if (e.eventType == PartEventType.Destroyed)
                {
                    removed.Add(e.partPersistentId);
                }
                else if (e.eventType == PartEventType.Decoupled)
                {
                    removed.Add(e.partPersistentId);
                    int root = -1;
                    for (int p = 0; p < spec.Parts.Count; p++)
                    {
                        if (spec.Parts[p].Pid == e.partPersistentId) { root = p; break; }
                    }
                    if (root < 0) continue;
                    var stack = new Stack<int>();
                    stack.Push(root);
                    var visited = new HashSet<int>();
                    while (stack.Count > 0)
                    {
                        int n = stack.Pop();
                        if (!visited.Add(n)) continue;
                        removed.Add(spec.Parts[n].Pid);
                        if (children[n] == null) continue;
                        for (int c = 0; c < children[n].Count; c++) stack.Push(children[n][c]);
                    }
                }
            }
            return removed;
        }

        /// <summary>
        /// Can a deploy-gated antenna communicate at <paramref name="ut"/>? The last deploy event
        /// at or before it decides (Extended = yes, Retracted / Broken = no). Before its first
        /// event the antenna is in the opposite state of that event (a first Broken implies it
        /// was extended, since stock antennas break while deployed). With no events the
        /// snapshot's own CanCommUnloaded decides.
        /// </summary>
        internal static bool DeployGatedCanCommAt(
            uint partPid, IList<PartEvent> sortedEvents, double ut, bool snapshotCanComm, int? deployEventModule = null)
        {
            PartEventType? last = null;
            PartEventType? first = null;
            for (int i = 0; i < sortedEvents.Count; i++)
            {
                PartEvent e = sortedEvents[i];
                if (e.partPersistentId != partPid
                    || (deployEventModule.HasValue && e.moduleIndex != deployEventModule.Value)) continue;
                if (e.eventType != PartEventType.DeployableExtended
                    && e.eventType != PartEventType.DeployableRetracted
                    && e.eventType != PartEventType.DeployableBroken)
                    continue;
                if (first == null) first = e.eventType;
                if (e.ut <= ut) last = e.eventType;
            }
            if (last.HasValue)
                return last.Value == PartEventType.DeployableExtended;
            if (first.HasValue)
                return first.Value != PartEventType.DeployableExtended;
            return snapshotCanComm;
        }

        private static GhostCommNetState EvaluateStateAt(
            GhostCommNetVesselSpec spec, List<PartEvent> sortedEvents, double ut, List<int>[] children)
        {
            HashSet<uint> removed = ComputeRemovedPids(spec, sortedEvents, ut, children);

            var inputs = new List<GhostAntennaPowerInput>(spec.Antennas.Count);
            var inputAntennaIndex = new List<int>(spec.Antennas.Count);
            for (int i = 0; i < spec.Antennas.Count; i++)
            {
                GhostAntennaSpec a = spec.Antennas[i];
                if (removed.Contains(a.PartPid)) continue;
                bool canComm = a.DeployGated
                    ? DeployGatedCanCommAt(a.PartPid, sortedEvents, ut, a.SnapshotCanComm, a.DeployEventModule)
                    : a.SnapshotCanComm;
                if (!canComm) continue;
                inputs.Add(new GhostAntennaPowerInput
                {
                    Power = a.Power,
                    IsRelay = a.IsRelay,
                    Combinable = a.Combinable,
                    Exponent = a.Exponent,
                });
                inputAntennaIndex.Add(i);
            }

            bool relayEnabler = false;
            for (int i = 0; i < spec.RelayEnablers.Count; i++)
            {
                if (spec.RelayEnablers[i].CanRelay && !removed.Contains(spec.RelayEnablers[i].PartPid))
                {
                    relayEnabler = true;
                    break;
                }
            }

            GhostCommNetPowers powers = ComputeVesselPowers(inputs, relayEnabler, 1.0);
            powers.TransmitAntenna = MapIndex(powers.TransmitAntenna, inputAntennaIndex);
            powers.RelayAntenna = MapIndex(powers.RelayAntenna, inputAntennaIndex);
            powers.ScienceAntenna = MapIndex(powers.ScienceAntenna, inputAntennaIndex);

            int qualifying = 0;
            for (int i = 0; i < spec.Crew.Count; i++)
            {
                GhostCrewSpec c = spec.Crew[i];
                if (c.Known && c.Qualifies && !removed.Contains(c.PartPid))
                    qualifying++;
            }
            var operable = new List<GhostControlPointSpec>(spec.ControlPoints.Count);
            for (int i = 0; i < spec.ControlPoints.Count; i++)
            {
                if (!removed.Contains(spec.ControlPoints[i].PartPid))
                    operable.Add(spec.ControlPoints[i]);
            }
            DecideControlPoint(operable, qualifying, out bool control, out bool multiHop);

            return new GhostCommNetState
            {
                Powers = powers,
                IsControlSource = control,
                IsControlSourceMultiHop = multiHop,
                ActiveAntennas = inputs.Count,
            };
        }

        private static int MapIndex(int inputIndex, List<int> map)
        {
            return inputIndex >= 0 && inputIndex < map.Count ? map[inputIndex] : -1;
        }

        /// <summary>
        /// The relay window of a committed recording (design 15.6). The real run only: the
        /// recording's own UT window from its ghost activation to its end, then held at the
        /// end position while its spawn is pending, while a mid-chain segment waits for its
        /// continuation, or while a later continuation that owns its terminal spawn has not
        /// taken the vessel over yet. The playback-enabled toggle is display only and is not
        /// an input.
        /// </summary>
        internal static GhostCommNetEligibility EvaluateEligibility(
            GhostCommNetEligibilityInput input, double currentUT)
        {
            if (!input.HasRecordingId) return Excluded("no-recording-id");
            if (input.IsDebris) return Excluded("debris");
            if (!input.HasRenderableData) return Excluded("no-trajectory");
            if (input.RewindRetired) return Excluded("rewind-retired");
            if (input.SupersededByRelation) return Excluded("superseded");
            if (input.SessionSuppressed) return Excluded("re-fly-session-suppressed");
            if (input.ExternalVesselSuppressed) return Excluded("real-vessel-exists");
            if (input.RealVesselRelays) return Excluded(ReasonRealVesselRelays);
            if (input.HistoricalNeverReplayed) return Excluded("historical-never-replayed");
            if (double.IsNaN(currentUT) || currentUT < input.ActivationStartUT)
                return Excluded("before-window");
            if (currentUT <= input.EndUT)
                return new GhostCommNetEligibility
                {
                    Eligible = true,
                    Reason = ReasonInWindow,
                    ExpectHoldPastEnd = ExpectsHoldPastEnd(input),
                };
            if (input.VesselSpawned) return Excluded("vessel-spawned");
            if (input.NeedsSpawn && !input.SpawnAbandoned && !input.CannotSpawnSafely)
                return new GhostCommNetEligibility { Eligible = true, HoldAtEnd = true, Reason = "held-for-spawn" };
            if (input.IsMidChain && currentUT <= input.ChainEndUT && !input.ChainSuccessorStarted)
                return new GhostCommNetEligibility { Eligible = true, HoldAtEnd = true, Reason = ReasonChainGapHold };
            if (input.HasContinuationHold && currentUT < input.ContinuationHoldUntilUT)
                return new GhostCommNetEligibility { Eligible = true, HoldAtEnd = true, Reason = ReasonContinuationGapHold };
            if (input.SpawnAbandoned || input.CannotSpawnSafely) return Excluded("spawn-abandoned");
            return Excluded(ReasonWindowEnded);
        }

        private static GhostCommNetEligibility Excluded(string reason)
        {
            return new GhostCommNetEligibility { Eligible = false, Reason = reason };
        }

        /// <summary>Will this in-window recording be held once its EndUT passes?</summary>
        internal static bool ExpectsHoldPastEnd(GhostCommNetEligibilityInput input)
        {
            if (input.VesselSpawned) return false;
            if (input.NeedsSpawn && !input.SpawnAbandoned && !input.CannotSpawnSafely) return true;
            if (input.HasContinuationHold && input.EndUT < input.ContinuationHoldUntilUT) return true;
            return input.IsMidChain && input.EndUT < input.ChainEndUT;
        }

        /// <summary>
        /// Should a scene host that ticks slower than every frame (the Tracking Station, every
        /// 0.25 s of real time) work out a recording's post-end hold while it is still in its
        /// window? Only near the end: <paramref name="lookaheadSeconds"/> of game time covers
        /// the next host tick, so the CommNet hook knows to keep the node lit across EndUT
        /// before the host's next tick turns it into a hold. Earlier ticks skip the cost.
        /// </summary>
        internal static bool ShouldPredictHoldPastEnd(double currentUT, double endUT, double lookaheadSeconds)
        {
            if (double.IsNaN(currentUT) || double.IsNaN(endUT) || currentUT > endUT)
                return false;
            if (double.IsNaN(lookaheadSeconds) || lookaheadSeconds < 0.0)
                lookaheadSeconds = 0.0;
            return endUT - currentUT <= lookaheadSeconds;
        }

        /// <summary>
        /// Real seconds one FLIGHT host tick is assumed to span when sizing the continuation-hold
        /// lookahead. FLIGHT ticks every frame; this covers Unity's default maximum frame delta
        /// (0.333 s) with margin, so a slow frame at high warp cannot step past EndUT unseen.
        /// </summary>
        internal const double FlightHoldPredictionTickSeconds = 0.5;

        /// <summary>
        /// Should a scene host resolve a recording's continuation hold
        /// (<see cref="ApplyContinuationHold"/>, which scans the committed list) at
        /// <paramref name="currentUT"/>? The hold is read only past EndUT: by
        /// <see cref="EvaluateEligibility"/> after the window, and in the window only through
        /// <see cref="ExpectsHoldPastEnd"/>, which the CommNet hook consults once it sees a UT
        /// past EndUT before the host's next tick. So it is needed past the end, or within
        /// <paramref name="lookaheadSeconds"/> of it; earlier ticks skip the scan.
        /// </summary>
        internal static bool ShouldResolveContinuationHold(
            double currentUT, double endUT, double lookaheadSeconds)
        {
            if (double.IsNaN(currentUT) || double.IsNaN(endUT))
                return false;
            return currentUT > endUT || ShouldPredictHoldPastEnd(currentUT, endUT, lookaheadSeconds);
        }

        /// <summary>
        /// Game-time lookahead for <see cref="ShouldPredictHoldPastEnd"/>: two host ticks at the
        /// current warp rate, never less than one second.
        /// </summary>
        internal static double HoldPredictionLookaheadSeconds(double tickIntervalRealSeconds, double warpRate)
        {
            if (double.IsNaN(warpRate) || warpRate < 1.0) warpRate = 1.0;
            if (double.IsNaN(tickIntervalRealSeconds) || tickIntervalRealSeconds < 0.0) tickIntervalRealSeconds = 0.0;
            return Math.Max(1.0, 2.0 * tickIntervalRealSeconds * warpRate);
        }

        /// <summary>
        /// Pure: may a continuation gap hold keep a relay node at a recording's end? Not along an
        /// escape from a moon or a planet: the ship goes on around the next body, which the stored orbit does
        /// not say, so the watch's gap coast and the map hold nothing there and a node would relay from a
        /// vessel nothing else shows (todo ESCAPE-END-COMMNET-ONLY). An escape from the Sun keeps the hold, as
        /// Orbiting, Docked and surface ends do (<see cref="EscapingEnding.StaysOnItsPath"/>).
        /// </summary>
        internal static bool IsContinuationHoldableEnd(bool isEscapeTrajectoryTerminal, bool staysOnItsPath = false)
        {
            return !isEscapeTrajectoryTerminal || staysOnItsPath;
        }

        /// <summary>
        /// Does a later continuation own this recording's real terminal spawn, so that the
        /// vessel it ended as keeps existing, on rails at its end state, until that
        /// continuation takes it over (design 15.6 scenario 15)? Either the ghost-chain walker
        /// suppressed an otherwise ready spawn because a later claim continues the vessel, or
        /// a later recording owns the end, or the vessel leaves the world on a later day
        /// (<see cref="GhostPlaybackLogic.WaitsPastItsEnd"/>). That case
        /// is checked structurally: a spawnable terminal on a leaf that is not debris or an
        /// undock branch, and has not spawned, been adopted or been destroyed.
        /// </summary>
        internal static bool ContinuationOwnsTerminalSpawn(
            bool chainIntermediateWouldSpawn,
            bool terminalSpawnSuperseded,
            bool hasSpawnableTerminal,
            bool isLeaf,
            bool isDebris,
            bool isBranchGhostOnly,
            bool alreadySpawnedOrDestroyed)
        {
            if (isDebris || alreadySpawnedOrDestroyed)
                return false;
            if (chainIntermediateWouldSpawn)
                return true;
            if (!terminalSpawnSuperseded)
                return false;
            return hasSpawnableTerminal && isLeaf && !isBranchGhostOnly;
        }

        /// <summary>
        /// When the continuation takes the vessel over, for a recording that ended at
        /// <paramref name="endUT"/>: the earliest of the later ghost-chain claims on the vessel
        /// (<paramref name="claimUTs"/>, a dock or board merges it into another vessel whose own
        /// recording carries it) and the activation of a later recording of the same vessel
        /// (<paramref name="carrierWindows"/>, activation start and end). Claims before
        /// <paramref name="endUT"/> and carriers that ended by it are history. A carrier already
        /// running at <paramref name="endUT"/> wins over every claim and carries the vessel at once
        /// (<see cref="ContinuationTakeoverKind.CarriedAtEnd"/>); with no known takeover the answer is
        /// <see cref="ContinuationTakeoverKind.None"/>, never an open-ended hold.
        /// <see cref="ContinuationTakeover.CarrierIndex"/> names the deciding carrier in
        /// <paramref name="carrierWindows"/> (-1 for a claim or None).
        /// </summary>
        internal static ContinuationTakeover ResolveContinuationTakeover(
            double endUT,
            IList<double> claimUTs,
            IList<KeyValuePair<double, double>> carrierWindows)
        {
            const double tol = ContinuationTakeoverToleranceSeconds;
            if (double.IsNaN(endUT))
                return ContinuationTakeover.NoTakeover;
            double until = double.PositiveInfinity;
            int untilCarrier = -1;
            double untilEnd = double.NaN;
            int claims = claimUTs != null ? claimUTs.Count : 0;
            for (int i = 0; i < claims; i++)
            {
                double ut = claimUTs[i];
                if (double.IsNaN(ut) || ut < endUT - tol) continue;
                if (ut < until) until = ut;
            }
            int carriers = carrierWindows != null ? carrierWindows.Count : 0;
            for (int i = 0; i < carriers; i++)
            {
                double start = carrierWindows[i].Key;
                double end = carrierWindows[i].Value;
                if (double.IsNaN(start) || double.IsNaN(end) || end <= endUT + tol) continue;
                if (start <= endUT + tol)
                    return new ContinuationTakeover
                    {
                        Kind = ContinuationTakeoverKind.CarriedAtEnd,
                        TakeoverUT = start,
                        CarrierIndex = i,
                    };
                // Two that start together: the one that flies on. A recording of a single sample
                // draws nothing, so a watch that waits for it waits in vain.
                bool together = untilCarrier >= 0 && Math.Abs(start - until) <= tol;
                // A docking claims the vessel at the very time its own recording starts: the recording
                // is what flies on, so it wins that tie too.
                bool withClaim = untilCarrier < 0 && start <= until + tol;
                if (together ? end > untilEnd : start < until || withClaim)
                {
                    until = start;
                    untilEnd = end;
                    untilCarrier = i;
                }
            }
            if (double.IsPositiveInfinity(until))
                return ContinuationTakeover.NoTakeover;
            return new ContinuationTakeover
            {
                Kind = ContinuationTakeoverKind.HoldUntil,
                TakeoverUT = until,
                CarrierIndex = untilCarrier,
            };
        }

        /// <summary>
        /// Pure: the same wait for a ship that leaves the world at <paramref name="removalUT"/>
        /// (<see cref="GhostPlaybackLogic.RemovedLaterAtUT"/>, NaN for never): it ends there when no later flight
        /// takes the ship on before (<see cref="ContinuationTakeover.ShipRemoved"/>). A carrier that already runs at
        /// the end keeps the vessel; the day it leaves the world is then that recording's.
        /// </summary>
        internal static ContinuationTakeover EndedByRemoval(ContinuationTakeover takeover, double removalUT)
        {
            if (double.IsNaN(removalUT) || takeover.Kind == ContinuationTakeoverKind.CarriedAtEnd
                || (takeover.Kind == ContinuationTakeoverKind.HoldUntil && takeover.TakeoverUT <= removalUT))
                return takeover;
            return new ContinuationTakeover
            {
                Kind = ContinuationTakeoverKind.HoldUntil,
                TakeoverUT = removalUT,
                CarrierIndex = -1,
                ShipRemoved = true,
            };
        }

        /// <summary>
        /// Live form of <see cref="ResolveContinuationTakeover(Recording, IReadOnlyList{Recording}, GhostChain, IReadOnlyDictionary{string, TimelineInactiveReason}, out Recording)"/>:
        /// the timeline-inactive set is read from the loaded scenario's supersede and rewind
        /// retirement rows (<see cref="EffectiveState.ComputeLiveTimelineInactiveRecordingIds"/>).
        /// Map presence (<c>GhostMapPresence.TryDecideSuccessorTookOverPastEnd</c>) reads it.
        /// </summary>
        internal static ContinuationTakeover ResolveContinuationTakeover(
            Recording rec,
            IReadOnlyList<Recording> committed,
            GhostChain chain,
            out Recording carrier)
        {
            if (rec == null)
            {
                carrier = null;
                return ContinuationTakeover.NoTakeover;
            }
            return ResolveContinuationTakeover(rec, committed, chain,
                EffectiveState.ComputeLiveTimelineInactiveRecordingIds(committed), out carrier);
        }

        /// <summary>
        /// The shared "successor of this recording" lookup: who takes <paramref name="rec"/>'s
        /// vessel over after its end, and when. Collects the takeovers exactly as
        /// <see cref="TryResolveContinuationHold"/> does (the links of <paramref name="chain"/>,
        /// null when the caller has none; every other committed recording of the same launch,
        /// and the recording its terminal spawn is superseded by, that is a carrier candidate,
        /// <see cref="IsContinuationCarrierCandidate"/>) and resolves them with
        /// <see cref="ResolveContinuationTakeover(double, IList{double}, IList{KeyValuePair{double, double}})"/>.
        /// <paramref name="carrier"/> is the deciding recording, for a docking the chain claims the joined ship's
        /// (<see cref="TryFindJoinedShipOfTheDecidingClaim"/>); null for any other claim or None.
        /// Pure over <paramref name="committed"/> and <paramref name="timelineInactiveIds"/>;
        /// map presence and the continuation coast read it. CommNet's hold resolves the same lists
        /// itself and ends at the docking's claim, not at the joined ship's first sample.
        /// </summary>
        internal static ContinuationTakeover ResolveContinuationTakeover(
            Recording rec,
            IReadOnlyList<Recording> committed,
            GhostChain chain,
            IReadOnlyDictionary<string, TimelineInactiveReason> timelineInactiveIds,
            out Recording carrier)
        {
            carrier = null;
            if (rec == null)
                return ContinuationTakeover.NoTakeover;
            var claims = new List<double>();
            var carriers = new List<KeyValuePair<double, double>>();
            var carrierRecordings = new List<Recording>();
            CollectContinuationTakeovers(rec, committed, chain, claims, carriers, carrierRecordings,
                timelineInactiveIds);
            ContinuationTakeover takeover = ResolveContinuationTakeover(rec.EndUT, claims, carriers);
            if (takeover.CarrierIndex >= 0 && takeover.CarrierIndex < carrierRecordings.Count)
                carrier = carrierRecordings[takeover.CarrierIndex];
            else if (takeover.Kind == ContinuationTakeoverKind.HoldUntil
                && TryFindJoinedShipOfTheDecidingClaim(chain, rec, takeover.TakeoverUT, carrierRecordings, out Recording joined))
            {
                carrier = joined;
                takeover.TakeoverUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(joined);
            }
            return takeover;
        }

        /// <summary>
        /// The joined ship of the docking at <paramref name="claimUT"/>, when that claim decides a takeover and no
        /// recording starts with it. The joined ship's first drawn sample comes a few physics frames after the docking
        /// (0.06 s in run 2026-12-30_2325, more than the tolerance), so by its start alone it is no tie with the claim, and the ship that
        /// waits for the docking would wait for nobody. It is held until that sample. One that draws a single
        /// sample is nobody to wait for. Pure.
        /// </summary>
        internal static bool TryFindJoinedShipOfTheDecidingClaim(GhostChain chain, Recording rec, double claimUT,
            IReadOnlyList<Recording> candidates, out Recording joined)
        {
            joined = null;
            if (chain == null || chain.Links == null || rec == null || candidates == null)
                return false;
            for (int i = 0; i < chain.Links.Count; i++)
            {
                ChainLink link = chain.Links[i];
                if (link.interactionType != "MERGE" || string.IsNullOrEmpty(link.branchPointId)
                    || !(Math.Abs(link.ut - claimUT) <= ContinuationTakeoverToleranceSeconds) || !ClaimsTheVesselOf(link, rec))
                    continue;
                for (int c = 0; c < candidates.Count; c++)
                {
                    Recording other = candidates[c];
                    if (other != null && string.Equals(other.ParentBranchPointId, link.branchPointId, StringComparison.Ordinal)
                        && other.EndUT > PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(other)
                            + ContinuationTakeoverToleranceSeconds)
                    {
                        joined = other;
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// A recording that may carry another recording's vessel past that one's end: not
        /// timeline-inactive (not superseded by a relation, not rewind-retired: absent from
        /// <paramref name="timelineInactiveIds"/>, null when the caller has no such rows). A
        /// superseded or retired recording is not on the timeline, so CommNet's hold, map
        /// presence and the watch's coast all skip it. Playback visibility is NOT read here:
        /// the playback toggle and the ghost-hide rule are display-only, and CommNet relays a
        /// hidden ghost's vessel as it does a drawn one (lane CN-1). The scenes that draw a waiting ship look
        /// past a hidden carrier afterwards (<see cref="HiddenFlightLookPast"/>).
        /// </summary>
        internal static bool IsContinuationCarrierCandidate(
            Recording carrier,
            IReadOnlyDictionary<string, TimelineInactiveReason> timelineInactiveIds)
        {
            if (carrier == null)
                return false;
            return timelineInactiveIds == null
                || string.IsNullOrEmpty(carrier.RecordingId)
                || !timelineInactiveIds.ContainsKey(carrier.RecordingId);
        }

        /// <summary>
        /// The takeover UTs of <paramref name="rec"/>, into cleared lists: <paramref name="claims"/>
        /// gets the UT of every link of <paramref name="chain"/> that claims the recording's own vessel
        /// (<see cref="ClaimsTheVesselOf"/>; none when null), <paramref name="carriers"/>
        /// every other committed recording of the same launch, the superseding recording and the joined
        /// ship of a docking the chain claims (<see cref="IsJoinedShipOfAClaim"/>) as
        /// (activation start, EndUT), with the recording itself in <paramref name="carrierRecordings"/>
        /// at the same index when that list is given. Only carrier candidates
        /// (<see cref="IsContinuationCarrierCandidate"/>) are collected.
        /// </summary>
        internal static void CollectContinuationTakeovers(
            Recording rec,
            IReadOnlyList<Recording> committed,
            GhostChain chain,
            List<double> claims,
            List<KeyValuePair<double, double>> carriers,
            List<Recording> carrierRecordings = null,
            IReadOnlyDictionary<string, TimelineInactiveReason> timelineInactiveIds = null)
        {
            CollectContinuationTakeovers(rec, committed, chain, claims, carriers, carrierRecordings,
                timelineInactiveIds, out _);
        }

        /// <summary>
        /// <see cref="CollectContinuationTakeovers(Recording, IReadOnlyList{Recording}, GhostChain, List{double}, List{KeyValuePair{double, double}}, List{Recording}, IReadOnlyDictionary{string, TimelineInactiveReason})"/>
        /// with the count of same-launch or superseding recordings left out as non-candidates.
        /// </summary>
        internal static void CollectContinuationTakeovers(
            Recording rec,
            IReadOnlyList<Recording> committed,
            GhostChain chain,
            List<double> claims,
            List<KeyValuePair<double, double>> carriers,
            List<Recording> carrierRecordings,
            IReadOnlyDictionary<string, TimelineInactiveReason> timelineInactiveIds,
            out int skippedCarriers)
        {
            skippedCarriers = 0;
            claims.Clear();
            carriers.Clear();
            if (carrierRecordings != null)
                carrierRecordings.Clear();
            if (rec == null)
                return;
            if (chain != null && chain.Links != null)
            {
                for (int i = 0; i < chain.Links.Count; i++)
                    if (ClaimsTheVesselOf(chain.Links[i], rec))
                        claims.Add(chain.Links[i].ut);
            }
            int count = committed != null ? committed.Count : 0;
            for (int i = 0; i < count; i++)
            {
                Recording other = committed[i];
                if (other == null || ReferenceEquals(other, rec))
                    continue;
                if (!string.IsNullOrEmpty(rec.RecordingId)
                    && string.Equals(other.RecordingId, rec.RecordingId, StringComparison.Ordinal))
                    continue;
                if (!CarriesTheVesselOn(rec, other) && !IsJoinedShipOfAClaim(chain, rec, other))
                    continue;
                if (!IsContinuationCarrierCandidate(other, timelineInactiveIds))
                {
                    skippedCarriers++;
                    continue;
                }
                carriers.Add(new KeyValuePair<double, double>(
                    PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(other), other.EndUT));
                if (carrierRecordings != null)
                    carrierRecordings.Add(other);
            }
        }

        /// <summary>
        /// Is <paramref name="other"/> a recording of the vessel <paramref name="rec"/> ended as: one of the same
        /// launch, the one its mark names, or the switch child that flies on the ship Parsek put back, which has
        /// a PID of its own (<see cref="RecordingTree.ChildFliesVesselOn(Recording, Recording)"/>)? Whether it
        /// comes later is the caller's question. Pure.
        /// </summary>
        internal static bool CarriesTheVesselOn(Recording rec, Recording other)
        {
            if (rec == null || other == null)
                return false;
            if (!string.IsNullOrEmpty(rec.TerminalSpawnSupersededByRecordingId)
                && string.Equals(other.RecordingId, rec.TerminalSpawnSupersededByRecordingId, StringComparison.Ordinal))
                return true;
            // The same PID says nothing when the launch differs: a relaunch of the craft reuses it.
            return VesselLaunchIdentity.RecordingsShareLaunch(rec, other)
                || (other.VesselPersistentId != rec.VesselPersistentId && RecordingTree.ChildFliesVesselOn(rec, other));
        }

        /// <summary>
        /// Does <paramref name="link"/> claim the vessel <paramref name="rec"/> records? A merged chain also holds the
        /// links of the ship its tip flies on as, whose dockings say nothing about this one. Pure.
        /// </summary>
        internal static bool ClaimsTheVesselOf(ChainLink link, Recording rec)
        {
            if (rec == null)
                return false;
            return link.claimedVesselPid == 0
                || (link.claimedVesselPid == rec.VesselPersistentId
                    && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(link.recordedVesselGuid, rec.RecordedVesselGuid));
        }

        /// <summary>
        /// Is <paramref name="other"/> the recording of the joined ship that starts where another ship docks with or
        /// boards <paramref name="rec"/>'s vessel, by <paramref name="chain"/>'s claims, at its end or later?
        /// The joined ship may fly on as the OTHER ship, so neither the launch nor
        /// a switch link names it; the mark does, but a build before 1.0.6 left it out for a docking in the
        /// background and for a ship Parsek had put back. Pure.
        /// </summary>
        internal static bool IsJoinedShipOfAClaim(GhostChain chain, Recording rec, Recording other)
        {
            if (chain == null || chain.Links == null || rec == null || other == null || string.IsNullOrEmpty(other.ParentBranchPointId))
                return false;
            for (int i = 0; i < chain.Links.Count; i++)
            {
                ChainLink link = chain.Links[i];
                if (link.interactionType == "MERGE"
                    && link.ut >= rec.EndUT - ContinuationTakeoverToleranceSeconds
                    && ClaimsTheVesselOf(link, rec)
                    && string.Equals(link.branchPointId, other.ParentBranchPointId, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Collects the takeover UTs of <paramref name="rec"/> and resolves its continuation
        /// hold (<see cref="ResolveContinuationTakeover(double, IList{double}, IList{KeyValuePair{double, double}})"/>). Claims: every link of
        /// <paramref name="chain"/> (the ghost chain that suppressed its spawn; null when none)
        /// that claims its vessel.
        /// Carriers: every other committed recording of the same launch (baked pid AND a launch
        /// guid that does not conclusively differ), the recording its terminal spawn is
        /// superseded by, and the joined ship of such a claim, each only when a carrier candidate
        /// (<see cref="IsContinuationCarrierCandidate"/> over <paramref name="timelineInactiveIds"/>). A ship that leaves
        /// the world first is held until <paramref name="removalUT"/>. <paramref name="source"/> names what ends the hold.
        /// </summary>
        internal static bool TryResolveContinuationHold(
            Recording rec,
            IReadOnlyList<Recording> committed,
            GhostChain chain,
            List<double> claimScratch,
            List<KeyValuePair<double, double>> carrierScratch,
            out double holdUntilUT,
            out string source,
            IReadOnlyDictionary<string, TimelineInactiveReason> timelineInactiveIds = null,
            double removalUT = double.NaN)
        {
            holdUntilUT = double.NaN;
            source = "none";
            if (rec == null)
                return false;
            var claims = claimScratch ?? new List<double>();
            var carriers = carrierScratch ?? new List<KeyValuePair<double, double>>();
            CollectContinuationTakeovers(rec, committed, chain, claims, carriers, null, timelineInactiveIds);
            ContinuationTakeover takeover = EndedByRemoval(
                ResolveContinuationTakeover(rec.EndUT, claims, carriers), removalUT);
            if (takeover.Kind != ContinuationTakeoverKind.HoldUntil)
                return false;
            holdUntilUT = takeover.TakeoverUT;
            source = takeover.ShipRemoved ? "ship-removed" : DescribeContinuationTakeover(holdUntilUT, claims, carriers);
            return true;
        }

        /// <summary>
        /// Fills the continuation-hold fields of a scene host's eligibility input for one
        /// committed recording, and logs the outcome once per change. Cheap early-out for the
        /// common case (no chain suppression, no later flight or removal of the vessel). A vessel that is
        /// real in the scene carries its own stock node and is never held.
        /// </summary>
        internal static void ApplyContinuationHold(
            ref GhostCommNetEligibilityInput input,
            Recording rec,
            IReadOnlyList<Recording> committed,
            Dictionary<uint, GhostChain> chains,
            bool chainIntermediateWouldSpawn,
            Func<Recording, bool> realVesselExists,
            string scene,
            List<double> claimScratch,
            List<KeyValuePair<double, double>> carrierScratch,
            IReadOnlyDictionary<string, TimelineInactiveReason> timelineInactiveIds = null)
        {
            input.HasContinuationHold = false;
            input.ContinuationHoldUntilUT = 0.0;
            if (rec == null)
                return;
            double removalUT = GhostPlaybackLogic.RemovedLaterAtUT(rec);
            bool superseded = !double.IsNaN(removalUT) || GhostPlaybackLogic.LaterFlightOwnsTheEnd(rec);
            if (!chainIntermediateWouldSpawn && !superseded)
                return;

            string key = rec.RecordingId;
            bool spawnable = GhostPlaybackLogic.HasSpawnableTerminal(rec);
            bool owns = ContinuationOwnsTerminalSpawn(
                chainIntermediateWouldSpawn,
                superseded,
                spawnable,
                // A breakup-continuous recording (no same-PID child) or one a switch
                // continuation of the same launch continues is its vessel's leaf here.
                GhostPlaybackLogic.IsContinuationOwnershipLeaf(rec),
                rec.IsDebris,
                rec.ChainBranch > 0,
                rec.VesselSpawned || rec.SpawnedVesselPersistentId != 0 || rec.VesselDestroyed);
            if (!owns)
            {
                if (ParsekLog.IsVerboseEnabled)
                    LogContinuationHold(key, rec.VesselName, scene, false, rec.EndUT, 0.0, null,
                        "terminal spawn not owned by a continuation");
                return;
            }
            if (realVesselExists != null && realVesselExists(rec))
            {
                if (ParsekLog.IsVerboseEnabled)
                    LogContinuationHold(key, rec.VesselName, scene, false, rec.EndUT, 0.0, null,
                        "real vessel exists and carries its own node");
                return;
            }
            if (!IsContinuationHoldableEnd(Recording.IsEscapeTrajectoryTerminal(rec), EscapingEnding.StaysOnItsPath(rec)))
            {
                if (ParsekLog.IsVerboseEnabled)
                    LogContinuationHold(key, rec.VesselName, scene, false, rec.EndUT, 0.0, null,
                        "escape-trajectory end: the gap coast and the map hold nothing either");
                return;
            }
            GhostChain chain = chains != null ? GhostChainWalker.FindIntermediateLinkChain(chains, rec) : null;
            if (TryResolveContinuationHold(rec, committed, chain, claimScratch, carrierScratch,
                    out double until, out string source, timelineInactiveIds, removalUT))
            {
                input.HasContinuationHold = true;
                input.ContinuationHoldUntilUT = until;
                if (ParsekLog.IsVerboseEnabled)
                    LogContinuationHold(key, rec.VesselName, scene, true, rec.EndUT, until, source, null);
                return;
            }
            if (ParsekLog.IsVerboseEnabled)
                LogContinuationHold(key, rec.VesselName, scene, false, rec.EndUT, 0.0, null,
                    "no takeover after the recording's end, or a later recording already carries the vessel");
        }

        private static string DescribeContinuationTakeover(
            double until, List<double> claims, List<KeyValuePair<double, double>> carriers)
        {
            for (int i = 0; i < carriers.Count; i++)
                if (carriers[i].Key == until) return "later-recording-of-vessel";
            for (int i = 0; i < claims.Count; i++)
                if (claims[i] == until) return "ghost-chain-claim";
            return "unknown";
        }

        /// <summary>
        /// Registration precedence when several candidates stand for one physical vessel:
        /// recordings in their window or spawn / chain holds first (pass 1), then a
        /// chain-ghosted vessel's despawn-snapshot node (pass 2, before its first claim), then
        /// continuation gap holds (pass 3). Pass 2 and 3 yield to an identity already relaying,
        /// so one vessel never carries two nodes.
        /// </summary>
        internal static int RegistrationPass(bool isChainGhostedVessel, string eligibilityReason)
        {
            if (isChainGhostedVessel) return 2;
            return eligibilityReason == ReasonContinuationGapHold ? 3 : 1;
        }

        /// <summary>
        /// The CommNet pre-update hook's decision for one rebuild. Before the window: dark.
        /// In the window: state and position at the current UT. Past EndUT: held (state at
        /// EndUT, position from the held source at the current UT) when the host holds it or
        /// already expects to; otherwise dark, even between two host ticks, so a destroyed
        /// vessel never relays past its recorded end.
        /// </summary>
        internal static GhostCommNetHookSample ResolveHookSample(
            double now, double windowStartUT, double endUT, bool holdAtEnd, bool expectHoldPastEnd)
        {
            if (holdAtEnd)
                return new GhostCommNetHookSample { Lit = true, Held = true, StateUT = endUT };
            if (double.IsNaN(now) || now < windowStartUT)
                return new GhostCommNetHookSample { DarkReason = "before-window", StateUT = now };
            if (now <= endUT)
                return new GhostCommNetHookSample { Lit = true, StateUT = now };
            if (expectHoldPastEnd)
                return new GhostCommNetHookSample { Lit = true, Held = true, StateUT = endUT };
            return new GhostCommNetHookSample { DarkReason = "past-end", StateUT = endUT };
        }

        /// <summary>
        /// Where a held node sits. A recorded terminal surface position wins (body-fixed, and
        /// what a landed spawn uses). A non-surface end with the spawn path's terminal orbit is
        /// propagated to the current UT, so the node stays with its planet through a warp-long
        /// spawn hold. Otherwise the recording's own end sample is used only when it is
        /// body-fixed (no orbit segment and no anchor-relative section at EndUT); an orbit or
        /// anchor end without a propagatable orbit has no sound position and stays dark.
        /// </summary>
        internal static GhostCommNetHeldPositionSource ChooseHeldPositionSource(
            bool hasTerminalSurfacePosition,
            bool terminalIsSurface,
            bool hasTerminalOrbit,
            bool endSampleIsBodyFixed)
        {
            if (hasTerminalSurfacePosition)
                return GhostCommNetHeldPositionSource.TerminalSurface;
            if (!terminalIsSurface && hasTerminalOrbit)
                return GhostCommNetHeldPositionSource.TerminalOrbit;
            if (endSampleIsBodyFixed)
                return GhostCommNetHeldPositionSource.RecordedEndBodyFixed;
            return GhostCommNetHeldPositionSource.None;
        }

        /// <summary>
        /// Registration only happens against stock CommNet types. RemoteTech and the difficulty
        /// switch both disable CommNet, so stock creates no CommNetScenario; RealAntennas /
        /// CommNetManager-derived networks replace the network or range model types.
        /// </summary>
        internal static GhostCommNetAvailability DecideAvailability(
            bool scenarioPresent, Type networkType, Type commNetType, Type rangeModelType)
        {
            if (!scenarioPresent)
                return GhostCommNetAvailability.CommNetDisabled;
            if (networkType == null || commNetType == null)
                return GhostCommNetAvailability.NetworkNotReady;
            if (networkType != typeof(CommNet.CommNetNetwork)
                || commNetType != typeof(CommNet.CommNetwork)
                || rangeModelType != typeof(CommNet.CommRangeModel))
                return GhostCommNetAvailability.ForeignNetworkTypes;
            return GhostCommNetAvailability.Available;
        }

        /// <summary>Keys to add and remove to turn <paramref name="registered"/> into <paramref name="desired"/>.</summary>
        internal static void ComputeRegistrationDiff(
            ICollection<string> desired,
            ICollection<string> registered,
            List<string> toAdd,
            List<string> toRemove)
        {
            toAdd.Clear();
            toRemove.Clear();
            if (registered != null)
            {
                foreach (string key in registered)
                {
                    if (desired == null || !desired.Contains(key))
                        toRemove.Add(key);
                }
            }
            if (desired != null)
            {
                foreach (string key in desired)
                {
                    if (registered == null || !registered.Contains(key))
                        toAdd.Add(key);
                }
            }
            toAdd.Sort(StringComparer.Ordinal);
            toRemove.Sort(StringComparer.Ordinal);
        }

        /// <summary>
        /// A chain-ghosted real vessel keeps its own node only while no committed recording
        /// of the same launch (baked pid AND a launch guid that does not conclusively differ,
        /// identity link rows read: a resumed spawn's recording keeps the guid from before the
        /// spawn, its live vessel carries a fresh one; or the ship Parsek put back for it) is already relaying, so one physical
        /// vessel never counts twice. <paramref name="askerIsRecording"/>: a recording's own hold
        /// asks, and what relays may be the ship Parsek put back for it, so the link is read from
        /// either side.
        /// </summary>
        internal static bool ChainVesselCoveredByRecording(
            uint chainPid,
            string chainLaunchGuid,
            IList<KeyValuePair<uint, string>> relayingRecordingIdentities,
            bool askerIsRecording = false)
        {
            if (relayingRecordingIdentities == null) return false;
            for (int i = 0; i < relayingRecordingIdentities.Count; i++)
            {
                var id = relayingRecordingIdentities[i];
                if (VesselLaunchIdentity.HeldShipIsRecordedShip(id.Key, id.Value, chainPid, chainLaunchGuid)
                    || (askerIsRecording && VesselLaunchIdentity.HeldShipIsRecordedShip(
                        chainPid, chainLaunchGuid, id.Key, id.Value)))
                    return true;
            }
            return false;
        }

        internal const string ReasonCoveredByRecordingNode = "covered-by-recording-node";
        internal const string ReasonNoCapability = "no-relay-or-control-capability";
        internal const string ReasonIgnoredVesselTypePrefix = "stock-ignored-vessel-type:";

        /// <summary>
        /// The three-pass registration resolve of one manager tick (design 15.6): which
        /// candidates get a ghost CommNet node and why every other one does not. Pass 1 takes
        /// recordings in their window or held for a spawn / chain gap; pass 2 a chain-ghosted
        /// real vessel's despawn-snapshot node unless a recording of the same launch already
        /// relays; pass 3 a continuation gap hold, which yields the same way (a pid-0 hold has
        /// no launch identity to compare and is never deduped). The order of
        /// <paramref name="rows"/> inside a pass decides only which of two same-launch pass-3
        /// holds wins, never whether a pass-1 node stands. Pure: the capability probe is the
        /// caller's snapshot derivation, and exclusions are handed back by row index.
        /// </summary>
        internal static GhostCommNetRegistrationCounts ResolveRegistrations(
            IList<GhostCommNetRegistrationRow> rows,
            GhostCommNetCapabilityProbe capabilityOf,
            ICollection<string> desiredOut,
            Action<int, string> noteExclusion,
            List<KeyValuePair<uint, string>> relayingScratch = null)
        {
            var counts = new GhostCommNetRegistrationCounts();
            // The per-frame caller passes its own scratch list so a tick allocates nothing.
            List<KeyValuePair<uint, string>> relaying = relayingScratch ?? new List<KeyValuePair<uint, string>>();
            relaying.Clear();
            int n = rows != null ? rows.Count : 0;
            for (int pass = 1; pass <= 3; pass++)
            {
                for (int i = 0; i < n; i++)
                {
                    GhostCommNetRegistrationRow r = rows[i];
                    if (string.IsNullOrEmpty(r.Key) || RegistrationPass(r.IsChain, r.Reason) != pass)
                        continue;
                    if (!r.Eligible)
                    {
                        noteExclusion?.Invoke(i, r.Reason);
                        continue;
                    }
                    bool dedupe = pass == 2 || (pass == 3 && r.Pid != 0);
                    if (dedupe && ChainVesselCoveredByRecording(r.Pid, r.Guid, relaying, askerIsRecording: pass == 3))
                    {
                        counts.Covered++;
                        noteExclusion?.Invoke(i, ReasonCoveredByRecordingNode);
                        continue;
                    }
                    counts.Eligible++;
                    string typeName = null;
                    GhostCommNetCapability cap = capabilityOf != null
                        ? capabilityOf(i, out typeName)
                        : GhostCommNetCapability.TypeIgnored;
                    if (cap == GhostCommNetCapability.TypeIgnored)
                    {
                        counts.TypeIgnored++;
                        noteExclusion?.Invoke(i, ReasonIgnoredVesselTypePrefix + (typeName ?? "?"));
                        continue;
                    }
                    if (cap == GhostCommNetCapability.Incapable)
                    {
                        counts.Incapable++;
                        noteExclusion?.Invoke(i, ReasonNoCapability);
                        continue;
                    }
                    desiredOut?.Add(r.Key);
                    relaying.Add(new KeyValuePair<uint, string>(r.Pid, r.Guid));
                }
            }
            return counts;
        }

        internal static string NodeNameForRecording(string recordingId)
        {
            return NodeNamePrefix + (recordingId ?? "");
        }

        /// <summary>
        /// A ghost node's display name: the recording's display name (its vessel name after
        /// the vessel name store applied a decision) first, the snapshot's name second.
        /// </summary>
        internal static string ResolveNodeDisplayName(string recordingVesselName, string snapshotVesselName)
        {
            if (!string.IsNullOrEmpty(recordingVesselName)) return recordingVesselName;
            return snapshotVesselName ?? "";
        }

        internal static string ChainKey(uint pid)
        {
            return "chain:" + pid.ToString(IC);
        }

        internal static void LogAvailability(string scene, GhostCommNetAvailability availability, string typeDetail)
        {
            switch (availability)
            {
                case GhostCommNetAvailability.CommNetDisabled:
                    ParsekLog.Info(Tag, "CommNet is off in scene " + scene
                        + " (difficulty setting, or a mod such as RemoteTech that replaces CommNet): no ghost CommNet nodes");
                    break;
                case GhostCommNetAvailability.ForeignNetworkTypes:
                    ParsekLog.Info(Tag, "CommNet network types are not stock in scene " + scene
                        + " (" + (typeDetail ?? "") + "); a CommNet-replacing mod (RealAntennas, CommNetManager)"
                        + " is active, ghost CommNet nodes are skipped");
                    break;
                case GhostCommNetAvailability.NetworkNotReady:
                    ParsekLog.Verbose(Tag, "CommNet network not initialized yet in scene " + scene);
                    break;
                default:
                    ParsekLog.Info(Tag, "Stock CommNet available in scene " + scene + ": ghost CommNet nodes enabled");
                    break;
            }
        }

        internal static void LogRegistered(
            string key, string nodeName, string vesselName, string scene, string reason, double ut,
            double windowStartUT, double endUT, bool holdAtEnd, bool dark,
            GhostCommNetState state, double rangeModifier)
        {
            ParsekLog.Info(Tag, string.Format(IC,
                "Registered ghost node: key={0} node={1} vessel=\"{2}\" scene={3} reason={4} ut={5:F1} " +
                "window=[{6:F1},{7:F1}] hold={8} dark={9} {10}",
                key, nodeName, vesselName ?? "", scene, reason ?? "(none)", ut,
                windowStartUT, endUT, holdAtEnd, dark, FormatState(state, rangeModifier)));
        }

        internal static void LogRemoved(string key, string vesselName, string scene, string reason, double ut)
        {
            ParsekLog.Info(Tag, string.Format(IC,
                "Removed ghost node: key={0} vessel=\"{1}\" scene={2} reason={3} ut={4:F1}",
                key, vesselName ?? "", scene, reason ?? "(none)", ut));
        }

        internal static void LogWindowChange(
            string key, string vesselName, string fromReason, string toReason, double ut, double endUT)
        {
            ParsekLog.Info(Tag, string.Format(IC,
                "Ghost node window: key={0} vessel=\"{1}\" {2} -> {3} ut={4:F1} endUT={5:F1}",
                key, vesselName ?? "", fromReason ?? "(none)", toReason ?? "(none)", ut, endUT));
        }

        internal static void LogStateChange(
            string key, string vesselName, double ut, GhostCommNetState state, double rangeModifier)
        {
            ParsekLog.Info(Tag, string.Format(IC,
                "Ghost node state change: key={0} vessel=\"{1}\" ut={2:F1} {3}",
                key, vesselName ?? "", ut, FormatState(state, rangeModifier)));
        }

        /// <summary>Once per held entry (per EndUT): where the held node is placed and why.</summary>
        internal static void LogHeldSource(
            string key, string vesselName, string scene, GhostCommNetHeldPositionSource source, double endUT, string detail)
        {
            ParsekLog.Info(Tag, string.Format(IC,
                "Held ghost node position source: key={0} vessel=\"{1}\" scene={2} source={3} endUT={4:F1} {5}",
                key, vesselName ?? "", scene, source, endUT, detail ?? ""));
        }

        /// <summary>
        /// The held-node position line (<c>GhostCommNetManager.NoteHeldPosition</c>): the node's
        /// distance from the held body's centre and the angle swept along a terminal orbit since
        /// EndUT (0 for surface and end-sample holds).
        /// </summary>
        internal static string FormatHeldPosition(
            string key, string vesselName, string scene, GhostCommNetHeldPositionSource source,
            double ut, double endUT, double radius, double sweptDeg)
        {
            return string.Format(IC,
                "Held ghost node position: key={0} vessel=\"{1}\" scene={2} source={3} ut={4:F1} " +
                "sinceEnd={5:F1} radius={6:F0} sweptDeg={7:F2}",
                key, vesselName ?? "", scene, source, ut, ut - endUT, radius, sweptDeg);
        }

        private struct ContinuationHoldLine
        {
            internal string Key;
            internal string VesselName;
            internal string Scene;
            internal bool Hold;
            internal double EndUT;
            internal double UntilUT;
            internal string Source;
            internal string Why;
        }

        private static string FormatContinuationHold(ContinuationHoldLine line)
        {
            return line.Hold
                ? string.Format(IC,
                    "Continuation hold: key={0} vessel=\"{1}\" scene={2} endUT={3:F1} until={4:F1} takeover={5} " +
                    "(a later continuation owns the terminal spawn; the node stays at the end state until it takes over)",
                    line.Key, line.VesselName ?? "", line.Scene, line.EndUT, line.UntilUT, line.Source ?? "")
                : string.Format(IC,
                    "Continuation hold: key={0} vessel=\"{1}\" scene={2} endUT={3:F1} none ({4})",
                    line.Key, line.VesselName ?? "", line.Scene, line.EndUT, line.Why ?? "");
        }

        /// <summary>What the last hold line of one recording was keyed on, so the per-frame call
        /// that changes nothing builds no string.</summary>
        private sealed class ContinuationHoldLogSlot
        {
            internal string Scene;
            internal string CompositeIdentity;
            internal bool Hold;
            internal double UntilUT;
            internal string Source;
            internal string Why;
            internal string State;
        }

        private static readonly ConcurrentDictionary<string, ContinuationHoldLogSlot> ContinuationHoldLogSlots =
            new ConcurrentDictionary<string, ContinuationHoldLogSlot>(StringComparer.Ordinal);
        private const int MaxContinuationHoldLogSlots = 4096;

        /// <summary>
        /// Once per change of a recording's continuation hold (design 15.6 scenario 15): the
        /// recording's terminal spawn is owned by a later continuation, and until when its node
        /// stands for the vessel on rails at its end state. Asked every frame for every such
        /// recording past its end; a call that does not print allocates nothing.
        /// </summary>
        internal static void LogContinuationHold(
            string key, string vesselName, string scene, bool hold, double endUT, double untilUT,
            string source, string why)
        {
            if (!ParsekLog.IsVerboseEnabled)
                return;
            if (!ContinuationHoldLogSlots.TryGetValue(key ?? "", out ContinuationHoldLogSlot slot)
                || !string.Equals(slot.Scene, scene, StringComparison.Ordinal))
            {
                if (ContinuationHoldLogSlots.Count >= MaxContinuationHoldLogSlots)
                    ContinuationHoldLogSlots.Clear();
                slot = new ContinuationHoldLogSlot
                {
                    Scene = scene,
                    CompositeIdentity = ParsekLog.ComposeKey(
                        Tag, "cont-hold|" + (scene ?? "") + "|" + (key ?? "")),
                };
                ContinuationHoldLogSlots[key ?? ""] = slot;
            }
            if (slot.State == null || slot.Hold != hold || !slot.UntilUT.Equals(untilUT)
                || !string.Equals(slot.Source, source, StringComparison.Ordinal)
                || !string.Equals(slot.Why, why, StringComparison.Ordinal))
            {
                slot.Hold = hold;
                slot.UntilUT = untilUT;
                slot.Source = source;
                slot.Why = why;
                slot.State = hold
                    ? string.Format(IC, "until={0:R}|{1}", untilUT, source ?? "")
                    : "none|" + (why ?? "");
            }
            ParsekLog.VerboseOnChangeComposed(
                Tag, slot.CompositeIdentity, slot.State,
                new ContinuationHoldLine
                {
                    Key = key, VesselName = vesselName, Scene = scene, Hold = hold,
                    EndUT = endUT, UntilUT = untilUT, Source = source, Why = why,
                },
                line => FormatContinuationHold(line));
        }

        internal static void LogRebind(int readded, string scene, string reason, double rangeModifier)
        {
            ParsekLog.Info(Tag, string.Format(IC,
                "Re-added {0} ghost node(s) to the new CommNet network in scene {1} ({2}), rangeModifier={3:R}",
                readded, scene, reason, rangeModifier));
        }

        /// <summary>
        /// One summary line per derivation (cached per recording). Info for a vessel that can
        /// relay or control; Verbose for the many that cannot, so a large timeline does not
        /// flood the log with antenna-less vessels.
        /// </summary>
        internal static void LogDerived(string key, GhostCommNetVesselSpec spec, GhostCommNetTimeline timeline)
        {
            string line = FormatSpecSummary(key, spec, timeline);
            if (timeline != null && timeline.HasCapability)
                ParsekLog.Info(Tag, line);
            else
                ParsekLog.Verbose(Tag, line);
        }

        internal static string FormatState(GhostCommNetState state, double rangeModifier)
        {
            return string.Format(IC,
                "relay={0:R} transmit={1:R} relayCombined={2} transmitCombined={3} control={4} multiHop={5} antennas={6}",
                state.Powers.RelayPower * rangeModifier,
                state.Powers.TransmitPower * rangeModifier,
                state.Powers.RelayCombined,
                state.Powers.TransmitCombined,
                state.IsControlSource,
                state.IsControlSourceMultiHop,
                state.ActiveAntennas);
        }

        internal static string FormatSpecSummary(string key, GhostCommNetVesselSpec spec, GhostCommNetTimeline timeline)
        {
            int relay = 0, direct = 0, gated = 0;
            for (int i = 0; i < spec.Antennas.Count; i++)
            {
                if (spec.Antennas[i].IsRelay) relay++; else direct++;
                if (spec.Antennas[i].DeployGated) gated++;
            }
            int known = 0, qualifying = 0;
            for (int i = 0; i < spec.Crew.Count; i++)
            {
                if (spec.Crew[i].Known) known++;
                if (spec.Crew[i].Known && spec.Crew[i].Qualifies) qualifying++;
            }
            return string.Format(IC,
                "Derived antennas: key={0} vessel=\"{1}\" source={2} type={3} parts={4} relayAntennas={5} " +
                "otherAntennas={6} deployGated={7} controlPoints={8} relayEnablers={9} crew={10} " +
                "knownCrew={11} pilots={12} unknownCrew={13} partsMissingPrefab={14} " +
                "moduleSnapshotsMissing={15} timelineStates={16} capable={17}",
                key,
                spec.VesselName ?? "",
                spec.SnapshotSource ?? "",
                spec.VesselTypeName ?? "(none)",
                spec.Parts.Count,
                relay,
                direct,
                gated,
                spec.ControlPoints.Count,
                spec.RelayEnablers.Count,
                spec.Crew.Count,
                known,
                qualifying,
                spec.UnknownCrew,
                spec.PartsMissingPrefab,
                spec.ModuleSnapshotsMissing,
                timeline != null ? timeline.Count : 0,
                timeline != null && timeline.HasCapability);
        }
    }

    /// <summary>What ends a finished recording's hold on its vessel
    /// (<see cref="GhostCommNetMath.ResolveContinuationTakeover(double, System.Collections.Generic.IList{double}, System.Collections.Generic.IList{System.Collections.Generic.KeyValuePair{double, double}})"/>).</summary>
    internal enum ContinuationTakeoverKind
    {
        /// <summary>No later carrier or chain claim is known.</summary>
        None,
        /// <summary>A later carrier already runs at the recording's end and carries the
        /// vessel at once.</summary>
        CarriedAtEnd,
        /// <summary>The vessel waits where the recording left it until
        /// <see cref="ContinuationTakeover.TakeoverUT"/>.</summary>
        HoldUntil,
    }

    /// <summary>The result of <c>GhostCommNetMath.ResolveContinuationTakeover</c>.</summary>
    internal struct ContinuationTakeover
    {
        internal static ContinuationTakeover NoTakeover => new ContinuationTakeover
        {
            Kind = ContinuationTakeoverKind.None,
            TakeoverUT = double.NaN,
            CarrierIndex = -1,
        };

        internal ContinuationTakeoverKind Kind;
        /// <summary>HoldUntil: when the takeover lands. CarriedAtEnd: the carrier's activation
        /// start (at or before the end). None: NaN.</summary>
        internal double TakeoverUT;
        /// <summary>The deciding carrier's index in the carrier list; -1 for a chain claim or None.</summary>
        internal int CarrierIndex;
        /// <summary>The vessel leaves the world at <see cref="TakeoverUT"/>; nothing takes it over.</summary>
        internal bool ShipRemoved;
    }
}
