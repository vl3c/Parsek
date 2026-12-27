using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The ending word of a flight that leaves its last body (todo FLYBY-ENDS-SUBORBITAL): the
    /// stored ending stays SubOrbital, and every screen reads the path ahead of it. The flight
    /// is the owner's: a probe past Eeloo that leaves the Sun, its recording stopped after the
    /// low point and inside Eeloo's sphere.
    /// </summary>
    [Collection("Sequential")]
    public class EscapingEndingTests : IDisposable
    {
        private const double EelooSma = -20000, EelooRadius = 210000, EelooMu = 7.4410815e10;
        private const double EelooPe = 10475;
        private const double EelooEcc = 1 + (EelooRadius + EelooPe) / -EelooSma;
        private const double SunSma = -323782395662.5, SunEcc = 1.04798;
        // Mean anomaly a second at the Eeloo pass.
        private static readonly double EelooRate = Math.Sqrt(EelooMu / -(EelooSma * EelooSma * EelooSma));

        public EscapingEndingTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionStructureBuilder.SuppressLogging = true;
            MissionCompositionBuilder.SuppressLogging = true;
            MissionStructureListBuilder.SuppressLogging = true;
            DockEventGraph.SuppressLogging = true;
        }

        public void Dispose()
        {
            EscapingEnding.ReadBodiesFrom(null);
            ParsekLog.ResetTestOverrides();
            MissionStructureBuilder.SuppressLogging = false;
            MissionCompositionBuilder.SuppressLogging = false;
            MissionStructureListBuilder.SuppressLogging = false;
            DockEventGraph.SuppressLogging = false;
        }

        private static OrbitSegment Conic(string body, double sma, double ecc, double mna = 0, double epoch = 1000)
            => new OrbitSegment
            {
                bodyName = body, semiMajorAxis = sma, eccentricity = ecc, meanAnomalyAtEpoch = mna, epoch = epoch,
                startUT = epoch, endUT = epoch,
            };

        private static bool Escapes(OrbitSegment orbit, double endUT = 1000, TerminalState state = TerminalState.SubOrbital)
            => EscapingEnding.Is(state, orbit, endUT, RecordingOptimizer.StockBodyFacts(orbit.bodyName));

        // ------------------------------------------------------------------ the rule

        // catches: the owner's flight, which leaves the Sun, read as suborbital.
        [Fact]
        public void OpenConicClearOfTheBody_Escapes_InboundToo()
        {
            Assert.True(Escapes(Conic("Sun", SunSma, SunEcc, mna: 0.5)));
            Assert.True(Escapes(Conic("Sun", SunSma, SunEcc, mna: -0.5)));
        }

        // catches: a probe on its way into the ground of a moon on an open path called escaping;
        // the same path once past its low point (a launch straight out) does leave.
        [Fact]
        public void OpenConicThroughTheGround_EscapesOnlyOnTheWayOut()
        {
            OrbitSegment through = Conic("Mun", -100000, 1.5, mna: -1);
            Assert.False(Escapes(through));
            double rate = Math.Sqrt(RecordingOptimizer.StockBodyFacts("Mun").GravParameter / 1e15);
            Assert.False(Escapes(through, 1000 + 0.9 / rate));
            Assert.True(Escapes(through, 1000 + 1.1 / rate));
        }

        // catches: an open path that comes back into the air of its body called escaping.
        [Fact]
        public void OpenConicIntoTheAir_Inbound_DoesNotEscape()
        {
            // Pe 640 km from the middle of Kerbin: 40 km up, inside the 70 km of air.
            Assert.False(Escapes(Conic("Kerbin", -1280000, 1.5, mna: -1)));
            Assert.True(Escapes(Conic("Kerbin", -1280000, 1.5, mna: 1)));
        }

        // A closed orbit leaves when it reaches past the sphere of influence (Mun: 2,429 km).
        [Theory]
        [InlineData(2000000, 0.5, 0, true)]      // Ap 3,000 km, Pe clear
        [InlineData(2000000, 0.5, 4, true)]      // falling, but Pe clear: round once more and out
        [InlineData(1500000, 0.5, 0.5, false)]   // Ap 2,250 km: a plain orbit
        [InlineData(1300000, 0.95, 0.5, true)]   // Pe under the ground, climbing out
        [InlineData(1300000, 0.95, 4, false)]    // Pe under the ground, falling
        [InlineData(1300000, 0.95, 6.8, true)]   // the same climb one turn later
        public void ClosedConic_EscapesPastTheSphereOfInfluence(double sma, double ecc, double mna, bool expected)
            => Assert.Equal(expected, Escapes(Conic("Mun", sma, ecc, mna)));

        // catches: a hop on Kerbin, or any ending but SubOrbital, renamed.
        [Fact]
        public void EverythingElse_KeepsItsWord()
        {
            Assert.False(Escapes(Conic("Kerbin", 450000, 0.5, mna: 1)));
            Assert.False(Escapes(Conic("Sun", 40000000000, 0.6)));
            foreach (TerminalState t in Enum.GetValues(typeof(TerminalState)))
            {
                if (t == TerminalState.SubOrbital) continue;
                Assert.False(Escapes(Conic("Sun", SunSma, SunEcc), state: t), t.ToString());
                Assert.Equal(MissionCompositionBuilder.TerminalName(t), MissionCompositionBuilder.TerminalName(t, true));
            }
            Assert.False(EscapingEnding.Is(null));
            Assert.False(EscapingEnding.Is(new Recording { TerminalStateValue = TerminalState.SubOrbital }));
        }

        [Fact]
        public void UnknownBody_OnlyAnOpenConicEscapes()
        {
            var none = default(RecordingOptimizer.BodyFacts);
            Assert.True(EscapingEnding.Is(TerminalState.SubOrbital, Conic("Nowhere", -1000, 1.5), 1000, none));
            Assert.False(EscapingEnding.Is(TerminalState.SubOrbital, Conic("Nowhere", 1000, 0.5), 1000, none));
        }

        // catches: a planet pack's or a rescaled system's bodies judged by the stock sizes.
        [Fact]
        public void GameBodies_AreReadWhenThereAreAny()
        {
            // Inbound, Pe 50 km over the stock Mun; a Mun of 300 km is hit.
            Recording rec = new ProfilePiece("p").Sec(SegmentEnvironment.ExoBallistic, 0, 100, "Mun")
                .Ends(TerminalState.SubOrbital, "Mun", -100000, 3.5, 100).Build();
            rec.TerminalOrbitMeanAnomalyAtEpoch = -1;
            Assert.True(EscapingEnding.Is(rec));
            EscapingEnding.ReadBodiesFrom(name =>
            {
                RecordingOptimizer.BodyFacts f = RecordingOptimizer.StockBodyFacts(name);
                f.Radius = 300000;
                return f;
            });
            Assert.False(EscapingEnding.Is(rec));
            Assert.Contains("EscapingEnding.ReadBodiesFrom(RecordingOptimizer.ResolveBodyFacts);",
                SourceScanText.ReadCode(System.IO.Path.GetFullPath(System.IO.Path.Combine(
                    AppContext.BaseDirectory, "..", "..", "..", "..", "Parsek", "Controllers", "ParsekHarmony.cs"))));
        }

        // ------------------------------------------------------------------ the owner's flight

        // Sun coast, Eeloo from 5000 on: low point at 6000, recorded in physics from 6100 to
        // 6200; the rest of the pass (to 9000) and the way out round the Sun are predicted.
        private static Recording PastEeloo(TerminalState end, double sunSma, double sunEcc)
        {
            Recording rec = new ProfilePiece("probe", "Eeloo Probe").StartsOn("Sun")
                .Cp(0, 5000, "Sun", 90000000000, 0.9)
                .Cp(5000, 6100, "Eeloo", EelooSma, EelooEcc, mEp: -1000 * EelooRate)
                .Sec(SegmentEnvironment.ExoBallistic, 6100, 6200, "Eeloo", 60000, 120000)
                .Ends(end, "Sun", sunSma, sunEcc, 9000).Build();
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 6200, endUT = 9000, bodyName = "Eeloo", semiMajorAxis = EelooSma, eccentricity = EelooEcc,
                epoch = 6200, meanAnomalyAtEpoch = 200 * EelooRate, isPredicted = true,
            });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 9000, endUT = 9060, bodyName = "Sun", semiMajorAxis = sunSma, eccentricity = sunEcc,
                epoch = 9000, isPredicted = true,
            });
            rec.ExplicitEndUT = 9060;
            rec.VesselPersistentId = 1;
            rec.VesselSituation = "ESCAPING Eeloo";
            rec.Controllers = new List<ControllerInfo> { new ControllerInfo { type = "ProbeCore" } };
            return rec;
        }

        private static RecordingTree Tree(Recording rec)
        {
            var tree = new RecordingTree { Id = "t", RootRecordingId = rec.RecordingId, TreeName = "Eeloo Fly-By" };
            tree.Recordings[rec.RecordingId] = rec;
            return tree;
        }

        private static MissionProfile Profile(Recording rec)
            => MissionProfileBuilder.BuildProfile(new MissionProfileRequest
            {
                Mission = new Mission("m", "t", "Eeloo Fly-By"),
                Tree = Tree(rec),
                BodyFacts = RecordingOptimizer.StockBodyFacts,
                DateFormatter = ut => "D",
            });

        // catches: the Profile's "Suborbital Sun" on a fly-by, "reached 115,056 km" (the height
        // of the sphere's edge) for how the pass went, and Eeloo missing from the bodies.
        [Fact]
        public void Profile_NamesTheWayOutAndTheLowPoint()
        {
            MissionProfile p = Profile(PastEeloo(TerminalState.SubOrbital, SunSma, SunEcc));
            Assert.Contains(p.Rows, r => r.Element == "End: Escaping Sun");
            Assert.DoesNotContain(p.Rows, r => (r.Element + r.Result + r.Hover).Contains("uborbital"));
            Assert.Contains("ends Escaping Sun.", p.Rows.First(r => r.Kind == MissionProfileRowKind.Line).Hover);
            Assert.Equal("closest 10 km", p.Rows.Single(r => r.Element == "Eeloo flyby").Result);
            Assert.Contains(p.SummaryFacts, f => f.StartsWith("Bodies: ") && f.Contains("Eeloo") && f.Contains("Sun"));
        }

        // catches: the low point taken off a conic a burn replaced before the ship got there, or
        // missed when the ship passed it on rails with no point recorded near it. The pass is on
        // rails until a burn at 6000, 60 to 65 km up.
        [Theory]
        [InlineData(5500, "closest 10 km")]   // passed before the burn
        [InlineData(6010, "closest 11 km")]   // 10 s short of it: where the conic stopped
        [InlineData(6500, "closest 60 km")]   // never reached: the burn's own points
        public void Flyby_LowPointCountsOnlyOnTheStretchFlown(double lowUT, string expected)
        {
            Recording rec = new ProfilePiece("p", "P").StartsOn("Sun")
                .Cp(0, 3000, "Sun", 90000000000, 0.9)
                .Cp(3000, 6000, "Eeloo", EelooSma, EelooEcc, mEp: (3000 - lowUT) * EelooRate)
                .Sec(SegmentEnvironment.ExoPropulsive, 6000, 6100, "Eeloo", 60000, 65000)
                .Cp(6100, 9000, "Eeloo", -30000, 10.5, mEp: 0.5)
                .Cp(9000, 9500, "Sun", 90000000000, 0.5)
                .Ends(TerminalState.Orbiting, "Sun", 90000000000, 0.5, 9500).Build();
            rec.VesselPersistentId = 1;
            rec.Controllers = new List<ControllerInfo> { new ControllerInfo { type = "ProbeCore" } };
            Assert.Equal(expected, Profile(rec).Rows.Single(r => r.Element == "Eeloo flyby").Result);
        }

        // ------------------------------------------------------------------ the other screens

        // catches: one screen left on the old word.
        [Fact]
        public void MissionsTab_LogAndDigest_ReadEscaping()
        {
            Recording rec = PastEeloo(TerminalState.SubOrbital, SunSma, SunEcc);
            RecordingTree tree = Tree(rec);
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            MissionThroughLineView view = MissionThroughLineBuilder.Build(structure);
            List<MissionCompositionNode> roots = MissionCompositionBuilder.Build(structure);
            Assert.Equal("Escaping", roots.Single().EndEvent);
            Assert.Equal("Escaping", MissionPresentation.ComputeSummaryFacts(structure, view, roots).TerminalWord);
            Assert.Equal("Sun" + MissionPresentation.SummarySpanArrow + "Eeloo" + MissionPresentation.SummarySpanArrow + "Sun",
                MissionPresentation.BuildBodyPathText(MissionsWindowUI.CollectMainLineBodySequences(tree, view, "probe")));
            Assert.Equal("End: Escaping", MissionStructureListBuilder.FormatEndLabel(TerminalState.SubOrbital, true));
            rec.EndBiome = "Glaciers";
            Assert.Equal("Sun", MissionStructureListBuilder.TerminalLocation(rec, TerminalState.SubOrbital, true));
        }

        // catches: a fly-by whose path ahead is an orbit round the Sun read as ending at Eeloo.
        [Fact]
        public void BodyPath_EndsWhereTheOrbitAheadIs()
        {
            RecordingTree tree = Tree(PastEeloo(TerminalState.Orbiting, 90000000000, 0.5));
            MissionThroughLineView view = MissionThroughLineBuilder.Build(MissionStructureBuilder.Build(tree));
            Assert.Equal("Sun", MissionsWindowUI.CollectMainLineBodySequences(tree, view, "probe").Last().Single());
        }

        [Fact]
        public void RecordingsTab_ReadsEscaping()
        {
            Recording rec = PastEeloo(TerminalState.SubOrbital, SunSma, SunEcc);
            Assert.Equal("Escaping Sun", RecordingsTableUI.FormatEndPosition(rec));
            Assert.Equal("Escaping", RecordingsTableUI.ResolveRecordingStatusText(rec, 20000, out _, out bool terminal));
            Assert.True(terminal);
            RecordingsTableUI.GetGroupStatus(new HashSet<int> { 0 }, new List<Recording> { rec }, 20000,
                out string folder, out _);
            Assert.Equal("Escaping", folder);

            Recording hop = new ProfilePiece("hop").Sec(SegmentEnvironment.ExoBallistic, 0, 100)
                .Ends(TerminalState.SubOrbital, "Kerbin", 450000, 0.5, 100).Build();
            Assert.Equal("Sub-orbital, Kerbin", RecordingsTableUI.FormatEndPosition(hop));
            Assert.Equal("SubOrbital", RecordingsTableUI.ResolveRecordingStatusText(hop, 20000, out _, out _));
        }

        [Fact]
        public void Timeline_ReadsEscaping()
        {
            Recording rec = PastEeloo(TerminalState.SubOrbital, SunSma, SunEcc);
            Assert.Equal("Ends escaping Sun.", TimelineRowHover.LaunchEnd(rec));
            // The recorded situation names the body the flight was still at.
            Assert.Equal("Spawn: Eeloo Probe (Escaping Sun)", TimelineEntryDisplay.GetVesselSpawnText(
                rec.VesselName, rec.TerminalStateValue, rec.VesselSituation, false, null,
                rec.TerminalOrbitBody, null, null, EscapingEnding.Is(rec)));
        }
    }
}
