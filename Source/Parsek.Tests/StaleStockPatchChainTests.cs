using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo LEFT-SHIP-CRASH-PREDICTED-LATE. Stock's own PatchedConics._CalculatePatch (the real
    /// Assembly-CSharp code) builds an escape prediction and then, after a capture burn, the
    /// final patch in the same Orbit objects, the way PatchedConicSolver.Update reuses its patch
    /// list; Parsek's own patch wrapper reads them.
    /// </summary>
    [Collection("Sequential")]
    public class StaleStockPatchChainTests : IDisposable
    {
        private const double MunMu = 6.5138398e10;
        private const double KerbinMu = 3.5316e12;
        private const double MunSoi = 2429559.1;
        private readonly Planetarium.CelestialFrame savedZup = Planetarium.Zup;
        private readonly Planetarium savedFetch = Planetarium.fetch;
        private readonly CelestialBody mun = BackgroundRecorderCharacterizationSupport.Alive<CelestialBody>();
        private readonly CelestialBody kerbin = BackgroundRecorderCharacterizationSupport.Alive<CelestialBody>();

        public StaleStockPatchChainTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            Planetarium.CelestialFrame.PlanetaryFrame(0.0, 90.0, 0.0, ref Planetarium.Zup);
            Planetarium p = BackgroundRecorderCharacterizationSupport.Alive<Planetarium>();
            p.orbits = new List<OrbitDriver>();
            Planetarium.fetch = p;

            Fill(mun, "Mun", 200000.0, MunMu, MunSoi);
            Fill(kerbin, "Kerbin", 600000.0, KerbinMu, 84159286.0);
            OrbitDriver driver = BackgroundRecorderCharacterizationSupport.Alive<OrbitDriver>();
            driver.orbit = new Orbit(0.0, 0.0, 12000000.0, 0.0, 0.0, 1.7, 0.0, kerbin);
            driver.celestialBody = mun;
            mun.orbitDriver = driver;
            kerbin.orbitingBodies.Add(mun);
            p.orbits.Add(driver);
        }

        public void Dispose()
        {
            Planetarium.Zup = savedZup;
            Planetarium.fetch = savedFetch;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void Fill(CelestialBody b, string name, double radius, double mu, double soi)
        {
            b.bodyName = name;
            b.Radius = radius;
            b.gravParameter = mu;
            b.sphereOfInfluence = soi;
            b.orbitingBodies = new List<CelestialBody>();
        }

        private static Dictionary<string, ExtrapolationBody> Bodies()
        {
            TerrainAltitudeResolver flat = (double la, double lo, out double alt) => { alt = 0.0; return true; };
            return new Dictionary<string, ExtrapolationBody>
            {
                ["Mun"] = new ExtrapolationBody
                {
                    Name = "Mun", GravitationalParameter = MunMu, Radius = 200000.0,
                    SphereOfInfluence = MunSoi, TerrainBelowDatum = true, TerrainAltitude = flat
                },
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin", GravitationalParameter = KerbinMu, Radius = 600000.0,
                    AtmosphereDepth = 70000.0, SphereOfInfluence = 84159286.0, TerrainAltitude = flat
                }
            };
        }

        private sealed class Source : IPatchedConicSnapshotSource
        {
            public string VesselName => "Stale Chain";
            public bool IsAvailable => true;
            public bool HasPatchLimitAccess => true;
            public int PatchLimit { get; set; } = 3;
            public IPatchedConicOrbitPatch RootPatch { get; set; }
            public void Update() { }
        }

        private static IPatchedConicOrbitPatch Wrap(Orbit root)
        {
            Type t = typeof(PatchedConicSnapshot).GetNestedType("VesselPatchedConicOrbitPatch", BindingFlags.NonPublic);
            Assert.NotNull(t);
            return (IPatchedConicOrbitPatch)Activator.CreateInstance(
                t, BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { root }, null);
        }

        /// <summary>One pass of the solver's loop: flags off, then patch by patch while stock says there is more.</summary>
        private static void SolverPass(List<Orbit> patches, double ut)
        {
            foreach (Orbit o in patches) o.activePatch = false;
            var pars = new PatchedConics.SolverParameters();
            int i = 0;
            while (i < patches.Count - 1
                && PatchedConics._CalculatePatch(patches[i], patches[i + 1], i == 0 ? ut : patches[i].StartUT, pars, null))
                i++;
        }

        private const double EscapeUT = 1000.0, CaptureUT = 7000.0, FallUT = 9000.0;

        private List<Orbit> ArriveThenCaptureThenDeorbit()
        {
            var patches = new List<Orbit> { new Orbit(), new Orbit(), new Orbit() };
            // Arrival at the Mun: a hyperbola with periapsis 20 km up, inbound.
            patches[0].SetOrbit(0.0, 1.1, -2200000.0, 0.0, 0.0, -0.4, EscapeUT, mun);
            SolverPass(patches, EscapeUT);
            Assert.Equal(Orbit.PatchTransitionType.ESCAPE, patches[0].patchEndTransition);
            Assert.Same(kerbin, patches[1].referenceBody);
            // Capture burn at periapsis, the last solver pass whose apoapsis is still outside the SOI:
            // the ship would leave the Mun slowly, so the predicted Kerbin orbit is close to the Mun's.
            patches[0].SetOrbit(0.0, (2600.0 - 220.0) / (2600.0 + 220.0), 1410000.0, 0.0, 0.0, 0.0, CaptureUT, mun);
            SolverPass(patches, CaptureUT);
            Assert.Equal(Orbit.PatchTransitionType.ESCAPE, patches[0].patchEndTransition);
            // Capture completed and deorbit burn in the same solver session: the ellipse of a 30 x -120 km fall.
            patches[0].SetOrbit(0.0, 75.0 / 155.0, 155000.0, 0.0, 0.0, Math.PI, FallUT, mun);
            SolverPass(patches, FallUT);
            return patches;
        }

        [Fact]
        public void StockFact_FinalPatchStaysLinkedToTheOldKerbinPatch_AndOnlyActivePatchSaysSo()
        {
            List<Orbit> p = ArriveThenCaptureThenDeorbit();
            Assert.Equal(Orbit.PatchTransitionType.FINAL, p[0].patchEndTransition);
            Assert.Same(p[1], p[0].nextPatch);
            Assert.Same(kerbin, p[1].referenceBody);
            Assert.Equal(p[0].EndUT, p[1].StartUT);
            string kerbinPatch = "sma=" + p[1].semiMajorAxis + " ecc=" + p[1].eccentricity + " inc=" + p[1].inclination
                + " lan=" + p[1].LAN + " argPe=" + p[1].argumentOfPeriapsis + " mEp=" + p[1].meanAnomalyAtEpoch
                + " epoch=" + p[1].epoch + " start=" + p[1].StartUT + " end=" + p[1].EndUT + " body=" + p[1].referenceBody?.name
                + " third=" + p[1].nextPatch?.referenceBody?.name;
            Assert.True(p[1].semiMajorAxis > 700000.0 && p[1].eccentricity < 1.0 && p[1].EndUT > p[1].StartUT
                && !double.IsNaN(p[1].LAN + p[1].argumentOfPeriapsis + p[1].meanAnomalyAtEpoch + p[1].inclination), kerbinPatch);
            Assert.True(p[0].activePatch);
            Assert.False(p[1].activePatch);
        }

        [Fact]
        public void FallingOntoTheMun_AfterAnEscapePrediction_EndsAtTheMun()
        {
            List<Orbit> p = ArriveThenCaptureThenDeorbit();
            PatchedConicSnapshotResult snap = PatchedConicSnapshot.SnapshotPatchedConicChain(
                new Source { RootPatch = Wrap(p[0]) }, FallUT, 8);
            var rec = new Recording
            {
                RecordingId = "stale-chain", VesselPersistentId = 77, ExplicitStartUT = 0.0, ExplicitEndUT = FallUT,
                VesselSnapshot = new ConfigNode("VESSEL")
            };
            Assert.True(IncompleteBallisticSceneExitFinalizer.TryCompleteFinalizationFromPatchedSnapshotForTesting(
                rec, snap, Bodies(),
                (out BallisticStateVector s) => { s = default(BallisticStateVector); return false; },
                null, out IncompleteBallisticFinalizationResult r));
            string got = "captured=" + snap.Segments.Count + " bodies="
                + string.Join(">", snap.Segments.Select(s => s.bodyName).ToArray())
                + " terminal=" + r.terminalState + " endUT=" + r.terminalUT.ToString("F0", CultureInfo.InvariantCulture)
                + " segs=" + string.Join(";", snap.Segments.Concat(r.appendedOrbitSegments ?? new List<OrbitSegment>()).Select(
                    x => x.bodyName + " " + x.startUT.ToString("F0", CultureInfo.InvariantCulture) + ".."
                    + x.endUT.ToString("F0", CultureInfo.InvariantCulture) + " sma=" + x.semiMajorAxis.ToString("F0", CultureInfo.InvariantCulture)
                    + " e=" + x.eccentricity.ToString("F3", CultureInfo.InvariantCulture)).ToArray())
                + " lastBody=" + (r.appendedOrbitSegments != null && r.appendedOrbitSegments.Count > 0
                    ? r.appendedOrbitSegments.Last().bodyName : "<none>");
            Assert.True(snap.Segments.Count == 1 && r.terminalState == TerminalState.Destroyed, got);
            Assert.True(r.terminalUT < p[0].EndUT, got);
        }

        // Mirror: while stock still predicts the escape, the Kerbin patch is real and is kept. A slow escape, whose
        // Kerbin orbit is closed: one that leaves Kerbin too has stock ask for the place of Kerbin's own parent, which
        // this world lacks and which reads a Unity transform.
        [Fact]
        public void LeavingTheMun_KeepsTheKerbinPatch()
        {
            var patches = new List<Orbit> { new Orbit(), new Orbit(), new Orbit() };
            patches[0].SetOrbit(0.0, (2600.0 - 220.0) / (2600.0 + 220.0), 1410000.0, 0.0, 0.0, 0.0, EscapeUT, mun);
            SolverPass(patches, EscapeUT);
            Assert.Equal(Orbit.PatchTransitionType.ESCAPE, patches[0].patchEndTransition);

            PatchedConicSnapshotResult snap = PatchedConicSnapshot.SnapshotPatchedConicChain(
                new Source { RootPatch = Wrap(patches[0]) }, EscapeUT, 8);

            Assert.True(snap.Segments.Count >= 2, "captured=" + snap.Segments.Count);
            Assert.Equal("Mun", snap.Segments[0].bodyName);
            Assert.Equal("Kerbin", snap.Segments[1].bodyName);
        }
    }
}
