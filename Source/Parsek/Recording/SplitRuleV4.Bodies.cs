using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The bodies the judgment reads (docs/dev/design-split-rule-v4.md 13). Version 4 reads the frozen stock table. Version 5 is
    /// the same judgment with the bodies of the running game, for a flight in a system that is not stock's: a rescale, JNSQ, a pack
    /// that adds planets. A row is judged once, by the pass of its commit, so the numbers are read then and not saved.
    /// </summary>
    internal static partial class SplitRuleV4
    {
        /// <summary>The same rules with the bodies of the running game. Stamped only where those are not stock's.</summary>
        internal const int VersionOwnBodies = LinkedOldTip.SplitRuleVersionOwnBodies;

        /// <summary>A row of version 4 or 5: cut causally, organized once, and appended to instead of folded.</summary>
        internal static bool IsCausalVersion(int version) => version == Version || version == VersionOwnBodies;

        /// <summary>One system: its bodies by name, by index and by parent.</summary>
        internal sealed class BodySystem
        {
            private readonly Body[] bodies;

            internal BodySystem(Body[] bodies) => this.bodies = bodies;

            internal Body Of(string name)
            {
                for (int i = 0; i < bodies.Length; i++)
                    if (string.Equals(bodies[i].Name, name, StringComparison.Ordinal)) return bodies[i];
                return default(Body);
            }

            internal string NameOfIndex(int index)
            {
                for (int i = 0; i < bodies.Length; i++)
                    if (bodies[i].Index == index) return bodies[i].Name;
                return null;
            }

            internal IEnumerable<Body> ChildrenOf(string parent)
            {
                for (int i = 0; i < bodies.Length; i++)
                    if (string.Equals(bodies[i].Parent, parent, StringComparison.Ordinal)) yield return bodies[i];
            }

            /// <summary>The same bodies on the same orbits as <paramref name="other"/>, within what no cut depends on: 1% of a
            /// size or a time, 0.01 of an eccentricity, one degree.</summary>
            internal bool Matches(BodySystem other)
            {
                if (bodies.Length != other.bodies.Length) return false;
                foreach (Body a in bodies)
                {
                    Body b = other.Of(a.Name);
                    if (!b.Known || a.Index != b.Index || !string.Equals(a.Parent, b.Parent, StringComparison.Ordinal)
                        || !Near(a.Radius, b.Radius) || !Near(a.AtmosphereDepth, b.AtmosphereDepth) || !Near(a.SoiRadius, b.SoiRadius)
                        || !Near(a.GravParameter, b.GravParameter) || !Near(a.RotationPeriod, b.RotationPeriod))
                        return false;
                    if (a.Parent != null && !(Near(a.Sma, b.Sma) && Math.Abs(a.Ecc - b.Ecc) <= 0.01 && SameAngle(a.Inc, b.Inc)
                            && SameAngle(PhaseDeg(a), PhaseDeg(b))))
                        return false;
                }
                return true;
            }

            // Where the body is on its orbit at UT 0, whatever its node and periapsis are called on an orbit that is flat or round.
            private static double PhaseDeg(in Body b) => b.Lan + b.ArgPe + b.MeanAnomalyAtEpoch * 180.0 / Math.PI;

            private static bool SameAngle(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 360.0)) <= 1.0;

            private static bool Near(double a, double b) => a.Equals(b) || Math.Abs(a - b) <= 0.01 * Math.Max(Math.Abs(a), Math.Abs(b));
        }

        // The bodies of the line that is being judged (JudgeBy), null outside a line of version 5. Per thread, because the tests of
        // other classes judge version-4 lines at the same time.
        [ThreadStatic]
        private static BodySystem judgedBy;

        private static BodySystem Bodies => judgedBy ?? StockSystem;

        /// <summary>Test hook: stands in for the bodies of the running game, which has none outside KSP.</summary>
        internal static Body[] RunningBodiesForTesting;

        /// <summary>Judges with <paramref name="system"/> instead of the frozen stock table until disposed.</summary>
        private static BodyScope JudgeBy(BodySystem system) => new BodyScope(system);

        private readonly struct BodyScope : IDisposable
        {
            internal BodyScope(BodySystem system) => judgedBy = system;

            public void Dispose() => judgedBy = null;
        }

        /// <summary>
        /// The version a new row is stamped with: 4 in the stock system, 5 in any other one. With no bodies to read (no game) it
        /// is 4. The bodies are asked for at each stamp, which is once per recording.
        /// </summary>
        internal static int VersionForNewRows()
        {
            int stock = RecordingOptimizer.SplitRuleVersionCurrent;
            if (CurrentVersionForTesting > 0) return stock;
            BodySystem running = RunningSystem();
            return running == null || running.Matches(StockSystem) ? stock : VersionOwnBodies;
        }

        /// <summary>The bodies of the running game; null when there are none to read.</summary>
        private static BodySystem RunningSystem()
        {
            if (RunningBodiesForTesting != null) return new BodySystem(RunningBodiesForTesting);
            try
            {
                Body[] live = ReadLiveBodiesCore();
                return live == null || live.Length == 0 ? null : new BodySystem(live);
            }
            catch (Exception ex)
            {
                // No live registry: headless, or an early load.
                ParsekLog.VerboseRateLimited("Optimizer", "split-rule-bodies-unread",
                    "Split rules v4: the bodies of the running game cannot be read (" + ex.GetType().Name + ")", 60.0);
                return null;
            }
        }

        // Keeps the FlightGlobals read (and its static initializer, which fails headless) out of every method a test calls.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Body[] ReadLiveBodiesCore()
        {
            List<CelestialBody> all = FlightGlobals.Bodies;
            if (all == null) return null;
            var bodies = new List<Body>(all.Count);
            foreach (CelestialBody body in all)
            {
                if (object.ReferenceEquals(body, null)) continue;
                CelestialBody parent = body.referenceBody;
                bool hasParent = !object.ReferenceEquals(parent, null) && !object.ReferenceEquals(parent, body);
                Orbit own = hasParent ? body.orbit : null;
                bodies.Add(new Body
                {
                    // Recordings store the object's name (TrajectoryPoint.bodyName, OrbitSegment.bodyName).
                    Known = true, Name = body.name, Index = body.flightGlobalsIndex, Radius = body.Radius,
                    AtmosphereDepth = body.atmosphere ? body.atmosphereDepth : 0.0,
                    SoiRadius = hasParent ? body.sphereOfInfluence : double.PositiveInfinity,
                    GravParameter = body.gravParameter, Parent = hasParent ? parent.name : null,
                    Sma = own != null ? own.semiMajorAxis : double.NaN, Ecc = own != null ? own.eccentricity : double.NaN,
                    Inc = own?.inclination ?? 0.0, Lan = own?.LAN ?? 0.0, ArgPe = own?.argumentOfPeriapsis ?? 0.0,
                    MeanAnomalyAtEpoch = own != null
                        ? AnomalyAtUTZero(own.meanAnomalyAtEpoch, own.epoch, own.semiMajorAxis, parent.gravParameter) : 0.0,
                    RotationPeriod = body.rotates ? body.rotationPeriod : double.NaN,
                });
            }
            return bodies.ToArray();
        }

        /// <summary>The table counts every orbit from UT 0; a planet pack may count from another epoch.</summary>
        internal static double AnomalyAtUTZero(double anomaly, double epoch, double sma, double parentGravParameter)
            => epoch == 0.0 ? anomaly : anomaly - epoch * Math.Sqrt(parentGravParameter / (sma * sma * sma));

        /// <summary>A pending version-5 row: a line with one is judged by the bodies of the running game, any other by the frozen
        /// stock table.</summary>
        private static bool AsksForOwnBodies(Recording rec)
            => rec != null && rec.SplitRuleVersion == VersionOwnBodies && IsPendingRow(rec) && JudgmentCovers(rec);
    }
}
