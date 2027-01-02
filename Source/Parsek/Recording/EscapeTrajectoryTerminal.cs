using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// The result of carrying an escape-trajectory terminal orbit to a spawn UT through
    /// patched conics (<see cref="EscapeTrajectoryTerminal.ResolveAtUT"/>).
    /// </summary>
    internal struct EscapeSpawnConicResolution
    {
        /// <summary>True when the vessel is still on a conic at the spawn UT.</summary>
        internal bool Resolved;

        /// <summary>The conic the vessel is on at the spawn UT (KSP-native elements).</summary>
        internal OrbitSegment Segment;

        /// <summary>The body whose sphere of influence holds the vessel at the spawn UT.</summary>
        internal string BodyName;

        /// <summary>Sphere-of-influence changes between the terminal orbit and the spawn UT.</summary>
        internal int SoiTransitions;

        /// <summary>Why the path does not reach the spawn UT (null when resolved).</summary>
        internal string RefusalReason;

        /// <summary>The UT the path ended at when refused (NaN when resolved).</summary>
        internal double RefusalUT;

        /// <summary>The conic the vessel is on after each sphere-of-influence change before the
        /// target UT, in order; its <c>startUT</c> is the UT of the change. Null when there is
        /// none, or the path was refused for another reason than an impact; a path that ends in
        /// the air or on the ground lists the changes before its end.</summary>
        internal List<OrbitSegment> SphereChanges;

        /// <summary>The ground height could not be read somewhere on the path and sea level
        /// stood in for it, so an impact on the ground is a guess.</summary>
        internal bool GroundHeightUnknown;

        /// <summary>Encounter-search samples this call spent (0 for a path read from the cache).</summary>
        internal int SamplesSpent;
    }

    /// <summary>
    /// A vessel left on an escape trajectory (owner ruling Q10, 2026-11-18: "spawn on its
    /// path"). KSP reports such a vessel ESCAPING (its conic is open, or closed with an
    /// apoapsis beyond the sphere of influence), and the terminal classifier folds that
    /// situation into <see cref="TerminalState.SubOrbital"/>, the "flight not settled yet"
    /// class every Re-Fly, timeline and map consumer already reads. What the ruling changes
    /// is the spawn: an escape SubOrbital spawns as a real vessel on its recorded terminal
    /// orbit carried to the spawn UT, through the same safety checks as an orbit spawn.
    ///
    /// <para>The escape evidence is the recorded terminal orbit itself: an open conic
    /// (eccentricity above 1), or, for a closed conic whose apoapsis needs the body's sphere
    /// of influence to judge, KSP's own ESCAPING situation in the vessel snapshot. Every
    /// other SubOrbital (a ballistic arc inside the sphere of influence) keeps not spawning.
    /// The live spawn re-judges the orbit at the spawn UT with the real body (sphere of
    /// influence, periapsis floor, inbound or outbound), so a stale snapshot situation can
    /// only refuse a spawn, never place a vessel on a path that falls back down.</para>
    /// </summary>
    internal static class EscapeTrajectoryTerminal
    {
        internal const string SnapshotSituationEscaping = "ESCAPING";

        /// <summary>The ending word of a flight on its way out (EscapingEnding), next to
        /// "Orbiting" and "Suborbital".</summary>
        internal const string EndingWord = "Escaping";

        private const string LogTag = "Extrapolator";

        /// <summary>Spawn UTs this close to the terminal orbit's own UT need no propagation.</summary>
        internal const double NoPropagationEpsilonSeconds = 1e-3;

        internal const string RefusalMissingBody = "missing-body";
        internal const string RefusalUnpropagatableElements = "unpropagatable-elements";
        internal const string RefusalImpactsBeforeSpawn = "path-ends-in-atmosphere-or-surface-before-spawn";
        internal const string RefusalSoiTransitionCap = "soi-transition-cap-before-spawn";
        internal const string RefusalExtrapolationFailed = "extrapolation-failed";
        internal const string RefusalChildEncounterSearchIncomplete = "child-encounter-search-incomplete-before-spawn";

        // Bounds of the spawn carry (ResolveAtUT): sphere changes followed, and distance
        // samples all its encounter searches may spend together (one search may spend them
        // all). Each sample is one Kepler solve of the vessel and one of the moon, about 2 us
        // headless, so a carry costs at most about a second once; one that needs more is
        // refused (soi-transition-cap-before-spawn /
        // child-encounter-search-incomplete-before-spawn).
        internal const int SpawnCarryMaxSoiTransitions = 4096;
        internal const int SpawnCarryMaxChildEntrySamples = 524288;
        // A computed carry path reaches this far past its spawn UT (a fraction of the gap, at
        // least the minimum), so the next retries read it instead of carrying again.
        internal const double SpawnCarryHorizonMarginFraction = 0.1;
        internal const double SpawnCarryHorizonMarginMinSeconds = 21600.0;
        // Carry paths kept (one per seed, start and body table); the oldest goes first.
        internal const int CarryPathCacheCapacity = 128;

        /// <summary>
        /// Relative distance from a sphere-of-influence boundary within which a start state
        /// at the terminal orbit's own epoch counts as sitting on it (a patch starts exactly
        /// on the boundary it crossed).
        /// </summary>
        internal const double BoundaryRelativeTolerance = 1e-6;

        /// <summary>
        /// Pure: does a recording with this terminal state, recorded terminal orbit and
        /// snapshot situation end on an escape trajectory that spawns on its path? SubOrbital
        /// terminal, a propagatable terminal orbit naming a body, and escape evidence: an
        /// open conic (<c>open-conic</c>), or KSP's ESCAPING situation in the snapshot
        /// (<c>snapshot-escaping</c>). <paramref name="evidence"/> is null when it is not.
        /// The recording-level entry point is Recording.IsEscapeTrajectoryTerminal.
        /// </summary>
        internal static bool IsEscapeTerminal(
            TerminalState? terminalState,
            OrbitSegment terminalOrbit,
            string snapshotSituation,
            out string evidence)
        {
            evidence = null;
            if (!terminalState.HasValue
                || terminalState.Value != TerminalState.SubOrbital
                || !IsPropagatableTerminalOrbit(terminalOrbit))
            {
                return false;
            }

            if (terminalOrbit.eccentricity > 1.0)
            {
                evidence = "open-conic";
                return true;
            }

            if (!string.IsNullOrEmpty(snapshotSituation)
                && string.Equals(snapshotSituation.Trim(), SnapshotSituationEscaping, StringComparison.OrdinalIgnoreCase))
            {
                evidence = "snapshot-escaping";
                return true;
            }

            return false;
        }

        /// <summary>
        /// Pure: the terminal orbit names a body and its elements form a conic the Kepler
        /// propagation can follow (finite, closed with a positive semi-major axis or open
        /// with a negative one, not parabolic).
        /// </summary>
        internal static bool IsPropagatableTerminalOrbit(OrbitSegment terminalOrbit)
        {
            return !string.IsNullOrEmpty(terminalOrbit.bodyName)
                && BallisticExtrapolator.TwoBodyOrbit.AreSegmentElementsPropagatable(terminalOrbit, 1.0);
        }

        /// <summary>
        /// Carries <paramref name="terminal"/> from its epoch to <paramref name="spawnUT"/>
        /// through patched conics (sphere-of-influence exits and encounters, the same
        /// two-body propagation the scene-exit finalizer uses). Refused when the path
        /// enters an atmosphere or reaches the surface before the spawn UT, or the chain
        /// cannot be followed. A spawn UT inside the terminal orbit's own sphere of influence
        /// with no encounter returns the terminal orbit unchanged.
        /// <para>The carry starts at <paramref name="captureUT"/> (the recording's end, where
        /// the vessel was known to be inside the terminal body's sphere) when that is later
        /// than the orbit's epoch. A terminal orbit captured on rails carries the epoch of its
        /// patch start, the last sphere-of-influence crossing, where the state sits on the
        /// boundary and the extrapolator's immediate exit / entry tests are numerical noise; a
        /// start still at that epoch does not take an immediate crossing of the boundary it
        /// sits on.</para>
        /// <para><paramref name="maxChildEntrySamples"/> bounds the encounter searches of this one
        /// carry (a caller that carries many ships in one frame).</para>
        /// </summary>
        internal static EscapeSpawnConicResolution ResolveAtUT(
            OrbitSegment terminal,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            double spawnUT,
            double captureUT = double.NaN,
            int maxChildEntrySamples = SpawnCarryMaxChildEntrySamples)
        {
            var resolution = new EscapeSpawnConicResolution
            {
                Resolved = false,
                Segment = terminal,
                BodyName = terminal.bodyName,
                SoiTransitions = 0,
                RefusalReason = null,
                RefusalUT = double.NaN
            };

            if (bodies == null
                || string.IsNullOrEmpty(terminal.bodyName)
                || !bodies.TryGetValue(terminal.bodyName, out ExtrapolationBody body)
                || body == null)
            {
                resolution.RefusalReason = RefusalMissingBody;
                return resolution;
            }

            double startUT = terminal.epoch;
            if (!double.IsNaN(captureUT) && !double.IsInfinity(captureUT) && captureUT > startUT)
                startUT = captureUT;
            if (double.IsNaN(spawnUT) || double.IsInfinity(spawnUT)
                || spawnUT - startUT <= NoPropagationEpsilonSeconds)
            {
                resolution.Resolved = true;
                return resolution;
            }

            if (!BallisticExtrapolator.TryPropagate(
                    terminal, body.GravitationalParameter, startUT,
                    out Vector3d startPosition, out Vector3d startVelocity)
                || !IsFinite(startPosition)
                || !IsFinite(startVelocity))
            {
                resolution.RefusalReason = RefusalUnpropagatableElements;
                resolution.RefusalUT = startUT;
                return resolution;
            }

            var startState = new BallisticStateVector
            {
                ut = startUT,
                bodyName = terminal.bodyName,
                position = startPosition,
                velocity = startVelocity,
                orbitalFrameRotation = terminal.orbitalFrameRotation
            };

            string suppressedParentExit = null;
            string suppressedChildEntry = null;
            if (Math.Abs(startUT - terminal.epoch) <= NoPropagationEpsilonSeconds)
            {
                ResolveBoundarySuppressions(
                    body, bodies, startUT, startPosition,
                    out suppressedParentExit, out suppressedChildEntry);
            }

            ExtrapolationResult extrapolated = ExtrapolateCarryPath(
                terminal, startState, bodies, spawnUT, suppressedParentExit, suppressedChildEntry,
                maxChildEntrySamples, out resolution.SamplesSpent);

            // PqsUnavailable is a soft fallback (the surface scan used sea level), not a
            // broken chain; every other reason means the path could not be followed.
            if (extrapolated.failureReason != ExtrapolationFailureReason.None
                && extrapolated.failureReason != ExtrapolationFailureReason.PqsUnavailable)
            {
                resolution.RefusalReason = RefusalExtrapolationFailed + ":" + extrapolated.failureReason;
                resolution.RefusalUT = extrapolated.terminalUT;
                return resolution;
            }

            resolution.GroundHeightUnknown =
                extrapolated.failureReason == ExtrapolationFailureReason.PqsUnavailable;

            // The encounter search spent its sample budget before the spawn UT (a long carry
            // over many revolutions): a missed encounter would leave the vessel on the wrong
            // conic, so the path is refused rather than guessed.
            if (extrapolated.childEntrySearchIncomplete
                && !(extrapolated.childEntrySearchStoppedUT >= spawnUT))
            {
                resolution.RefusalReason = RefusalChildEncounterSearchIncomplete;
                resolution.RefusalUT = extrapolated.childEntrySearchStoppedUT;
                resolution.BodyName = extrapolated.terminalBodyName;
                return resolution;
            }

            if (extrapolated.terminalState == TerminalState.Destroyed
                && extrapolated.terminalUT <= spawnUT)
            {
                resolution.RefusalReason = RefusalImpactsBeforeSpawn;
                resolution.RefusalUT = extrapolated.terminalUT;
                resolution.BodyName = extrapolated.terminalBodyName;
                resolution.SphereChanges = CollectSphereChanges(
                    terminal, extrapolated.segments, extrapolated.terminalUT, out _, out _);
                return resolution;
            }

            if (extrapolated.terminalUT < spawnUT - 1.0)
            {
                resolution.RefusalReason = RefusalSoiTransitionCap;
                resolution.RefusalUT = extrapolated.terminalUT;
                resolution.BodyName = extrapolated.terminalBodyName;
                return resolution;
            }

            List<OrbitSegment> sphereChanges = CollectSphereChanges(
                terminal, extrapolated.segments, spawnUT, out int transitions, out OrbitSegment chosen);

            resolution.Resolved = true;
            resolution.SoiTransitions = transitions;
            resolution.SphereChanges = sphereChanges;
            if (transitions == 0
                && string.Equals(chosen.bodyName, terminal.bodyName, StringComparison.Ordinal))
            {
                // Still on the terminal conic: keep the recorded elements exactly rather than
                // a frame round trip of the same conic.
                resolution.Segment = terminal;
                resolution.BodyName = terminal.bodyName;
                return resolution;
            }

            resolution.Segment = chosen;
            resolution.BodyName = chosen.bodyName;
            return resolution;
        }

        /// <summary>
        /// Pure: the conics of <paramref name="segments"/> that begin a new sphere by
        /// <paramref name="untilUT"/> (null when none does), the number of transitions between two
        /// of them, and the conic the vessel is on at that UT.
        /// </summary>
        private static List<OrbitSegment> CollectSphereChanges(
            OrbitSegment terminal, List<OrbitSegment> segments, double untilUT,
            out int transitions, out OrbitSegment chosen)
        {
            transitions = 0;
            chosen = terminal;
            List<OrbitSegment> sphereChanges = null;
            for (int i = 0; segments != null && i < segments.Count; i++)
            {
                OrbitSegment seg = segments[i];
                if (seg.startUT > untilUT)
                    break;
                // The first conic can already be past a change: a start on a boundary leaves
                // no zero-length conic before it.
                string previousBody = i > 0 ? segments[i - 1].bodyName : terminal.bodyName;
                if (!string.Equals(seg.bodyName, previousBody, StringComparison.Ordinal))
                {
                    if (i > 0)
                        transitions++;
                    if (sphereChanges == null)
                        sphereChanges = new List<OrbitSegment>();
                    sphereChanges.Add(seg);
                }
                chosen = seg;
            }
            return sphereChanges;
        }

        /// <summary>
        /// The patched-conic path from <paramref name="startState"/> to at least
        /// <paramref name="spawnUT"/>, or to where it ends before then. A path already
        /// computed from the same seed, start and bodies is reused while it answers the spawn
        /// UT: it reaches past it, or it ended before its own horizon (a crash, the transition
        /// bound, an encounter search that stopped), which a longer horizon would end the same
        /// way. A blocked spawn is retried every few seconds, so a long carry runs once, not on every
        /// retry, and every retry reads the same path. A new path reaches
        /// <see cref="SpawnCarryHorizonMarginFraction"/> of the gap (at least
        /// <see cref="SpawnCarryHorizonMarginMinSeconds"/>) past the spawn UT, so a retry a few
        /// seconds later still reads it.
        /// </summary>
        private static ExtrapolationResult ExtrapolateCarryPath(
            OrbitSegment terminal,
            BallisticStateVector startState,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            double spawnUT,
            string suppressedParentExit,
            string suppressedChildEntry,
            int maxChildEntrySamples,
            out int samplesSpent)
        {
            samplesSpent = 0;
            string key = BuildCarryPathKey(terminal, startState.ut, bodies, suppressedParentExit, suppressedChildEntry);
            // A path cut short by a smaller budget must not answer a caller with the full one.
            if (maxChildEntrySamples != SpawnCarryMaxChildEntrySamples)
                key += "||samples=" + maxChildEntrySamples.ToString(CultureInfo.InvariantCulture);
            if (carryPathCache.TryGetValue(key, out CarryPath cached)
                && CarryPathAnswers(cached.Result, cached.HorizonUT, spawnUT))
            {
                ParsekLog.VerboseRateLimited(LogTag, "carry-path-reuse|" + (terminal.bodyName ?? "") + "|"
                    + terminal.epoch.ToString("R", CultureInfo.InvariantCulture),
                    string.Format(CultureInfo.InvariantCulture,
                        "Spawn carry path reused: body={0} startUT={1:F3} spawnUT={2:F3} horizonUT={3:F3} " +
                        "terminalUT={4:F3} segments={5}",
                        terminal.bodyName ?? "(null)",
                        startState.ut,
                        spawnUT,
                        cached.HorizonUT,
                        cached.Result.terminalUT,
                        cached.Result.segments?.Count ?? 0));
                return cached.Result;
            }

            double horizonUT = spawnUT + Math.Max(
                SpawnCarryHorizonMarginMinSeconds,
                SpawnCarryHorizonMarginFraction * (spawnUT - startState.ut));
            ExtrapolationLimits limits = ExtrapolationLimits.Default;
            // The horizon is past the spawn UT (plus a hair so the last conic reaches it).
            limits.maxHorizonYears = (horizonUT - startState.ut + 1.0) / BallisticExtrapolator.SecondsPerYear;
            // Stock keeps a vessel on rails through every sphere change however long the gap,
            // so the carry follows every one too (a debris orbit crossing a moon's path can
            // meet it many times over years) and searches each conic for encounters over the
            // whole gap; both bounds only stop a runaway carry.
            limits.maxSoiTransitions = SpawnCarryMaxSoiTransitions;
            limits.maxChildEntrySamples = maxChildEntrySamples;
            limits.maxTotalChildEntrySamples = maxChildEntrySamples;
            // The carry follows the path all the way: a stable conic reached on the way is not
            // an ending here, an encounter beyond its first period still counts.
            ExtrapolationResult result = BallisticExtrapolator.Extrapolate(
                startState, bodies, limits, warnOnSubSurfaceStart: false,
                initialSuppressedParentExitParentBodyName: suppressedParentExit,
                initialSuppressedChildEntryBodyName: suppressedChildEntry,
                stopOnFinalConic: false);

            samplesSpent = result.childEntrySamplesSpent;
            StoreCarryPath(key, new CarryPath { Result = result, HorizonUT = horizonUT });
            ParsekLog.Verbose(LogTag, string.Format(
                CultureInfo.InvariantCulture,
                "Spawn carry path computed: body={0} startUT={1:F3} spawnUT={2:F3} horizonUT={3:F3} " +
                "terminalUT={4:F3} terminalBody={5} state={6} segments={7} searchIncomplete={8} searchSamples={9} failure={10} cached={11}",
                terminal.bodyName ?? "(null)",
                startState.ut,
                spawnUT,
                horizonUT,
                result.terminalUT,
                result.terminalBodyName ?? "(null)",
                result.terminalState,
                result.segments?.Count ?? 0,
                result.childEntrySearchIncomplete,
                result.childEntrySamplesSpent,
                result.failureReason,
                carryPathCache.Count));
            return result;
        }

        /// <summary>
        /// Pure: a path computed to <paramref name="horizonUT"/> answers
        /// <paramref name="spawnUT"/> when it reaches past it, or when it ended before its
        /// own horizon (a failure, a crash, the transition bound or an encounter search that
        /// stopped), an ending a later spawn UT would meet the same way.
        /// </summary>
        internal static bool CarryPathAnswers(ExtrapolationResult result, double horizonUT, double spawnUT)
        {
            if (spawnUT <= horizonUT)
                return true;
            if (result.failureReason != ExtrapolationFailureReason.None
                && result.failureReason != ExtrapolationFailureReason.PqsUnavailable)
            {
                return true;
            }
            if (result.childEntrySearchIncomplete && result.childEntrySearchStoppedUT < horizonUT)
                return true;
            return result.terminalUT < horizonUT - 1.0;
        }

        /// <summary>
        /// Pure: the identity of a carry: the seed's elements, the start UT, the boundary
        /// suppressions and every body's constants and position at the start UT (bodies on
        /// rails are fixed by those), all round-trip formatted.
        /// </summary>
        internal static string BuildCarryPathKey(
            OrbitSegment terminal,
            double startUT,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            string suppressedParentExit,
            string suppressedChildEntry)
        {
            var sb = new StringBuilder(256);
            CultureInfo ic = CultureInfo.InvariantCulture;
            sb.Append(terminal.bodyName).Append('|')
                .Append(terminal.semiMajorAxis.ToString("R", ic)).Append('|')
                .Append(terminal.eccentricity.ToString("R", ic)).Append('|')
                .Append(terminal.inclination.ToString("R", ic)).Append('|')
                .Append(terminal.longitudeOfAscendingNode.ToString("R", ic)).Append('|')
                .Append(terminal.argumentOfPeriapsis.ToString("R", ic)).Append('|')
                .Append(terminal.meanAnomalyAtEpoch.ToString("R", ic)).Append('|')
                .Append(terminal.epoch.ToString("R", ic)).Append('|')
                .Append(startUT.ToString("R", ic)).Append('|')
                .Append(suppressedParentExit).Append('|')
                .Append(suppressedChildEntry);
            if (bodies != null)
            {
                var names = new List<string>(bodies.Keys);
                names.Sort(StringComparer.Ordinal);
                for (int i = 0; i < names.Count; i++)
                {
                    ExtrapolationBody b = bodies[names[i]];
                    sb.Append("||").Append(names[i]);
                    if (b == null)
                        continue;
                    sb.Append('|').Append(b.ParentBodyName)
                        .Append('|').Append(b.GravitationalParameter.ToString("R", ic))
                        .Append('|').Append(b.Radius.ToString("R", ic))
                        .Append('|').Append(b.SphereOfInfluence.ToString("R", ic))
                        .Append('|').Append(b.AtmosphereDepth.ToString("R", ic))
                        .Append('|').Append(b.DeletionAltitude.ToString("R", ic))
                        .Append('|').Append(b.MaxTerrainAltitude.ToString("R", ic))
                        // The lowest ground: a caller may judge an ocean body by its sea floor.
                        .Append('|').Append(b.SurfaceFloorAltitude.ToString("R", ic));
                    if (b.ParentFrameState != null)
                    {
                        b.ParentFrameState(startUT, out Vector3d p, out Vector3d v);
                        sb.Append('|').Append(p.x.ToString("R", ic)).Append(',').Append(p.y.ToString("R", ic))
                            .Append(',').Append(p.z.ToString("R", ic))
                            .Append('|').Append(v.x.ToString("R", ic)).Append(',').Append(v.y.ToString("R", ic))
                            .Append(',').Append(v.z.ToString("R", ic));
                    }
                }
            }
            return sb.ToString();
        }

        private struct CarryPath
        {
            public ExtrapolationResult Result;
            public double HorizonUT;
        }

        private static readonly Dictionary<string, CarryPath> carryPathCache =
            new Dictionary<string, CarryPath>(StringComparer.Ordinal);
        // Keys in the order they were first stored, for oldest-first eviction.
        private static readonly Queue<string> carryPathOrder = new Queue<string>();

        private static void StoreCarryPath(string key, CarryPath path)
        {
            if (!carryPathCache.ContainsKey(key))
            {
                while (carryPathCache.Count >= CarryPathCacheCapacity && carryPathOrder.Count > 0)
                    carryPathCache.Remove(carryPathOrder.Dequeue());
                carryPathOrder.Enqueue(key);
            }
            carryPathCache[key] = path;
        }

        internal static int CarryPathCacheCountForTesting => carryPathCache.Count;

        internal static void ResetCarryPathCacheForTesting()
        {
            carryPathCache.Clear();
            carryPathOrder.Clear();
        }

        /// <summary>
        /// Pure: for a start state at a patch start, the boundary it sits on (within
        /// <see cref="BoundaryRelativeTolerance"/>): its own body's sphere (suppress the
        /// immediate exit into the parent) and the nearest child sphere (suppress the
        /// immediate entry into that child).
        /// </summary>
        internal static void ResolveBoundarySuppressions(
            ExtrapolationBody body,
            IReadOnlyDictionary<string, ExtrapolationBody> bodies,
            double ut,
            Vector3d position,
            out string suppressedParentExitParentBodyName,
            out string suppressedChildEntryBodyName)
        {
            suppressedParentExitParentBodyName = null;
            suppressedChildEntryBodyName = null;
            if (body == null)
                return;

            double radius = Magnitude(position);
            if (!string.IsNullOrEmpty(body.ParentBodyName)
                && body.SphereOfInfluence > 0.0
                && Math.Abs(radius - body.SphereOfInfluence)
                    <= body.SphereOfInfluence * BoundaryRelativeTolerance)
            {
                suppressedParentExitParentBodyName = body.ParentBodyName;
            }

            if (bodies == null)
                return;

            double nearest = double.PositiveInfinity;
            foreach (ExtrapolationBody child in bodies.Values)
            {
                if (child == null
                    || child.SphereOfInfluence <= 0.0
                    || child.ParentFrameState == null
                    || !string.Equals(child.ParentBodyName, body.Name, StringComparison.Ordinal))
                {
                    continue;
                }

                child.ParentFrameState(ut, out Vector3d childPosition, out _);
                double gap = Math.Abs(Magnitude(position - childPosition) - child.SphereOfInfluence);
                if (gap <= child.SphereOfInfluence * BoundaryRelativeTolerance && gap < nearest)
                {
                    nearest = gap;
                    suppressedChildEntryBodyName = child.Name;
                }
            }
        }

        private static double Magnitude(Vector3d v)
        {
            return Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
        }

        private static bool IsFinite(Vector3d v)
        {
            return !(double.IsNaN(v.x) || double.IsNaN(v.y) || double.IsNaN(v.z)
                || double.IsInfinity(v.x) || double.IsInfinity(v.y) || double.IsInfinity(v.z));
        }

        /// <summary>Formats a resolution for a log line (InvariantCulture).</summary>
        internal static string Describe(EscapeSpawnConicResolution resolution, double spawnUT)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "resolved={0} body={1} soiTransitions={2} spawnUT={3:F2} sma={4:F1} ecc={5:F5} reason={6} refusalUT={7}",
                resolution.Resolved,
                resolution.BodyName ?? "(null)",
                resolution.SoiTransitions,
                spawnUT,
                resolution.Segment.semiMajorAxis,
                resolution.Segment.eccentricity,
                resolution.RefusalReason ?? "(none)",
                double.IsNaN(resolution.RefusalUT)
                    ? "n/a"
                    : resolution.RefusalUT.ToString("F2", CultureInfo.InvariantCulture));
        }
    }
}
