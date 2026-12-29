using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Losket's marks on replays: what a saved part says, when along the flight it was laid down, and
    /// what is handed to the mod's drawing. The drawing itself is the in-game category BurnMarks.</summary>
    [Collection("Sequential")]
    public class GhostMarkTests : IDisposable
    {
        private readonly List<string> log = new List<string>();

        public GhostMarkTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => log.Add(line);
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // A planet that is flat: a metre of longitude is a metre along x, the altitude is y.
        private sealed class FlatWorld : IGhostMarkWorld
        {
            internal double density = 0.01, ground;
            internal int groundReads;
            public double AirDensity(string bodyName, double altitude) => altitude < 70000 ? density : 0.0;
            public Vector3d OverTheGround(in TrajectoryPoint a, in TrajectoryPoint b)
                => new Vector3d(b.longitude - a.longitude, b.altitude - a.altitude, b.latitude - a.latitude);
            public double GroundAltitude(in TrajectoryPoint at) { groundReads++; return ground; }
        }

        private static TrajectoryPoint At(double ut, double along, double altitude, Quaternion? rotation = null)
            => new TrajectoryPoint
            {
                ut = ut, longitude = along, altitude = altitude, bodyName = "Kerbin", rotation = rotation ?? Quaternion.identity,
            };

        private static Recording Flight(string id, params TrajectoryPoint[] points)
            => new Recording
            {
                RecordingId = id, VesselName = id, Points = points.ToList(),
                ExplicitStartUT = points[0].ut, ExplicitEndUT = points[points.Length - 1].ut,
            };

        // 2 km/s for 100 s at 40 km, sampled every second.
        private static Recording Entry(string id, double from = 0, double seconds = 100)
            => Flight(id, Enumerable.Range(0, (int)seconds + 1).Select(i => At(from + i, 2000.0 * (from + i), 40000)).ToArray());

        private static ConfigNode PartNode(uint pid, float scorch = 0, float soot = 0, float dust = 0, int parent = 0,
            float peak = 0, string affectedBy = "Both", bool shielded = false)
        {
            var part = new ConfigNode("PART");
            part.AddValue("persistentId", pid.ToString());
            part.AddValue("parent", parent.ToString());
            part.AddValue("position", "0,1,0");
            part.AddValue("rotation", "0,0,0,1");
            part.AddValue("shielded", shielded.ToString());
            ConfigNode m = part.AddNode("MODULE");
            m.AddValue("name", GhostMarkPart.ScorchModule);
            m.AddValue("dose", scorch.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            m.AddValue("peakSkinTemp", peak.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            m.AddValue("dirAccum", "(0, " + (-scorch).ToString("G9", System.Globalization.CultureInfo.InvariantCulture) + ", 0)");
            m.AddValue("affectedBy", affectedBy);
            m.AddValue("sootR", "0.25");
            m = part.AddNode("MODULE");
            m.AddValue("name", GhostMarkPart.DustModule);
            m.AddValue("dose", dust.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            m = part.AddNode("MODULE");
            m.AddValue("name", GhostMarkPart.SootModule);
            m.AddValue("dose", soot.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            return part;
        }

        private static ConfigNode Ship(params ConfigNode[] parts)
        {
            var ship = new ConfigNode("VESSEL");
            foreach (ConfigNode part in parts) ship.AddNode(part);
            return ship;
        }

        private static float DoseAt(GhostMarkPlan plan, uint pid, GhostMarkKind kind, double ut)
        {
            Assert.True(plan.TryGet(pid, kind, ut, out GhostMarkTotals totals, out GhostMarkPart setUp));
            Assert.NotNull(setUp);
            return totals.Dose(kind);
        }

        private static void Near(double expected, double actual, int digits) => Assert.Equal(expected, actual, digits);

        private static PartEvent Engine(double ut, uint pid, float throttle)
            => new PartEvent { ut = ut, partPersistentId = pid, value = throttle, eventType = PartEventType.EngineIgnited };

        [Fact]
        public void ScorchGrowsWithTheHeatOfTheFlight()
        {
            // Half the flight above the air, then the entry.
            Recording rec = Flight("a", Enumerable.Range(0, 201)
                .Select(i => At(i, 2000.0 * i, i < 100 ? 70001 : 69999)).ToArray());
            rec.GhostVisualSnapshot = Ship(PartNode(1));
            rec.VesselSnapshot = Ship(PartNode(1, scorch: 2e7f));
            GhostMarkPlan plan = GhostMarkSource.Build(rec, null, new FlatWorld());

            Assert.Equal(0f, DoseAt(plan, 1, GhostMarkKind.Scorch, 0));
            Assert.Equal(0f, DoseAt(plan, 1, GhostMarkKind.Scorch, 99));
            Assert.InRange(DoseAt(plan, 1, GhostMarkKind.Scorch, 150), 0.95e7f, 1.05e7f);
            Assert.Equal(2e7f, DoseAt(plan, 1, GhostMarkKind.Scorch, 200));
            Assert.Equal(2e7f, DoseAt(plan, 1, GhostMarkKind.Scorch, 500));
            Assert.Contains(log, l => l.Contains("[GhostMarks]") && l.Contains("Marks planned: rec=a"));
        }

        [Fact]
        public void ADestroyedShipIsScorchedByTheModsFormula()
        {
            // Nose first into the wind: rolled so that the part's up is the way it flies.
            Quaternion nose = new Quaternion(0f, 0f, -0.70710678f, 0.70710678f);
            Recording rec = Flight("a", Enumerable.Range(0, 101).Select(i => At(i, 2000.0 * i, 40000, nose)).ToArray());
            rec.GhostVisualSnapshot = Ship(PartNode(1), PartNode(2, shielded: true));
            var plan = GhostMarkSource.Build(rec, null, new FlatWorld());

            float expected = (float)(100 * (1.83e-4 * Math.Sqrt(0.01) * 8e9 - 5000));
            Near(expected, DoseAt(plan, 1, GhostMarkKind.Scorch, 100), 0);
            Assert.InRange(DoseAt(plan, 1, GhostMarkKind.Scorch, 50), expected * 0.49f, expected * 0.51f);
            Assert.Equal(0f, DoseAt(plan, 2, GhostMarkKind.Scorch, 100));
            Assert.False(plan.EverDrawn(2, GhostMarkKind.Scorch));
            plan.TryGet(1, GhostMarkKind.Scorch, 100, out GhostMarkTotals totals, out _);
            GhostMarkShown shown = GhostMarkLook.Show(GhostMarkKind.Scorch, totals);
            Assert.True(plan.EverDrawn(1, GhostMarkKind.Scorch) == shown.IsDrawn);
            Assert.InRange(shown.from.y, 0.999f, 1.001f);
            Assert.InRange(shown.steady, 0.999f, 1f);
        }

        [Theory]
        [InlineData(0.01, 199.0, false)]
        [InlineData(1.2, 200.0, false)]   // 1.6 kW/m2: under the threshold
        [InlineData(1.2, 400.0, true)]
        [InlineData(0.0, 3000.0, false)]
        public void HeatFluxHasTheModsLimits(double density, double speed, bool marks)
            => Assert.Equal(marks, GhostMarkPath.HeatFlux(density, speed) > 0.0);

        [Fact]
        public void AStageThatCameOffSaysWhatItsPartsHadByThen()
        {
            Recording rec = Entry("ship");
            rec.TreeId = "t";
            rec.GhostVisualSnapshot = Ship(PartNode(1), PartNode(2));
            rec.VesselSnapshot = Ship(PartNode(1, scorch: 1e7f));
            Recording stage = Entry("stage", from: 40, seconds: 5);
            stage.TreeId = "t";
            stage.ParentBranchPointId = "bp";
            stage.GhostVisualSnapshot = Ship(PartNode(2, scorch: 6e6f));
            var tree = new RecordingTree { Id = "t" };
            tree.Recordings["ship"] = rec;
            tree.Recordings["stage"] = stage;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp", UT = 40, Type = BranchPointType.JointBreak,
                ParentRecordingIds = new List<string> { "ship" }, ChildRecordingIds = new List<string> { "stage" },
            });
            GhostMarkPlan plan = GhostMarkSource.Build(rec, tree, new FlatWorld());

            Assert.InRange(DoseAt(plan, 2, GhostMarkKind.Scorch, 20), 2.9e6f, 3.1e6f);
            Assert.Equal(6e6f, DoseAt(plan, 2, GhostMarkKind.Scorch, 40));
            // The part that stayed on is not touched by it.
            Assert.InRange(DoseAt(plan, 1, GhostMarkKind.Scorch, 40), 3.9e6f, 4.1e6f);
            // The stage's own replay starts where the ship's left it.
            GhostMarkPlan own = GhostMarkSource.Build(stage, tree, new FlatWorld());
            Assert.Equal(6e6f, DoseAt(own, 2, GhostMarkKind.Scorch, 40));
        }

        [Fact]
        public void TheMarksRunOnOverThePiecesOfACutFlight()
        {
            // The optimizer copies the start ship into both pieces and moves the end ship to the last one.
            Recording a = Entry("a", 0, 50), b = Entry("b", 50, 50);
            a.TreeId = b.TreeId = "t";
            a.ChainId = b.ChainId = "c";
            a.ChainIndex = 0;
            b.ChainIndex = 1;
            a.GhostVisualSnapshot = Ship(PartNode(1));
            b.GhostVisualSnapshot = Ship(PartNode(1));
            b.VesselSnapshot = Ship(PartNode(1, scorch: 1e7f));
            // Another flight from the same rewind point does not belong to this one.
            Recording other = Entry("other", 20, 60);
            other.TreeId = "t";
            other.ChainId = "c";
            other.ChainIndex = 1;
            var tree = new RecordingTree { Id = "t" };
            foreach (Recording r in new[] { other, a, b }) tree.Recordings[r.RecordingId] = r;

            foreach (Recording piece in new[] { a, b })
            {
                GhostMarkPlan plan = GhostMarkSource.Build(piece, tree, new FlatWorld());
                Assert.InRange(DoseAt(plan, 1, GhostMarkKind.Scorch, 50), 4.9e6f, 5.1e6f);
                Assert.Equal(1e7f, DoseAt(plan, 1, GhostMarkKind.Scorch, 100));
            }
        }

        [Fact]
        public void AShipSavedOnlyAtTheEndStartsClean()
        {
            Recording rec = Entry("a");
            rec.GhostVisualSnapshot = Ship(PartNode(1, scorch: 1e7f));
            rec.VesselSnapshot = Ship(PartNode(1, scorch: 1e7f));
            GhostMarkPlan plan = GhostMarkSource.Build(rec, null, new FlatWorld());
            Assert.True(plan.StartedClean);
            Assert.Equal(0f, DoseAt(plan, 1, GhostMarkKind.Scorch, 0));
            Assert.Equal(1e7f, DoseAt(plan, 1, GhostMarkKind.Scorch, 100));

            // A piece that came off keeps the marks it came off with, and takes on more on its way down.
            rec.ParentBranchPointId = "bp";
            plan = GhostMarkSource.Build(rec, null, new FlatWorld());
            Assert.False(plan.StartedClean);
            Assert.Equal(1e7f, DoseAt(plan, 1, GhostMarkKind.Scorch, 0));
            Assert.True(DoseAt(plan, 1, GhostMarkKind.Scorch, 100) > 1.2e7f);
        }

        [Fact]
        public void AMarkedShipThatOnlyCoastsKeepsItsMarks()
        {
            Recording rec = Flight("a", At(0, 0, 100000), At(50, 100000, 100000));
            rec.GhostVisualSnapshot = Ship(PartNode(1, scorch: 1e7f, soot: 3f, dust: 80f));
            rec.VesselSnapshot = Ship(PartNode(1, scorch: 1e7f, soot: 3f, dust: 80f));
            GhostMarkPlan plan = GhostMarkSource.Build(rec, null, new FlatWorld());
            foreach (GhostMarkKind kind in new[] { GhostMarkKind.Scorch, GhostMarkKind.Soot, GhostMarkKind.Dust })
                Assert.Equal(DoseAt(plan, 1, kind, 50), DoseAt(plan, 1, kind, 0));
        }

        [Fact]
        public void ARowWithoutAnySamplesShowsItsSavedMarks()
        {
            var rec = new Recording { RecordingId = "a", VesselName = "a", ExplicitStartUT = 0, ExplicitEndUT = 100 };
            rec.GhostVisualSnapshot = Ship(PartNode(1, scorch: 1e7f, dust: 80f));
            rec.VesselSnapshot = rec.GhostVisualSnapshot.CreateCopy();
            GhostMarkPlan plan = GhostMarkSource.Build(rec, null, new FlatWorld());
            Assert.Equal(1e7f, DoseAt(plan, 1, GhostMarkKind.Scorch, 0));
            Assert.Equal(80f, DoseAt(plan, 1, GhostMarkKind.Dust, 100));
        }

        [Fact]
        public void WipedMarksStayUntilTheNextSavedShip()
        {
            Recording rec = Entry("a");
            rec.GhostVisualSnapshot = Ship(PartNode(1, dust: 90f));
            rec.VesselSnapshot = Ship(PartNode(1, dust: 10f));
            GhostMarkPlan plan = GhostMarkSource.Build(rec, null, new FlatWorld());
            Assert.Equal(90f, DoseAt(plan, 1, GhostMarkKind.Dust, 99));
            Assert.Equal(10f, DoseAt(plan, 1, GhostMarkKind.Dust, 100));
        }

        [Fact]
        public void SootGrowsWhileThePartsOwnEngineBurns()
        {
            Recording rec = Flight("a", At(0, 0, 100000), At(50, 1000, 100000), At(100, 2000, 100000));
            rec.PartEvents = new List<PartEvent>
            {
                Engine(0, 1, 1f), Engine(60, 2, 0.5f),
                new PartEvent { ut = 20, partPersistentId = 1, eventType = PartEventType.EngineShutdown },
            }.OrderBy(e => e.ut).ToList();
            rec.GhostVisualSnapshot = Ship(PartNode(1), PartNode(2), PartNode(3));
            rec.VesselSnapshot = Ship(PartNode(1, soot: 4f), PartNode(2, soot: 4f), PartNode(3, soot: 4f));
            GhostMarkPlan plan = GhostMarkSource.Build(rec, null, new FlatWorld());

            Near(2f, DoseAt(plan, 1, GhostMarkKind.Soot, 10), 3);
            Near(4f, DoseAt(plan, 1, GhostMarkKind.Soot, 20), 3);
            Near(0f, DoseAt(plan, 2, GhostMarkKind.Soot, 60), 3);
            Near(2f, DoseAt(plan, 2, GhostMarkKind.Soot, 80), 3);
            // 20 s at full and 40 s at half throttle: a part without an engine goes by all of them.
            Near(2f, DoseAt(plan, 3, GhostMarkKind.Soot, 40), 3);
            Near(3f, DoseAt(plan, 3, GhostMarkKind.Soot, 80), 3);
        }

        [Fact]
        public void AnEngineStopsCountingWhenItsStageIsDropped()
        {
            Recording rec = Flight("a", At(0, 0, 100000), At(100, 2000, 100000));
            rec.PartEvents = new List<PartEvent>
            {
                Engine(0, 3, 1f), new PartEvent { ut = 30, partPersistentId = 2, eventType = PartEventType.Decoupled },
            };
            // 1 <- 2 (decoupler) <- 3 (engine)
            rec.GhostVisualSnapshot = Ship(PartNode(1), PartNode(2, parent: 0), PartNode(3, parent: 1));
            GhostMarkPlan plan = GhostMarkSource.Build(rec, null, new FlatWorld());
            Assert.Equal(30.0, plan.path.allEngines.Total, 6);
            Assert.Equal(15.0, plan.path.Soot(3).At(15), 6);
        }

        [Fact]
        public void LowAndFastWithAnEngineOnAllThreeMarksGrow()
        {
            // The flight the in-game cost cell plays.
            Recording rec = Flight("a", Enumerable.Range(0, 151).Select(i => At(i, 2000.0 * Math.Max(0, i - 50), 40)).ToArray());
            rec.PartEvents = new List<PartEvent> { Engine(50, 1, 1f) };
            rec.GhostVisualSnapshot = Ship(PartNode(1), PartNode(2));
            rec.VesselSnapshot = Ship(PartNode(1, 2e7f, 4f, 150f), PartNode(2, 2e7f, 4f, 150f));
            GhostMarkPlan plan = GhostMarkSource.Build(rec, null, new FlatWorld());
            foreach (GhostMarkKind kind in new[] { GhostMarkKind.Scorch, GhostMarkKind.Soot, GhostMarkKind.Dust })
                foreach (uint pid in new uint[] { 1, 2 })
                {
                    float full = DoseAt(plan, pid, kind, 150);
                    Assert.Equal(0f, DoseAt(plan, pid, kind, 45));
                    Near(0.1, DoseAt(plan, pid, kind, 60) / full, 2);
                    Near(0.4, DoseAt(plan, pid, kind, 90) / full, 2);
                }
        }

        [Theory]
        [InlineData("Prelaunch", false)]
        [InlineData("Landed", true)]
        public void DustIsRaisedNearTheGroundButNotOnThePad(string situation, bool atTheStart)
        {
            // Up from the ground, over the top and down again, engines on all the way.
            var points = new List<TrajectoryPoint>();
            for (int i = 0; i <= 100; i++) points.Add(At(i, 0, i <= 50 ? i * 10 : (100 - i) * 10));
            Recording rec = Flight("a", points.ToArray());
            rec.StartSituation = situation;
            rec.PartEvents = new List<PartEvent> { Engine(0, 1, 1f) };
            rec.GhostVisualSnapshot = Ship(PartNode(1));
            rec.VesselSnapshot = Ship(PartNode(1, dust: 100f));
            var world = new FlatWorld();
            GhostMarkPlan plan = GhostMarkSource.Build(rec, null, world);

            Assert.Equal(atTheStart, DoseAt(plan, 1, GhostMarkKind.Dust, 15) > 1f);
            float up = DoseAt(plan, 1, GhostMarkKind.Dust, 50);
            Near(up, DoseAt(plan, 1, GhostMarkKind.Dust, 89), 3);
            Assert.True(DoseAt(plan, 1, GhostMarkKind.Dust, 97) > up + 10f);
            Assert.Equal(100f, DoseAt(plan, 1, GhostMarkKind.Dust, 100));
            // The ground is not asked for at every sample far above it.
            Assert.InRange(world.groundReads, 1, 60);
        }

        [Fact]
        public void ARelativeSectionIsReadByItsBodyFixedSamples()
        {
            Recording rec = Entry("a");
            List<TrajectoryPoint> flown = rec.Points;
            rec.TrackSections = new List<TrackSection>
            {
                new TrackSection
                {
                    referenceFrame = ReferenceFrame.Relative, startUT = 0, endUT = 100, bodyFixedFrames = flown,
                    // Metres from the anchor: read as a place they would be 100 km/s.
                    frames = new List<TrajectoryPoint> { At(0, 0, 0), At(1, 100000, 0) },
                },
            };
            rec.GhostVisualSnapshot = Ship(PartNode(1));
            double relative = GhostMarkSource.Build(rec, null, new FlatWorld()).path.scorch.Total;
            Recording plain = Entry("b");
            plain.GhostVisualSnapshot = Ship(PartNode(1));
            Assert.Equal(GhostMarkSource.Build(plain, null, new FlatWorld()).path.scorch.Total, relative, 3);
        }

        [Fact]
        public void AFlightWithoutTheModHasNoPlan()
        {
            Recording rec = Entry("a");
            var part = new ConfigNode("PART");
            part.AddValue("persistentId", "1");
            rec.GhostVisualSnapshot = Ship(part);
            Assert.Null(GhostMarkSource.Build(rec, null, new FlatWorld()));
            rec.GhostVisualSnapshot = null;
            Assert.Null(GhostMarkSource.Build(rec, null, new FlatWorld()));
        }

        [Fact]
        public void APartThePlayerKeptCleanStaysClean()
        {
            Recording rec = Entry("a");
            rec.GhostVisualSnapshot = Ship(PartNode(1, affectedBy: "None"), PartNode(2, affectedBy: "Dust"), PartNode(3, affectedBy: "Burn"));
            rec.VesselSnapshot = Ship(PartNode(1, 1e7f, 4f, 90f, affectedBy: "None"), PartNode(2, 1e7f, 4f, 90f, affectedBy: "Dust"),
                PartNode(3, 1e7f, 4f, 90f, affectedBy: "Burn"));
            GhostMarkPlan plan = GhostMarkSource.Build(rec, null, new FlatWorld());
            Assert.Equal(new[] { false, false, false }, Drawn(plan, 1));
            Assert.Equal(new[] { false, false, true }, Drawn(plan, 2));
            Assert.Equal(new[] { true, true, false }, Drawn(plan, 3));
            Assert.False(plan.TryGet(1, GhostMarkKind.Scorch, 50, out _, out _));
        }

        private static bool[] Drawn(GhostMarkPlan plan, uint pid)
            => new[] { GhostMarkKind.Scorch, GhostMarkKind.Soot, GhostMarkKind.Dust }.Select(k => plan.EverDrawn(pid, k)).ToArray();

        [Fact]
        public void TemperaturesAreEvenedOutAlongTheShip()
        {
            Dictionary<uint, GhostMarkPart> ship = GhostMarkPart.ReadAll(Ship(
                PartNode(1, peak: 300), PartNode(2, peak: 900, parent: 0), PartNode(3, peak: 600, parent: 1)));
            Near(0.4f * 300 + 0.6f * 600, ship[1].totals.peakSkinTemp, 2);
            Near(0.4f * 900 + 0.6f * 600, ship[2].totals.peakSkinTemp, 2);
            Near(0.4f * 600 + 0.6f * 750, ship[3].totals.peakSkinTemp, 2);
        }

        [Fact]
        public void TheModIsHandedItsOwnParametersOnly()
        {
            GhostMarkPart part = GhostMarkPart.Read(PartNode(1, scorch: 2e7f, peak: 525));
            part.windowRange = 4f;
            part.tileSeed = 3248f;
            part.scorchBox.state = GhostMarkBox.Stowed;
            foreach (GhostMarkKind kind in new[] { GhostMarkKind.Scorch, GhostMarkKind.Soot, GhostMarkKind.Dust })
            {
                var given = new Dictionary<string, object>();
                GhostMarkLook.Fill(kind, part, GhostMarkLook.Show(kind, part.totals), (name, value) => given[name] = value);
                Assert.Empty(given.Keys.Except(GhostMarkLook.Fields));
                // The part's style goes to scorch and soot alike, never to dust.
                Assert.Equal(kind != GhostMarkKind.Dust, given.ContainsKey("TileSeed") && (float)given["TileSeed"] == 3248f);
                if (kind != GhostMarkKind.Scorch) continue;
                Near(1f - (float)Math.Exp(-1), (float)given["BurnMag"], 4);
                Near(0.5f, (float)given["PeakTemp"], 3);
                Near(1.3f, (float)given["Wrap"], 3);
                Near(0.25f, ((Color)given["DepositColor"]).r, 3);
                Near(1f, ((Matrix4x4)given["PartToPattern"]).m13, 3);
                Assert.True((bool)given["UsePatternWindow"] && (bool)given["UseEnvelope"] && (bool)given["FreezePose"]);
            }
        }

        [Theory]
        [InlineData("({0}, {1}, {2})", "({0}, {1}, {2}, {3})")] // How the game saves a part module's field.
        [InlineData("{0},{1},{2}", "{0},{1},{2},{3}")]
        public void EveryVectorOfAModuleIsReadHoweverItIsWritten(string vector, string rotation)
        {
            string At(string x, string y, string z) => string.Format(vector, x, y, z);
            ConfigNode node = PartNode(1, scorch: 5f, soot: 2f, dust: 3f);
            ConfigNode[] modules = node.GetNodes("MODULE");
            ConfigNode scorch = modules[0], dust = modules[1], soot = modules[2];
            scorch.SetValue("dirAccum", At("0", "-0.600000024", "-2.5E-05"));
            scorch.AddValue("patternFrameSet", "True");
            scorch.AddValue("patternFramePos", At("0.5", "1", "-2"));
            scorch.AddValue("patternFrameRot", string.Format(rotation, "0.707106829", "0", "0", "-0.707106829"));
            scorch.AddValue("hullTip", At("1", "2", "3"));
            scorch.AddValue("hullAxis", At("0", "0", "1"));
            scorch.AddValue("envMin", At("-1", "-2", "-3"));
            scorch.AddValue("envMax", At("4", "5", "6"));
            soot.AddValue("dirAccum", At("1", "0", "0"));
            soot.AddValue("flowAccum", At("0", "2", "0"));
            soot.AddValue("posAccum", At("0", "0", "3"));
            dust.AddValue("dirAccum", At("0", "4", "0"));
            dust.AddValue("colorAccum", At("0.5", "0.25", "0.125"));

            GhostMarkPart part = GhostMarkPart.Read(node);
            Assert.Equal(new Vector3(0f, -0.600000024f, -2.5E-05f), part.totals.scorchDir);
            Assert.Equal(new Vector3(0.5f, 1f, -2f), part.framePos);
            Near(0.7071068, part.frameRot.x, 5);
            Near(-0.7071068, part.frameRot.w, 5);
            Assert.Equal(new Vector3(1f, 2f, 3f), part.hullTip);
            Assert.Equal(new Vector3(0f, 0f, 1f), part.hullAxis);
            Assert.Equal(new Vector3(-1f, -2f, -3f), part.scorchBox.min);
            Assert.Equal(new Vector3(4f, 5f, 6f), part.scorchBox.max);
            Assert.Equal(new Vector3(1f, 0f, 0f), part.totals.sootDir);
            Assert.Equal(new Vector3(0f, 2f, 0f), part.totals.sootFlow);
            Assert.Equal(new Vector3(0f, 0f, 3f), part.totals.sootPos);
            Assert.Equal(new Vector3(0f, 4f, 0f), part.totals.dustDir);
            Assert.Equal(new Vector3(0.5f, 0.25f, 0.125f), part.totals.dustColor);
        }

        [Fact]
        public void BrokenNumbersReadAsNothing()
        {
            ConfigNode node = PartNode(1, scorch: 5f);
            node.GetNodes("MODULE")[0].SetValue("dose", "NaN");
            node.GetNodes("MODULE")[0].SetValue("dirAccum", "(1, Infinity, 0)");
            node.SetValue("rotation", "0,0,0,0");
            GhostMarkPart part = GhostMarkPart.Read(node);
            Assert.Equal(0f, part.totals.scorchDose);
            Assert.Equal(Vector3.zero, part.totals.scorchDir);
            Assert.Equal(1f, part.rotation.w);
        }

        [Theory]
        [InlineData("KSP/Bumped Specular", "Opaque", 2000, false, true)]
        [InlineData("KSP/Alpha/Cutoff", "TransparentCutout", 2450, false, true)]
        [InlineData("KSP/Alpha/Translucent", "Transparent", 3000, false, false)]
        [InlineData("KSP/Alpha/Translucent", "Transparent", 3000, true, true)]
        [InlineData("KSP/Particles/Additive", "Transparent", 2000, true, false)]
        [InlineData("DepthMask", "Opaque", 1999, false, false)]
        [InlineData("ShineFix/InteriorClip", "Opaque", 2000, false, false)]
        [InlineData("ShineFix/Glass", "Opaque", 2000, false, true)]
        public void OnlySolidSurfacesAreMarked(string shader, string renderType, int queue, bool isFlag, bool marked)
            => Assert.Equal(marked, GhostMarkHull.IsSurface(shader, renderType, queue, isFlag));

        [Fact]
        public void AMarkIsSetAnewOnlyWhenItLooksDifferent()
        {
            var drawn = new GhostMarkShown { cover = 0.5f, heat = 0.2f, from = Vector3.down, steady = 0.9f };
            GhostMarkShown now = drawn;
            now.cover += 0.004f;
            Assert.False(now.HasGrown(drawn) || now.HasAnotherShape(drawn));
            now.cover += 0.02f;
            Assert.True(now.HasGrown(drawn));
            Assert.False(now.HasAnotherShape(drawn));
            now.from = new Vector3(0.1f, -0.995f, 0f);
            Assert.True(now.HasAnotherShape(drawn));
        }

        [Fact]
        public void AMissingMemberOfTheModIsNamed()
            => Assert.Equal(LosketBinding.RigTypeName, LosketBinding.Resolve(typeof(string).Assembly));
    }
}
