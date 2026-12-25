using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Parsek.Reaim;

namespace Parsek.Tests
{
    // Re-aim Phase 4, implementation Phase 2: the PURE destination-constraint selector
    // (DestinationConstraintExtractor.ExtractDestinationConstraints). It picks the arrival-solve
    // constraint set out of the mission's already-extracted constraints WITHOUT touching the Support
    // classification (the regression-critical invariant: cross-parent missions must stay
    // UnsupportedCrossParent so the re-aim path still runs). No engine wiring is exercised here.
    [Collection("Sequential")]
    public class DestinationConstraintExtractorTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public DestinationConstraintExtractorTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionPeriodicity.SuppressLogging = false;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            MissionPeriodicity.SuppressLogging = false;
        }

        // === fixtures =========================================================================

        private static PhaseConstraint Rotation(string body, double period = 65517.0)
            => new PhaseConstraint { Kind = ConstraintKind.Rotation, BodyName = body,
                PeriodSeconds = period, PhaseOffsetSeconds = 0.0, RelativeToParent = false };

        private static PhaseConstraint Orbital(string body, double period = 1.0e7, bool crossParent = true)
            => new PhaseConstraint { Kind = ConstraintKind.Orbital, BodyName = body,
                PeriodSeconds = period, PhaseOffsetSeconds = 0.0, RelativeToParent = crossParent };

        // Resolves the parent (reference body) per a supplied map; everything else is the period/SOI
        // data the selector does not consult.
        private sealed class ParentFake : IBodyInfo
        {
            private readonly Dictionary<string, string> parents;
            public ParentFake(Dictionary<string, string> parents) { this.parents = parents; }
            public double RotationPeriod(string b) => double.NaN;
            public double OrbitPeriod(string b) => double.NaN;
            public string ReferenceBodyName(string b) => parents.TryGetValue(b, out string p) ? p : null;
            public double SoiRadius(string b) => double.NaN;
            public double OrbitalVelocity(string b) => double.NaN;
            public double GravParameter(string b) => double.NaN;
            public double Radius(string b) => 6.0e5;
            public bool TryGetVesselOrbit(uint pid, string recordedVesselGuid, out double periodSeconds, out string orbitBodyName)
            { periodSeconds = double.NaN; orbitBodyName = null; return false; }
        }

        private static IBodyInfo Bodies(params (string body, string parent)[] pairs)
            => new ParentFake(pairs.ToDictionary(p => p.body, p => p.parent));

        // === Phase-2 test cases ===============================================================

        [Fact]
        public void CrossParentLanding_Duna_EmitsDestRotationOnly()
        {
            // A captured-then-deorbit Duna landing: the extraction emits the launch-pad rotation, the
            // Duna landing rotation, and the Duna SOI-entry orbital. The selector keeps ONLY the Duna
            // rotation (DestRotation); it drops the launch-pad rotation and the target's own orbital.
            var all = new List<PhaseConstraint>
            {
                Rotation("Kerbin"),          // launch pad - not an arrival constraint
                Rotation("Duna"),            // the landing -> DestRotation
                Orbital("Duna"),             // the destination SOI entry - excluded (direction irrelevant)
            };
            var bodies = Bodies(("Duna", "Sun"), ("Kerbin", "Sun"));

            var r = DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Duna", bodies);

            Assert.True(r.Supported);
            Assert.True(r.HasLandingRotation);
            Assert.Equal(0, r.ConstrainedMoonCount);
            Assert.Single(r.Constraints);
            Assert.Equal(ConstraintKind.Rotation, r.Constraints[0].Kind);
            Assert.Equal("Duna", r.Constraints[0].BodyName);
        }

        [Fact]
        public void CrossParentLanding_WithOneMoon_EmitsDestRotationPlusMoonConfig()
        {
            // The recorded arc also enters Ike's SOI: DestRotation(Duna) + MoonConfig(Ike); the target's
            // own Duna orbital is still excluded.
            var all = new List<PhaseConstraint>
            {
                Rotation("Duna"),
                Orbital("Duna"),
                Orbital("Ike", period: 65518.0),
            };
            var bodies = Bodies(("Duna", "Sun"), ("Ike", "Duna"));

            var r = DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Duna", bodies);

            Assert.True(r.Supported);
            Assert.True(r.HasLandingRotation);
            Assert.Equal(1, r.ConstrainedMoonCount);
            Assert.Equal(2, r.Constraints.Count);
            Assert.Contains(r.Constraints, c => c.Kind == ConstraintKind.Rotation && c.BodyName == "Duna");
            Assert.Contains(r.Constraints, c => c.Kind == ConstraintKind.Orbital && c.BodyName == "Ike");
            Assert.DoesNotContain(r.Constraints, c => c.BodyName == "Duna" && c.Kind == ConstraintKind.Orbital);
        }

        [Fact]
        public void OrbitOnlyFlyby_NoLanding_EmptyConstraintsButSupported()
        {
            // A captured orbit with no landing records no target rotation: the selector emits nothing
            // (any window is faithful for an orbit-only arrival), still Supported.
            var all = new List<PhaseConstraint>
            {
                Rotation("Kerbin"),
                Orbital("Duna"),
            };
            var bodies = Bodies(("Duna", "Sun"), ("Kerbin", "Sun"));

            var r = DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Duna", bodies);

            Assert.True(r.Supported);
            Assert.False(r.HasLandingRotation);
            Assert.Equal(0, r.ConstrainedMoonCount);
            Assert.Empty(r.Constraints);
        }

        [Fact]
        public void ZeroMoonDestination_Moho_DestRotationOnly()
        {
            // A 0-moon destination (Moho): DestRotation only.
            var all = new List<PhaseConstraint>
            {
                Rotation("Moho"),
                Orbital("Moho"),
            };
            var bodies = Bodies(("Moho", "Sun"));

            var r = DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Moho", bodies);

            Assert.True(r.Supported);
            Assert.Equal(0, r.ConstrainedMoonCount);
            Assert.Single(r.Constraints);
            Assert.Equal("Moho", r.Constraints[0].BodyName);
            Assert.Equal(ConstraintKind.Rotation, r.Constraints[0].Kind);
        }

        [Fact]
        public void TwoConstrainedMoons_JoolClass_EmitsMultiMoonSet()
        {
            // M-MIS-6 (supersedes the pre-M-MIS-6 fail-closed pin): a Jool-class destination the
            // recorded arc visits two moons of EMITS the full multi-moon set - Supported, all
            // MoonConfigs in Constraints (plus the DestRotation); the multi-moon configuration
            // hold decides engage-vs-amber downstream in ArrivalHoldPlanner.
            var all = new List<PhaseConstraint>
            {
                Rotation("Jool"),
                Orbital("Jool"),
                Orbital("Laythe"),
                Orbital("Vall"),
            };
            var bodies = Bodies(("Jool", "Sun"), ("Laythe", "Jool"), ("Vall", "Jool"));

            var r = DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Jool", bodies);

            Assert.True(r.Supported);
            Assert.Null(r.Reason);
            Assert.Equal(2, r.ConstrainedMoonCount);
            Assert.Equal(3, r.Constraints.Count);    // DestRotation(Jool) + 2 MoonConfigs
            Assert.Contains(r.Constraints, c => c.Kind == ConstraintKind.Rotation && c.BodyName == "Jool");
            Assert.Contains(r.Constraints, c => c.Kind == ConstraintKind.Orbital && c.BodyName == "Laythe");
            Assert.Contains(r.Constraints, c => c.Kind == ConstraintKind.Orbital && c.BodyName == "Vall");
            Assert.Empty(r.MoonRotations);           // no moon landing recorded here
        }

        [Fact]
        public void ExcludesTargetOwnOrbitalAndForeignMoons()
        {
            // The target's own orbital is excluded; so is a moon of a DIFFERENT body (e.g. the launch
            // body's own moon), which is not a constrained moon of the target.
            var all = new List<PhaseConstraint>
            {
                Rotation("Duna"),
                Orbital("Duna"),             // target's own SOI entry - excluded
                Orbital("Mun"),              // a moon of KERBIN, not Duna - not a target moon
            };
            var bodies = Bodies(("Duna", "Sun"), ("Mun", "Kerbin"));

            var r = DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Duna", bodies);

            Assert.True(r.Supported);
            Assert.Equal(0, r.ConstrainedMoonCount);  // Mun does not count (parent is Kerbin, not Duna)
            Assert.Single(r.Constraints);
            Assert.Equal("Duna", r.Constraints[0].BodyName);
            Assert.Equal(ConstraintKind.Rotation, r.Constraints[0].Kind);
        }

        [Fact]
        public void DuplicateMoonSoiEntries_CountedOnce()
        {
            // The arc enters Ike's SOI twice (two Orbital(Ike) constraints): one MoonConfig, count 1.
            var all = new List<PhaseConstraint>
            {
                Rotation("Duna"),
                Orbital("Ike", period: 65518.0),
                Orbital("Ike", period: 65518.0),
            };
            var bodies = Bodies(("Duna", "Sun"), ("Ike", "Duna"));

            var r = DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Duna", bodies);

            Assert.True(r.Supported);
            Assert.Equal(1, r.ConstrainedMoonCount);
            Assert.Equal(2, r.Constraints.Count);     // DestRotation(Duna) + one MoonConfig(Ike)
        }

        [Fact]
        public void MoonRotation_NotCountedAsMoonConfig()
        {
            // A moon's ROTATION constraint must never be mistaken for a MoonConfig (which is an Orbital
            // SOI entry). With Rotation(Ike) present, only the Orbital(Ike) counts as the moon and the
            // Constraints list is unchanged (DestRotation = the target rotation); since M-MIS-6 the
            // moon's rotation is captured in the separate MoonRotations field (consumed only by the
            // multi-moon configuration hold, so this 1-moon shape stays byte-identical).
            var all = new List<PhaseConstraint>
            {
                Rotation("Duna"),
                Rotation("Ike"),                       // a moon's rotation - never in Constraints
                Orbital("Ike", period: 65518.0),       // the only thing that makes Ike a constrained moon
            };
            var bodies = Bodies(("Duna", "Sun"), ("Ike", "Duna"));

            var r = DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Duna", bodies);

            Assert.True(r.Supported);
            Assert.Equal(1, r.ConstrainedMoonCount);           // the Orbital(Ike), not the Rotation(Ike)
            Assert.Equal(2, r.Constraints.Count);              // DestRotation(Duna) + MoonConfig(Ike)
            Assert.Equal("Duna", r.Constraints[0].BodyName);   // DestRotation is the target's rotation
            Assert.Equal(ConstraintKind.Rotation, r.Constraints[0].Kind);
            Assert.DoesNotContain(r.Constraints, c => c.Kind == ConstraintKind.Rotation && c.BodyName == "Ike");
            Assert.Single(r.MoonRotations);                    // M-MIS-6: captured for the config hold
            Assert.Equal("Ike", r.MoonRotations[0].BodyName);
        }

        [Fact]
        public void DoesNotMutateInput()
        {
            // Pure selector: the caller's constraint list is untouched (it is the live extraction output).
            var all = new List<PhaseConstraint>
            {
                Rotation("Kerbin"), Rotation("Duna"), Orbital("Duna"), Orbital("Ike", period: 65518.0),
            };
            var bodies = Bodies(("Duna", "Sun"), ("Ike", "Duna"), ("Kerbin", "Sun"));
            int before = all.Count;

            DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Duna", bodies);

            Assert.Equal(before, all.Count);
            Assert.Equal(ConstraintKind.Rotation, all[0].Kind);
            Assert.Equal("Kerbin", all[0].BodyName);  // first element unchanged
        }

        [Fact]
        public void SummaryLogLine_EmittedOnce()
        {
            var all = new List<PhaseConstraint> { Rotation("Duna"), Orbital("Duna") };
            var bodies = Bodies(("Duna", "Sun"));

            DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Duna", bodies);

            var lines = logLines.Where(l => l.Contains("[ReaimArrival]") && l.Contains("dest-constraints")).ToList();
            Assert.Single(lines);
            Assert.Contains("target=Duna", lines[0]);
            Assert.Contains("landingRotation=", lines[0]);
            Assert.Contains("moons=", lines[0]);
            Assert.Contains("supported=", lines[0]);
        }

        // === M4c (Tier 2): the destination-station shape + D8 ================================

        private static PhaseConstraint Station(string orbitedBody, double period = 1800.0, uint pid = 4242)
            => new PhaseConstraint { Kind = ConstraintKind.VesselOrbital, BodyName = orbitedBody,
                PeriodSeconds = period, PhaseOffsetSeconds = 800.0, AnchorVesselPid = pid };

        [Fact]
        public void StationAtTarget_HasStation_PeriodAndPid_ConstraintsListUnchanged()
        {
            // M4c plan test 6: a VesselOrbital orbiting the target IS the destination station -
            // flagged with its live period + pid - but it is NOT added to the Constraints list
            // (that list stays "DestRotation + 0/1 MoonConfig" for the unwired SolveArrivalWindow,
            // whose contract D8 keeps untouched).
            var all = new List<PhaseConstraint> { Rotation("Kerbin"), Orbital("Duna"), Station("Duna") };
            var bodies = Bodies(("Duna", "Sun"), ("Kerbin", "Sun"));

            var r = DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Duna", bodies);

            Assert.True(r.Supported);
            Assert.True(r.HasStation);
            Assert.Equal(1800.0, r.StationPeriodSeconds, 9);
            Assert.Equal(4242u, r.StationAnchorPid);
            Assert.False(r.HasLandingRotation);
            Assert.Empty(r.Constraints); // no station inside the solver list
        }

        [Fact]
        public void LaunchSideStation_SkippedAndCounted_NoStationFields()
        {
            // M4c plan test 7a: a station orbiting a NON-destination body (the launch-side Kerbin
            // fuel depot) is not a destination constraint - skipped, counted in the log line, no
            // station fields, no amber-feeding failure.
            var all = new List<PhaseConstraint> { Orbital("Duna"), Station("Kerbin") };
            var bodies = Bodies(("Duna", "Sun"), ("Kerbin", "Sun"));

            var r = DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Duna", bodies);

            Assert.True(r.Supported);
            Assert.False(r.HasStation);
            Assert.True(double.IsNaN(r.StationPeriodSeconds));
            Assert.Contains(logLines, l =>
                l.Contains("dest-constraints") && l.Contains("nonDestStations=1"));
        }

        [Fact]
        public void MoonOrbitingStation_FailsClosed_WithInSystemReason()
        {
            // M4c plan test 7b, reason updated by the post-M4c joint wiring: a station orbiting
            // a MOON of the target (an Ike depot on a Duna mission) is in-system geometry the
            // joint solve does not cover - fail closed, HasStation set (so the arrival amber
            // fires), reason names what is still unsupported.
            var all = new List<PhaseConstraint> { Orbital("Duna"), Station("Ike") };
            var bodies = Bodies(("Duna", "Sun"), ("Ike", "Duna"));

            var r = DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Duna", bodies);

            Assert.False(r.Supported);
            Assert.True(r.HasStation);
            Assert.Contains("moon-orbiting station stays fail-closed", r.Reason);
            Assert.Contains("Ike", r.Reason);
        }

        // The hold waits for the moon; the station there is left to the turn of the path (MoonStationLock).
        [Fact]
        public void StationRoundTheOneConstrainedMoon_IsNamed_AndTheMoonStaysSupported()
        {
            var bodies = Bodies(("Duna", "Sun"), ("Ike", "Duna"), ("Tal", "Duna"));
            DestinationConstraintExtractor.DestinationConstraintSet Of(params PhaseConstraint[] all)
                => DestinationConstraintExtractor.ExtractDestinationConstraints(all.ToList(), "Duna", bodies);
            PhaseConstraint ike = Orbital("Ike", period: 65518.0);

            var r = Of(Orbital("Duna"), ike, Station("Ike"));
            Assert.True(r.Supported);
            Assert.False(r.HasStation);
            Assert.Equal("Ike", r.MoonStation.Value.BodyName);
            Assert.Equal("Ike", Assert.Single(r.Constraints).BodyName);

            // Anything else that has to be in place beside it: closed as before.
            foreach (var other in new[]
            {
                Of(Orbital("Duna"), ike, Station("Ike"), Station("Duna")),
                Of(Rotation("Duna"), Orbital("Duna"), ike, Station("Ike")),
                Of(Orbital("Duna"), ike, Orbital("Tal", period: 9000.0), Station("Ike")),
                Of(Orbital("Duna"), ike, Station("Tal")),
            })
            {
                Assert.False(other.Supported);
                Assert.Null(other.MoonStation);
            }
        }

        [Fact]
        public void StationPlusLanding_JointCandidate_StaysSupported()
        {
            // Post-M4c SolveArrivalWindow wiring (supersedes the M4c fail-closed pin for D8
            // shape a): landing rotation + station at one destination stays Supported and is
            // flagged the JOINT candidate; ArrivalHoldPlanner's joint branch decides
            // engage-vs-amber. The Constraints contract is unchanged (DestRotation only; the
            // station rides the dedicated StationConstraint field).
            var all = new List<PhaseConstraint>
            {
                Rotation("Duna"), Orbital("Duna"), Station("Duna"),
            };
            var bodies = Bodies(("Duna", "Sun"));

            var r = DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Duna", bodies);

            Assert.True(r.Supported);
            Assert.True(r.HasStation);
            Assert.True(r.HasLandingRotation);
            Assert.True(r.IsJointLandingStation);
            Assert.NotNull(r.StationConstraint);
            Assert.Equal(ConstraintKind.VesselOrbital, r.StationConstraint.Value.Kind);
            Assert.Single(r.Constraints);
            Assert.Equal(ConstraintKind.Rotation, r.Constraints[0].Kind);
            Assert.Null(r.Reason);
        }

        [Fact]
        public void StationPlusConstrainedMoon_D8Widened_FailsClosed()
        {
            // M4c plan test 8b (the D8 widening), reason updated by the post-M4c joint wiring:
            // a constrained moon is a THIRD destination-side period the landing+station joint
            // solve does not cover - station + moon stays fail-closed.
            var all = new List<PhaseConstraint>
            {
                Orbital("Duna"), Orbital("Ike", period: 65518.0), Station("Duna"),
            };
            var bodies = Bodies(("Duna", "Sun"), ("Ike", "Duna"));

            var r = DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Duna", bodies);

            Assert.False(r.Supported);
            Assert.True(r.HasStation);
            Assert.False(r.IsJointLandingStation);
            Assert.Equal(1, r.ConstrainedMoonCount);
            Assert.Contains("covers landing+station only", r.Reason);
        }

        [Fact]
        public void LandingPlusMoon_NoStation_StaysSupported_DunaOneRegression()
        {
            // M4c plan test 8c: the SHIPPED landing+moon combo (Duna One: hold T_rot, Ike rides
            // the Duna-synchronous resonance) is untouched by the D8 widening - byte-identical.
            var all = new List<PhaseConstraint>
            {
                Rotation("Duna"), Orbital("Duna"), Orbital("Ike", period: 65518.0),
            };
            var bodies = Bodies(("Duna", "Sun"), ("Ike", "Duna"));

            var r = DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Duna", bodies);

            Assert.True(r.Supported);
            Assert.False(r.HasStation);
            Assert.True(r.HasLandingRotation);
            Assert.False(r.IsJointLandingStation);
            Assert.Equal(1, r.ConstrainedMoonCount);
            Assert.Equal(2, r.Constraints.Count);
        }

        [Fact]
        public void StationBearingJoolClass_StationMoonReasonWins_StationFieldsSurvive()
        {
            // M4c plan test 8d, REVISED by M-MIS-6: with the 2+-moon early return gone, the
            // station+moon reject owns the station-bearing Jool-class shape (still fail-closed -
            // the config hold covers the NO-station multi-moon shape only), and the station
            // fields are populated so the arrival amber still fires.
            var all = new List<PhaseConstraint>
            {
                Orbital("Jool"), Orbital("Laythe", period: 52981.0), Orbital("Vall", period: 105962.0),
                Station("Jool"),
            };
            var bodies = Bodies(("Jool", "Sun"), ("Laythe", "Jool"), ("Vall", "Jool"));

            var r = DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Jool", bodies);

            Assert.False(r.Supported);
            Assert.Contains("station rendezvous + constrained moon SOI", r.Reason);
            Assert.True(r.HasStation);
            Assert.Equal(1800.0, r.StationPeriodSeconds, 9);
        }

        [Fact]
        public void StationLogLine_CarriesPidPeriodAndNonDestCount()
        {
            var all = new List<PhaseConstraint> { Orbital("Duna"), Station("Duna") };
            var bodies = Bodies(("Duna", "Sun"));

            DestinationConstraintExtractor.ExtractDestinationConstraints(all, "Duna", bodies);

            Assert.Contains(logLines, l =>
                l.Contains("dest-constraints") && l.Contains("station=4242@Duna T=1800s") &&
                l.Contains("nonDestStations=0"));
        }
    }
}
