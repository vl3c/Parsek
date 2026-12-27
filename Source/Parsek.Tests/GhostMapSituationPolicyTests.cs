using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ghost map vessel is a real Owned Vessel: stock Vessel.updateSituation would announce
    /// its situation changes through onVesselSituationChange, which the stock orbit / suborbit /
    /// flight / reach-space / landing nodes and the EnterOrbit contract goal read for any Owned
    /// vessel. The policy owns a ghost's situation (orbit-only, never a surface one) and writes
    /// it to situation and lastSituation together so nothing is announced.
    /// </summary>
    [Collection("Sequential")]
    public class GhostMapSituationPolicyTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        // Kerbin-like body: atmosphere 70 km, SOI ~84,159 km.
        private const double Soi = 84159286.0;
        private const double AtmDepth = 70000.0;

        public GhostMapSituationPolicyTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostMapPresence.ResetForTesting();
        }

        public void Dispose()
        {
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        [Theory]
        // insideAtm, ecc, apR, soi, peA, hasAtm, atmDepth, expected
        [InlineData(true, 0.0, 700000.0, Soi, 80000.0, true, AtmDepth, Vessel.Situations.FLYING)]
        [InlineData(true, 1.5, -1.0, Soi, -500000.0, true, AtmDepth, Vessel.Situations.FLYING)]
        [InlineData(false, 0.01, 700000.0, Soi, 80000.0, true, AtmDepth, Vessel.Situations.ORBITING)]
        [InlineData(false, 0.2, 900000.0, Soi, 30000.0, true, AtmDepth, Vessel.Situations.SUB_ORBITAL)]
        [InlineData(false, 0.9, 900000.0, Soi, -400000.0, true, AtmDepth, Vessel.Situations.SUB_ORBITAL)]
        [InlineData(false, 0.0, 700000.0, Soi, AtmDepth, true, AtmDepth, Vessel.Situations.ORBITING)]
        [InlineData(false, 0.1, 300000.0, 2429559.0, 5000.0, false, 0.0, Vessel.Situations.ORBITING)]
        [InlineData(false, 0.3, 300000.0, 2429559.0, -1000.0, false, 0.0, Vessel.Situations.SUB_ORBITAL)]
        [InlineData(false, 1.0, 700000.0, Soi, 80000.0, true, AtmDepth, Vessel.Situations.ESCAPING)]
        [InlineData(false, 1.7, -2000000.0, Soi, 80000.0, true, AtmDepth, Vessel.Situations.ESCAPING)]
        [InlineData(false, 0.95, 90000000.0, Soi, 80000.0, true, AtmDepth, Vessel.Situations.ESCAPING)]
        [InlineData(false, double.NaN, 700000.0, Soi, 80000.0, true, AtmDepth, Vessel.Situations.ESCAPING)]
        [InlineData(false, 0.1, double.NaN, Soi, 80000.0, true, AtmDepth, Vessel.Situations.ESCAPING)]
        [InlineData(false, 0.1, 700000.0, double.PositiveInfinity, 80000.0, true, AtmDepth, Vessel.Situations.ORBITING)]
        public void Resolve_TruthTable(bool insideAtm, double ecc, double apR, double soi,
            double peA, bool hasAtm, double atmDepth, Vessel.Situations expected)
        {
            Vessel.Situations s = GhostMapSituationPolicy.Resolve(insideAtm, ecc, apR, soi, peA, hasAtm, atmDepth);
            Assert.Equal(expected, s);
            Assert.False(GhostMapSituationPolicy.IsSurfaceSituation(s));
        }

        [Theory]
        // sma, ecc, expected (Jool: radius 6,000 km, air 200 km, SOI 2,455,985 km)
        [InlineData(-50000000.0, 1.10, Vessel.Situations.ESCAPING)]   // out past Pol, low point under the clouds
        [InlineData(5000000.0, 0.9, Vessel.Situations.SUB_ORBITAL)]
        [InlineData(8000000.0, 0.1, Vessel.Situations.ORBITING)]
        [InlineData(1500000000.0, 0.99, Vessel.Situations.ESCAPING)]
        public void ResolveOnConic_ReadsTheTwoShapeElements(double sma, double ecc, Vessel.Situations expected)
        {
            Assert.Equal(expected, GhostMapSituationPolicy.ResolveOnConic(
                false, sma, ecc, 2455985200.0, 6000000.0, true, 200000.0));
            Assert.Equal(Vessel.Situations.FLYING, GhostMapSituationPolicy.ResolveOnConic(
                true, sma, ecc, 2455985200.0, 6000000.0, true, 200000.0));
        }

        [Fact]
        public void Resolve_NeverAnswersASurfaceSituation_OverAGrid()
        {
            bool[] bools = { false, true };
            double[] eccs = { 0.0, 0.5, 0.9948, 1.0, 3.0, double.NaN };
            double[] radii = { -1e7, 0.0, 6e5, 1e8, double.NaN, double.PositiveInfinity };
            double[] alts = { -1e6, -1.0, 0.0, 69999.0, 70000.0, 1e9, double.NaN };
            int checkedCount = 0;
            foreach (bool inside in bools)
                foreach (double ecc in eccs)
                    foreach (double apR in radii)
                        foreach (double peA in alts)
                            foreach (bool hasAtm in bools)
                            {
                                var s = GhostMapSituationPolicy.Resolve(inside, ecc, apR, Soi, peA, hasAtm, AtmDepth);
                                Assert.False(GhostMapSituationPolicy.IsSurfaceSituation(s), s.ToString());
                                checkedCount++;
                            }
            Assert.Equal(2 * 6 * 6 * 7 * 2, checkedCount);
        }

        [Theory]
        [InlineData(Vessel.Situations.LANDED, true)]
        [InlineData(Vessel.Situations.SPLASHED, true)]
        [InlineData(Vessel.Situations.PRELAUNCH, true)]
        [InlineData(Vessel.Situations.FLYING, false)]
        [InlineData(Vessel.Situations.SUB_ORBITAL, false)]
        [InlineData(Vessel.Situations.ORBITING, false)]
        [InlineData(Vessel.Situations.ESCAPING, false)]
        [InlineData(Vessel.Situations.DOCKED, false)]
        public void IsSurfaceSituation_Table(Vessel.Situations s, bool expected)
        {
            Assert.Equal(expected, GhostMapSituationPolicy.IsSurfaceSituation(s));
        }

        [Fact]
        public void ShouldOwnSituation_GhostPidRoutesToPolicy_OtherPidDoesNot()
        {
            GhostMapPresence.RegisterGhostMapVesselPidForTesting(424242u);
            Assert.True(GhostMapSituationPatch.ShouldOwnSituation(424242u));
            Assert.False(GhostMapSituationPatch.ShouldOwnSituation(424243u));
            Assert.False(GhostMapSituationPatch.ShouldOwnSituation(0u));
        }

        [Fact]
        public void TryOwnSituation_NullVessel_RunsStock()
        {
            var last = Vessel.Situations.LANDED;
            Assert.False(GhostMapSituationPolicy.TryOwnSituation(null, true, ref last, "test"));
            Assert.Equal(Vessel.Situations.LANDED, last);
        }

        [Fact]
        public void Apply_WritesSituationAndLastSituationTogether_FromBirthDefault()
        {
            // ProtoVessel.Load leaves lastSituation at the enum default (0, no member).
            var situation = Vessel.Situations.ORBITING;
            var last = (Vessel.Situations)0;
            var written = GhostMapSituationPolicy.Apply(7001u, "Ghost: Probe",
                situation, Vessel.Situations.ORBITING, false, false, "", "create test",
                ref situation, ref last);

            Assert.Equal(Vessel.Situations.ORBITING, written);
            Assert.Equal(Vessel.Situations.ORBITING, situation);
            Assert.Equal(situation, last);
            Assert.Contains(logLines, l => l.Contains("[GhostMapSituation]")
                && l.Contains("Ghost map vessel situation owned: pid=7001")
                && l.Contains("situation=ORBITING")
                && l.Contains("site=create test"));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));
        }

        [Fact]
        public void Apply_SituationChange_AlsoMovesLastSituation_AndLogsOncePerState()
        {
            var situation = Vessel.Situations.SUB_ORBITAL;
            var last = Vessel.Situations.SUB_ORBITAL;
            GhostMapSituationPolicy.Apply(7002u, "Ghost: Station", situation,
                Vessel.Situations.ORBITING, false, false, "", "updateSituation",
                ref situation, ref last);
            Assert.Equal(Vessel.Situations.ORBITING, situation);
            Assert.Equal(Vessel.Situations.ORBITING, last);

            int before = CountOwned(7002u);
            for (int i = 0; i < 50; i++)
                GhostMapSituationPolicy.Apply(7002u, "Ghost: Station", situation,
                    Vessel.Situations.ORBITING, false, false, "", "updateSituation",
                    ref situation, ref last);
            Assert.Equal(before, CountOwned(7002u));
            Assert.Equal(1, before);
        }

        [Fact]
        public void Apply_SurfaceResolvedValue_IsNeverWritten()
        {
            var situation = Vessel.Situations.ORBITING;
            var last = Vessel.Situations.ORBITING;
            GhostMapSituationPolicy.Apply(7003u, "Ghost: X", situation,
                Vessel.Situations.LANDED, false, false, "", "test",
                ref situation, ref last);
            Assert.False(GhostMapSituationPolicy.IsSurfaceSituation(situation));
            Assert.Equal(situation, last);
        }

        [Theory]
        [InlineData(true, false, "", Vessel.Situations.ORBITING)]
        [InlineData(false, true, "", Vessel.Situations.ORBITING)]
        [InlineData(false, false, "KSC_LaunchPad_Platform", Vessel.Situations.ORBITING)]
        [InlineData(false, false, "", Vessel.Situations.LANDED)]
        [InlineData(false, false, "", Vessel.Situations.PRELAUNCH)]
        public void Apply_SurfaceStateSeen_WarnsRateLimited(bool landed, bool splashed,
            string landedAt, Vessel.Situations previous)
        {
            var situation = previous;
            var last = previous;
            for (int i = 0; i < 5; i++)
                GhostMapSituationPolicy.Apply(7004u, "Ghost: Lander", situation,
                    Vessel.Situations.SUB_ORBITAL, landed, splashed, landedAt, "updateSituation",
                    ref situation, ref last);
            int warns = 0;
            foreach (var l in logLines)
                if (l.Contains("[WARN]") && l.Contains("[GhostMapSituation]")
                    && l.Contains("Ghost map vessel seen with a surface state: pid=7004"))
                    warns++;
            Assert.Equal(1, warns);
            Assert.Equal(Vessel.Situations.SUB_ORBITAL, situation);
            Assert.Equal(Vessel.Situations.SUB_ORBITAL, last);
        }

        [Fact]
        public void StockMembersThePatchNames_Exist()
        {
            Assert.NotNull(AccessTools.DeclaredMethod(typeof(Vessel), "updateSituation", Type.EmptyTypes));
            FieldInfo f = AccessTools.DeclaredField(typeof(Vessel), "lastSituation");
            Assert.NotNull(f);
            Assert.Equal(typeof(Vessel.Situations), f.FieldType);

            var attr = (HarmonyPatch)Attribute.GetCustomAttribute(typeof(GhostMapSituationPatch), typeof(HarmonyPatch));
            Assert.NotNull(attr);
            Assert.Equal(typeof(Vessel), attr.info.declaringType);
            Assert.Equal("updateSituation", attr.info.methodName);
        }

        private int CountOwned(uint pid)
        {
            int n = 0;
            foreach (var l in logLines)
                if (l.Contains("Ghost map vessel situation owned: pid=" + pid))
                    n++;
            return n;
        }
    }
}
