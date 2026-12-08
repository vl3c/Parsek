using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Map icons step 9 (todo MAP-ICON-GROUND-ENDINGS), the split-vs-unsplit parity table: a
    /// flight stored in two chain pieces must show the same map icons as the same flight stored
    /// whole. For a crash, a landing, an orbit and a transfer the table samples the flight's
    /// whole life and past its end, resolves the live Tracking Station source of every recording
    /// (ResolveTrackingStationPlacedSource: the Placed source and the one-owner-per-chain rule
    /// on) and asserts, at every sampled UT, the same icon count and the same position: the same
    /// recorded point for a point-carried icon (Placed or state vector), the same conic for an
    /// orbit-carried one.
    /// </summary>
    [Collection("Sequential")]
    public class ChainSplitParityTests : IDisposable
    {
        private const uint SharedPid = 515151u;
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        public ChainSplitParityTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            GhostMapPresence.ResetForTesting();
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
        }

        public void Dispose()
        {
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(null);
            GhostMapPresence.ResetForTesting();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ---- flight shapes ---------------------------------------------------------

        private static TrajectoryPoint Point(double ut, double lon, double alt, double speed, string body = "Kerbin")
        {
            return new TrajectoryPoint
            {
                ut = ut,
                latitude = 0.1,
                longitude = lon,
                altitude = alt,
                bodyName = body,
                velocity = new UnityEngine.Vector3((float)speed, 0f, 0f)
            };
        }

        private static OrbitSegment Conic(double startUT, double endUT, string body, double sma, double ecc)
        {
            return new OrbitSegment
            {
                startUT = startUT,
                endUT = endUT,
                bodyName = body,
                semiMajorAxis = sma,
                eccentricity = ecc,
                inclination = 0.2,
                longitudeOfAscendingNode = 10.0,
                argumentOfPeriapsis = 20.0,
                meanAnomalyAtEpoch = 0.3,
                epoch = startUT,
            };
        }

        /// <summary>A flight: its points, its conics, its ending, its end.</summary>
        private sealed class Flight
        {
            internal List<TrajectoryPoint> Points = new List<TrajectoryPoint>();
            internal List<OrbitSegment> Conics = new List<OrbitSegment>();
            internal TerminalState? Ending;
            internal double ExplicitEndUT = double.NaN;
            internal string TerminalBody;
            internal double TerminalSma;
            internal double TerminalEcc;
            internal double SeamUT;
            internal double[] SampleUTs;
        }

        // An up-and-down arc: 10 s samples, up to 30 km and back to the ground at 400.
        private static void AddArc(Flight f, double fromUT, double toUT)
        {
            for (double ut = fromUT; ut <= toUT + 1e-9; ut += 10.0)
            {
                double t = (ut - fromUT) / (toUT - fromUT);
                f.Points.Add(Point(ut, -74.5 + 2.0 * t, 30000.0 * 4.0 * t * (1.0 - t), 900.0));
            }
        }

        // An ascent to 75 km, 10 s samples.
        private static void AddAscent(Flight f, double fromUT, double toUT)
        {
            for (double ut = fromUT; ut <= toUT + 1e-9; ut += 10.0)
            {
                double t = (ut - fromUT) / (toUT - fromUT);
                f.Points.Add(Point(ut, -74.5 + 20.0 * t, 75000.0 * t, 2300.0 * t));
            }
        }

        private static Flight Crash()
        {
            var f = new Flight { Ending = TerminalState.Destroyed, SeamUT = 250.0 };
            AddArc(f, 100.0, 400.0);
            f.SampleUTs = new[] { 90.0, 100.0, 175.0, 245.0, 250.0, 255.0, 330.0, 399.0, 400.0, 450.0 };
            return f;
        }

        private static Flight Landing()
        {
            var f = new Flight { Ending = TerminalState.Landed, SeamUT = 250.0, ExplicitEndUT = 460.0 };
            AddArc(f, 100.0, 400.0);
            f.SampleUTs = new[] { 90.0, 100.0, 175.0, 250.0, 330.0, 400.0, 430.0, 460.0, 500.0 };
            return f;
        }

        private static Flight Orbit()
        {
            var f = new Flight
            {
                Ending = TerminalState.Orbiting, SeamUT = 300.0,
                TerminalBody = "Kerbin", TerminalSma = 700000.0, TerminalEcc = 0.01,
            };
            AddAscent(f, 100.0, 300.0);
            f.Conics.Add(Conic(300.0, 2000.0, "Kerbin", 700000.0, 0.01));
            f.SampleUTs = new[] { 90.0, 150.0, 295.0, 300.0, 305.0, 900.0, 1999.0, 2500.0 };
            return f;
        }

        private static Flight Transfer()
        {
            var f = new Flight
            {
                Ending = TerminalState.Orbiting, SeamUT = 1000.0,
                TerminalBody = "Mun", TerminalSma = 250000.0, TerminalEcc = 0.05,
            };
            AddAscent(f, 100.0, 300.0);
            f.Conics.Add(Conic(300.0, 1000.0, "Kerbin", 6000000.0, 0.88));
            f.Conics.Add(Conic(1000.0, 3000.0, "Mun", 250000.0, 0.05));
            f.SampleUTs = new[] { 150.0, 300.0, 700.0, 999.0, 1000.0, 1001.0, 2000.0, 3500.0 };
            return f;
        }

        private static Flight ShapeOf(string shape)
        {
            switch (shape)
            {
                case "crash": return Crash();
                case "landing": return Landing();
                case "orbit": return Orbit();
                case "transfer": return Transfer();
                default: throw new ArgumentException(shape);
            }
        }

        // ---- storing a flight whole or in two pieces --------------------------------

        private static Recording NewRecording(string id, Flight f, bool tip)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = "Parity",
                MergeState = MergeState.Immutable,
                VesselPersistentId = SharedPid,
                TreeId = "tree_" + id,
            };
            if (tip)
            {
                rec.TerminalStateValue = f.Ending;
                rec.ExplicitEndUT = f.ExplicitEndUT;
                if (f.TerminalBody != null)
                {
                    rec.TerminalOrbitBody = f.TerminalBody;
                    rec.TerminalOrbitSemiMajorAxis = f.TerminalSma;
                    rec.TerminalOrbitEccentricity = f.TerminalEcc;
                    rec.TerminalOrbitEpoch = f.SampleUTs[0];
                }
            }
            return rec;
        }

        private static void Register(params Recording[] recs)
        {
            var tree = new RecordingTree { Id = recs[0].TreeId, TreeName = recs[0].TreeId };
            tree.RootRecordingId = recs[0].RecordingId;
            foreach (Recording r in recs)
            {
                r.TreeId = tree.Id;
                tree.AddOrReplaceRecording(r);
                RecordingStore.AddCommittedInternal(r);
            }
            RecordingStore.AddCommittedTreeForTesting(tree);
        }

        private static List<Recording> StoreWhole(Flight f)
        {
            Recording whole = NewRecording("whole", f, tip: true);
            whole.Points.AddRange(f.Points);
            whole.OrbitSegments.AddRange(f.Conics);
            Register(whole);
            return new List<Recording> { whole };
        }

        private static List<Recording> StoreSplit(Flight f)
        {
            Recording head = NewRecording("head", f, tip: false);
            Recording tipRec = NewRecording("tip", f, tip: true);
            head.ChainId = tipRec.ChainId = "chain_parity";
            head.ChainIndex = 0;
            tipRec.ChainIndex = 1;
            head.ChainBranch = tipRec.ChainBranch = 0;
            foreach (TrajectoryPoint p in f.Points)
            {
                if (p.ut <= f.SeamUT + 1e-9) head.Points.Add(p);
                if (p.ut >= f.SeamUT - 1e-9) tipRec.Points.Add(p);
            }
            foreach (OrbitSegment s in f.Conics)
            {
                if (s.endUT <= f.SeamUT + 1e-9) head.OrbitSegments.Add(s);
                else tipRec.OrbitSegments.Add(s);
            }
            // A seam at a body change starts the tip on its own conic with no point.
            if (tipRec.Points.Count == 0 && head.Points.Count > 0 && f.Conics.Count > 0)
                head.ExplicitEndUT = f.SeamUT;
            Register(head, tipRec);
            return new List<Recording> { head, tipRec };
        }

        // ---- what the map shows at one UT --------------------------------------------

        /// <summary>The icons the recordings' map vessels show at <paramref name="ut"/>: one
        /// position key per recording with an accepted source.</summary>
        private static List<string> IconsAt(List<Recording> stored, double ut, StringBuilder trace)
        {
            var keys = new List<string>();
            var committed = RecordingStore.CommittedRecordings;
            for (int i = 0; i < stored.Count; i++)
            {
                int idx = -1;
                for (int k = 0; k < committed.Count; k++)
                    if (ReferenceEquals(committed[k], stored[i])) idx = k;
                GhostMapPresence.TrackingStationGhostSource source =
                    GhostMapPresence.ResolveTrackingStationPlacedSource(
                        idx, stored[i], null, ut, ut, GhostPlaybackLogic.LoopUnitSet.Empty,
                        "parity-test", out OrbitSegment seg, out TrajectoryPoint point, out string skip);
                trace.AppendFormat(ic, " {0}={1}{2}", stored[i].RecordingId, source,
                    source == GhostMapPresence.TrackingStationGhostSource.None ? "(" + skip + ")" : "");
                if (source == GhostMapPresence.TrackingStationGhostSource.None)
                    continue;
                keys.Add(PositionKey(source, seg, point));
            }
            return keys;
        }

        private static string PositionKey(
            GhostMapPresence.TrackingStationGhostSource source, OrbitSegment seg, TrajectoryPoint point)
        {
            bool pointCarried = GhostMapPresence.IsStateVectorGhostSource(source)
                || source == GhostMapPresence.TrackingStationGhostSource.Placed;
            if (pointCarried)
                return string.Format(ic, "point {0} lat={1:F5} lon={2:F5} alt={3:F1}",
                    point.bodyName, point.latitude, point.longitude, point.altitude);
            return string.Format(ic, "conic {0} sma={1:F1} ecc={2:F4}",
                seg.bodyName, seg.semiMajorAxis, seg.eccentricity);
        }

        [Theory]
        [InlineData("crash")]
        [InlineData("landing")]
        [InlineData("orbit")]
        [InlineData("transfer")]
        public void SplitFlight_ShowsTheIconsOfTheWholeFlight_AtEverySampledUT(string shape)
        {
            Flight f = ShapeOf(shape);

            var wholeRows = new List<List<string>>();
            var traceWhole = new StringBuilder();
            List<Recording> whole = StoreWhole(f);
            foreach (double ut in f.SampleUTs)
            {
                traceWhole.AppendFormat(ic, "\n  ut={0:F1}:", ut);
                wholeRows.Add(IconsAt(whole, ut, traceWhole));
            }

            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            GhostMapPresence.ResetForTesting();

            var traceSplit = new StringBuilder();
            List<Recording> split = StoreSplit(f);
            var mismatches = new List<string>();
            for (int i = 0; i < f.SampleUTs.Length; i++)
            {
                double ut = f.SampleUTs[i];
                traceSplit.AppendFormat(ic, "\n  ut={0:F1}:", ut);
                List<string> splitIcons = IconsAt(split, ut, traceSplit);
                List<string> wholeIcons = wholeRows[i];
                if (splitIcons.Count != wholeIcons.Count)
                {
                    mismatches.Add(string.Format(ic, "ut={0:F1} count whole={1} split={2}",
                        ut, wholeIcons.Count, splitIcons.Count));
                    continue;
                }
                for (int k = 0; k < wholeIcons.Count; k++)
                    if (!splitIcons.Contains(wholeIcons[k]))
                        mismatches.Add(string.Format(ic, "ut={0:F1} position whole=[{1}] split=[{2}]",
                            ut, wholeIcons[k], string.Join("; ", splitIcons)));
            }

            Assert.True(mismatches.Count == 0,
                shape + ": " + string.Join(" | ", mismatches)
                + "\nwhole:" + traceWhole + "\nsplit:" + traceSplit);

            // Every shape shows exactly one icon somewhere inside its life (the table is not
            // vacuously equal on zero icons). Mutation-checked: with the live resolve's
            // one-owner-per-chain rule off, all four shapes red (two icons at and past the seam).
            Assert.Contains(wholeRows, row => row.Count == 1);
            Assert.DoesNotContain(wholeRows, row => row.Count > 1);
        }
    }
}
