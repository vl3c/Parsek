using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Rendering;
using Parsek.Tests.Generators;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Synthetic recording generator and manual save injector. Concurrency hazard:
    /// InjectAllRecordings purges <c>saves/&lt;save&gt;/Parsek/Recordings/</c> before
    /// rewriting fixtures, so never point it at a save a live KSP session is
    /// using. The purge path probes <c>KSP.log</c> and refuses when KSP appears
    /// active, but contributors should still treat reinjection as a closed-KSP
    /// operation.
    /// </summary>
    [Collection("Sequential")]
    public class SyntheticRecordingTests
    {
        internal static string ProjectRoot => ResolveProjectRoot();

        /// <summary>
        /// Walks up from the test working directory probing for
        /// <c>Source/Parsek.sln</c> and returns the repo root. INTERNAL so other test
        /// files share ONE implementation rather than each hard-coding a `..` count
        /// (xUnit runs from <c>Source/Parsek.Tests/bin/Debug/net472/</c>, so a
        /// hard-coded count silently breaks if the output layout moves). Falls back to
        /// the five-segment relative walk.
        /// </summary>
        internal static string ResolveProjectRoot()
        {
            string current = Directory.GetCurrentDirectory();
            for (int i = 0; i < 10; i++)
            {
                if (string.IsNullOrEmpty(current))
                    break;

                if (File.Exists(Path.Combine(current, "Source", "Parsek.sln")))
                    return current;

                var parent = Directory.GetParent(current);
                if (parent == null)
                    break;
                current = parent.FullName;
            }

            // Fallback to previous relative behavior from test output directory.
            return Path.GetFullPath(
                Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", ".."));
        }

        /// <summary>
        /// The target save an injector writes into: KSP root, then
        /// PARSEK_INJECT_SAVE_NAME (else the injector's default), then
        /// PARSEK_INJECT_TARGET_SAVE (else 1.sfs). The injector bodies resolve the same
        /// three inputs.
        /// </summary>
        internal static string ResolveInjectTargetPath(string defaultSaveName)
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? defaultSaveName;
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            return Path.Combine(ResolveKspRoot(), "saves", saveName, targetSave);
        }

        /// <summary>
        /// Skips an injector at discovery when its target save is absent, so a normal
        /// suite run reports it as skipped instead of a pass that ran nothing. xUnit 2.4
        /// has no runtime skip (a thrown SkipException reports as a failure, which is
        /// what the KSP.log lock refusal inside the bodies does), so the check lives on
        /// the attribute.
        /// </summary>
        internal sealed class InjectTargetFactAttribute : FactAttribute
        {
            public InjectTargetFactAttribute(string defaultSaveName)
            {
                string targetPath = ResolveInjectTargetPath(defaultSaveName);
                if (!File.Exists(targetPath))
                    Skip = "Injector target save not found: " + targetPath
                        + " (stage it, or set KSPDIR / PARSEK_INJECT_SAVE_NAME / PARSEK_INJECT_TARGET_SAVE)";
            }
        }

        private static string ResolveKspRoot()
        {
            string envKsp = System.Environment.GetEnvironmentVariable("KSPDIR");
            if (!string.IsNullOrWhiteSpace(envKsp))
            {
                string full = Path.GetFullPath(envKsp);
                if (Directory.Exists(full))
                    return full;
            }

            string envKspAlt = System.Environment.GetEnvironmentVariable("KSPDir");
            if (!string.IsNullOrWhiteSpace(envKspAlt))
            {
                string full = Path.GetFullPath(envKspAlt);
                if (Directory.Exists(full))
                    return full;
            }

            string[] candidates =
            {
                Path.Combine(ProjectRoot, "Kerbal Space Program"),
                Path.Combine(ProjectRoot, "..", "Kerbal Space Program")
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                string candidate = Path.GetFullPath(candidates[i]);
                if (Directory.Exists(candidate))
                    return candidate;
            }

            // Keep previous behavior for CI-safe skip path when save is absent.
            return Path.GetFullPath(Path.Combine(ProjectRoot, "Kerbal Space Program"));
        }

        #region Recording Builders

        // Offsets from baseUT for each recording (30s apart)
        // Pad Walk:          +30s  to +60s   (30s EVA ghost)
        // KSC Hopper:        +60s  to +116s  (56s ghost)
        // Flea Flight:       +90s  to +180s  (90s vessel spawn)
        // Suborbital Arc:    +120s to +420s  (300s ghost)
        // KSC Pad Destroyed: +150s to +162s  (12s sphere ghost)
        // Orbit-1:           +180s to +3180s (3000s vessel spawn)
        // Close Spawn:       +210s to +222s  (12s vessel spawn)
        // Island Probe:      +240s to +420s  (180s vessel spawn)
        // EVA Board Chain:   +270s to +340s  (3-segment chain, 70s total)
        // EVA Walk Chain:    +350s to +450s  (2-segment V→EVA chain, 100s total)
        // Kerbin Ascent:     +430s to +610s  (3-segment chain, 180s total)
        // Mun Transfer:      +630s to +1330s (4-segment chain, 700s total)
        // Reentry East:      +0s   to +90s   (90s looped ghost, reentry FX)
        // Reentry Shallow:   +0s   to +120s  (120s looped ghost, reentry FX)
        // Reentry South:     +0s   to +90s   (90s looped ghost, reentry FX)

        // Approximate "upright on surface" rotation at KSC for UT ~17000.
        // Surface-relative rotation for upright vessel at KSC pad.
        // Captured empirically from v.srfRelRotation in KSP runtime.
        private const float KscRotX = -0.7009714f, KscRotY = -0.09230039f, KscRotZ = -0.09728389f, KscRotW = 0.7004681f;

        internal static RecordingBuilder PadWalk(double baseUT = 0)
        {
            // EVA: Jeb walks ~200m along the road east of the VAB (flat terrain, no structures)
            double t = baseUT + 30;
            var b = new RecordingBuilder("Pad Walk");
            b.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);
            double baseLat = -0.0465;
            double baseLon = -74.6100;

            b.AddPoint(t,     baseLat, baseLon,          69);
            b.AddPoint(t+3,   baseLat, baseLon + 0.0002, 69);
            b.AddPoint(t+6,   baseLat, baseLon + 0.0004, 69);
            b.AddPoint(t+9,   baseLat, baseLon + 0.0006, 69);
            b.AddPoint(t+12,  baseLat, baseLon + 0.0008, 69);
            b.AddPoint(t+15,  baseLat, baseLon + 0.0010, 69);
            b.AddPoint(t+18,  baseLat, baseLon + 0.0012, 69);
            b.AddPoint(t+21,  baseLat, baseLon + 0.0014, 69);
            b.AddPoint(t+24,  baseLat, baseLon + 0.0016, 69);
            b.AddPoint(t+30,  baseLat, baseLon + 0.0018, 69);

            // Ghost-only EVA snapshot (no vessel spawn, no crew reservation)
            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.EvaKerbal("Jebediah Kerman", pid: 55555555)
                    .AsLanded(baseLat, baseLon + 0.0018, 69));

            return b;
        }

        internal static RecordingBuilder KscHopper(double baseUT = 0)
        {
            double t = baseUT + 60;
            var b = new RecordingBuilder("KSC Hopper");
            b.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);
            double baseLat = -0.0972;
            double baseLon = -74.5575;

            b.AddPoint(t,    baseLat, baseLon, 77);
            b.AddPoint(t+4,  baseLat, baseLon + 0.0003, 150);
            b.AddPoint(t+8,  baseLat, baseLon + 0.0008, 300);
            b.AddPoint(t+12, baseLat, baseLon + 0.0015, 500);
            b.AddPoint(t+16, baseLat, baseLon + 0.0024, 490);
            b.AddPoint(t+20, baseLat, baseLon + 0.0032, 460);
            b.AddPoint(t+24, baseLat, baseLon + 0.0038, 420);
            b.AddPoint(t+28, baseLat + 0.0002, baseLon + 0.0043, 370);
            b.AddPoint(t+32, baseLat + 0.0004, baseLon + 0.0047, 310);
            b.AddPoint(t+36, baseLat + 0.0005, baseLon + 0.0050, 250);
            b.AddPoint(t+40, baseLat + 0.0006, baseLon + 0.0052, 200);
            b.AddPoint(t+44, baseLat + 0.0006, baseLon + 0.0053, 150);
            b.AddPoint(t+48, baseLat + 0.0007, baseLon + 0.0054, 110);
            b.AddPoint(t+52, baseLat + 0.0007, baseLon + 0.0054, 88);
            b.AddPoint(t+56, baseLat + 0.0007, baseLon + 0.0054, 77);

            // Engine events: SRB ignition at launch, shutdown at burnout
            b.AddPartEvent(t, 101111, 5, "solidBooster.sm.v2", value: 1f);       // EngineIgnited
            b.AddPartEvent(t + 8, 101111, 6, "solidBooster.sm.v2");              // EngineShutdown

            // Part events: SRB decouple + parachute deploy
            b.AddPartEvent(t + 8, 101111, 0, "solidBooster.sm.v2");    // Decoupled
            b.AddPartEvent(t + 40, 102222, 2, "parachuteSingle");      // ParachuteDeployed

            // Ghost-only: visual fidelity without vessel spawn or crew reservation
            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket("KSC Hopper", "Valentina Kerman", pid: 11111111)
                    .AsLanded(baseLat + 0.0007, baseLon + 0.0054, 77));

            return b;
        }

        internal static RecordingBuilder FleaFlight(double baseUT = 0)
        {
            // Real flight data: mk1pod.v2 + solidBooster.sm.v2 + parachuteSingle
            // Launch → 620m apex → parachute descent → landing
            double t = baseUT + 90;
            var b = new RecordingBuilder("Flea Flight");
            b.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);
            double baseLat = -0.0972;
            double baseLon = -74.5575;

            b.AddPoint(t,     baseLat, baseLon, 77,                       funds: 42469);
            b.AddPoint(t+2,   baseLat, baseLon + 0.0001, 100,             funds: 42469);
            b.AddPoint(t+4,   baseLat, baseLon + 0.0004, 145,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+6,   baseLat, baseLon + 0.0008, 200,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+8,   baseLat, baseLon + 0.0014, 270,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+10,  baseLat, baseLon + 0.0022, 345,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+12,  baseLat, baseLon + 0.0032, 415,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+14,  baseLat, baseLon + 0.0044, 480,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+16,  baseLat, baseLon + 0.0056, 535,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+18,  baseLat, baseLon + 0.0068, 580,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+20,  baseLat, baseLon + 0.0080, 615,             funds: 48229, rep: 1.2f);
            // SRB burnout — coasting with lateral drift
            b.AddPoint(t+24,  baseLat, baseLon + 0.0095, 620,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+28,  baseLat, baseLon + 0.0108, 605,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+32,  baseLat, baseLon + 0.0118, 575,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+36,  baseLat, baseLon + 0.0128, 535,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+40,  baseLat, baseLon + 0.0135, 485,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+45,  baseLat, baseLon + 0.0143, 415,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+50,  baseLat, baseLon + 0.0150, 340,             funds: 48229, rep: 1.2f);
            // Parachute deploys — slow lateral drift under canopy
            b.AddPoint(t+55,  baseLat, baseLon + 0.0155, 270,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+60,  baseLat, baseLon + 0.0160, 215,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+65,  baseLat, baseLon + 0.0163, 170,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+70,  baseLat, baseLon + 0.0166, 130,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+75,  baseLat, baseLon + 0.0169, 100,             funds: 48229, rep: 1.2f);
            b.AddPoint(t+80,  baseLat, baseLon + 0.0172, 85,              funds: 48229, rep: 1.2f);
            b.AddPoint(t+85,  baseLat, baseLon + 0.0174, 78,              funds: 48229, rep: 1.2f);
            b.AddPoint(t+90,  baseLat, baseLon + 0.0175, 77,              funds: 48229, rep: 1.2f);

            // Engine events: SRB ignition at launch, shutdown at burnout
            b.AddPartEvent(t, 101111, 5, "solidBooster.sm.v2", value: 1f);       // EngineIgnited
            b.AddPartEvent(t + 20, 101111, 6, "solidBooster.sm.v2");             // EngineShutdown

            // Part events
            b.AddPartEvent(t + 20, 101111, 0, "solidBooster.sm.v2");   // Decoupled (SRB burnout)
            b.AddPartEvent(t + 50, 102222, 2, "parachuteSingle");      // ParachuteDeployed

            // Vessel spawn: FleaRocket with Bob — lands ~2km east of pad
            var snapshot = VesselSnapshotBuilder.FleaRocket("Flea Flight", "Bob Kerman", pid: 22222222)
                .AddResourceToPart(1, "SolidFuel", 0, 227)   // SRB emptied after flight
                .AsLanded(baseLat, baseLon + 0.0175, 77);
            b.WithVesselSnapshot(snapshot);
            b.WithTerrainHeightAtEnd(65.0);

            // Resource manifests: Flea has 227 SolidFuel at start, 0 at end
            b.WithStartResources(new Dictionary<string, ResourceAmount>
            {
                { "SolidFuel", new ResourceAmount { amount = 227.0, maxAmount = 227.0 } }
            });
            b.WithEndResources(new Dictionary<string, ResourceAmount>
            {
                { "SolidFuel", new ResourceAmount { amount = 0.0, maxAmount = 227.0 } }
            });

            return b;
        }

        // Booster Drop pair (parent + v13 debris) — exercises the
        // PR 3b debris parent-anchor contract end-to-end through the
        // injector → save → load → render pipeline. Returns 2 builders
        // sharing one tree:
        //
        //   index 0: "Booster Drop" — short ascent from KSC pad. Has an
        //            explicit Absolute TrackSection so the resolver can
        //            resolve it as the parent at any sample UT.
        //   index 1: "Booster Drop SRB" — debris child. IsDebris=true,
        //            ParentAnchorRecordingId=parent's recording id, and
        //            a Relative TrackSection anchored to parent. The
        //            section's frames carry anchor-local Cartesian metres
        //            (dx, dy, dz) per the v6+ contract — the SRB drifts
        //            from (-3, 0, -2) to (-15, 0, -50) over 20 s, behind
        //            and below the parent.
        //
        // After PR 3b: the resolver's TryResolveRelativeSectionPose
        // composes parent_world_pos + (dx, dy, dz) for each frame, and
        // the SRB ghost renders trailing the parent ghost. Validates the
        // injector's plumbing for the new ParentAnchorRecordingId field
        // round-trips correctly through ScenarioWriter into a save that
        // KSP can load.
        internal static RecordingBuilder[] BoosterDropDebrisPair(double baseUT = 0)
        {
            double t = baseUT + 700; // slot after Mun Transfer (which ends at +1330 — see offsets table)
            double baseLat = -0.0972;
            double baseLon = -74.5575;

            // Stable recording ids so the debris's ParentAnchorRecordingId
            // can reference the parent without a tree-build dance.
            const string parentId = "synth-booster-drop-parent";
            const string debrisId = "synth-booster-drop-debris";

            // ----- Parent: Booster Drop -----
            var parent = new RecordingBuilder("Booster Drop");
            parent.WithRecordingId(parentId);
            parent.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);

            var parentFrames = new List<TrajectoryPoint>();
            int parentSamples = 21; // every 1.5 s for 30 s
            for (int i = 0; i < parentSamples; i++)
            {
                double ut = t + i * 1.5;
                double alt = 80 + i * 18; // 80 → 440 m
                double lon = baseLon + i * 0.00005; // tiny easterly drift
                parent.AddPoint(ut, baseLat, lon, alt);
                parentFrames.Add(new TrajectoryPoint
                {
                    ut = ut,
                    latitude = baseLat,
                    longitude = lon,
                    altitude = alt,
                    rotation = new Quaternion(KscRotX, KscRotY, KscRotZ, KscRotW),
                    velocity = Vector3.zero,
                    bodyName = "Kerbin",
                    recordedGroundClearance = double.NaN
                });
            }
            parent.AddTrackSection(
                SegmentEnvironment.Atmospheric,
                ReferenceFrame.Absolute,
                TrackSectionSource.Active,
                t,
                t + 30.0,
                parentFrames,
                new List<OrbitSegment>(),
                sampleRateHz: 0.667f);
            parent.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket("Booster Drop", "Bill Kerman", pid: 70010001)
                    .AsLanded(baseLat, baseLon, 80));
            parent.WithRecordingGroup("Synthetic");

            // ----- Debris: Booster Drop SRB -----
            // Uses a Relative TrackSection anchored to parent. The
            // latitude/longitude/altitude fields here are anchor-local
            // metres (dx, dy, dz) per the v6+ contract — NOT body-fixed
            // coords. See CLAUDE.md "Rotation / world frame" notes.
            var debris = new RecordingBuilder("Booster Drop SRB");
            debris.WithRecordingId(debrisId);
            debris.AsDebris();
            debris.WithParentAnchorRecordingId(parentId);
            debris.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);

            var debrisFrames = new List<TrajectoryPoint>();
            int debrisSamples = 14; // every ~1.5 s for 20 s, starting at t+10
            for (int i = 0; i < debrisSamples; i++)
            {
                double ut = t + 10 + i * 1.5;
                // Linear drift behind + below parent, anchor-local metres.
                double dx = -3.0 - i * 0.92;   // -3 m → -15 m (drifts back)
                double dy = 0.0;
                double dz = -2.0 - i * 3.7;    // -2 m → -50 m (falls below)
                debrisFrames.Add(new TrajectoryPoint
                {
                    ut = ut,
                    latitude = dx,
                    longitude = dy,
                    altitude = dz,
                    rotation = Quaternion.identity, // anchor-local rotation
                    velocity = Vector3.zero,
                    bodyName = "Kerbin",
                    recordedGroundClearance = double.NaN
                });
            }
            debris.AddTrackSection(
                SegmentEnvironment.Atmospheric,
                ReferenceFrame.Relative,
                TrackSectionSource.Active,
                t + 10.0,
                t + 30.0,
                debrisFrames,
                new List<OrbitSegment>(),
                anchorRecordingId: parentId,
                sampleRateHz: 0.667f);
            // Ghost-only debris snapshot (single SRB part, no spawn).
            debris.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.ProbeShip("Booster Drop SRB", pid: 70010002));
            debris.WithRecordingGroup("Synthetic");

            return new[] { parent, debris };
        }

        internal static RecordingBuilder SuborbitalArc(double baseUT = 0)
        {
            double t = baseUT + 120;
            var b = new RecordingBuilder("Suborbital Arc");
            double lat = -0.0972;
            double lon = -74.5575;

            // Ascent with gravity-turn rotation (Z-axis pitch-over)
            b.AddPoint(t,     lat, lon, 77,                             rotZ: 0f,     rotW: 1f);
            b.AddPoint(t+5,   lat, lon, 300,                            rotZ: 0.044f, rotW: 0.999f);
            b.AddPoint(t+10,  lat, lon, 800,                            rotZ: 0.087f, rotW: 0.996f);
            b.AddPoint(t+15,  lat, lon + 0.001, 1800,                   rotZ: 0.131f, rotW: 0.991f);
            b.AddPoint(t+20,  lat, lon + 0.003, 3500,                   rotZ: 0.174f, rotW: 0.985f);
            b.AddPoint(t+25,  lat + 0.001, lon + 0.006, 6000,           rotZ: 0.216f, rotW: 0.976f);
            b.AddPoint(t+30,  lat + 0.002, lon + 0.01, 9500,            rotZ: 0.259f, rotW: 0.966f);
            // SRB burnout + decouple at t+30
            b.AddPoint(t+35,  lat + 0.003, lon + 0.015, 14000,          rotZ: 0.309f, rotW: 0.951f);
            b.AddPoint(t+40,  lat + 0.004, lon + 0.02, 19000,           rotZ: 0.342f, rotW: 0.940f);
            b.AddPoint(t+50,  lat + 0.006, lon + 0.035, 28000,          rotZ: 0.383f, rotW: 0.924f);
            b.AddPoint(t+60,  lat + 0.008, lon + 0.055, 37000,          rotZ: 0.423f, rotW: 0.906f);
            b.AddPoint(t+70,  lat + 0.01, lon + 0.08, 46000,            rotZ: 0.454f, rotW: 0.891f);
            b.AddPoint(t+80,  lat + 0.012, lon + 0.11, 55000,           rotZ: 0.500f, rotW: 0.866f);
            b.AddPoint(t+90,  lat + 0.014, lon + 0.14, 63000,           rotZ: 0.545f, rotW: 0.838f);
            b.AddPoint(t+100, lat + 0.015, lon + 0.17, 68000,           rotZ: 0.574f, rotW: 0.819f);
            b.AddPoint(t+110, lat + 0.016, lon + 0.20, 70500,           rotZ: 0.588f, rotW: 0.809f);
            b.AddPoint(t+120, lat + 0.017, lon + 0.23, 71000,           rotZ: 0.574f, rotW: 0.819f);
            // Apex — begin descent, nose tilting back
            b.AddPoint(t+130, lat + 0.018, lon + 0.26, 70200,           rotZ: 0.545f, rotW: 0.838f);
            b.AddPoint(t+140, lat + 0.019, lon + 0.29, 67000,           rotZ: 0.500f, rotW: 0.866f);
            b.AddPoint(t+160, lat + 0.021, lon + 0.35, 55000,           rotZ: 0.383f, rotW: 0.924f);
            b.AddPoint(t+180, lat + 0.023, lon + 0.42, 40000,           rotZ: 0.259f, rotW: 0.966f);
            b.AddPoint(t+210, lat + 0.026, lon + 0.52, 22000,           rotZ: 0.131f, rotW: 0.991f);
            b.AddPoint(t+240, lat + 0.028, lon + 0.62, 8000,            rotZ: 0.044f, rotW: 0.999f);
            // Parachute deploy at t+240, descent under canopy
            b.AddPoint(t+270, lat + 0.029, lon + 0.70, 1500,            rotZ: 0f,     rotW: 1f);
            b.AddPoint(t+300, lat + 0.03, lon + 0.75, 0,                rotZ: 0f,     rotW: 1f);

            // Engine events: SRB ignition at launch, shutdown at burnout
            b.AddPartEvent(t, 101111, 5, "solidBooster.sm.v2", value: 1f);       // EngineIgnited
            b.AddPartEvent(t + 30, 101111, 6, "solidBooster.sm.v2");             // EngineShutdown

            // Part event: SRB decouple after burnout
            b.AddPartEvent(t + 30, 101111, 0, "solidBooster.sm.v2");   // Decoupled

            // Ghost-only: visual fidelity without vessel spawn or crew reservation
            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket("Suborbital Arc", "Bill Kerman", pid: 33333333)
                    .AsLanded(lat + 0.03, lon + 0.75, 0));

            return b;
        }

        internal static RecordingBuilder KscPadDestroyed(double baseUT = 0)
        {
            // Edge case: vessel destroyed near KSC pad. No vessel snapshot on purpose.
            double t = baseUT + 150;
            var b = new RecordingBuilder("KSC Pad Destroyed");
            b.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);
            double lat = -0.0972;
            double lon = -74.5576;

            b.AddPoint(t + 0, lat, lon, 70, funds: 43429);
            b.AddPoint(t + 2, lat, lon, 95, funds: 43429);
            b.AddPoint(t + 4, lat, lon + 0.0002, 150, funds: 43429);
            b.AddPoint(t + 6, lat, lon + 0.0005, 210, funds: 43429);
            b.AddPoint(t + 8, lat, lon + 0.0008, 160, funds: 43429);
            b.AddPoint(t + 10, lat, lon + 0.0011, 90, funds: 43429);
            b.AddPoint(t + 12, lat, lon + 0.0012, 65, funds: 43429);

            // No snapshot intentionally to force destroyed/no-snapshot fallback path.
            b.WithTerminalState((int)TerminalState.Destroyed);
            return b;
        }

        internal static RecordingBuilder Orbit1(double baseUT = 0)
        {
            double t = baseUT + 180;
            var b = new RecordingBuilder("Orbit-1");
            double lat = -0.0972;
            double lon = -74.5575;

            // 11 ascent points with gravity-turn rotation
            b.AddPoint(t,     lat, lon, 77,                             rotZ: 0f,     rotW: 1f);
            b.AddPoint(t+50,  lat, lon + 0.005, 5000,                   rotZ: 0.131f, rotW: 0.991f);
            b.AddPoint(t+100, lat + 0.005, lon + 0.02, 15000,           rotZ: 0.259f, rotW: 0.966f);
            b.AddPoint(t+150, lat + 0.01, lon + 0.05, 30000,            rotZ: 0.383f, rotW: 0.924f);
            b.AddPoint(t+200, lat + 0.015, lon + 0.1, 45000,            rotZ: 0.500f, rotW: 0.866f);
            b.AddPoint(t+250, lat + 0.02, lon + 0.16, 58000,            rotZ: 0.588f, rotW: 0.809f);
            b.AddPoint(t+300, lat + 0.025, lon + 0.24, 68000,           rotZ: 0.643f, rotW: 0.766f);
            b.AddPoint(t+350, lat + 0.03, lon + 0.34, 75000,            rotZ: 0.683f, rotW: 0.731f);
            b.AddPoint(t+400, lat + 0.035, lon + 0.46, 79000,           rotZ: 0.700f, rotW: 0.714f);
            b.AddPoint(t+450, lat + 0.04, lon + 0.55, 80000,            rotZ: 0.707f, rotW: 0.707f);
            // Engine staging at t+450 — orbit insertion burn complete
            b.AddPoint(t+500, lat + 0.045, lon + 0.60, 80000,           rotZ: 0.707f, rotW: 0.707f);

            // Engine events: liquid engine ignition at launch, shutdown before staging
            b.AddPartEvent(t, 102222, 5, "liquidEngine", value: 1f);             // EngineIgnited
            b.AddPartEvent(t + 450, 102222, 6, "liquidEngine");                  // EngineShutdown

            // Part event: engine stage separation before orbit
            // VesselSnapshotBuilder part uids: 100000 (pod), 101111 (tank), 102222 (engine)
            b.AddPartEvent(t + 450, 102222, 0, "liquidEngine");  // Decoupled

            // Orbit segment starts at last ascent point
            double segStart = t + 500;
            double segEnd = t + 3000;
            b.AddOrbitSegment(segStart, segEnd,
                inc: 28.5, ecc: 0.001, sma: 700000,
                lan: 90, argPe: 45, mna: 0, epoch: segStart,
                body: "Kerbin",
                ofrY: 1f);

            // Multi-part vessel: command pod + fuel tank + engine (Y-up positions)
            b.WithVesselSnapshot(
                VesselSnapshotBuilder.CrewedShip("Orbit-1", "Bill Kerman", pid: 12345678)
                    .AddPart("fuelTank", position: "0,-0.75,0")
                    .AddPart("liquidEngine", position: "0,-1.5,0")
                    .AsOrbiting(sma: 700000, ecc: 0.001, inc: 28.5,
                        lan: 90, argPe: 45, mna: 0, epoch: segStart));

            return b;
        }

        internal static RecordingBuilder CloseSpawnConflict(double baseUT = 0)
        {
            // Edge case: landed vessel very near KSC to exercise spawn offset logic.
            double t = baseUT + 210;
            var b = new RecordingBuilder("Close Spawn Conflict");
            b.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);
            double lat = -0.09718;
            double lon = -74.55755;

            b.AddPoint(t + 0, lat, lon, 70);
            b.AddPoint(t + 4, lat + 0.00002, lon + 0.00002, 70);
            b.AddPoint(t + 8, lat + 0.00003, lon + 0.00003, 70);
            b.AddPoint(t + 12, lat + 0.00003, lon + 0.00003, 70);

            b.WithVesselSnapshot(
                VesselSnapshotBuilder.FleaRocket("Close Spawn Conflict", "Jebediah Kerman", pid: 44444444)
                    .AsLanded(lat + 0.00003, lon + 0.00003, 70));
            b.WithTerrainHeightAtEnd(65.0);

            return b;
        }

        internal static RecordingBuilder IslandProbe(double baseUT = 0)
        {
            double t = baseUT + 240;
            var b = new RecordingBuilder("Island Probe");
            b.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);
            double startLat = -0.0972;
            double startLon = -74.5575;
            double endLat = -1.52;
            double endLon = -71.97;

            b.AddPoint(t,     startLat, startLon, 77);
            b.AddPoint(t+10,  startLat, startLon, 200);
            b.AddPoint(t+20,  -0.15, -74.40, 400);
            b.AddPoint(t+30,  -0.25, -74.20, 600);
            b.AddPoint(t+40,  -0.40, -73.95, 800);
            b.AddPoint(t+50,  -0.55, -73.70, 900);
            b.AddPoint(t+60,  -0.70, -73.45, 950);
            b.AddPoint(t+70,  -0.82, -73.20, 1000);
            b.AddPoint(t+80,  -0.93, -72.95, 1000);
            b.AddPoint(t+90,  -1.03, -72.70, 1000);
            b.AddPoint(t+100, -1.12, -72.50, 1000);
            b.AddPoint(t+110, -1.20, -72.30, 950);
            b.AddPoint(t+120, -1.28, -72.15, 900);
            b.AddPoint(t+130, -1.34, -72.05, 800);
            b.AddPoint(t+140, -1.39, -71.98, 600);
            b.AddPoint(t+150, -1.43, -71.97, 400);
            b.AddPoint(t+160, -1.47, -71.97, 200);
            b.AddPoint(t+170, -1.50, -71.97, 80);
            b.AddPoint(t+175, -1.51, -71.97, 50);
            b.AddPoint(t+180, endLat, endLon, 40);

            b.WithVesselSnapshot(
                VesselSnapshotBuilder.FleaRocket("Island Probe", "Valentina Kerman", pid: 87654321)
                    .AsLanded(endLat, endLon, 40));
            b.WithTerrainHeightAtEnd(35.0);

            return b;
        }

        internal static RecordingBuilder PipelineOutlierKraken(double baseUT = 0)
        {
            // Phase 8 manual fixture: a mostly smooth atmospheric section with
            // one single-tick >2.5 km position spike. The immediate return-to-
            // path sample is also bubble-rejected, leaving 10/12 clean samples
            // so the spline can still fit and the cluster bit stays below the
            // 20% section-wide warning threshold.
            double t = baseUT + 260;
            double baseLat = -0.0972;
            double baseLon = -74.5575;
            double baseAlt = 900.0;
            Quaternion rot = new Quaternion(KscRotX, KscRotY, KscRotZ, KscRotW);

            var frames = new List<TrajectoryPoint>();
            var b = new RecordingBuilder("Pipeline Outlier Kraken")
                .WithRecordingId("pipeline-outlier-kraken")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);

            for (int i = 0; i < 12; i++)
            {
                double ut = t + i;
                double lat = baseLat + i * 0.00001;
                double lon = baseLon + i * 0.00001;
                double alt = baseAlt + i * 5.0;
                if (i == 5)
                {
                    lat = baseLat + 0.25;
                    lon = baseLon + 0.25;
                    alt = baseAlt + 300.0;
                }

                b.AddPoint(ut, lat, lon, alt);
                frames.Add(new TrajectoryPoint
                {
                    ut = ut,
                    latitude = lat,
                    longitude = lon,
                    altitude = alt,
                    rotation = rot,
                    velocity = Vector3.zero,
                    bodyName = "Kerbin",
                    recordedGroundClearance = double.NaN
                });
            }

            b.AddTrackSection(
                SegmentEnvironment.Atmospheric,
                ReferenceFrame.Absolute,
                TrackSectionSource.Active,
                t,
                t + 11.0,
                frames,
                new List<OrbitSegment>(),
                sampleRateHz: 1.0f);
            return b;
        }

        [Fact]
        public void PipelineOutlierKrakenFixture_ClassifiesBubbleSpikeWithoutCluster()
        {
            RecordingBuilder builder = PipelineOutlierKraken(baseUT: 1000.0);
            Assert.Equal("pipeline-outlier-kraken", builder.GetRecordingId());

            var rec = new Recording
            {
                RecordingId = builder.GetRecordingId(),
                TrackSections = builder.GetTrackSections()
            };
            OutlierFlags flags = OutlierClassifier.Classify(rec, 0, OutlierThresholds.Default);

            Assert.Equal(2, flags.RejectedCount);
            Assert.True(flags.IsRejected(5));
            Assert.True(flags.IsRejected(6));
            Assert.Equal(
                (byte)OutlierClassifier.ClassifierBit.BubbleRadius,
                (byte)(flags.ClassifierMask & (byte)OutlierClassifier.ClassifierBit.BubbleRadius));
            Assert.Equal(
                0,
                flags.ClassifierMask & (byte)OutlierClassifier.ClassifierBit.Cluster);
        }

        internal static RecordingBuilder[] EvaBoardChain(double baseUT = 0)
        {
            string chainId = "chain-eva-board-test";
            double t = baseUT + 270;
            double baseLat = -0.0972;
            double baseLon = -74.5575;

            // Segment 0: Vessel launch, 30s — FleaRocket with Jeb
            var seg0 = new RecordingBuilder("Flea Chain")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithRecordingId("chain-seg0")
                .WithChainId(chainId)
                .WithChainIndex(0);

            seg0.AddPoint(t,    baseLat, baseLon,          77);
            seg0.AddPoint(t+5,  baseLat, baseLon + 0.0003, 150);
            seg0.AddPoint(t+10, baseLat, baseLon + 0.0008, 280);
            seg0.AddPoint(t+15, baseLat, baseLon + 0.0014, 350);
            seg0.AddPoint(t+20, baseLat, baseLon + 0.0020, 300);
            seg0.AddPoint(t+25, baseLat, baseLon + 0.0025, 200);
            seg0.AddPoint(t+30, baseLat, baseLon + 0.0028, 100);

            // Engine events: SRB ignition and burnout
            seg0.AddPartEvent(t, 101111, 5, "solidBooster.sm.v2", value: 1f);
            seg0.AddPartEvent(t + 15, 101111, 6, "solidBooster.sm.v2");
            seg0.AddPartEvent(t + 15, 101111, 0, "solidBooster.sm.v2"); // Decouple

            // Ghost-only (mid-chain — no VesselSnapshot)
            seg0.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket("Flea Chain", "Jebediah Kerman", pid: 66666666)
                    .AsLanded(baseLat, baseLon + 0.0028, 100));

            // Segment 1: EVA walk, 20s — Jeb walks from vessel landing point
            double evaLon = baseLon + 0.0028;
            var seg1 = new RecordingBuilder("Jebediah Kerman")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithRecordingId("chain-seg1")
                .WithChainId(chainId)
                .WithChainIndex(1)
                .WithParentRecordingId("chain-seg0")
                .WithEvaCrewName("Jebediah Kerman");

            seg1.AddPoint(t + 30, baseLat, evaLon,          100); // boundary anchor
            seg1.AddPoint(t + 35, baseLat, evaLon + 0.0002, 95);
            seg1.AddPoint(t + 40, baseLat, evaLon + 0.0004, 85);
            seg1.AddPoint(t + 45, baseLat, evaLon + 0.0006, 77);
            seg1.AddPoint(t + 50, baseLat, evaLon + 0.0008, 70);

            // Ghost-only (EVA mid-chain)
            seg1.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.EvaKerbal("Jebediah Kerman", pid: 77777777)
                    .AsLanded(baseLat, evaLon + 0.0008, 70));

            // Segment 2: Vessel resume, 20s — back on FleaRocket
            double resumeLon = evaLon + 0.0008;
            var seg2 = new RecordingBuilder("Flea Chain")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithRecordingId("chain-seg2")
                .WithChainId(chainId)
                .WithChainIndex(2)
                .WithParentRecordingId("chain-seg1");

            seg2.AddPoint(t + 50, baseLat, resumeLon,          70);  // boundary anchor
            seg2.AddPoint(t + 55, baseLat, resumeLon + 0.0003, 150);
            seg2.AddPoint(t + 60, baseLat, resumeLon + 0.0008, 250);
            seg2.AddPoint(t + 65, baseLat, resumeLon + 0.0012, 200);
            seg2.AddPoint(t + 70, baseLat, resumeLon + 0.0015, 100);

            // Final segment: has VesselSnapshot (spawns!)
            seg2.WithVesselSnapshot(
                VesselSnapshotBuilder.FleaRocket("Flea Chain", "Jebediah Kerman", pid: 66666666)
                    .AsLanded(baseLat, resumeLon + 0.0015, 100));
            seg2.WithTerrainHeightAtEnd(65.0);

            return new[] { seg0, seg1, seg2 };
        }

        /// <summary>
        /// 2-segment V→EVA chain based on real test flight: FleaRocket launches,
        /// arcs ~1km east, lands, then Bill goes EVA and walks ~25m.
        /// Ghost-only (no VesselSnapshot) — tests chain ghost playback and holding.
        /// </summary>
        internal static RecordingBuilder[] EvaWalkChain(double baseUT = 0)
        {
            string chainId = "chain-eva-walk-test";
            double t = baseUT + 350;
            double baseLat = -0.0972;
            double baseLon = -74.5575;

            // Segment 0: Vessel flight — FleaRocket launch, arc east, land ~1km away (75s)
            var seg0 = new RecordingBuilder("Landing Craft")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithRecordingId("chain-walk-seg0")
                .WithChainId(chainId)
                .WithChainIndex(0);

            // Launch phase — vertical then tilting east
            seg0.AddPoint(t,      baseLat, baseLon,            77);
            seg0.AddPoint(t + 3,  baseLat, baseLon + 0.0002,   120);
            seg0.AddPoint(t + 6,  baseLat, baseLon + 0.0006,   200);
            seg0.AddPoint(t + 9,  baseLat, baseLon + 0.0012,   300);
            seg0.AddPoint(t + 12, baseLat, baseLon + 0.0020,   390);
            seg0.AddPoint(t + 15, baseLat, baseLon + 0.0030,   453); // apex
            // Descent
            seg0.AddPoint(t + 20, baseLat, baseLon + 0.0042,   420);
            seg0.AddPoint(t + 25, baseLat, baseLon + 0.0054,   360);
            seg0.AddPoint(t + 30, baseLat, baseLon + 0.0064,   290);
            seg0.AddPoint(t + 35, baseLat, baseLon + 0.0072,   220);
            seg0.AddPoint(t + 40, baseLat, baseLon + 0.0079,   160);
            seg0.AddPoint(t + 45, baseLat, baseLon + 0.0084,   110);
            seg0.AddPoint(t + 50, baseLat - 0.0005, baseLon + 0.0088, 80);
            // Parachute descent — slow final approach (KSC terrain ~67-69m)
            seg0.AddPoint(t + 55, baseLat - 0.0008, baseLon + 0.0091, 75);
            seg0.AddPoint(t + 60, baseLat - 0.0012, baseLon + 0.0093, 72);
            seg0.AddPoint(t + 65, baseLat - 0.0014, baseLon + 0.0094, 70);
            seg0.AddPoint(t + 70, baseLat - 0.0016, baseLon + 0.0095, 69);
            seg0.AddPoint(t + 75, baseLat - 0.0016, baseLon + 0.0095, 69); // landed

            // Engine events: SRB ignition and burnout
            seg0.AddPartEvent(t, 101111, 5, "solidBooster.sm.v2", value: 1f);
            seg0.AddPartEvent(t + 12, 101111, 6, "solidBooster.sm.v2");
            seg0.AddPartEvent(t + 12, 101111, 0, "solidBooster.sm.v2"); // Decouple
            seg0.AddPartEvent(t + 40, 102222, 2, "parachuteSingle");    // ParachuteDeployed

            // Continuation keeps VesselSnapshot — vessel spawns at landing position at chain end
            double landLat = baseLat - 0.0016;
            double landLon = baseLon + 0.0095;
            seg0.WithVesselSnapshot(
                VesselSnapshotBuilder.FleaRocket("Landing Craft", "Bill Kerman", pid: 88888888)
                    .AsLanded(landLat, landLon, 69));
            seg0.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket("Landing Craft", "Bill Kerman", pid: 88888888)
                    .AsLanded(landLat, landLon, 69));
            seg0.WithTerrainHeightAtEnd(65.0);

            // Segment 1: EVA walk — Bill walks ~25m from landing point (25s)
            var seg1 = new RecordingBuilder("Bill Kerman")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithRecordingId("chain-walk-seg1")
                .WithChainId(chainId)
                .WithChainIndex(1)
                .WithParentRecordingId("chain-walk-seg0")
                .WithEvaCrewName("Bill Kerman");

            // Boundary anchor — same position as vessel's final point
            seg1.AddPoint(t + 75, landLat,           landLon,            69);
            seg1.AddPoint(t + 80, landLat - 0.0001,  landLon + 0.0001,  69);
            seg1.AddPoint(t + 85, landLat - 0.0002,  landLon + 0.0002,  69);
            seg1.AddPoint(t + 90, landLat - 0.0003,  landLon + 0.0002,  69);
            seg1.AddPoint(t + 95, landLat - 0.0003,  landLon + 0.0003,  69);
            seg1.AddPoint(t + 100, landLat - 0.0004, landLon + 0.0003,  69);

            // Ghost-only EVA snapshot
            seg1.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.EvaKerbal("Bill Kerman", pid: 99999999)
                    .AsLanded(landLat - 0.0004, landLon + 0.0003, 69));

            return new[] { seg0, seg1 };
        }

        /// <summary>
        /// 3-segment atmosphere boundary chain: atmo ascent → exo coast → atmo reentry.
        /// Tests SegmentPhase/SegmentBodyName serialization and chain grouping in UI.
        /// </summary>
        internal static RecordingBuilder[] KerbinAscentChain(double baseUT = 0)
        {
            string chainId = "chain-atmo-split-test";
            double t = baseUT + 430;
            double baseLat = -0.0972;
            double baseLon = -74.5575;

            // Segment 0: Atmospheric ascent (0-60s, 77m → 71000m)
            var seg0 = new RecordingBuilder("Kerbin Ascent")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithRecordingId("chain-atmo-seg0")
                .WithChainId(chainId)
                .WithChainIndex(0)
                .WithSegmentPhase("atmo")
                .WithSegmentBodyName("Kerbin");

            seg0.AddPoint(t,      baseLat, baseLon,            77);
            seg0.AddPoint(t + 10, baseLat, baseLon + 0.001,    5000);
            seg0.AddPoint(t + 20, baseLat, baseLon + 0.003,    15000);
            seg0.AddPoint(t + 30, baseLat, baseLon + 0.007,    30000);
            seg0.AddPoint(t + 40, baseLat, baseLon + 0.012,    50000);
            seg0.AddPoint(t + 50, baseLat, baseLon + 0.018,    65000);
            seg0.AddPoint(t + 60, baseLat, baseLon + 0.025,    71000); // boundary crossing

            seg0.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket("Kerbin Ascent", "Valentina Kerman", pid: 77000000)
                    .AsLanded(baseLat, baseLon, 77));

            // Segment 1: Exo-atmospheric coast (60-120s, 71000m → 80000m → 71000m)
            var seg1 = new RecordingBuilder("Kerbin Ascent")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithRecordingId("chain-atmo-seg1")
                .WithChainId(chainId)
                .WithChainIndex(1)
                .WithParentRecordingId("chain-atmo-seg0")
                .WithSegmentPhase("exo")
                .WithSegmentBodyName("Kerbin");

            seg1.AddPoint(t + 60,  baseLat, baseLon + 0.025,  71000); // boundary anchor
            seg1.AddPoint(t + 70,  baseLat, baseLon + 0.032,  75000);
            seg1.AddPoint(t + 80,  baseLat, baseLon + 0.040,  80000); // apoapsis
            seg1.AddPoint(t + 90,  baseLat, baseLon + 0.048,  78000);
            seg1.AddPoint(t + 100, baseLat, baseLon + 0.055,  74000);
            seg1.AddPoint(t + 110, baseLat, baseLon + 0.062,  72000);
            seg1.AddPoint(t + 120, baseLat, baseLon + 0.068,  71000); // re-entry boundary

            seg1.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket("Kerbin Ascent", "Valentina Kerman", pid: 77000000)
                    .AsLanded(baseLat, baseLon, 77));

            // Segment 2: Atmospheric reentry (120-180s, 71000m → 55m landed)
            var seg2 = new RecordingBuilder("Kerbin Ascent")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithRecordingId("chain-atmo-seg2")
                .WithChainId(chainId)
                .WithChainIndex(2)
                .WithParentRecordingId("chain-atmo-seg1")
                .WithSegmentPhase("atmo")
                .WithSegmentBodyName("Kerbin");

            double landLat = baseLat + 0.005;
            double landLon = baseLon + 0.075;
            seg2.AddPoint(t + 120, baseLat,           baseLon + 0.068, 71000); // boundary anchor
            seg2.AddPoint(t + 130, baseLat + 0.001,   baseLon + 0.070, 55000);
            seg2.AddPoint(t + 140, baseLat + 0.002,   baseLon + 0.072, 35000);
            seg2.AddPoint(t + 150, baseLat + 0.003,   baseLon + 0.073, 15000);
            seg2.AddPoint(t + 160, baseLat + 0.004,   baseLon + 0.074, 5000);
            seg2.AddPoint(t + 170, landLat - 0.0005,  landLon - 0.0005, 500);
            seg2.AddPoint(t + 180, landLat,            landLon,          55); // landed

            seg2.WithVesselSnapshot(
                VesselSnapshotBuilder.FleaRocket("Kerbin Ascent", "Valentina Kerman", pid: 77000000)
                    .AsLanded(landLat, landLon, 55));
            seg2.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket("Kerbin Ascent", "Valentina Kerman", pid: 77000000)
                    .AsLanded(baseLat, baseLon, 77));
            seg2.WithTerrainHeightAtEnd(55.0);

            return new[] { seg0, seg1, seg2 };
        }

        /// <summary>
        /// 4-segment chain: Kerbin atmo → Kerbin exo → Mun space → Kerbin exo (return).
        /// Tests SOI-change auto-split with orbit segments at the Mun.
        /// </summary>
        internal static RecordingBuilder[] KerbinMunTransfer(double baseUT = 0)
        {
            string chainId = "chain-mun-transfer-test";
            double t = baseUT + 630;
            double baseLat = -0.0972;
            double baseLon = -74.5575;

            // Segment 0: Atmospheric ascent (0-60s)
            var seg0 = new RecordingBuilder("Mun Transfer")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithRecordingId("chain-mun-seg0")
                .WithChainId(chainId)
                .WithChainIndex(0)
                .WithSegmentPhase("atmo")
                .WithSegmentBodyName("Kerbin");

            seg0.AddPoint(t,      baseLat, baseLon,            77);
            seg0.AddPoint(t + 20, baseLat, baseLon + 0.003,    25000);
            seg0.AddPoint(t + 40, baseLat, baseLon + 0.012,    55000);
            seg0.AddPoint(t + 60, baseLat, baseLon + 0.025,    71000);

            seg0.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket("Mun Transfer", "Bill Kerman", pid: 88000000)
                    .AsLanded(baseLat, baseLon, 77));

            // Segment 1: Kerbin exo — coast to Mun SOI (60-300s, with orbit segment)
            var seg1 = new RecordingBuilder("Mun Transfer")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithRecordingId("chain-mun-seg1")
                .WithChainId(chainId)
                .WithChainIndex(1)
                .WithParentRecordingId("chain-mun-seg0")
                .WithSegmentPhase("exo")
                .WithSegmentBodyName("Kerbin");

            seg1.AddPoint(t + 60,  baseLat, baseLon + 0.025, 71000);
            seg1.AddPoint(t + 80,  baseLat, baseLon + 0.04,  100000);
            seg1.AddPoint(t + 100, baseLat, baseLon + 0.06,  150000);
            // Orbit segment for coast phase
            seg1.AddOrbitSegment(t + 100, t + 300,
                inc: 0, ecc: 0.7, sma: 3000000,
                lan: 0, argPe: 0, mna: 0.5, epoch: t + 100,
                body: "Kerbin");
            seg1.AddPoint(t + 300, 5.0, -60.0, 500000); // approaching Mun SOI

            seg1.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket("Mun Transfer", "Bill Kerman", pid: 88000000)
                    .AsLanded(baseLat, baseLon, 77));

            // Segment 2: Mun space — orbit the Mun (300-500s)
            var seg2 = new RecordingBuilder("Mun Transfer")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithRecordingId("chain-mun-seg2")
                .WithChainId(chainId)
                .WithChainIndex(2)
                .WithParentRecordingId("chain-mun-seg1")
                .WithSegmentPhase("space")
                .WithSegmentBodyName("Mun");

            seg2.AddPoint(t + 300, 0.0, 0.0, 50000, body: "Mun");
            // Orbit segment around the Mun
            seg2.AddOrbitSegment(t + 300, t + 500,
                inc: 5, ecc: 0.01, sma: 250000,
                lan: 0, argPe: 90, mna: 0, epoch: t + 300,
                body: "Mun");
            seg2.AddPoint(t + 500, 0.0, 90.0, 50000, body: "Mun");

            seg2.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket("Mun Transfer", "Bill Kerman", pid: 88000000)
                    .AsLanded(baseLat, baseLon, 77));

            // Segment 3: Return to Kerbin exo (500-700s)
            var seg3 = new RecordingBuilder("Mun Transfer")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithRecordingId("chain-mun-seg3")
                .WithChainId(chainId)
                .WithChainIndex(3)
                .WithParentRecordingId("chain-mun-seg2")
                .WithSegmentPhase("exo")
                .WithSegmentBodyName("Kerbin");

            seg3.AddPoint(t + 500, 5.0, -60.0, 500000);
            seg3.AddOrbitSegment(t + 500, t + 700,
                inc: 0, ecc: 0.8, sma: 4000000,
                lan: 0, argPe: 180, mna: 2.5, epoch: t + 500,
                body: "Kerbin");
            seg3.AddPoint(t + 700, baseLat + 1.0, baseLon + 2.0, 100000);

            seg3.WithVesselSnapshot(
                VesselSnapshotBuilder.FleaRocket("Mun Transfer", "Bill Kerman", pid: 88000000)
                    .AsOrbiting(sma: 4000000, ecc: 0.8, inc: 0));
            seg3.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket("Mun Transfer", "Bill Kerman", pid: 88000000)
                    .AsLanded(baseLat, baseLon, 77));

            return new[] { seg0, seg1, seg2, seg3 };
        }

        internal static RecordingBuilder TruncatedPlaneCruise(double baseUT = 0)
        {
            double t = baseUT + 760;
            double lat = -0.115;
            double lon = -74.30;
            var b = new RecordingBuilder("Truncated Plane Cruise");
            b.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);

            b.AddPoint(t + 0, lat, lon, 3000);
            b.AddPoint(t + 5, lat + 0.003, lon + 0.060, 3050);
            b.AddPoint(t + 10, lat + 0.006, lon + 0.120, 3090);
            b.AddPoint(t + 15, lat + 0.009, lon + 0.180, 3120);
            b.AddPoint(t + 20, lat + 0.012, lon + 0.240, 3140);
            b.AddPoint(t + 25, lat + 0.015, lon + 0.300, 3160);

            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket("Truncated Plane Cruise", "Jebediah Kerman", pid: 88110001)
                    .AsLanded(lat + 0.015, lon + 0.300, 3160));

            return b;
        }

        internal static RecordingBuilder TruncatedSuborbitalRecording(double baseUT = 0)
        {
            double t = baseUT + 820;
            double lat = -0.0972;
            double lon = -74.5575;
            var b = new RecordingBuilder("Truncated Suborbital Recording");
            b.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);

            b.AddPoint(t + 0, lat, lon, 15000);
            b.AddPoint(t + 20, lat + 0.004, lon + 0.040, 32000);
            b.AddPoint(t + 40, lat + 0.008, lon + 0.090, 52000);
            b.AddPoint(t + 60, lat + 0.011, lon + 0.145, 64500);
            b.AddPoint(t + 80, lat + 0.013, lon + 0.190, 70500);
            b.AddOrbitSegment(t + 80, t + 260,
                inc: 4.0, ecc: 0.78, sma: 980000,
                lan: 90, argPe: 45, mna: 0.2, epoch: t + 80,
                body: "Kerbin");

            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket("Truncated Suborbital Recording", "Valentina Kerman", pid: 88110002)
                    .AsLanded(lat + 0.013, lon + 0.190, 70500));

            return b;
        }

        internal static RecordingBuilder TruncatedHyperbolicRecording(double baseUT = 0)
        {
            double t = baseUT + 900;
            double lat = -0.020;
            double lon = -72.800;
            var b = new RecordingBuilder("Truncated Hyperbolic Recording");
            b.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);

            b.AddPoint(t + 0, lat, lon, 82000);
            b.AddPoint(t + 30, lat + 0.010, lon + 0.150, 130000);
            b.AddPoint(t + 60, lat + 0.020, lon + 0.320, 210000);
            b.AddPoint(t + 90, lat + 0.028, lon + 0.520, 320000);
            b.AddOrbitSegment(t + 60, t + 3600,
                inc: 7.0, ecc: 1.12, sma: -4500000,
                lan: 105, argPe: 15, mna: 0.1, epoch: t + 60,
                body: "Kerbin");

            b.WithVesselSnapshot(
                VesselSnapshotBuilder.FleaRocket("Truncated Hyperbolic Recording", "Bob Kerman", pid: 88110003)
                    .AsOrbiting(sma: 700000, ecc: 0.001, inc: 7.0, lan: 105, argPe: 15, mna: 0.1, epoch: t + 60));

            return b;
        }

        internal static RecordingBuilder TruncatedMunFlybyRecording(double baseUT = 0)
        {
            double t = baseUT + 980;
            double lat = -0.010;
            double lon = -69.500;
            var b = new RecordingBuilder("Truncated Mun Flyby Recording");
            b.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);

            b.AddPoint(t + 0, lat, lon, 90000);
            b.AddPoint(t + 40, lat + 0.020, lon + 0.220, 180000);
            b.AddPoint(t + 80, lat + 0.050, lon + 0.480, 320000);
            b.AddPoint(t + 120, lat + 0.090, lon + 0.760, 510000);
            b.AddOrbitSegment(t + 60, t + 2100,
                inc: 5.0, ecc: 0.92, sma: 4200000,
                lan: 75, argPe: 20, mna: 0.4, epoch: t + 60,
                body: "Kerbin");

            b.WithVesselSnapshot(
                VesselSnapshotBuilder.FleaRocket("Truncated Mun Flyby Recording", "Bill Kerman", pid: 88110004)
                    .AsOrbiting(sma: 4200000, ecc: 0.92, inc: 5.0, lan: 75, argPe: 20, mna: 0.4, epoch: t + 60));

            return b;
        }

        internal static RecordingBuilder TruncatedMunImpactRecording(double baseUT = 0)
        {
            double t = baseUT + 1060;
            double lat = 0.0;
            double lon = 30.0;
            var b = new RecordingBuilder("Truncated Mun Impact Recording");
            b.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);

            b.AddPoint(t + 0, lat, lon, 45000, body: "Mun");
            b.AddPoint(t + 20, lat + 0.004, lon + 0.080, 32000, body: "Mun");
            b.AddPoint(t + 40, lat + 0.008, lon + 0.150, 18000, body: "Mun");
            b.AddPoint(t + 60, lat + 0.011, lon + 0.210, 12000, body: "Mun");
            b.AddOrbitSegment(t + 20, t + 180,
                inc: 2.0, ecc: 0.12, sma: 185000,
                lan: 25, argPe: 110, mna: 0.3, epoch: t + 20,
                body: "Mun");

            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket("Truncated Mun Impact Recording", "Bill Kerman", pid: 88110005)
                    .AsLanded(lat + 0.011, lon + 0.210, 12000));

            return b;
        }

        /// <summary>
        /// Steep reentry capsule descending over the sea east of KSC toward the island.
        /// High speed + mid-atmosphere density produces bright reentry FX trail.
        /// </summary>
        internal static RecordingBuilder ReentryEast(double baseUT = 0)
        {
            double t = baseUT;
            var b = new RecordingBuilder("Reentry East");
            b.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);

            // 70km → splashdown, heading east over sea toward island
            b.AddPoint(t,      -0.35, -74.20, 70000);
            b.AddPoint(t + 8,  -0.38, -73.80, 62000);
            b.AddPoint(t + 16, -0.42, -73.35, 52000);
            b.AddPoint(t + 24, -0.47, -72.90, 42000);
            b.AddPoint(t + 32, -0.52, -72.50, 33000);
            b.AddPoint(t + 40, -0.57, -72.20, 25000);
            b.AddPoint(t + 48, -0.62, -71.98, 18000);
            b.AddPoint(t + 56, -0.66, -71.82, 12000);
            b.AddPoint(t + 66, -0.71, -71.70, 6000);
            b.AddPoint(t + 76, -0.75, -71.64, 2000);
            b.AddPoint(t + 90, -0.80, -71.60, 0);

            // Parachute deploy during slow descent
            b.AddPartEvent(t + 66, 102222, 2, "parachuteSingle"); // ParachuteDeployed

            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.ReentryCapsule("Reentry East", "Jebediah Kerman", pid: 90000001)
                    .AsLanded(-0.80, -71.60, 0));

            return b;
        }

        /// <summary>
        /// Shallow-angle reentry capsule on a long arc over the sea.
        /// More horizontal travel produces a longer, more gradual reentry trail.
        /// </summary>
        internal static RecordingBuilder ReentryShallow(double baseUT = 0)
        {
            double t = baseUT;
            var b = new RecordingBuilder("Reentry Shallow");
            b.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);

            // 68km → splashdown, shallow descent angle
            b.AddPoint(t,       -0.20, -74.30, 68000);
            b.AddPoint(t + 10,  -0.24, -73.80, 62000);
            b.AddPoint(t + 20,  -0.30, -73.25, 54000);
            b.AddPoint(t + 30,  -0.37, -72.70, 46000);
            b.AddPoint(t + 40,  -0.45, -72.20, 38000);
            b.AddPoint(t + 50,  -0.53, -71.80, 30000);
            b.AddPoint(t + 60,  -0.60, -71.50, 23000);
            b.AddPoint(t + 70,  -0.66, -71.28, 17000);
            b.AddPoint(t + 80,  -0.72, -71.12, 12000);
            b.AddPoint(t + 90,  -0.77, -71.00, 8000);
            b.AddPoint(t + 105, -0.83, -70.92, 3000);
            b.AddPoint(t + 120, -0.88, -70.88, 0);

            // Parachute deploy
            b.AddPartEvent(t + 90, 102222, 2, "parachuteSingle"); // ParachuteDeployed

            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.ReentryCapsule("Reentry Shallow", "Bill Kerman", pid: 90000002)
                    .AsLanded(-0.88, -70.88, 0));

            return b;
        }

        /// <summary>
        /// Reentry capsule approaching from the north, arcing south toward the island.
        /// Different visual angle from the east-heading trajectories.
        /// </summary>
        internal static RecordingBuilder ReentrySouth(double baseUT = 0)
        {
            double t = baseUT;
            var b = new RecordingBuilder("Reentry South");
            b.WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);

            // 65km → splashdown, heading south over sea toward island
            b.AddPoint(t,      0.20,  -73.20, 65000);
            b.AddPoint(t + 8,  0.05,  -73.10, 57000);
            b.AddPoint(t + 16, -0.12, -73.00, 48000);
            b.AddPoint(t + 24, -0.30, -72.88, 39000);
            b.AddPoint(t + 32, -0.48, -72.75, 30000);
            b.AddPoint(t + 40, -0.65, -72.62, 22000);
            b.AddPoint(t + 50, -0.85, -72.45, 14000);
            b.AddPoint(t + 60, -1.00, -72.30, 7000);
            b.AddPoint(t + 72, -1.12, -72.18, 2500);
            b.AddPoint(t + 90, -1.22, -72.10, 0);

            // Parachute deploy
            b.AddPartEvent(t + 60, 102222, 2, "parachuteSingle"); // ParachuteDeployed

            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.ReentryCapsule("Reentry South", "Valentina Kerman", pid: 90000003)
                    .AsLanded(-1.22, -72.10, 0));

            return b;
        }

        /// <summary>
        /// Generalized helper for building a static-trajectory, looping showcase recording
        /// that toggles a pair of part events every 3 seconds. Used for lights, deployables,
        /// gear, cargo bays, engines, and deployed science fixtures.
        /// </summary>
        private static RecordingBuilder BuildPartShowcaseRecording(
            double baseUT, string vesselName, string partName, int rowIndex,
            double distanceFromPadMeters, PartEventType onEvent, PartEventType offEvent,
            uint pidBase, uint evtPid, float eventValue = 0f, int moduleIndex = 0,
            Action<ConfigNode> configureGhostPartNode = null,
            double firstEventOffsetSeconds = 3.0,
            double onDurationSeconds = 3.0,
            double offDurationSeconds = 3.0,
            string companionPartName = null,
            string companionPartPosition = null,
            string companionPartRotation = null,
            double rowOffsetMeters = 0.0,
            double distanceOffsetMeters = 0.0,
            PartEventType? innerOnEvent = null,
            PartEventType? innerOffEvent = null)
        {
            double t = baseUT + 30;
            ShowcasePosition(rowIndex, distanceFromPadMeters, out double lat, out double lon, out double alt,
                rowOffsetMeters, distanceOffsetMeters);
            alt += ShowcaseAltitudeOffset(partName);

            var b = new RecordingBuilder(vesselName)
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithLoopPlayback(loop: true, intervalSeconds: 0.0)
                .WithRecordingGroup("Part Showcases");

            // Static trajectory (24s) so the visual focus is part event playback.
            for (int i = 0; i <= 8; i++)
                b.AddPoint(t + (i * 3), lat, lon, alt);

            // Toggle events across the clip. Category builders can bias on/off timing.
            double eventOffset = firstEventOffsetSeconds;
            double onStep = onDurationSeconds > 0 ? onDurationSeconds : 3.0;
            double offStep = offDurationSeconds > 0 ? offDurationSeconds : 3.0;
            // An optional INNER pair nests inside each on-span (MINE-0: a drill or ISRU
            // starts its converter after it deploys and stops it before it retracts), so
            // the events stay in UT order: on, inner-on, inner-off, off.
            bool nested = innerOnEvent.HasValue && innerOffEvent.HasValue
                && onStep > ShowcaseInnerLeadSeconds + ShowcaseInnerTrailSeconds;
            bool on = true;
            for (int evtIndex = 0; evtIndex < 8; evtIndex++)
            {
                if (!on && nested)
                    b.AddPartEvent(t + eventOffset - ShowcaseInnerTrailSeconds, evtPid,
                        (int)innerOffEvent.Value, partName, 0f, moduleIndex);
                b.AddPartEvent(
                    t + eventOffset,
                    pid: evtPid,
                    type: on ? (int)onEvent : (int)offEvent,
                    partName: partName,
                    value: on ? eventValue : 0f,
                    moduleIndex: moduleIndex);
                if (on && nested)
                    b.AddPartEvent(t + eventOffset + ShowcaseInnerLeadSeconds, evtPid,
                        (int)innerOnEvent.Value, partName, 0f, moduleIndex);
                eventOffset += on ? onStep : offStep;
                on = !on;
            }

            // rotY(-90°): upright fixture facing east (away from pad).
            var snapshotBuilder = new VesselSnapshotBuilder()
                .WithName(vesselName)
                .WithPersistentId((uint)(pidBase + rowIndex))
                .AddPart(partName, rotation: "0,-0.7071068,0,0.7071068");

            if (!string.IsNullOrEmpty(companionPartName))
            {
                snapshotBuilder.AddPart(
                    companionPartName,
                    position: companionPartPosition ?? "2.25,0,0",
                    rotation: companionPartRotation ?? "0,0.7071068,0,0.7071068",
                    parentIndex: 0);
            }

            var snap = snapshotBuilder
                .AsLanded(lat, lon, alt)
                .Build();

            if (configureGhostPartNode != null)
            {
                var partNodes = snap.GetNodes("PART");
                if (partNodes != null && partNodes.Length > 0)
                    configureGhostPartNode(partNodes[0]);
            }

            b.WithGhostVisualSnapshot(snap);

            return b;
        }

        private static RecordingBuilder BuildInflatableHeatShieldShowcaseRecording(
            double baseUT, int rowIndex, double distanceFromPadMeters)
        {
            const string partName = "InflatableHeatShield";
            const string vesselName = "Part Showcase - Inflatable Heat Shield";

            double t = baseUT + 30;
            ShowcasePosition(rowIndex, distanceFromPadMeters, out double lat, out double lon, out double alt);
            alt += ShowcaseAltitudeOffset(partName);

            var b = new RecordingBuilder(vesselName)
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithLoopPlayback(loop: true, intervalSeconds: 0.0)
                .WithRecordingGroup("Part Showcases");

            for (int i = 0; i <= 8; i++)
                b.AddPoint(t + (i * 3), lat, lon, alt);

            // Two-stage visual playback:
            // 1) jettison fairing shell, 2) inflate/deflate shield body.
            b.AddPartEvent(t + 0.5, SinglePartPid, (int)PartEventType.ShroudJettisoned, partName);
            b.AddPartEvent(t + 1.0, SinglePartPid, (int)PartEventType.DeployableExtended, partName);
            b.AddPartEvent(t + 4.5, SinglePartPid, (int)PartEventType.DeployableRetracted, partName);
            b.AddPartEvent(t + 7.5, SinglePartPid, (int)PartEventType.DeployableExtended, partName);
            b.AddPartEvent(t + 10.5, SinglePartPid, (int)PartEventType.DeployableRetracted, partName);
            b.AddPartEvent(t + 13.5, SinglePartPid, (int)PartEventType.DeployableExtended, partName);
            b.AddPartEvent(t + 16.5, SinglePartPid, (int)PartEventType.DeployableRetracted, partName);
            b.AddPartEvent(t + 19.5, SinglePartPid, (int)PartEventType.DeployableExtended, partName);

            var snap = new VesselSnapshotBuilder()
                .WithName(vesselName)
                .WithPersistentId((uint)(SpecialDeployShowcasePidBase + rowIndex))
                .AddPart(partName, rotation: "0,-0.7071068,0,0.7071068")
                .AsLanded(lat, lon, alt)
                .Build();

            b.WithGhostVisualSnapshot(snap);
            return b;
        }

        /// <summary>Seconds after the deploy that a nested converter pair starts (MINE-0).</summary>
        private const double ShowcaseInnerLeadSeconds = 1.5;

        /// <summary>Seconds before the retract that a nested converter pair stops (MINE-0).</summary>
        private const double ShowcaseInnerTrailSeconds = 0.5;

        // The first part added by VesselSnapshotBuilder gets persistentId = 100000.
        // Event PIDs must match this so the ghost visual builder can find the part.
        private const uint SinglePartPid = 100000;
        private const uint LightShowcasePidBase = 88000000;
        private const uint DeployableShowcasePidBase = 89000000;
        private const uint GearShowcasePidBase = 90000000;
        private const uint CargoBayShowcasePidBase = 91000000;
        private const uint LadderShowcasePidBase = 93000000;
        private const uint RcsShowcasePidBase = 94000000;
        private const uint FairingShowcasePidBase = 95000000;
        private const uint RadiatorShowcasePidBase = 96000000;
        private const uint DrillShowcasePidBase = 97000000;
        private const uint DeployedScienceShowcasePidBase = 98000000;
        private const uint InventoryPlacementPid = 98100000;
        private const uint AnimationGroupShowcasePidBase = 98200000;
        private const uint ParachuteShowcasePidBase = 98300000;
        private const uint SpecialDeployShowcasePidBase = 98400000;
        private const uint JettisonShowcasePidBase = 98500000;
        private const uint RoboticsShowcasePidBase = 98600000;
        private const uint AeroSurfaceShowcasePidBase = 98700000;
        private const uint RobotArmScannerShowcasePidBase = 98800000;
        private const uint ControlSurfaceShowcasePidBase = 98900000;
        private const uint WheelDynamicsShowcasePidBase = 99000000;
        private const uint AnimateHeatShowcasePidBase = 99100000;
        private const uint EngineShowcasePidBase = 99200000;
        private const uint ColorChangerShowcasePidBase = 99300000;
        // Recorded-signal fixtures (2026-08-09 part-action audit): the chute-REPACK showcase and the
        // moving surface rover. The 99400000 band is SHARED with FlagPlantShowcasePid below: the
        // flag showcase uses 99400000 exactly, and these rows offset from the base by
        // 242/243 * 1111, so no actual pid collides. A new band would have been cleaner but the
        // next one (99500000) is taken by RestockPlus.
        private const uint RecordedSignalShowcasePidBase = 99400000;
        private const uint FlagPlantShowcasePid = 99400000;
        private const uint RestockPlusShowcasePidBase = 99500000;
        // Optional companion part (e.g., kerbal actor) receives the second slot.
        // Total visible showcase row entries (indices 0-235, including inventory placement).
        private const int ShowcaseRowCount = 245;
        // Split showcase into three parallel lines to avoid runway clipping.
        private static readonly int ShowcaseEntriesPerLine = (ShowcaseRowCount + 2) / 3;
        private const double ShowcaseLineSpacingMeters = 20.0;
        // ReStock+ showcase rows live on their own line band behind the three stock
        // lines (row indices restart at 0 with this distance offset). Extending the
        // stock row indices instead would wrap RS+ rows onto stock rows' latitudes,
        // and bumping ShowcaseRowCount would reshuffle every existing row.
        private const double RestockPlusDistanceOffsetMeters = 3.0 * ShowcaseLineSpacingMeters;
        // Keep showcases close to the launchpad centerline without overlapping pad geometry.
        private const double ShowcaseDistanceFromPadMeters = 200.0;
        // Recorded-signal fixture row indices. Both sit inside the existing 0..ShowcaseRowCount-1
        // band; 242 and 243 were the free gap (rows through 241 are the stock showcases and 244 is
        // already taken), so no existing row's lat/lon moves - bumping ShowcaseRowCount would
        // reshuffle every one of them.
        private const int ChuteRepackShowcaseRowIndex = 242;
        private const int SurfaceRoverRowIndex = 243;
        // The rover's ground speed and clip length. 8 m/s is a realistic rover cruise and, over the
        // 0.35 m default wheel radius, ~23 rad/s - unmistakable spin at playback speed.
        private const double SurfaceRoverGroundSpeedMetersPerSecond = 8.0;
        private const double SurfaceRoverDriveDurationSeconds = 30.0;
        private const int SurfaceRoverDrivePointCount = 15;   // one sample every 2 s
        // Target top height (meters above KSC ground level). Every part's top is placed at
        // this height. With Clydesdale (topY=10.8, total ~22.3m) the bottom sits ~5.7m
        // above ground. Small parts float at ~28m — fine at 200m viewing distance.
        private const double ShowcaseTargetTopHeight = 28.0;

        // Maps partName -> topY (meters above part origin, from node_stack_top Y or visual
        // estimate). Used to compute per-part altitude offset for top-aligned showcase layout.
        // Surface-attach-only parts (lights, control surfaces, RCS, etc.) use 0.0.
        private static readonly Dictionary<string, double> ShowcasePartTopY = new Dictionary<string, double>
        {
            // ── Lights (surface-attach) ──
            { "domeLight1", 0.0 },
            { "navLight1", 0.0 },
            { "stripLight1", 0.0 },
            { "spotLight3", 0.0 },
            { "groundLight1", 0.0 },
            { "groundLight2", 0.0 },
            { "spotLight1", 0.0 },
            { "spotLight1_v2", 0.0 },
            { "spotLight2", 0.0 },
            { "spotLight2_v2", 0.0 },

            // ── Solar panels / Antennas / Radiator (surface-attach or radial) ──
            { "solarPanels4", 0.0 },
            { "largeSolarPanel", 0.0 },
            { "LgRadialSolarPanel", 0.0 },
            { "solarPanelOX10C", 0.0 },
            { "solarPanelOX10L", 0.0 },
            { "solarPanels1", 0.0 },
            { "solarPanels2", 0.0 },
            { "solarPanels3", 0.0 },
            { "solarPanels5", 0.0 },
            { "solarPanelSP10C", 0.0 },
            { "solarPanelSP10L", 0.0 },
            { "longAntenna", 0.0 },
            { "commDish", 0.0 },
            { "HighGainAntenna", 0.0 },
            { "HighGainAntenna5", 0.0 },
            { "HighGainAntenna5.v2", 0.0 },
            { "mediumDishAntenna", 0.0 },
            { "foldingRadSmall", 0.0 },
            { "foldingRadMed", 0.0 },
            { "foldingRadLarge", 0.0 },

            // ── Landing gear (surface-attach) ──
            { "SmallGearBay", 0.0 },
            { "GearSmall", 0.0 },
            { "GearMedium", 0.0 },
            { "GearLarge", 0.0 },

            // ── Landing legs (surface-attach) ──
            { "landingLeg1", 0.0 },
            { "landingLeg1-2", 0.0 },
            { "miniLandingLeg", 0.0 },

            // ── Service bays / Cargo bays ──
            { "ServiceBay.125.v2", 0.3 },
            { "ServiceBay.250.v2", 0.65 },
            { "ServiceModule18", 0.75 },
            { "ServiceModule25", 1.55 },
            { "Size1to0ServiceModule", 0.3125 },
            { "mk2CargoBayS", 0.9375 },
            { "mk2CargoBayL", 1.875 },
            { "mk3CargoBayS", 1.25 },
            { "mk3CargoBayM", 2.5 },
            { "mk3CargoBayL", 5.0 },
            { "mk3CargoRamp", 3.0 },

            // ── Engines (EngineShowcaseRecordings — shroud jettison + flame) ──
            { "liquidEngineMainsail.v2", 1.01359 },
            { "engineLargeSkipper.v2", 1.013 },
            { "SSME", 0.0 },

            // ── Ladders (surface-attach) ──
            { "telescopicLadder", 0.0 },
            { "telescopicLadderBay", 0.0 },

            // ── RCS (surface-attach) ──
            { "RCSBlock.v2", 0.0 },
            { "RCSblock.01.small", 0.0 },
            { "RCSLinearSmall", 0.0 },
            { "linearRcs", 0.0 },
            { "vernierEngine", 0.0 },

            // ── Fairings ──
            { "fairingSize1", 0.22 },
            { "fairingSize1p5", 0.22 },
            { "fairingSize2", 0.22 },
            { "fairingSize3", 0.22 },
            { "fairingSize4", 0.22 },

            // ── ISRU / Scanners (ModuleAnimationGroup) ──
            { "ISRU", 1.5 },
            { "OrbitalScanner", 0.0 },

            // ── Drills (surface-attach / radial) ──
            { "MiniDrill", 0.0 },
            { "RadialDrill", 0.0 },

            // ── Deployed science (surface-attach) ──
            { "DeployedCentralStation", 0.0 },
            { "DeployedGoExOb", 0.0 },
            { "DeployedIONExp", 0.0 },
            { "DeployedRTG", 0.0 },
            { "DeployedSatDish", 0.0 },
            { "DeployedSeismicSensor", 0.0 },
            { "DeployedSolarPanel", 0.0 },
            { "DeployedWeatherStn", 0.0 },

            // ── Animation group / Survey / Anchor ──
            { "groundAnchor", 0.12236 },
            { "SurveyScanner", 0.0 },

            // ── Parachutes (surface-attach / radial) ──
            { "parachuteSingle", 0.0 },
            { "parachuteRadial", 0.0 },
            { "parachuteDrogue", 0.0 },
            { "radialDrogue", 0.0 },
            { "parachuteLarge", 0.0 },

            // ── Special deploy animations ──
            { "roverWheelM1-F", 0.0 },
            { "GooExperiment", 0.0 },
            { "science_module", 0.49 },
            { "Magnetometer", 0.0 },
            { "InflatableHeatShield", 1.4 },       // Inverted nodes: real top is node_stack_bottom Y
            { "InflatableAirlock", 0.0 },
            { "dockingPort1", 0.0 },
            { "dockingPortLateral", 0.5753132 },
            { "GrapplingDevice", 0.0 },             // node_stack_top Y is negative; treat as 0.0
            { "smallClaw", 0.0 },                    // node_stack_top Y is negative; treat as 0.0
            { "mk2DockingPort", 0.625 },
            { "mk2LanderCabin_v2", 0.751929 },

            // ── Jets (part showcase, non-flame) ──
            { "JetEngine", 0.972875 },
            { "turboFanSize2", 2.0 },

            // ── Robotics ──
            { "hinge.01", 0.3125 },
            { "hinge.01.s", 0.10348 },
            { "hinge.03", 0.0 },                    // Negative node_stack_top; treat as 0.0
            { "hinge.03.s", 0.0 },                  // Negative node_stack_top; treat as 0.0
            { "hinge.04", 0.0 },                    // Negative node_stack_top; treat as 0.0
            { "piston.01", 1.30408 },
            { "piston.02", 0.643867 },
            { "piston.03", 1.32439 },
            { "piston.04", 0.662193 },
            { "rotoServo.00", 0.21796 },
            { "rotoServo.02", 0.21796 },
            { "rotoServo.03", 0.62483 },
            { "rotoServo.04", 0.9375 },
            { "rotor.01", 0.415 },
            { "rotor.01s", 0.343347 },
            { "rotor.02", 0.42 },
            { "rotor.02s", 0.42 },
            { "rotor.03", 1.25 },
            { "rotor.03s", 0.955512 },
            { "RotorEngine.02", 0.415 },
            { "RotorEngine.03", 0.415 },

            // ── Airbrake (surface-attach) ──
            { "airbrake1", 0.0 },

            // ── Robot arm scanners (surface-attach) ──
            { "RobotArmScanner_S1", 0.0 },
            { "RobotArmScanner_S2", 0.0 },
            { "RobotArmScanner_S3", 0.0 },

            // ── Control surfaces (surface-attach) ──
            { "AdvancedCanard", 0.0 },
            { "airlinerCtrlSrf", 0.0 },
            { "airlinerTailFin", 0.0 },
            { "CanardController", 0.0 },
            { "elevon2", 0.0 },
            { "elevon3", 0.0 },
            { "elevon5", 0.0 },
            { "largeFanBlade", 0.0 },
            { "largeHeliBlade", 0.0 },
            { "largePropeller", 0.0 },
            { "mediumFanBlade", 0.0 },
            { "mediumHeliBlade", 0.0 },
            { "mediumPropeller", 0.0 },
            { "R8winglet", 0.0 },
            { "smallCtrlSrf", 0.0 },
            { "smallFanBlade", 0.0 },
            { "smallHeliBlade", 0.0 },
            { "smallPropeller", 0.0 },
            { "StandardCtrlSrf", 0.0 },
            { "tailfin", 0.0 },
            { "winglet3", 0.0 },
            { "wingShuttleElevon1", 0.0 },
            { "wingShuttleElevon2", 0.0 },
            { "wingShuttleRudder", 0.0 },

            // ── Wheel dynamics (surface-attach) ──
            { "GearFixed", 0.0 },
            { "GearFree", 0.0 },
            { "roverWheel1", 0.0 },
            { "roverWheel2", 0.0 },
            { "roverWheel3", 0.0 },
            { "wheelMed", 0.0 },

            // ── ColorChanger cabin lights (command pods) ──
            { "mk1pod.v2", 0.6424 },
            { "mk1-3pod", 1.2894 },
            { "cupola", 0.8518 },
            { "mk2LanderCabin.v2", 0.9019 },
            { "Mark1Cockpit", 0.6424 },
            { "mk2Cockpit.Standard", 0.5 },
            { "kv1Pod", 1.025 },
            { "kv2Pod", 1.025 },
            { "kv3Pod", 1.025 },
            { "landerCabinSmall", 0.625 },
            { "Mark2Cockpit", 0.9375 },
            { "mk2Cockpit.Inline", 1.25 },
            { "mk3Cockpit.Shuttle", 3.1875 },
            { "Mk2Pod", 1.0 },
            { "crewCabin", 0.986899 },
            { "MK1CrewCabin", 0.9375 },
            { "mk2CrewCabin", 0.9375 },
            { "mk3CrewCabin", 1.875 },
            { "Large.Crewed.Lab", 1.825 },
            { "MEMLander", 1.338 },
            { "dockingPort2", 0.2828832 },
            { "dockingPortLarge", 0.29 },

            // ── ColorChanger EVA (kerbal helmet light) ──
            { "kerbalEVA", 1.0 },                   // standalone EVA kerbal (~1m head height)
            { "kerbalEVAFuture", 0.0 },
            { "kerbalEVAfemaleFuture", 0.0 },

            // ── AnimateHeat parts ──
            { "airplaneTail", 0.0 },
            { "airplaneTailB", 0.0 },
            { "avionicsNoseCone", 0.0 },
            { "CircularIntake", 0.0 },
            { "MK1IntakeFuselage", 0.9375 },
            { "nacelleBody", 0.9375 },
            { "noseConeAdapter", 1.125 },
            { "pointyNoseConeA", 0.0 },
            { "pointyNoseConeB", 0.0 },
            { "radialEngineBody", 0.9375 },
            { "ramAirIntake", 0.0 },
            { "shockConeIntake", 0.0 },
            { "standardNoseCone", 0.0 },

            // ── Jettison coverage: engine plates ──
            { "EnginePlate1p5", 0.15 },
            { "EnginePlate2", 0.2 },
            { "EnginePlate3", 0.3 },
            { "EnginePlate4", 0.4 },
            { "EnginePlate5", 0.1 },

            // ── Jettison coverage: heat shields ──
            { "HeatShield1", 0.022 },
            { "HeatShield2", 0.034 },
            { "HeatShield3", 0.25 },
            { "HeatShield1p5", 0.125 },

            // ── Jettison coverage: engines (v1 / v2 / MH) ──
            { "liquidEngine", 0.721461 },           // scale=0.1 applied
            { "liquidEngine.v2", 0.0 },
            { "liquidEngine2", 0.721461 },           // scale=0.1 applied
            { "liquidEngine2.v2", 0.0 },
            { "liquidEngine2-2.v2", 0.0 },
            { "liquidEngine3.v2", 0.0 },
            { "liquidEngineMini.v2", 0.0 },
            { "nuclearEngine", 1.40383 },
            { "toroidalAerospike", 0.0 },
            { "Mite", 0.874462 },
            { "Shrimp", 1.98582 },
            { "solidBooster.sm.v2", 0.7575 },
            { "solidBooster.v2", 1.2818375 },
            { "Size3AdvancedEngine", 1.487975 },
            { "LiquidEngineKE-1", 0.8 },
            { "LiquidEngineLV-T91", 0.84028 },
            { "LiquidEngineLV-TX87", 0.76784 },
            { "LiquidEngineRE-I2", 1.80521 },
            { "LiquidEngineRE-J10", 0.361067 },
            { "LiquidEngineRK-7", 0.75 },

            // ── Engine flame showcase: additional liquid engines ──
            { "microEngine.v2", 0.0 },
            { "radialEngineMini.v2", 0.0 },
            { "smallRadialEngine", 0.0 },
            { "smallRadialEngine.v2", 0.0 },
            { "radialLiquidEngine1-2", 0.0 },
            { "omsEngine", 0.0 },
            { "Size2LFB.v2", 4.356 },
            { "Size3EngineCluster", 1.527248 },
            { "LiquidEngineRV-1", 0.0 },
            { "RAPIER", 0.741545 },

            // ── SRB flame showcase: additional SRBs ──
            { "solidBooster1-1", 3.92 },
            { "MassiveBooster", 7.429159 },
            { "Thoroughbred", 6.14614 },
            { "Clydesdale", 10.8 },
            { "Pollux", 7.83746 },
            { "sepMotor1", 0.0 },

            // ── Jet flame showcase ──
            { "miniJetEngine", 0.0 },
            { "turboFanEngine", 1.4 },
            { "turboJet", 0.0 },
            { "ionEngine", 0.2135562 },

            // ── Engine flame showcase: LES + MH tank/engine hybrid ──
            { "LaunchEscapeSystem", 0.0 },       // No node_stack_top; surface-attach LES tower
            { "Size1p5.Tank.05", 0.0 },           // No node_stack_top; integrated engine tank

            // ── Inventory placement (kerbalEVA companion, not offset) ──
            // DeployedWeatherStn already listed above.
        };

        /// <summary>
        /// Returns the altitude offset (meters above base altitude) so the part's top aligns
        /// with <see cref="ShowcaseTargetTopHeight"/> above KSC ground level.
        /// </summary>
        private static double ShowcaseAltitudeOffset(string partName)
        {
            if (ShowcasePartTopY.TryGetValue(partName, out double topY))
                return ShowcaseTargetTopHeight - topY;
            return ShowcaseTargetTopHeight; // fallback: assume origin is at top
        }

        /// <summary>
        /// Computes lat/lon/alt for a showcase row, splitting rows across three parallel lines.
        /// Line 0 (back): 200m from pad, Line 1 (middle): 220m from pad, Line 2 (front): 240m from pad.
        /// </summary>
        private static void ShowcasePosition(int rowIndex, double distanceFromPadMeters,
            out double lat, out double lon, out double alt,
            double rowOffsetMeters = 0.0, double distanceOffsetMeters = 0.0)
        {
            const double metersPerDegree = (2.0 * Math.PI * 600000.0) / 360.0;
            const double spacingMeters = 5.0;

            int lineIndex = rowIndex / ShowcaseEntriesPerLine;
            int lineRowIndex = rowIndex % ShowcaseEntriesPerLine;

            double rowCenterOffsetMeters = -((ShowcaseEntriesPerLine - 1) * spacingMeters * 0.5);
            lat = -0.0972 + ((lineRowIndex * spacingMeters + rowCenterOffsetMeters + rowOffsetMeters) / metersPerDegree);
            lon = -74.5575 + ((distanceFromPadMeters + lineIndex * ShowcaseLineSpacingMeters + distanceOffsetMeters) / metersPerDegree);
            alt = 116.0; // 50m above ground level so engine exhaust is visible from below
        }

        /// <summary>
        /// Builds a light showcase recording with an on → blink → off cycle that exercises
        /// all 5 light event types: LightOn, LightOff, LightBlinkEnabled, LightBlinkDisabled,
        /// LightBlinkRate. 24s clip with 9 trajectory points.
        /// </summary>
        private static RecordingBuilder BuildLightBlinkShowcaseRecording(
            double baseUT, string vesselName, string lightPartName, int rowIndex)
        {
            double t = baseUT + 30;
            ShowcasePosition(rowIndex, ShowcaseDistanceFromPadMeters, out double lat, out double lon, out double alt);
            alt += ShowcaseAltitudeOffset(lightPartName);

            var b = new RecordingBuilder(vesselName)
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithLoopPlayback(loop: true, intervalSeconds: 0.0)
                .WithRecordingGroup("Part Showcases");

            // Static trajectory (24s).
            for (int i = 0; i <= 8; i++)
                b.AddPoint(t + (i * 3), lat, lon, alt);

            // On → slow blink → solid → fast blink → faster blink → solid → off.
            b.AddPartEvent(t + 0.0,  SinglePartPid, (int)PartEventType.LightOn, lightPartName);
            b.AddPartEvent(t + 6.0,  SinglePartPid, (int)PartEventType.LightBlinkEnabled, lightPartName, value: 0.5f);
            b.AddPartEvent(t + 12.0, SinglePartPid, (int)PartEventType.LightBlinkDisabled, lightPartName);
            b.AddPartEvent(t + 15.0, SinglePartPid, (int)PartEventType.LightBlinkEnabled, lightPartName, value: 2.0f);
            b.AddPartEvent(t + 18.0, SinglePartPid, (int)PartEventType.LightBlinkRate, lightPartName, value: 5.0f);
            b.AddPartEvent(t + 21.0, SinglePartPid, (int)PartEventType.LightBlinkDisabled, lightPartName);
            b.AddPartEvent(t + 22.0, SinglePartPid, (int)PartEventType.LightOff, lightPartName);

            var snap = new VesselSnapshotBuilder()
                .WithName(vesselName)
                .WithPersistentId((uint)(LightShowcasePidBase + rowIndex))
                .AddPart(lightPartName, rotation: "0,-0.7071068,0,0.7071068")
                .AsLanded(lat, lon, alt)
                .Build();

            b.WithGhostVisualSnapshot(snap);
            return b;
        }

        /// <summary>
        /// Unified engine showcase builder. Handles liquid engines, SRBs, and jets with
        /// optional shroud jettison before the flame cycle.
        /// - Liquid/jet with shroud: ShroudJettisoned at t+0.5, then 7 throttle events (8 total)
        /// - Liquid/jet without shroud: 8 throttle events (ignite→ramp→full→shutdown→restart cycle)
        /// - SRB with shroud: ShroudJettisoned at t+0.5, then ignite+shutdown (3 total)
        /// - SRB without shroud: ignite+shutdown (2 events)
        /// 24s clip with 9 trajectory points.
        /// </summary>
        private static RecordingBuilder BuildCombinedEngineShowcaseRecording(
            double baseUT, string vesselName, string enginePartName, int rowIndex,
            uint pidBase, bool isSrb = false, bool hasShroud = false,
            double distanceOffsetMeters = 0.0)
        {
            double t = baseUT + 30;
            ShowcasePosition(rowIndex, ShowcaseDistanceFromPadMeters, out double lat, out double lon, out double alt,
                distanceOffsetMeters: distanceOffsetMeters);
            alt += ShowcaseAltitudeOffset(enginePartName);

            var b = new RecordingBuilder(vesselName)
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithLoopPlayback(loop: true, intervalSeconds: 0.0)
                .WithRecordingGroup("Part Showcases");

            for (int i = 0; i <= 8; i++)
                b.AddPoint(t + (i * 3), lat, lon, alt);

            if (isSrb)
            {
                if (hasShroud)
                    b.AddPartEvent(t + 0.5, SinglePartPid, (int)PartEventType.ShroudJettisoned, enginePartName);
                double igniteT = hasShroud ? t + 3 : t + 0;
                b.AddPartEvent(igniteT,      SinglePartPid, (int)PartEventType.EngineIgnited,  enginePartName, value: 1.0f);
                b.AddPartEvent(igniteT + 12, SinglePartPid, (int)PartEventType.EngineShutdown, enginePartName);
            }
            else
            {
                if (hasShroud)
                {
                    b.AddPartEvent(t + 0.5, SinglePartPid, (int)PartEventType.ShroudJettisoned, enginePartName);
                    b.AddPartEvent(t + 3,   SinglePartPid, (int)PartEventType.EngineIgnited,  enginePartName, value: 0.3f);
                    b.AddPartEvent(t + 6,   SinglePartPid, (int)PartEventType.EngineThrottle, enginePartName, value: 0.7f);
                    b.AddPartEvent(t + 9,   SinglePartPid, (int)PartEventType.EngineThrottle, enginePartName, value: 1.0f);
                    b.AddPartEvent(t + 12,  SinglePartPid, (int)PartEventType.EngineShutdown, enginePartName);
                    b.AddPartEvent(t + 15,  SinglePartPid, (int)PartEventType.EngineIgnited,  enginePartName, value: 1.0f);
                    b.AddPartEvent(t + 18,  SinglePartPid, (int)PartEventType.EngineThrottle, enginePartName, value: 0.5f);
                    b.AddPartEvent(t + 21,  SinglePartPid, (int)PartEventType.EngineShutdown, enginePartName);
                }
                else
                {
                    b.AddPartEvent(t + 0,  SinglePartPid, (int)PartEventType.EngineIgnited,  enginePartName, value: 0.3f);
                    b.AddPartEvent(t + 3,  SinglePartPid, (int)PartEventType.EngineThrottle, enginePartName, value: 0.7f);
                    b.AddPartEvent(t + 6,  SinglePartPid, (int)PartEventType.EngineThrottle, enginePartName, value: 1.0f);
                    b.AddPartEvent(t + 9,  SinglePartPid, (int)PartEventType.EngineShutdown, enginePartName);
                    b.AddPartEvent(t + 12, SinglePartPid, (int)PartEventType.EngineIgnited,  enginePartName, value: 1.0f);
                    b.AddPartEvent(t + 15, SinglePartPid, (int)PartEventType.EngineThrottle, enginePartName, value: 0.5f);
                    b.AddPartEvent(t + 18, SinglePartPid, (int)PartEventType.EngineThrottle, enginePartName, value: 0.15f);
                    b.AddPartEvent(t + 21, SinglePartPid, (int)PartEventType.EngineShutdown, enginePartName);
                }
            }

            var snap = new VesselSnapshotBuilder()
                .WithName(vesselName)
                .WithPersistentId((uint)(pidBase + rowIndex))
                .AddPart(enginePartName, rotation: "0,-0.7071068,0,0.7071068")
                .AsLanded(lat, lon, alt)
                .Build();

            b.WithGhostVisualSnapshot(snap);
            return b;
        }

        /// <summary>
        /// RAPIER mode-switch showcase: jet mode (midx=0) then rocket mode (midx=1).
        /// Demonstrates per-module FX switching via EngineIgnited/EngineShutdown events.
        /// </summary>
        private static RecordingBuilder BuildRapierModeSwitchShowcase(
            double baseUT, int rowIndex, uint pidBase)
        {
            double t = baseUT + 30;
            ShowcasePosition(rowIndex, ShowcaseDistanceFromPadMeters, out double lat, out double lon, out double alt);
            alt += ShowcaseAltitudeOffset("RAPIER");

            var b = new RecordingBuilder("Part Showcase - RAPIER")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithLoopPlayback(loop: true, intervalSeconds: 0.0)
                .WithRecordingGroup("Part Showcases");

            for (int i = 0; i <= 8; i++)
                b.AddPoint(t + (i * 3), lat, lon, alt);

            // Jet mode (AirBreathing = midx 0): red exhaust
            b.AddPartEvent(t + 0,    SinglePartPid, (int)PartEventType.EngineIgnited,  "RAPIER", value: 0.5f, moduleIndex: 0);
            b.AddPartEvent(t + 3,    SinglePartPid, (int)PartEventType.EngineThrottle, "RAPIER", value: 1.0f, moduleIndex: 0);
            b.AddPartEvent(t + 6,    SinglePartPid, (int)PartEventType.EngineShutdown, "RAPIER", moduleIndex: 0);
            // Switch to rocket mode (ClosedCycle = midx 1): blue exhaust
            b.AddPartEvent(t + 6.1,  SinglePartPid, (int)PartEventType.EngineIgnited,  "RAPIER", value: 0.8f, moduleIndex: 1);
            b.AddPartEvent(t + 9,    SinglePartPid, (int)PartEventType.EngineThrottle, "RAPIER", value: 1.0f, moduleIndex: 1);
            b.AddPartEvent(t + 15,   SinglePartPid, (int)PartEventType.EngineShutdown, "RAPIER", moduleIndex: 1);
            // Back to jet mode
            b.AddPartEvent(t + 15.1, SinglePartPid, (int)PartEventType.EngineIgnited,  "RAPIER", value: 1.0f, moduleIndex: 0);
            b.AddPartEvent(t + 21,   SinglePartPid, (int)PartEventType.EngineShutdown, "RAPIER", moduleIndex: 0);

            var snap = new VesselSnapshotBuilder()
                .WithName("Part Showcase - RAPIER")
                .WithPersistentId((uint)(pidBase + rowIndex))
                .AddPart("RAPIER", rotation: "0,-0.7071068,0,0.7071068")
                .AsLanded(lat, lon, alt)
                .Build();

            b.WithGhostVisualSnapshot(snap);
            return b;
        }

        internal static RecordingBuilder[] LightShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildLightBlinkShowcaseRecording(baseUT, "Part Showcase - Lights v1", "domeLight1", rowIndex: 0),
                BuildLightBlinkShowcaseRecording(baseUT, "Part Showcase - Light - Nav v1", "navLight1", rowIndex: 1),
                BuildLightBlinkShowcaseRecording(baseUT, "Part Showcase - Light - Strip v1", "stripLight1", rowIndex: 2),
                BuildLightBlinkShowcaseRecording(baseUT, "Part Showcase - Light - Spot v1", "spotLight3", rowIndex: 3),
                BuildLightBlinkShowcaseRecording(baseUT, "Part Showcase - Light - Ground Small v1", "groundLight1", rowIndex: 4),
                BuildLightBlinkShowcaseRecording(baseUT, "Part Showcase - Light - Ground Stand v1", "groundLight2", rowIndex: 5),
                BuildLightBlinkShowcaseRecording(baseUT, "Part Showcase - Light - Spot Mk1", "spotLight1", rowIndex: 185),
                BuildLightBlinkShowcaseRecording(baseUT, "Part Showcase - Light - Spot Mk1 v2", "spotLight1_v2", rowIndex: 186),
                BuildLightBlinkShowcaseRecording(baseUT, "Part Showcase - Light - Spot Mk2", "spotLight2", rowIndex: 187),
                BuildLightBlinkShowcaseRecording(baseUT, "Part Showcase - Light - Spot Mk2 v2", "spotLight2_v2", rowIndex: 188)
            };
        }

        // Three parallel lines (rows 0-80 at 200m, rows 81-161 at 220m, rows 162-242 at 240m from pad):
        // Back line — Lights: 0-5, Deployables: 6-23, Airplane Gear: 24-27, Landing Legs: 28-30,
        //   Cargo: 31-41, Engines (old unused): 42-44, Ladders: 45-46, RCS: 47-49, Fairings: 50-54,
        //   Extra Radiators: 55-56, Drills: 57-58, Deployed Science: 59-66,
        //   Animation Group: 67-68, Parachutes: 69-73, Special Deploy Animations: 74-85 (partial)
        // Middle line — Special Deploy (cont): 86+, Jettison (non-engine): 86-94,
        //   ColorChanger Cabin Lights: 95-116, Robotics: 117-137, AeroSurface: 138,
        //   Robot Arm Scanners: 139-141, Control Surfaces: 142-161 (partial)
        // Front line — Control Surfaces (cont): 162-165, Wheel Dynamics: 166-171,
        //   AnimateHeat: 172-184, Lights (extra): 185-188, RCS (extra): 189-190,
        //   Engines (all 47): 191-238, EVA ColorChanger: 236, Inventory Placement: 242.

        internal static RecordingBuilder[] DeployableShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Solar Tracking", "solarPanels4", 6,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Solar Large", "largeSolarPanel", 7,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Solar Radial XL", "LgRadialSolarPanel", 8,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Solar OX-10C", "solarPanelOX10C", 9,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Solar OX-10L", "solarPanelOX10L", 10,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Solar 3x2 Shrouded", "solarPanels1", 11,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Solar 1x6 Shrouded", "solarPanels2", 12,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Solar 3x2", "solarPanels3", 13,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Solar Flat", "solarPanels5", 14,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Solar SP-10C", "solarPanelSP10C", 15,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Solar SP-10L", "solarPanelSP10L", 16,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Antenna Comm", "longAntenna", 17,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Antenna Dish", "commDish", 18,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Antenna High Gain", "HighGainAntenna", 19,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Antenna HG-5", "HighGainAntenna5", 20,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Antenna HG-5 v2", "HighGainAntenna5.v2", 21,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Antenna Medium Dish", "mediumDishAntenna", 22,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Radiator", "foldingRadSmall", 23,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployableShowcasePidBase, SinglePartPid)
            };
        }

        internal static RecordingBuilder[] GearShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Gear Bay", "SmallGearBay", 24,
                    ShowcaseDistanceFromPadMeters, PartEventType.GearDeployed, PartEventType.GearRetracted, GearShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Gear Small", "GearSmall", 25,
                    ShowcaseDistanceFromPadMeters, PartEventType.GearDeployed, PartEventType.GearRetracted, GearShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Gear Medium", "GearMedium", 26,
                    ShowcaseDistanceFromPadMeters, PartEventType.GearDeployed, PartEventType.GearRetracted, GearShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Gear Large", "GearLarge", 27,
                    ShowcaseDistanceFromPadMeters, PartEventType.GearDeployed, PartEventType.GearRetracted, GearShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Landing Leg LT-1", "landingLeg1", 28,
                    ShowcaseDistanceFromPadMeters, PartEventType.GearDeployed, PartEventType.GearRetracted, GearShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Landing Leg LT-2", "landingLeg1-2", 29,
                    ShowcaseDistanceFromPadMeters, PartEventType.GearDeployed, PartEventType.GearRetracted, GearShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Landing Leg LT-05", "miniLandingLeg", 30,
                    ShowcaseDistanceFromPadMeters, PartEventType.GearDeployed, PartEventType.GearRetracted, GearShowcasePidBase, SinglePartPid)
            };
        }

        internal static RecordingBuilder[] CargoBayShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Service Bay", "ServiceBay.125.v2", 31,
                    ShowcaseDistanceFromPadMeters, PartEventType.CargoBayOpened, PartEventType.CargoBayClosed, CargoBayShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Service Bay 2.5", "ServiceBay.250.v2", 32,
                    ShowcaseDistanceFromPadMeters, PartEventType.CargoBayOpened, PartEventType.CargoBayClosed, CargoBayShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Service Module 1.8", "ServiceModule18", 33,
                    ShowcaseDistanceFromPadMeters, PartEventType.CargoBayOpened, PartEventType.CargoBayClosed, CargoBayShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Service Module 2.5", "ServiceModule25", 34,
                    ShowcaseDistanceFromPadMeters, PartEventType.CargoBayOpened, PartEventType.CargoBayClosed, CargoBayShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Service Module 1-0", "Size1to0ServiceModule", 35,
                    ShowcaseDistanceFromPadMeters, PartEventType.CargoBayOpened, PartEventType.CargoBayClosed, CargoBayShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Cargo Mk2", "mk2CargoBayS", 36,
                    ShowcaseDistanceFromPadMeters, PartEventType.CargoBayOpened, PartEventType.CargoBayClosed, CargoBayShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Cargo Mk2 Long", "mk2CargoBayL", 37,
                    ShowcaseDistanceFromPadMeters, PartEventType.CargoBayOpened, PartEventType.CargoBayClosed, CargoBayShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Cargo Mk3", "mk3CargoBayS", 38,
                    ShowcaseDistanceFromPadMeters, PartEventType.CargoBayOpened, PartEventType.CargoBayClosed, CargoBayShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Cargo Mk3 Medium", "mk3CargoBayM", 39,
                    ShowcaseDistanceFromPadMeters, PartEventType.CargoBayOpened, PartEventType.CargoBayClosed, CargoBayShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Cargo Mk3 Long", "mk3CargoBayL", 40,
                    ShowcaseDistanceFromPadMeters, PartEventType.CargoBayOpened, PartEventType.CargoBayClosed, CargoBayShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Cargo Mk3 Ramp", "mk3CargoRamp", 41,
                    ShowcaseDistanceFromPadMeters, PartEventType.CargoBayOpened, PartEventType.CargoBayClosed, CargoBayShowcasePidBase, SinglePartPid)
            };
        }

        internal static RecordingBuilder[] EngineShowcaseRecordings(double baseUT = 0)
        {
            const uint pidBase = EngineShowcasePidBase;
            return new[]
            {
                // ── Liquid engines with shroud jettison + flame (rows 191-210) ──
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - LV-T30", "liquidEngine", 191, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - LV-T30 v2", "liquidEngine.v2", 192, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - LV-T45", "liquidEngine2", 193, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - LV-T45 v2", "liquidEngine2.v2", 194, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Poodle v2", "liquidEngine2-2.v2", 195, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Terrier v2", "liquidEngine3.v2", 196, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Spark v2", "liquidEngineMini.v2", 197, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - NERV", "nuclearEngine", 198, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Aerospike", "toroidalAerospike", 199, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Vector", "Size3AdvancedEngine", 200, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Kodiak", "LiquidEngineKE-1", 201, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Cheetah", "LiquidEngineLV-T91", 202, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Wolfhound", "LiquidEngineLV-TX87", 203, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Bobcat", "LiquidEngineRE-I2", 204, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Skiff", "LiquidEngineRE-J10", 205, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Mastodon", "LiquidEngineRK-7", 206, pidBase, hasShroud: true),
                // SRBs with shroud (rows 207-210)
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Flea v2", "solidBooster.sm.v2", 207, pidBase, isSrb: true, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Hammer v2", "solidBooster.v2", 208, pidBase, isSrb: true, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Mite", "Mite", 209, pidBase, isSrb: true, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Shrimp", "Shrimp", 210, pidBase, isSrb: true, hasShroud: true),

                // ── Liquid engines flame only (rows 211-216) ──
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Ant", "microEngine.v2", 211, pidBase),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Spider", "radialEngineMini.v2", 212, pidBase),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Twitch", "smallRadialEngine", 213, pidBase),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Twitch v2", "smallRadialEngine.v2", 214, pidBase),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Thud", "radialLiquidEngine1-2", 215, pidBase),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Cub", "omsEngine", 216, pidBase),

                // ── Liquid engines with shroud jettison + flame (rows 217-219) ──
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Mainsail", "liquidEngineMainsail.v2", 217, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Skipper", "engineLargeSkipper.v2", 218, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - SSME", "SSME", 219, pidBase, hasShroud: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Twin-Boar", "Size2LFB.v2", 220, pidBase),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Mammoth", "Size3EngineCluster", 221, pidBase),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Pug", "LiquidEngineRV-1", 222, pidBase),
                BuildRapierModeSwitchShowcase(baseUT, 223, pidBase),

                // ── SRBs flame only (rows 224-229) ──
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Thumper", "solidBooster1-1", 224, pidBase, isSrb: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Kickback", "MassiveBooster", 225, pidBase, isSrb: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Thoroughbred", "Thoroughbred", 226, pidBase, isSrb: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Clydesdale", "Clydesdale", 227, pidBase, isSrb: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Pollux", "Pollux", 228, pidBase, isSrb: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Sepatron", "sepMotor1", 229, pidBase, isSrb: true),

                // ── Jets (rows 230-234) ──
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Juno", "miniJetEngine", 230, pidBase),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Wheesley", "JetEngine", 231, pidBase),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Whiplash", "turboFanEngine", 232, pidBase),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Panther", "turboJet", 233, pidBase),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Goliath", "turboFanSize2", 234, pidBase),

                // ── Special (row 235) ──
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - Ion", "ionEngine", 235, pidBase),

                // ── Additional engines (rows 237-238) ──
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - LES", "LaunchEscapeSystem", 238, pidBase, isSrb: true),
                BuildCombinedEngineShowcaseRecording(baseUT, "Part Showcase - FL-C1000 Tank", "Size1p5.Tank.05", 239, pidBase, isSrb: true)
            };
        }

        internal static RecordingBuilder[] LadderShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Ladder Telescopic", "telescopicLadder", 45,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, LadderShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Ladder Bay", "telescopicLadderBay", 46,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, LadderShowcasePidBase, SinglePartPid)
            };
        }

        internal static RecordingBuilder[] RcsShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - RCS RV-105", "RCSBlock.v2", 47,
                    ShowcaseDistanceFromPadMeters, PartEventType.RCSActivated, PartEventType.RCSStopped, RcsShowcasePidBase, SinglePartPid,
                    eventValue: 1.0f, moduleIndex: 0,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - RCS RV-1X", "RCSblock.01.small", 48,
                    ShowcaseDistanceFromPadMeters, PartEventType.RCSActivated, PartEventType.RCSStopped, RcsShowcasePidBase, SinglePartPid,
                    eventValue: 1.0f, moduleIndex: 0,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - RCS Linear", "RCSLinearSmall", 49,
                    ShowcaseDistanceFromPadMeters, PartEventType.RCSActivated, PartEventType.RCSStopped, RcsShowcasePidBase, SinglePartPid,
                    eventValue: 1.0f, moduleIndex: 0,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - RCS Linear Port", "linearRcs", 189,
                    ShowcaseDistanceFromPadMeters, PartEventType.RCSActivated, PartEventType.RCSStopped, RcsShowcasePidBase, SinglePartPid,
                    eventValue: 1.0f, moduleIndex: 0,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - RCS Vernor", "vernierEngine", 190,
                    ShowcaseDistanceFromPadMeters, PartEventType.RCSActivated, PartEventType.RCSStopped, RcsShowcasePidBase, SinglePartPid,
                    eventValue: 1.0f, moduleIndex: 0,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5)
            };
        }

        private static void AddProceduralFairingModule(
            ConfigNode partNode, float baseRadius, float topHeight)
        {
            if (partNode == null) return;

            var module = new ConfigNode("MODULE");
            module.AddValue("name", "ModuleProceduralFairing");
            module.AddValue("fsm", "st_proc");

            // Minimal cross-section profile for synthetic fairing shell generation.
            var sec0 = new ConfigNode("XSECTION");
            sec0.AddValue("h", "0");
            sec0.AddValue("r", baseRadius.ToString("R", CultureInfo.InvariantCulture));
            module.AddNode(sec0);

            var sec1 = new ConfigNode("XSECTION");
            sec1.AddValue("h", topHeight.ToString("R", CultureInfo.InvariantCulture));
            sec1.AddValue("r", "0");
            module.AddNode(sec1);

            partNode.AddNode(module);
        }

        internal static RecordingBuilder[] FairingShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Fairing Size 1", "fairingSize1", 50,
                    ShowcaseDistanceFromPadMeters, PartEventType.FairingJettisoned, PartEventType.FairingJettisoned, FairingShowcasePidBase, SinglePartPid,
                    configureGhostPartNode: part => AddProceduralFairingModule(part, baseRadius: 0.625f, topHeight: 2.0f)),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Fairing Size 1.5", "fairingSize1p5", 51,
                    ShowcaseDistanceFromPadMeters, PartEventType.FairingJettisoned, PartEventType.FairingJettisoned, FairingShowcasePidBase, SinglePartPid,
                    configureGhostPartNode: part => AddProceduralFairingModule(part, baseRadius: 0.9375f, topHeight: 2.8f)),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Fairing Size 2", "fairingSize2", 52,
                    ShowcaseDistanceFromPadMeters, PartEventType.FairingJettisoned, PartEventType.FairingJettisoned, FairingShowcasePidBase, SinglePartPid,
                    configureGhostPartNode: part => AddProceduralFairingModule(part, baseRadius: 1.25f, topHeight: 3.2f)),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Fairing Size 3", "fairingSize3", 53,
                    ShowcaseDistanceFromPadMeters, PartEventType.FairingJettisoned, PartEventType.FairingJettisoned, FairingShowcasePidBase, SinglePartPid,
                    configureGhostPartNode: part => AddProceduralFairingModule(part, baseRadius: 1.875f, topHeight: 4.5f)),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Fairing Size 4", "fairingSize4", 54,
                    ShowcaseDistanceFromPadMeters, PartEventType.FairingJettisoned, PartEventType.FairingJettisoned, FairingShowcasePidBase, SinglePartPid,
                    configureGhostPartNode: part => AddProceduralFairingModule(part, baseRadius: 2.5f, topHeight: 6.0f))
            };
        }

        /// <summary>Test seam for the ReStock+ install probe (null = real directory check).</summary>
        internal static Func<bool> RestockPlusInstalledOverrideForTesting;

        /// <summary>
        /// True when ReStock+ is installed in the target KSP instance. Showcase entries
        /// for RS+ parts are injected only then; ghost snapshots referencing missing
        /// parts would otherwise produce broken showcase ghosts.
        /// </summary>
        internal static bool IsRestockPlusInstalled(string kspRoot)
        {
            if (RestockPlusInstalledOverrideForTesting != null)
                return RestockPlusInstalledOverrideForTesting();
            return Directory.Exists(Path.Combine(kspRoot, "GameData", "ReStockPlus"));
        }

        /// <summary>
        /// ReStock+ part showcases (engines, RCS, deployable antennas, service bay,
        /// fairing bases), placed on the dedicated RS+ line band. Row indices restart
        /// at 0; one pid base for all RS+ rows. Part names are the RS+ cfg names
        /// verbatim (no underscores except relay-radial-2_v2 -> dot-form at runtime).
        /// </summary>
        internal static RecordingBuilder[] RestockPlusShowcaseRecordings(double baseUT = 0)
        {
            const uint pidBase = RestockPlusShowcasePidBase;
            const double dist = ShowcaseDistanceFromPadMeters;
            const double offset = RestockPlusDistanceOffsetMeters;

            RecordingBuilder Engine(string name, string part, int row, bool isSrb = false, bool hasShroud = false) =>
                BuildCombinedEngineShowcaseRecording(baseUT, name, part, row, pidBase,
                    isSrb: isSrb, hasShroud: hasShroud, distanceOffsetMeters: offset);

            RecordingBuilder Rcs(string name, string part, int row) =>
                BuildPartShowcaseRecording(baseUT, name, part, row,
                    dist, PartEventType.RCSActivated, PartEventType.RCSStopped, pidBase, SinglePartPid,
                    eventValue: 1.0f, moduleIndex: 0,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5,
                    distanceOffsetMeters: offset);

            RecordingBuilder Deployable(string name, string part, int row) =>
                BuildPartShowcaseRecording(baseUT, name, part, row,
                    dist, PartEventType.DeployableExtended, PartEventType.DeployableRetracted,
                    pidBase, SinglePartPid, distanceOffsetMeters: offset);

            RecordingBuilder Fairing(string name, string part, int row, float baseRadius, float topHeight) =>
                BuildPartShowcaseRecording(baseUT, name, part, row,
                    dist, PartEventType.FairingJettisoned, PartEventType.FairingJettisoned,
                    pidBase, SinglePartPid,
                    configureGhostPartNode: p => AddProceduralFairingModule(p, baseRadius, topHeight),
                    distanceOffsetMeters: offset);

            return new[]
            {
                // ── Engines (rows 0-16) ──
                Engine("Part Showcase - RS+ Torch", "restock-engine-torch", 0, hasShroud: true),
                Engine("Part Showcase - RS+ Valiant", "restock-engine-125-valiant", 1, hasShroud: true),
                Engine("Part Showcase - RS+ Pug 1.25m", "restock-engine-125-pug", 2, hasShroud: true),
                Engine("Part Showcase - RS+ Caravel", "restock-engine-caravel-1", 3, hasShroud: true),
                Engine("Part Showcase - RS+ Galleon", "restock-engine-galleon-1", 4, hasShroud: true),
                Engine("Part Showcase - RS+ Schnauzer", "restock-engine-schnauzer-1", 5, hasShroud: true),
                Engine("Part Showcase - RS+ Ursa", "restock-engine-ursa-1", 6, hasShroud: true),
                Engine("Part Showcase - RS+ Boar", "restock-engine-boar", 7, hasShroud: true),
                Engine("Part Showcase - RS+ Cherenkov", "restock-engine-cherenkov", 8, hasShroud: true),
                Engine("Part Showcase - RS+ Corgi", "restock-engine-375-corgi", 9, hasShroud: true),
                Engine("Part Showcase - RS+ Panda", "restock-engine-panda-1", 10),
                Engine("Part Showcase - RS+ Mallet", "restock-srb-mallet-1", 11, isSrb: true, hasShroud: true),
                Engine("Part Showcase - RS+ Striker", "restock-srb-striker-1", 12, isSrb: true, hasShroud: true),
                Engine("Part Showcase - RS+ Anvil", "restock-srb-anvil-1", 13, isSrb: true),
                Engine("Part Showcase - RS+ Castor", "restock-srb-castor-1", 14, isSrb: true),
                Engine("Part Showcase - RS+ LES", "restock-engine-les-2", 15, isSrb: true),
                Engine("Part Showcase - RS+ Soyuz Tank Motors", "restock-fueltank-1875-soyuz-1", 16, isSrb: true),

                // ── RCS blocks (rows 17-28) ──
                Rcs("Part Showcase - RS+ RCS Dual", "restock-rcs-block-dual-1", 17),
                Rcs("Part Showcase - RS+ RCS Dual Mini", "restock-rcs-block-dual-mini-1", 18),
                Rcs("Part Showcase - RS+ RCS Multi", "restock-rcs-block-multi-2", 19),
                Rcs("Part Showcase - RS+ RCS Multi Mini", "restock-rcs-block-multi-mini-2", 20),
                Rcs("Part Showcase - RS+ RCS Quad Angled", "restock-rcs-block-quad-angled-1", 21),
                Rcs("Part Showcase - RS+ RCS Quad Angled Mini", "restock-rcs-block-quad-angled-mini-1", 22),
                Rcs("Part Showcase - RS+ RCS Quad Mini", "restock-rcs-block-quad-mini-1", 23),
                Rcs("Part Showcase - RS+ RCS Quint", "restock-rcs-block-quint-1", 24),
                Rcs("Part Showcase - RS+ RCS Quint Mini", "restock-rcs-block-qunit-mini-1", 25),
                Rcs("Part Showcase - RS+ RCS Triple Angled", "restock-rcs-block-triple-angled-1", 26),
                Rcs("Part Showcase - RS+ RCS Triple Angled Mini", "restock-rcs-block-triple-angled-mini-1", 27),
                Rcs("Part Showcase - RS+ RCS Single Mini", "restock-rcs-single-mini-1", 28),

                // ── Deployable antennas (rows 29-31) ──
                Deployable("Part Showcase - RS+ Antenna Stack", "restock-antenna-stack-3", 29),
                Deployable("Part Showcase - RS+ Relay Radial", "restock-relay-radial-2", 30),
                Deployable("Part Showcase - RS+ Relay Radial v2", "restock-relay-radial-2.v2", 31),

                // ── Service bay (row 32) ──
                BuildPartShowcaseRecording(baseUT, "Part Showcase - RS+ Service Bay", "restock-service-bay-1875-1", 32,
                    dist, PartEventType.CargoBayOpened, PartEventType.CargoBayClosed, pidBase, SinglePartPid,
                    distanceOffsetMeters: offset),

                // ── Fairing bases (rows 33-35) ──
                Fairing("Part Showcase - RS+ Fairing 0.625m", "restock-fairing-base-0625-1", 33, 0.3125f, 1.2f),
                Fairing("Part Showcase - RS+ Fairing 1.875m", "restock-fairing-base-1875-1", 34, 0.9375f, 2.8f),
                Fairing("Part Showcase - RS+ Fairing 5m", "restock-fairing-base-5-1", 35, 2.5f, 6.0f)
            };
        }

        internal static RecordingBuilder[] RadiatorShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Radiator Medium", "foldingRadMed", 55,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, RadiatorShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Radiator Large", "foldingRadLarge", 56,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, RadiatorShowcasePidBase, SinglePartPid)
            };
        }

        internal static RecordingBuilder[] DrillShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Drill Junior", "MiniDrill", 57,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DrillShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5,
                    innerOnEvent: PartEventType.ConverterActivated, innerOffEvent: PartEventType.ConverterDeactivated),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Drill-O-Matic", "RadialDrill", 58,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DrillShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5,
                    innerOnEvent: PartEventType.ConverterActivated, innerOffEvent: PartEventType.ConverterDeactivated)
            };
        }

        internal static RecordingBuilder[] DeployedScienceShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Deployed Central Station", "DeployedCentralStation", 59,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployedScienceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Deployed Goo Observation", "DeployedGoExOb", 60,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployedScienceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Deployed Ion Collector", "DeployedIONExp", 61,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployedScienceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Deployed RTG", "DeployedRTG", 62,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployedScienceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Deployed Sat Dish", "DeployedSatDish", 63,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployedScienceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Deployed Seismic Sensor", "DeployedSeismicSensor", 64,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployedScienceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Deployed Solar Panel", "DeployedSolarPanel", 65,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployedScienceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Deployed Weather Station", "DeployedWeatherStn", 66,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, DeployedScienceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5)
            };
        }

        internal static RecordingBuilder[] AnimationGroupShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Ground Anchor", "groundAnchor", 67,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, AnimationGroupShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Survey Scanner", "SurveyScanner", 68,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, AnimationGroupShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ISRU", "ISRU", 240,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, AnimationGroupShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5,
                    innerOnEvent: PartEventType.ConverterActivated, innerOffEvent: PartEventType.ConverterDeactivated),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Orbital Scanner", "OrbitalScanner", 241,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, AnimationGroupShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5)
            };
        }

        internal static RecordingBuilder[] ParachuteShowcaseRecordings(double baseUT = 0)
        {
            // 3-phase cycle: semi-deployed (streamer) → deployed (dome) → cut → repeat
            return new[]
            {
                BuildParachuteShowcaseRecording(baseUT, "Part Showcase - Parachute Mk16", "parachuteSingle", 69, ParachuteShowcasePidBase),
                BuildParachuteShowcaseRecording(baseUT, "Part Showcase - Parachute Mk2-R", "parachuteRadial", 70, ParachuteShowcasePidBase),
                BuildParachuteShowcaseRecording(baseUT, "Part Showcase - Drogue Mk25", "parachuteDrogue", 71, ParachuteShowcasePidBase),
                BuildParachuteShowcaseRecording(baseUT, "Part Showcase - Drogue Mk12-R", "radialDrogue", 72, ParachuteShowcasePidBase),
                BuildParachuteShowcaseRecording(baseUT, "Part Showcase - Parachute Mk16-XL", "parachuteLarge", 73, ParachuteShowcasePidBase)
            };
        }

        private static RecordingBuilder BuildParachuteShowcaseRecording(
            double baseUT, string vesselName, string partName, int rowIndex, uint pidBase)
        {
            double t = baseUT + 30;
            ShowcasePosition(rowIndex, ShowcaseDistanceFromPadMeters, out double lat, out double lon, out double alt);
            alt += ShowcaseAltitudeOffset(partName);

            var b = new RecordingBuilder(vesselName)
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithLoopPlayback(loop: true, intervalSeconds: 0.0)
                .WithRecordingGroup("Part Showcases");

            // Static trajectory (24s)
            for (int i = 0; i <= 8; i++)
                b.AddPoint(t + (i * 3), lat, lon, alt);

            // 3-phase parachute cycle: semi-deployed (3s) → deployed (3s) → cut (2s) → repeat
            double offset = 0.0;
            for (int cycle = 0; cycle < 3; cycle++)
            {
                b.AddPartEvent(t + offset, SinglePartPid, (int)PartEventType.ParachuteSemiDeployed, partName);
                offset += 3.0;
                b.AddPartEvent(t + offset, SinglePartPid, (int)PartEventType.ParachuteDeployed, partName);
                offset += 3.0;
                b.AddPartEvent(t + offset, SinglePartPid, (int)PartEventType.ParachuteCut, partName);
                offset += 2.0;
            }

            var snap = new VesselSnapshotBuilder()
                .WithName(vesselName)
                .WithPersistentId((uint)(pidBase + rowIndex))
                .AddPart(partName, rotation: "0,-0.7071068,0,0.7071068")
                .AsLanded(lat, lon, alt)
                .Build();
            b.WithGhostVisualSnapshot(snap);

            return b;
        }

        /// <summary>
        /// Chute-REPACK showcase (row <see cref="ChuteRepackShowcaseRowIndex"/>), the fixture for the
        /// 2026-08-09 audit's parachute fix. Deliberately NOT folded into
        /// <see cref="ParachuteShowcaseRecordings"/>: that family cycles
        /// semi-deployed -> deployed -> CUT and stops there, which is exactly the sequence that
        /// looked correct while the bug was live. The transition this fixture exists for is the one
        /// the old three-state encoding could not represent at all -
        /// <c>CUT -&gt; STOWED</c>, i.e. <see cref="PartEventType.ParachuteRepacked"/> - and the
        /// visual it exists to expose is the CAP coming back on.
        ///
        /// Two full deploy -> cut -> repack cycles in the 24 s clip, so the reversibility is visible
        /// on a single loop: if the repack handler is ever regressed to a no-op, the ghost renders as
        /// an empty can from the first cut onward and never recovers.
        /// </summary>
        internal static RecordingBuilder ChuteRepackShowcaseRecording(double baseUT = 0)
        {
            const string partName = "parachuteSingle";
            const string vesselName = "Part Showcase - Parachute Repack Mk16";
            double t = baseUT + 30;
            ShowcasePosition(ChuteRepackShowcaseRowIndex, ShowcaseDistanceFromPadMeters,
                out double lat, out double lon, out double alt);
            alt += ShowcaseAltitudeOffset(partName);

            var b = new RecordingBuilder(vesselName)
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithLoopPlayback(loop: true, intervalSeconds: 0.0)
                .WithRecordingGroup("Part Showcases");

            // Static trajectory (24s), same cadence as the rest of the showcase line.
            for (int i = 0; i <= 8; i++)
                b.AddPoint(t + (i * 3), lat, lon, alt);

            // Deployed (4s) -> cut (4s) -> repacked (4s), twice.
            double offset = 0.0;
            for (int cycle = 0; cycle < 2; cycle++)
            {
                b.AddPartEvent(t + offset, SinglePartPid, (int)PartEventType.ParachuteDeployed, partName);
                offset += 4.0;
                b.AddPartEvent(t + offset, SinglePartPid, (int)PartEventType.ParachuteCut, partName);
                offset += 4.0;
                b.AddPartEvent(t + offset, SinglePartPid, (int)PartEventType.ParachuteRepacked, partName);
                offset += 4.0;
            }

            var snap = new VesselSnapshotBuilder()
                .WithName(vesselName)
                .WithPersistentId(RecordedSignalShowcasePidBase + ChuteRepackShowcaseRowIndex)
                .AddPart(partName, rotation: ShowcasePrimaryRotation)
                .AsLanded(lat, lon, alt)
                .Build();
            b.WithGhostVisualSnapshot(snap);

            return b;
        }

        /// <summary>
        /// Surface rover driving east at <see cref="SurfaceRoverGroundSpeedMetersPerSecond"/>, the
        /// fixture for the wheel-spin derivation. NOT a "Part Showcase" row and deliberately so: the
        /// existing wheel families are STATIC single parts driven by recorded
        /// <c>RoboticMotion*</c> events, and wheel spin no longer comes from an event at all. The
        /// only thing that can drive it now is MOTION, so the fixture has to move.
        ///
        /// Two properties are load-bearing and both are what the old recorded signal could not
        /// produce:
        ///   * It carries ZERO part events. The spin has to appear anyway, from the trajectory - and
        ///     a recording with no part events is precisely the case that used to reach no
        ///     <c>UpdateActiveRobotics</c> call at all (<c>ApplyPartEvents</c> early-returns on it).
        ///   * It carries a <see cref="SegmentEnvironment.SurfaceMobile"/> TrackSection over the
        ///     whole span, which is what OPENS the ground-contact gate. Without a Surface section the
        ///     gate holds the wheels still, so a fixture with no sections would look like the bug.
        /// </summary>
        internal static RecordingBuilder SurfaceRoverDriveRecording(double baseUT = 0)
        {
            const string vesselName = "Surface Rover Drive";
            const string coreName = "probeCoreOcto";
            const string wheelName = "roverWheel1";
            const double metersPerDegree = (2.0 * Math.PI * 600000.0) / 360.0;
            // A lane of its own, well clear of the three showcase lines and the pad.
            const double startLat = -0.0890;
            const double startLon = -74.5300;
            const double groundAlt = 70.0;

            double t = baseUT + 30;
            double endUT = t + SurfaceRoverDriveDurationSeconds;

            var b = new RecordingBuilder(vesselName)
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithLoopPlayback(loop: true, intervalSeconds: 0.0)
                .WithRecordingGroup("Synthetic");

            // Drive due east at a constant ground speed. Longitude is what advances, so the
            // successive points really are separated by SurfaceRoverGroundSpeedMetersPerSecond *
            // dt on the ground - which is the quantity the playback derivation reads.
            for (int i = 0; i <= SurfaceRoverDrivePointCount; i++)
            {
                double dt = i * (SurfaceRoverDriveDurationSeconds / SurfaceRoverDrivePointCount);
                double travelled = SurfaceRoverGroundSpeedMetersPerSecond * dt;
                b.AddPoint(t + dt, startLat, startLon + (travelled / metersPerDegree), groundAlt);
            }

            // The gate's only input. SurfaceMobile over the whole span = wheels on the ground.
            b.AddTrackSection(
                SegmentEnvironment.SurfaceMobile, ReferenceFrame.Absolute, TrackSectionSource.Active,
                t, endUT, sampleRateHz: 10.0f);

            var snap = new VesselSnapshotBuilder()
                .WithName(vesselName)
                .WithPersistentId(RecordedSignalShowcasePidBase + SurfaceRoverRowIndex)
                .AddPart(coreName, rotation: ShowcasePrimaryRotation)
                .AddPart(wheelName, position: "0.9,0,0.9", rotation: ShowcasePrimaryRotation)
                .AddPart(wheelName, position: "-0.9,0,0.9", rotation: ShowcasePrimaryRotation)
                .AddPart(wheelName, position: "0.9,0,-0.9", rotation: ShowcasePrimaryRotation)
                .AddPart(wheelName, position: "-0.9,0,-0.9", rotation: ShowcasePrimaryRotation)
                .AsLanded(startLat, startLon, groundAlt)
                .Build();
            b.WithGhostVisualSnapshot(snap);
            b.WithVesselSnapshot(snap.CreateCopy());

            return b;
        }

        internal static RecordingBuilder[] SpecialDeployAnimationShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Rover Wheel M1-F", "roverWheelM1-F", 74,
                    ShowcaseDistanceFromPadMeters, PartEventType.GearDeployed, PartEventType.GearRetracted, SpecialDeployShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Goo Experiment", "GooExperiment", 75,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, SpecialDeployShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Science Jr", "science_module", 76,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, SpecialDeployShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Magnetometer Boom", "Magnetometer", 77,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, SpecialDeployShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildInflatableHeatShieldShowcaseRecording(baseUT, 78, ShowcaseDistanceFromPadMeters),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Inflatable Airlock", "InflatableAirlock", 79,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, SpecialDeployShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Docking Port Shielded", "dockingPort1", 80,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, SpecialDeployShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Docking Port Inline", "dockingPortLateral", 81,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, SpecialDeployShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Grappling Device", "GrapplingDevice", 82,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, SpecialDeployShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Small Claw", "smallClaw", 83,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, SpecialDeployShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Mk2 Docking Port", "mk2DockingPort", 84,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, SpecialDeployShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Mk2 Lander Cabin", "mk2LanderCabin_v2", 85,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, SpecialDeployShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5)
            };
        }

        internal static RecordingBuilder[] RoboticsShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Hinge G-11", "hinge.01", 117,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 45f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Hinge G-00", "hinge.01.s", 118,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 45f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Hinge M-12", "hinge.03", 119,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 45f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Hinge M-06", "hinge.03.s", 120,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 45f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Hinge XL", "hinge.04", 121,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 45f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Piston 3P6", "piston.01", 122,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 0.3f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Piston 1P2", "piston.02", 123,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 0.2f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Piston 1P4", "piston.03", 124,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 0.4f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Piston 3P12", "piston.04", 125,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 0.9f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Rotation Servo M-06", "rotoServo.00", 126,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 90f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Rotation Servo M-12", "rotoServo.02", 127,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 90f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Rotation Servo F-12", "rotoServo.03", 128,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 90f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Rotation Servo F-33", "rotoServo.04", 129,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 90f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Rotor EM-16", "rotor.01", 130,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 240f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Rotor EM-16S", "rotor.01s", 131,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 240f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Rotor EM-32", "rotor.02", 132,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 240f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Rotor EM-32S", "rotor.02s", 133,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 240f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Rotor EM-64", "rotor.03", 134,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 240f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Rotor EM-64S", "rotor.03s", 135,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 240f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Rotor Motor R121", "RotorEngine.02", 136,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 240f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robotics Rotor Motor R7000", "RotorEngine.03", 137,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, RoboticsShowcasePidBase, SinglePartPid,
                    eventValue: 240f, firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5)
            };
        }

        internal static RecordingBuilder[] AeroSurfaceShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Airbrake", "airbrake1", 138,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, AeroSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5)
            };
        }

        internal static RecordingBuilder[] RobotArmScannerShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robot Arm Scanner S1", "RobotArmScanner_S1", 139,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, RobotArmScannerShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robot Arm Scanner S2", "RobotArmScanner_S2", 140,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, RobotArmScannerShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Robot Arm Scanner S3", "RobotArmScanner_S3", 141,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, RobotArmScannerShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5)
            };
        }

        internal static RecordingBuilder[] ControlSurfaceShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Advanced Canard", "AdvancedCanard", 142,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Airliner", "airlinerCtrlSrf", 143,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Airliner Tail", "airlinerTailFin", 144,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Canard", "CanardController", 145,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Elevon 2", "elevon2", 146,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Elevon 3", "elevon3", 147,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Elevon 5", "elevon5", 148,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Large Fan Blade", "largeFanBlade", 149,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Large Heli Blade", "largeHeliBlade", 150,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Large Propeller", "largePropeller", 151,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Medium Fan Blade", "mediumFanBlade", 152,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Medium Heli Blade", "mediumHeliBlade", 153,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Medium Propeller", "mediumPropeller", 154,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface R8 Winglet", "R8winglet", 155,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Small", "smallCtrlSrf", 156,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Small Fan Blade", "smallFanBlade", 157,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Small Heli Blade", "smallHeliBlade", 158,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Small Propeller", "smallPropeller", 159,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Standard", "StandardCtrlSrf", 160,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Tailfin", "tailfin", 161,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Winglet", "winglet3", 162,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Shuttle Elevon 1", "wingShuttleElevon1", 163,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Shuttle Elevon 2", "wingShuttleElevon2", 164,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Control Surface Shuttle Rudder", "wingShuttleRudder", 165,
                    ShowcaseDistanceFromPadMeters, PartEventType.DeployableExtended, PartEventType.DeployableRetracted, ControlSurfaceShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5)
            };
        }

        internal static RecordingBuilder[] WheelDynamicsShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Wheel Dynamics Gear Fixed", "GearFixed", 166,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, WheelDynamicsShowcasePidBase, SinglePartPid,
                    eventValue: 0.08f, moduleIndex: 0,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Wheel Dynamics Gear Free", "GearFree", 167,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, WheelDynamicsShowcasePidBase, SinglePartPid,
                    eventValue: 24f, moduleIndex: 1,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Wheel Dynamics Rover M1", "roverWheel1", 168,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, WheelDynamicsShowcasePidBase, SinglePartPid,
                    eventValue: 180f, moduleIndex: 2,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Wheel Dynamics Rover S2", "roverWheel2", 169,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, WheelDynamicsShowcasePidBase, SinglePartPid,
                    eventValue: 180f, moduleIndex: 2,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Wheel Dynamics Rover XL3", "roverWheel3", 170,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, WheelDynamicsShowcasePidBase, SinglePartPid,
                    eventValue: 120f, moduleIndex: 1,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Wheel Dynamics TR-2L", "wheelMed", 171,
                    ShowcaseDistanceFromPadMeters, PartEventType.RoboticMotionStarted, PartEventType.RoboticMotionStopped, WheelDynamicsShowcasePidBase, SinglePartPid,
                    eventValue: 180f, moduleIndex: 2,
                    firstEventOffsetSeconds: 0.0, onDurationSeconds: 4.5, offDurationSeconds: 1.5)
            };
        }

        internal static RecordingBuilder[] AnimateHeatShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildAnimateHeat3StateShowcase(baseUT, "Part Showcase - AnimateHeat Airplane Tail", "airplaneTail", 172),
                BuildAnimateHeat3StateShowcase(baseUT, "Part Showcase - AnimateHeat Airplane Tail B", "airplaneTailB", 173),
                BuildAnimateHeat3StateShowcase(baseUT, "Part Showcase - AnimateHeat Avionics Nose Cone", "avionicsNoseCone", 174),
                BuildAnimateHeat3StateShowcase(baseUT, "Part Showcase - AnimateHeat Circular Intake", "CircularIntake", 175),
                BuildAnimateHeat3StateShowcase(baseUT, "Part Showcase - AnimateHeat Mk1 Intake Fuselage", "MK1IntakeFuselage", 176),
                BuildAnimateHeat3StateShowcase(baseUT, "Part Showcase - AnimateHeat Nacelle Body", "nacelleBody", 177),
                BuildAnimateHeat3StateShowcase(baseUT, "Part Showcase - AnimateHeat Nose Cone Adapter", "noseConeAdapter", 178),
                BuildAnimateHeat3StateShowcase(baseUT, "Part Showcase - AnimateHeat Pointy Nose Cone A", "pointyNoseConeA", 179),
                BuildAnimateHeat3StateShowcase(baseUT, "Part Showcase - AnimateHeat Pointy Nose Cone B", "pointyNoseConeB", 180),
                BuildAnimateHeat3StateShowcase(baseUT, "Part Showcase - AnimateHeat Radial Engine Body", "radialEngineBody", 181),
                BuildAnimateHeat3StateShowcase(baseUT, "Part Showcase - AnimateHeat Ram Air Intake", "ramAirIntake", 182),
                BuildAnimateHeat3StateShowcase(baseUT, "Part Showcase - AnimateHeat Shock Cone Intake", "shockConeIntake", 183),
                BuildAnimateHeat3StateShowcase(baseUT, "Part Showcase - AnimateHeat Standard Nose Cone", "standardNoseCone", 184)
            };
        }

        /// <summary>
        /// Builds an AnimateHeat showcase recording with a 3-state cycle:
        /// Cold -> Medium -> Hot -> Medium -> Cold, repeating across the 24-second clip.
        /// 10 events per recording.
        /// </summary>
        private static RecordingBuilder BuildAnimateHeat3StateShowcase(
            double baseUT, string vesselName, string partName, int rowIndex)
        {
            double t = baseUT + 30;
            ShowcasePosition(rowIndex, ShowcaseDistanceFromPadMeters, out double lat, out double lon, out double alt);
            alt += ShowcaseAltitudeOffset(partName);

            var b = new RecordingBuilder(vesselName)
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithLoopPlayback(loop: true, intervalSeconds: 0.0)
                .WithRecordingGroup("Part Showcases");

            // Static trajectory (24s)
            for (int i = 0; i <= 8; i++)
                b.AddPoint(t + (i * 3), lat, lon, alt);

            // 3-state heat cycle: Cold -> Medium -> Hot -> Medium -> Cold (repeating)
            b.AddPartEvent(t + 0.0,  SinglePartPid, (int)PartEventType.ThermalAnimationMedium, partName, value: 0.5f);
            b.AddPartEvent(t + 2.0,  SinglePartPid, (int)PartEventType.ThermalAnimationHot,    partName, value: 1.0f);
            b.AddPartEvent(t + 5.0,  SinglePartPid, (int)PartEventType.ThermalAnimationMedium, partName, value: 0.5f);
            b.AddPartEvent(t + 7.0,  SinglePartPid, (int)PartEventType.ThermalAnimationCold,   partName, value: 0.0f);
            b.AddPartEvent(t + 10.0, SinglePartPid, (int)PartEventType.ThermalAnimationMedium, partName, value: 0.5f);
            b.AddPartEvent(t + 12.0, SinglePartPid, (int)PartEventType.ThermalAnimationHot,    partName, value: 1.0f);
            b.AddPartEvent(t + 15.0, SinglePartPid, (int)PartEventType.ThermalAnimationMedium, partName, value: 0.5f);
            b.AddPartEvent(t + 17.0, SinglePartPid, (int)PartEventType.ThermalAnimationCold,   partName, value: 0.0f);
            b.AddPartEvent(t + 20.0, SinglePartPid, (int)PartEventType.ThermalAnimationMedium, partName, value: 0.5f);
            b.AddPartEvent(t + 22.0, SinglePartPid, (int)PartEventType.ThermalAnimationHot,    partName, value: 1.0f);

            var snap = new VesselSnapshotBuilder()
                .WithName(vesselName)
                .WithPersistentId((uint)(AnimateHeatShowcasePidBase + rowIndex))
                .AddPart(partName, rotation: "0,-0.7071068,0,0.7071068")
                .AsLanded(lat, lon, alt)
                .Build();

            b.WithGhostVisualSnapshot(snap);

            return b;
        }

        /// <summary>
        /// Showcase recordings for parts with ModuleColorChanger cabin lights (Pattern A:
        /// toggleInFlight=true, _EmissiveColor). These toggle LightOn/LightOff events to
        /// exercise the emissive color change on command pods that use ModuleColorChanger
        /// instead of ModuleLight.
        /// </summary>
        internal static RecordingBuilder[] ColorChangerShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                // Pattern A: Cabin lights (command pods, rows 95-100)
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Mk1 Pod", "mk1pod.v2", 95,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Mk1-3 Pod", "mk1-3pod", 96,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Cupola", "cupola", 97,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Mk2 Lander", "mk2LanderCabin.v2", 98,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Mk1 Cockpit", "Mark1Cockpit", 99,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Mk2 Cockpit", "mk2Cockpit.Standard", 100,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),

                // Pattern A continued: MH command pods + stock cabins (rows 101-116)
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger KV-1 Pod", "kv1Pod", 101,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger KV-2 Pod", "kv2Pod", 102,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger KV-3 Pod", "kv3Pod", 103,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Mk1 Lander Can", "landerCabinSmall", 104,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Mk2 Cockpit Inline", "Mark2Cockpit", 105,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Mk2 Cockpit IVA", "mk2Cockpit.Inline", 106,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Mk3 Shuttle Cockpit", "mk3Cockpit.Shuttle", 107,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Mk2 Pod", "Mk2Pod", 108,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Crew Cabin", "crewCabin", 109,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Mk1 Crew Cabin", "MK1CrewCabin", 110,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Mk2 Crew Cabin", "mk2CrewCabin", 111,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Mk3 Crew Cabin", "mk3CrewCabin", 112,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Science Lab", "Large.Crewed.Lab", 113,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger MEM Lander", "MEMLander", 114,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Docking Port", "dockingPort2", 115,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger Docking Port Sr", "dockingPortLarge", 116,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid),

                // Pattern A: EVA kerbal helmet lights (rows 236-237)
                // Kerbals face toward pad (rotY+90°) so observer sees front, not back
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger EVA Kerbal", "kerbalEVAFuture", 236,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid,
                    configureGhostPartNode: node => node.SetValue("rot", "0,0.7071068,0,0.7071068", true)),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - ColorChanger EVA Kerbal Female", "kerbalEVAfemaleFuture", 237,
                    ShowcaseDistanceFromPadMeters, PartEventType.LightOn, PartEventType.LightOff, ColorChangerShowcasePidBase, SinglePartPid,
                    configureGhostPartNode: node => node.SetValue("rot", "0,0.7071068,0,0.7071068", true))
            };
        }

        internal static RecordingBuilder[] JettisonShowcaseRecordings(double baseUT = 0)
        {
            return new[]
            {
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Engine Plate 1.5", "EnginePlate1p5", 86,
                    ShowcaseDistanceFromPadMeters, PartEventType.ShroudJettisoned, PartEventType.ShroudJettisoned, JettisonShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 3.0),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Engine Plate 2", "EnginePlate2", 87,
                    ShowcaseDistanceFromPadMeters, PartEventType.ShroudJettisoned, PartEventType.ShroudJettisoned, JettisonShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 3.0),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Engine Plate 3", "EnginePlate3", 88,
                    ShowcaseDistanceFromPadMeters, PartEventType.ShroudJettisoned, PartEventType.ShroudJettisoned, JettisonShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 3.0),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Engine Plate 4", "EnginePlate4", 89,
                    ShowcaseDistanceFromPadMeters, PartEventType.ShroudJettisoned, PartEventType.ShroudJettisoned, JettisonShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 3.0),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Engine Plate 5", "EnginePlate5", 90,
                    ShowcaseDistanceFromPadMeters, PartEventType.ShroudJettisoned, PartEventType.ShroudJettisoned, JettisonShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 3.0),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Heat Shield 1", "HeatShield1", 91,
                    ShowcaseDistanceFromPadMeters, PartEventType.ShroudJettisoned, PartEventType.ShroudJettisoned, JettisonShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 3.0),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Heat Shield 2", "HeatShield2", 92,
                    ShowcaseDistanceFromPadMeters, PartEventType.ShroudJettisoned, PartEventType.ShroudJettisoned, JettisonShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 3.0),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Heat Shield 3", "HeatShield3", 93,
                    ShowcaseDistanceFromPadMeters, PartEventType.ShroudJettisoned, PartEventType.ShroudJettisoned, JettisonShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 3.0),
                BuildPartShowcaseRecording(baseUT, "Part Showcase - Heat Shield 1.5", "HeatShield1p5", 94,
                    ShowcaseDistanceFromPadMeters, PartEventType.ShroudJettisoned, PartEventType.ShroudJettisoned, JettisonShowcasePidBase, SinglePartPid,
                    firstEventOffsetSeconds: 3.0)
            };
        }

        internal static RecordingBuilder InventoryPlacementShowcaseRecording(double baseUT = 0)
        {
            const int rowIndex = ShowcaseRowCount - 1;
            const string partName = "DeployedWeatherStn";
            double t = baseUT + 30;
            ShowcasePosition(rowIndex, ShowcaseDistanceFromPadMeters, out double lat, out double lon, out double alt);
            alt += ShowcaseAltitudeOffset(partName);
            var b = new RecordingBuilder("Part Showcase - Inventory Placement")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithLoopPlayback(loop: true, intervalSeconds: 0.0)
                .WithRecordingGroup("Part Showcases");

            for (int i = 0; i <= 8; i++)
                b.AddPoint(t + (i * 3), lat, lon, alt);

            // 24s loop: place -> deploy -> retract -> remove, then repeat once.
            b.AddPartEvent(t + 0.5, SinglePartPid, (int)PartEventType.InventoryPartPlaced, partName);
            b.AddPartEvent(t + 1.0, SinglePartPid, (int)PartEventType.DeployableExtended, partName);
            b.AddPartEvent(t + 4.0, SinglePartPid, (int)PartEventType.DeployableRetracted, partName);
            b.AddPartEvent(t + 4.5, SinglePartPid, (int)PartEventType.InventoryPartRemoved, partName);
            b.AddPartEvent(t + 12.5, SinglePartPid, (int)PartEventType.InventoryPartPlaced, partName);
            b.AddPartEvent(t + 13.0, SinglePartPid, (int)PartEventType.DeployableExtended, partName);
            b.AddPartEvent(t + 16.0, SinglePartPid, (int)PartEventType.DeployableRetracted, partName);
            b.AddPartEvent(t + 16.5, SinglePartPid, (int)PartEventType.InventoryPartRemoved, partName);

            var snap = new VesselSnapshotBuilder()
                .WithName("Part Showcase - Inventory Placement")
                .WithPersistentId(InventoryPlacementPid)
                .AddPart(partName, rotation: "0,-0.7071068,0,0.7071068")
                .AddPart("kerbalEVA", position: "2.25,0,0", rotation: "0,0.7071068,0,0.7071068", parentIndex: 0)
                .AsLanded(lat, lon, alt)
                .Build();

            b.WithGhostVisualSnapshot(snap);
            return b;
        }

        internal static RecordingBuilder FlagPlantShowcaseRecording(double baseUT = 0)
        {
            const int rowIndex = ShowcaseRowCount - 1; // last row
            double t = baseUT + 30;
            ShowcasePosition(rowIndex, ShowcaseDistanceFromPadMeters, out double lat, out double lon, out double alt);
            alt += ShowcaseAltitudeOffset("kerbalEVA");

            var b = new RecordingBuilder("Part Showcase - Flag Plant")
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithLoopPlayback(loop: true, intervalSeconds: 0.0)
                .WithRecordingGroup("Part Showcases");

            for (int i = 0; i <= 8; i++)
                b.AddPoint(t + (i * 3), lat, lon, alt);

            // Flag appears 3s into the 24s loop, stays visible until loop resets
            b.AddFlagEvent(t + 3.0, "Showcase Flag", "Jeb Kerman", "Part Showcase",
                "Squad/Flags/default", lat, lon + 0.00005, alt,
                rotX: KscRotX, rotY: KscRotY, rotZ: KscRotZ, rotW: KscRotW,
                body: "Kerbin");

            // EVA kerbal ghost (to show who planted it)
            var snap = new VesselSnapshotBuilder()
                .WithName("Part Showcase - Flag Plant")
                .WithPersistentId(FlagPlantShowcasePid)
                .AddPart("kerbalEVA", rotation: "0,-0.7071068,0,0.7071068")
                .AsLanded(lat, lon, alt)
                .Build();

            b.WithGhostVisualSnapshot(snap);
            return b;
        }

        #endregion

        #region Unit Tests

        private const string ShowcasePrimaryRotation = "0,-0.7071068,0,0.7071068";

        private static double ParseInvariantDouble(string value)
        {
            return double.Parse(value, CultureInfo.InvariantCulture);
        }

        private static float ParseInvariantFloat(string value)
        {
            return float.Parse(value, CultureInfo.InvariantCulture);
        }

        private static void AssertFloatClose(float expected, float actual, float tolerance = 0.0001f)
        {
            Assert.True(
                Math.Abs(expected - actual) <= tolerance,
                $"Expected {expected.ToString("R", CultureInfo.InvariantCulture)} but got {actual.ToString("R", CultureInfo.InvariantCulture)}");
        }

        private static void AssertEventTargetsPrimaryPart(ConfigNode eventNode, ConfigNode primaryPart)
        {
            Assert.Equal(primaryPart.GetValue("persistentId"), eventNode.GetValue("pid"));
            Assert.Equal(primaryPart.GetValue("name"), eventNode.GetValue("part"));
        }

        private static void AssertAlternatingPartEvents(
            ConfigNode recording,
            PartEventType onEvent,
            PartEventType offEvent,
            double firstEventOffsetSeconds,
            double onDurationSeconds,
            double offDurationSeconds,
            float expectedOnValue,
            int expectedModuleIndex = 0,
            int expectedEventCount = 8)
        {
            ConfigNode[] events = recording.GetNodes("PART_EVENT");
            Assert.Equal(expectedEventCount, events.Length);

            ConfigNode ghost = recording.GetNode("GHOST_VISUAL_SNAPSHOT");
            Assert.NotNull(ghost);
            ConfigNode[] parts = ghost.GetNodes("PART");
            Assert.True(parts.Length >= 1, $"Missing ghost PART for {recording.GetValue("vesselName")}");
            ConfigNode primaryPart = parts[0];

            double baseUt = ParseInvariantDouble(events[0].GetValue("ut")) - firstEventOffsetSeconds;
            double expectedOffset = firstEventOffsetSeconds;
            for (int i = 0; i < events.Length; i++)
            {
                bool onPhase = (i % 2) == 0;
                ConfigNode evt = events[i];

                Assert.Equal(
                    ((int)(onPhase ? onEvent : offEvent)).ToString(CultureInfo.InvariantCulture),
                    evt.GetValue("type"));
                AssertEventTargetsPrimaryPart(evt, primaryPart);
                Assert.Equal(expectedModuleIndex.ToString(CultureInfo.InvariantCulture), evt.GetValue("midx"));

                float expectedValue = onPhase ? expectedOnValue : 0f;
                float actualValue = ParseInvariantFloat(evt.GetValue("value"));
                AssertFloatClose(expectedValue, actualValue);

                double expectedUt = baseUt + expectedOffset;
                double actualUt = ParseInvariantDouble(evt.GetValue("ut"));
                Assert.Equal(expectedUt, actualUt, 6);

                expectedOffset += onPhase ? onDurationSeconds : offDurationSeconds;
            }
        }

        [Fact]
        public void PadWalk_HasEvaGhostSnapshot()
        {
            var node = PadWalk().Build();
            Assert.Equal("Pad Walk", node.GetValue("vesselName"));
            Assert.Equal("10", node.GetValue("pointCount"));
            Assert.Equal(10, node.GetNodes("POINT").Length);
            Assert.Null(node.GetNode("VESSEL_SNAPSHOT"));

            var ghost = node.GetNode("GHOST_VISUAL_SNAPSHOT");
            Assert.NotNull(ghost);
            Assert.Equal("EVA", ghost.GetValue("type"));
        }

        [Fact]
        public void KscHopper_BuildsValidRecording()
        {
            var node = KscHopper().Build();
            Assert.Equal("KSC Hopper", node.GetValue("vesselName"));
            Assert.Equal("15", node.GetValue("pointCount"));
            Assert.Equal(15, node.GetNodes("POINT").Length);
            Assert.Empty(node.GetNodes("ORBIT_SEGMENT"));
            Assert.Null(node.GetNode("VESSEL_SNAPSHOT"));

            var ghost = node.GetNode("GHOST_VISUAL_SNAPSHOT");
            Assert.NotNull(ghost);
            Assert.Equal(3, ghost.GetNodes("PART").Length);

            // Part events: engine ignited/shutdown + SRB decouple + parachute deploy
            var partEvents = node.GetNodes("PART_EVENT");
            Assert.Equal(4, partEvents.Length);
            Assert.Equal("5", partEvents[0].GetValue("type"));   // EngineIgnited
            Assert.Equal("6", partEvents[1].GetValue("type"));   // EngineShutdown
            Assert.Equal("0", partEvents[2].GetValue("type"));   // Decoupled
            Assert.Equal("2", partEvents[3].GetValue("type"));   // ParachuteDeployed
        }

        [Fact]
        public void FleaFlight_HasVesselSnapshotAndPartEvents()
        {
            var node = FleaFlight().Build();
            Assert.Equal("Flea Flight", node.GetValue("vesselName"));

            var snapshot = node.GetNode("VESSEL_SNAPSHOT");
            Assert.NotNull(snapshot);
            Assert.Equal("Ship", snapshot.GetValue("type"));
            Assert.Equal(3, snapshot.GetNodes("PART").Length);
            Assert.Equal("Bob Kerman", snapshot.GetNodes("PART")[0].GetValue("crew"));

            // Part events: engine ignited/shutdown + SRB decouple + parachute deploy
            var partEvents = node.GetNodes("PART_EVENT");
            Assert.Equal(4, partEvents.Length);
            Assert.Equal("5", partEvents[0].GetValue("type"));   // EngineIgnited
            Assert.Equal("6", partEvents[1].GetValue("type"));   // EngineShutdown
            Assert.Equal("0", partEvents[2].GetValue("type"));   // Decoupled
            Assert.Equal("2", partEvents[3].GetValue("type"));   // ParachuteDeployed

            // Resource transition: funds increase during flight
            var points = node.GetNodes("POINT");
            double firstFunds = double.Parse(points[0].GetValue("funds"), CultureInfo.InvariantCulture);
            double lastFunds = double.Parse(points[points.Length - 1].GetValue("funds"), CultureInfo.InvariantCulture);
            Assert.True(lastFunds > firstFunds, "Funds should increase during flight");
        }

        [Fact]
        public void SuborbitalArc_BuildsValidRecording()
        {
            var node = SuborbitalArc().Build();
            Assert.Equal("Suborbital Arc", node.GetValue("vesselName"));
            Assert.Equal("25", node.GetValue("pointCount"));
            Assert.Equal(25, node.GetNodes("POINT").Length);
            Assert.Null(node.GetNode("VESSEL_SNAPSHOT"));

            var ghost = node.GetNode("GHOST_VISUAL_SNAPSHOT");
            Assert.NotNull(ghost);
            Assert.Equal(3, ghost.GetNodes("PART").Length);

            // Verify UT ordering
            var points = node.GetNodes("POINT");
            double prevUT = 0;
            foreach (var pt in points)
            {
                double ut = double.Parse(pt.GetValue("ut"), CultureInfo.InvariantCulture);
                Assert.True(ut > prevUT, $"UT {ut} should be > {prevUT}");
                prevUT = ut;
            }

            // Part events: engine ignited/shutdown + SRB decouple
            var partEvents = node.GetNodes("PART_EVENT");
            Assert.Equal(3, partEvents.Length);
            Assert.Equal("5", partEvents[0].GetValue("type"));   // EngineIgnited
            Assert.Equal("6", partEvents[1].GetValue("type"));   // EngineShutdown
            Assert.Equal("0", partEvents[2].GetValue("type"));   // Decoupled
        }

        [Fact]
        public void KscPadDestroyed_HasNoSnapshot()
        {
            var node = KscPadDestroyed().Build();
            Assert.Equal("KSC Pad Destroyed", node.GetValue("vesselName"));
            Assert.Equal(7, node.GetNodes("POINT").Length);
            Assert.Null(node.GetNode("VESSEL_SNAPSHOT"));
            Assert.Null(node.GetNode("GHOST_VISUAL_SNAPSHOT"));
        }

        [Fact]
        public void Orbit1_HasOrbitSegmentAndSnapshot()
        {
            var node = Orbit1().Build();
            Assert.Equal("Orbit-1", node.GetValue("vesselName"));
            Assert.Equal(11, node.GetNodes("POINT").Length);
            Assert.Single(node.GetNodes("ORBIT_SEGMENT"));

            var seg = node.GetNodes("ORBIT_SEGMENT")[0];
            Assert.Equal("Kerbin", seg.GetValue("body"));
            Assert.Equal("1", seg.GetValue("ofrY"));  // retrograde rotation stored

            var snapshot = node.GetNode("VESSEL_SNAPSHOT");
            Assert.NotNull(snapshot);
            Assert.Equal("Orbit-1", snapshot.GetValue("name"));
            Assert.Equal("ORBITING", snapshot.GetValue("sit"));

            // Multi-part vessel: pod + fuel tank + engine
            var parts = snapshot.GetNodes("PART");
            Assert.Equal(3, parts.Length);
            Assert.Equal("Bill Kerman", parts[0].GetValue("crew"));
            Assert.Equal("fuelTank", parts[1].GetValue("name"));
            Assert.Equal("liquidEngine", parts[2].GetValue("name"));

            // Part events: engine ignited/shutdown + stage separation
            var partEvents = node.GetNodes("PART_EVENT");
            Assert.Equal(3, partEvents.Length);
            Assert.Equal("5", partEvents[0].GetValue("type"));   // EngineIgnited
            Assert.Equal("6", partEvents[1].GetValue("type"));   // EngineShutdown
            Assert.Equal("0", partEvents[2].GetValue("type"));   // Decoupled
        }

        [Fact]
        public void Orbit1_OrbitSegment_HasAngularVelocityKeys()
        {
            // Build and check the orbit segment has no av keys by default
            var node = Orbit1().Build();
            var seg = node.GetNodes("ORBIT_SEGMENT")[0];
            Assert.Null(seg.GetValue("avX"));  // default Orbit1 has no angular velocity

            // Build a fresh one with angular velocity
            var b2 = new RecordingBuilder("Orbit-1-Spinning");
            double t = 17180;
            double segStart = t + 500, segEnd = t + 3000;
            b2.AddOrbitSegment(segStart, segEnd,
                inc: 28.5, ecc: 0.001, sma: 700000,
                lan: 90, argPe: 45, mna: 0, epoch: segStart,
                body: "Kerbin",
                avX: 0.1f);
            var node2 = b2.Build();
            var seg2 = node2.GetNodes("ORBIT_SEGMENT")[0];
            Assert.NotNull(seg2.GetValue("avX"));
            // Parse and verify
            float avX;
            Assert.True(float.TryParse(seg2.GetValue("avX"),
                NumberStyles.Float,
                CultureInfo.InvariantCulture, out avX));
            Assert.Equal(0.1f, avX, 0.00001f);  // tolerance
        }

        [Fact]
        public void TruncatedPlaneCruise_BuildsValidRecording()
        {
            var node = TruncatedPlaneCruise().Build();
            Assert.Equal("Truncated Plane Cruise", node.GetValue("vesselName"));
            Assert.Equal(6, node.GetNodes("POINT").Length);
            Assert.Empty(node.GetNodes("ORBIT_SEGMENT"));
            Assert.NotNull(node.GetNode("GHOST_VISUAL_SNAPSHOT"));
        }

        [Fact]
        public void TruncatedSuborbitalRecording_HasKerbinTailSegment()
        {
            var node = TruncatedSuborbitalRecording().Build();
            Assert.Equal("Truncated Suborbital Recording", node.GetValue("vesselName"));
            Assert.Equal(5, node.GetNodes("POINT").Length);
            Assert.Single(node.GetNodes("ORBIT_SEGMENT"));
            Assert.Equal("Kerbin", node.GetNodes("ORBIT_SEGMENT")[0].GetValue("body"));
        }

        [Fact]
        public void TruncatedHyperbolicRecording_HasHyperbolicOrbitSegment()
        {
            var node = TruncatedHyperbolicRecording().Build();
            Assert.Equal("Truncated Hyperbolic Recording", node.GetValue("vesselName"));
            Assert.Single(node.GetNodes("ORBIT_SEGMENT"));
            Assert.Equal("Kerbin", node.GetNodes("ORBIT_SEGMENT")[0].GetValue("body"));
            Assert.Equal("-4500000", node.GetNodes("ORBIT_SEGMENT")[0].GetValue("sma"));
        }

        [Fact]
        public void TruncatedMunFlybyRecording_HasKerbinOrbitSnapshot()
        {
            var node = TruncatedMunFlybyRecording().Build();
            Assert.Equal("Truncated Mun Flyby Recording", node.GetValue("vesselName"));
            Assert.Single(node.GetNodes("ORBIT_SEGMENT"));
            Assert.Equal("Kerbin", node.GetNodes("ORBIT_SEGMENT")[0].GetValue("body"));
            Assert.NotNull(node.GetNode("VESSEL_SNAPSHOT"));
        }

        [Fact]
        public void TruncatedMunImpactRecording_HasMunOrbitSegment()
        {
            var node = TruncatedMunImpactRecording().Build();
            Assert.Equal("Truncated Mun Impact Recording", node.GetValue("vesselName"));
            Assert.Single(node.GetNodes("ORBIT_SEGMENT"));
            Assert.Equal("Mun", node.GetNodes("ORBIT_SEGMENT")[0].GetValue("body"));
            Assert.NotNull(node.GetNode("GHOST_VISUAL_SNAPSHOT"));
        }

        [Fact]
        public void CloseSpawnConflict_HasLandedSnapshotNearKsc()
        {
            var node = CloseSpawnConflict().Build();
            Assert.Equal("Close Spawn Conflict", node.GetValue("vesselName"));
            var snapshot = node.GetNode("VESSEL_SNAPSHOT");
            Assert.NotNull(snapshot);
            Assert.Equal("LANDED", snapshot.GetValue("sit"));
            Assert.Equal(3, snapshot.GetNodes("PART").Length);
            Assert.Equal("Jebediah Kerman", snapshot.GetNodes("PART")[0].GetValue("crew"));
        }

        [Fact]
        public void IslandProbe_HasFleaRocketWithCrew()
        {
            var node = IslandProbe().Build();
            Assert.Equal("Island Probe", node.GetValue("vesselName"));
            Assert.Equal(20, node.GetNodes("POINT").Length);

            var snapshot = node.GetNode("VESSEL_SNAPSHOT");
            Assert.NotNull(snapshot);
            Assert.Equal("LANDED", snapshot.GetValue("sit"));
            Assert.Equal("Ship", snapshot.GetValue("type"));

            var parts = snapshot.GetNodes("PART");
            Assert.Equal(3, parts.Length);
            Assert.Equal("Valentina Kerman", parts[0].GetValue("crew"));
        }

        [Fact]
        public void ScenarioWriter_SerializesCorrectly()
        {
            var writer = new ScenarioWriter();
            writer.AddRecordingAsTree(KscHopper());

            var scenarioNode = writer.BuildScenarioNode();
            Assert.Equal("ParsekScenario", scenarioNode.GetValue("name"));
            Assert.Single(scenarioNode.GetNodes("RECORDING_TREE"));

            string text = writer.SerializeConfigNode(scenarioNode, "SCENARIO", 1);
            Assert.Contains("name = ParsekScenario", text);
            Assert.Contains("RECORDING_TREE", text);
        }

        [Fact]
        public void ScenarioWriter_AddRecordingsAsTree_PreservesChainParentLinks()
        {
            var writer = new ScenarioWriter().WithV3Format();
            var segments = EvaBoardChain();
            for (int i = 0; i < segments.Length; i++)
                segments[i].WithLoopPlayback().WithRecordingGroup("Synthetic");

            writer.AddRecordingsAsTree(segments);

            var scenarioNode = writer.BuildScenarioNode();
            var treeNodes = scenarioNode.GetNodes("RECORDING_TREE");
            Assert.Single(treeNodes);

            var tree = RecordingTree.Load(treeNodes[0]);
            Assert.Equal(segments.Length, tree.Recordings.Count);
            Assert.Equal("chain-seg0", tree.RootRecordingId);
            Assert.Equal("Flea Chain", tree.TreeName);
            Assert.Equal(tree.Id, tree.Recordings["chain-seg0"].TreeId);
            Assert.Equal(tree.Id, tree.Recordings["chain-seg1"].TreeId);
            Assert.Equal(tree.Id, tree.Recordings["chain-seg2"].TreeId);
            Assert.Equal("chain-seg0", tree.Recordings["chain-seg1"].ParentRecordingId);
            Assert.Equal("chain-seg1", tree.Recordings["chain-seg2"].ParentRecordingId);
        }

        [Fact]
        public void ScenarioWriter_InjectIntoSave_InsertsBeforeFlightstate()
        {
            string fakeSave =
                "GAME\n{\n" +
                "\tSCENARIO\n\t{\n\t\tname = SomeOther\n\t\tscene = 5\n\t}\n" +
                "\tFLIGHTSTATE\n\t{\n\t\tversion = 1.12.5\n\t}\n" +
                "}\n";

            var writer = new ScenarioWriter();
            writer.AddRecordingAsTree(KscHopper());

            string result = writer.InjectIntoSave(fakeSave);

            // ParsekScenario appears before FLIGHTSTATE
            int scenarioIdx = result.IndexOf("name = ParsekScenario");
            int flightstateIdx = result.IndexOf("FLIGHTSTATE");
            Assert.True(scenarioIdx > 0);
            Assert.True(scenarioIdx < flightstateIdx);

            // Original scenario still present
            Assert.Contains("name = SomeOther", result);
        }

        [Fact]
        public void ScenarioWriter_InjectIntoSave_ReplacesExistingParsekScenario()
        {
            string saveWithParsek =
                "GAME\n{\n" +
                "\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n\t\tscene = 5\n\t\tRECORDING\n\t\t{\n\t\t\tvesselName = Old\n\t\t}\n\t}\n" +
                "\tFLIGHTSTATE\n\t{\n\t\tversion = 1.12.5\n\t}\n" +
                "}\n";

            var writer = new ScenarioWriter();
            writer.AddRecordingAsTree(KscHopper());

            string result = writer.InjectIntoSave(saveWithParsek);

            // Only one ParsekScenario
            int firstIdx = result.IndexOf("name = ParsekScenario");
            int secondIdx = result.IndexOf("name = ParsekScenario", firstIdx + 1);
            Assert.True(firstIdx > 0);
            Assert.Equal(-1, secondIdx);

            // Old recording gone, new one present
            Assert.DoesNotContain("vesselName = Old", result);
            Assert.Contains("vesselName = KSC Hopper", result);
        }

        [Fact]
        public void ScenarioWriter_InjectIntoSave_Idempotent()
        {
            string fakeSave =
                "GAME\n{\n" +
                "\tFLIGHTSTATE\n\t{\n\t\tversion = 1.12.5\n\t}\n" +
                "}\n";

            var writer = new ScenarioWriter();
            writer.AddRecordingAsTree(KscHopper());

            string first = writer.InjectIntoSave(fakeSave);
            string second = writer.InjectIntoSave(first);

            // Count occurrences of ParsekScenario
            int count = 0;
            int idx = 0;
            while ((idx = second.IndexOf("name = ParsekScenario", idx)) >= 0)
            {
                count++;
                idx += 1;
            }
            Assert.Equal(1, count);
        }

        [Fact]
        public void ScenarioWriter_InjectIntoSave_HandlesVariousWhitespace()
        {
            // Tabs + extra spacing, CRLF line endings, extra values in scenario
            string saveWithParsek =
                "GAME\r\n{\r\n" +
                "\tSCENARIO\r\n\t{\r\n" +
                "\t\tname = ParsekScenario\r\n" +
                "\t\tscene = 5, 6, 7, 8\r\n" +
                "\t\tRECORDING\r\n\t\t{\r\n" +
                "\t\t\tvesselName = Old\r\n" +
                "\t\t\tpointCount = 5\r\n" +
                "\t\t\tPOINT\r\n\t\t\t{\r\n\t\t\t\tut = 100\r\n\t\t\t}\r\n" +
                "\t\t}\r\n" +
                "\t}\r\n" +
                "\tFLIGHTSTATE\r\n\t{\r\n\t\tversion = 1.12.5\r\n\t}\r\n" +
                "}\r\n";

            var writer = new ScenarioWriter();
            writer.AddRecordingAsTree(KscHopper());

            string result = writer.InjectIntoSave(saveWithParsek);

            // Only one ParsekScenario
            int firstIdx = result.IndexOf("name = ParsekScenario");
            int secondIdx = result.IndexOf("name = ParsekScenario", firstIdx + 1);
            Assert.True(firstIdx > 0);
            Assert.Equal(-1, secondIdx);

            // Old data gone
            Assert.DoesNotContain("vesselName = Old", result);
            Assert.Contains("vesselName = KSC Hopper", result);
        }

        [Fact]
        public void VesselSnapshotBuilder_DeterministicPid()
        {
            var v1 = VesselSnapshotBuilder.ProbeShip("Test", pid: 42).Build();
            var v2 = VesselSnapshotBuilder.ProbeShip("Test", pid: 42).Build();
            Assert.Equal(v1.GetValue("pid"), v2.GetValue("pid"));
        }

        #endregion

        #region v3 External File Tests

        [Fact]
        public void SerializeTrajectory_RoundTrip_PreservesData()
        {
            RecordingStore.SuppressLogging = true;
            MilestoneStore.ResetForTesting();
            bool priorGameStateSuppress = GameStateStore.SuppressLogging;
            GameStateStore.SuppressLogging = true;
            try
            {
                // Build a recording with points, orbit segments, and part events
                var rec = new Recording();
                rec.RecordingId = "roundtrip_test";
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = 100.5, latitude = -0.0972, longitude = -74.5575, altitude = 77.3,
                    rotation = new Quaternion(0.1f, 0.2f, 0.3f, 0.9f),
                    velocity = new Vector3(10.5f, 20.3f, -5.7f),
                    bodyName = "Kerbin", funds = 42000.5, science = 12.3f, reputation = 5.7f
                });
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = 103.5, latitude = -0.0970, longitude = -74.5570, altitude = 150.0,
                    rotation = new Quaternion(0.15f, 0.25f, 0.35f, 0.85f),
                    velocity = new Vector3(15.0f, 25.0f, -3.0f),
                    bodyName = "Kerbin", funds = 42000.5, science = 12.3f, reputation = 5.7f
                });
                rec.OrbitSegments.Add(new OrbitSegment
                {
                    startUT = 200, endUT = 500, inclination = 28.5, eccentricity = 0.001,
                    semiMajorAxis = 700000, longitudeOfAscendingNode = 90,
                    argumentOfPeriapsis = 45, meanAnomalyAtEpoch = 0, epoch = 200,
                    bodyName = "Kerbin"
                });
                rec.PartEvents.Add(new PartEvent
                {
                    ut = 150, partPersistentId = 12345, eventType = PartEventType.Decoupled,
                    partName = "solidBooster"
                });

                // Serialize to ConfigNode
                var node = new ConfigNode("PARSEK_RECORDING");
                node.AddValue("version",
                    RecordingStore.CurrentRecordingFormatVersion.ToString(CultureInfo.InvariantCulture));
                node.AddValue("recordingSchemaGeneration",
                    RecordingStore.CurrentRecordingSchemaGeneration.ToString(CultureInfo.InvariantCulture));
                node.AddValue("recordingId", rec.RecordingId);
                TrajectoryTextSidecarCodec.SerializeTrajectoryInto(node, rec);

                // Deserialize into a fresh recording
                var rec2 = new Recording();
                TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(node, rec2);

                // Verify points
                Assert.Equal(rec.Points.Count, rec2.Points.Count);
                Assert.Equal(rec.Points[0].ut, rec2.Points[0].ut);
                Assert.Equal(rec.Points[0].latitude, rec2.Points[0].latitude);
                Assert.Equal(rec.Points[0].longitude, rec2.Points[0].longitude);
                Assert.Equal(rec.Points[0].altitude, rec2.Points[0].altitude);
                Assert.Equal(rec.Points[0].bodyName, rec2.Points[0].bodyName);
                Assert.Equal(rec.Points[0].funds, rec2.Points[0].funds);
                Assert.Equal((double)rec.Points[0].science, (double)rec2.Points[0].science, 3);
                Assert.Equal((double)rec.Points[0].reputation, (double)rec2.Points[0].reputation, 3);
                Assert.Equal(rec.Points[1].ut, rec2.Points[1].ut);

                // Verify orbit segments
                Assert.Equal(rec.OrbitSegments.Count, rec2.OrbitSegments.Count);
                Assert.Equal(rec.OrbitSegments[0].startUT, rec2.OrbitSegments[0].startUT);
                Assert.Equal(rec.OrbitSegments[0].semiMajorAxis, rec2.OrbitSegments[0].semiMajorAxis);
                Assert.Equal(rec.OrbitSegments[0].bodyName, rec2.OrbitSegments[0].bodyName);

                // Verify part events
                Assert.Equal(rec.PartEvents.Count, rec2.PartEvents.Count);
                Assert.Equal(rec.PartEvents[0].ut, rec2.PartEvents[0].ut);
                Assert.Equal(rec.PartEvents[0].partPersistentId, rec2.PartEvents[0].partPersistentId);
                Assert.Equal(rec.PartEvents[0].eventType, rec2.PartEvents[0].eventType);
                Assert.Equal(rec.PartEvents[0].partName, rec2.PartEvents[0].partName);
            }
            finally
            {
                RecordingStore.SuppressLogging = false;
                // The flag is static and this class is [Collection("Sequential")]: leaving it raised
                // suppresses GameStateStore logging for every later cell in the collection.
                GameStateStore.SuppressLogging = priorGameStateSuppress;
            }
        }

        [Fact]
        public void SerializeTrajectory_SaveToFile_WritesExpectedContent()
        {
            RecordingStore.SuppressLogging = true;
            MilestoneStore.ResetForTesting();
            bool priorGameStateSuppress = GameStateStore.SuppressLogging;
            GameStateStore.SuppressLogging = true;
            string tempDir = Path.Combine(Path.GetTempPath(), "parsek_test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                // Build recording with data
                var rec = new Recording { RecordingId = "filetest" };
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = 500, latitude = 1.5, longitude = -74.0, altitude = 100,
                    rotation = new Quaternion(0, 0, 0, 1), velocity = new Vector3(5, 10, 0),
                    bodyName = "Kerbin", funds = 1000
                });
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = 503, latitude = 1.6, longitude = -73.9, altitude = 200,
                    rotation = new Quaternion(0, 0, 0, 1), velocity = new Vector3(5, 15, 0),
                    bodyName = "Kerbin"
                });

                // Serialize to ConfigNode and save to file
                var precNode = new ConfigNode("PARSEK_RECORDING");
                precNode.AddValue("version",
                    RecordingStore.CurrentRecordingFormatVersion.ToString(CultureInfo.InvariantCulture));
                precNode.AddValue("recordingSchemaGeneration",
                    RecordingStore.CurrentRecordingSchemaGeneration.ToString(CultureInfo.InvariantCulture));
                precNode.AddValue("recordingId", "filetest");
                TrajectoryTextSidecarCodec.SerializeTrajectoryInto(precNode, rec);

                string precPath = Path.Combine(tempDir, "filetest.prec");
                precNode.Save(precPath);

                // Verify file exists and contains expected content
                Assert.True(File.Exists(precPath), "Expected .prec file to be written");
                string content = File.ReadAllText(precPath);
                Assert.Contains("recordingId = filetest", content);
                Assert.Contains(
                    "version = " + RecordingStore.CurrentRecordingFormatVersion.ToString(CultureInfo.InvariantCulture),
                    content);
                Assert.Contains(
                    "recordingSchemaGeneration = " +
                    RecordingStore.CurrentRecordingSchemaGeneration.ToString(CultureInfo.InvariantCulture),
                    content);
                Assert.Contains("POINT", content);
                Assert.Contains("ut = 500", content);
                Assert.Contains("ut = 503", content);
                Assert.Contains("body = Kerbin", content);

                // Also save a vessel snapshot and verify
                var vesselSnapshot = VesselSnapshotBuilder.ProbeShip("Test Probe", pid: 999).Build();
                string vesselPath = Path.Combine(tempDir, "filetest_vessel.craft");
                vesselSnapshot.Save(vesselPath);

                Assert.True(File.Exists(vesselPath), "Expected _vessel.craft file to be written");
                string vesselContent = File.ReadAllText(vesselPath);
                Assert.Contains("name = Test Probe", vesselContent);
            }
            finally
            {
                RecordingStore.SuppressLogging = false;
                GameStateStore.SuppressLogging = priorGameStateSuppress;
                Directory.Delete(tempDir, true);
            }
        }

        [Fact]
        public void RecordingBuilder_BuildV3Metadata_HasNoInlineData()
        {
            var builder = new RecordingBuilder("Test Vessel")
                .WithRecordingId("abc123")
                .AddPoint(100, 0, 0, 0)
                .AddPoint(103, 0.1, 0.1, 100)
                .AddOrbitSegment(200, 500)
                .AddPartEvent(150, 12345, 0, "solidBooster")
                .WithVesselSnapshot(VesselSnapshotBuilder.ProbeShip("Test"));

            var v3Node = builder.BuildV3Metadata();

            // Has metadata
            Assert.Equal("Test Vessel", v3Node.GetValue("vesselName"));
            Assert.Equal("abc123", v3Node.GetValue("recordingId"));
            Assert.Equal(RecordingStore.CurrentRecordingFormatVersion.ToString(CultureInfo.InvariantCulture),
                v3Node.GetValue("recordingFormatVersion"));
            Assert.Equal("2", v3Node.GetValue("pointCount"));

            // No inline bulk data
            Assert.Empty(v3Node.GetNodes("POINT"));
            Assert.Empty(v3Node.GetNodes("ORBIT_SEGMENT"));
            Assert.Empty(v3Node.GetNodes("PART_EVENT"));
            Assert.Null(v3Node.GetNode("VESSEL_SNAPSHOT"));
            Assert.Null(v3Node.GetNode("GHOST_VISUAL_SNAPSHOT"));
        }

        [Fact]
        public void RecordingBuilder_WithLoopPlayback_WritesLoopMetadata()
        {
            var node = new RecordingBuilder("Loop Test")
                .WithRecordingId("loop123")
                .WithLoopPlayback(loop: true, intervalSeconds: 0.0)
                .AddPoint(100, 0, 0, 0)
                .AddPoint(108, 0, 0, 0)
                .BuildV3Metadata();

            Assert.Equal("True", node.GetValue("loopPlayback"));
            // #412: builder auto-derives the interval from trajectory duration (8 s here)
            // when the caller leaves intervalSeconds=0 with loop=true, so fixtures never
            // persist a degenerate value that triggers the ResolveLoopInterval clamp warning.
            // Duration must be >= MinCycleDuration (5 s, #443) for auto-derivation to pick
            // up the duration; shorter trajectories fall back to DefaultLoopIntervalSeconds.
            Assert.Equal("8", node.GetValue("loopIntervalSeconds"));
        }

        [Fact]
        public void RecordingBuilder_BuildTrajectoryNode_HasBulkData()
        {
            var builder = new RecordingBuilder("Test Vessel")
                .WithRecordingId("abc123")
                .AddPoint(100, 0, 0, 0)
                .AddPoint(103, 0.1, 0.1, 100)
                .AddOrbitSegment(200, 500)
                .AddPartEvent(150, 12345, 0, "solidBooster");

            var trajNode = builder.BuildTrajectoryNode();

            Assert.Equal("PARSEK_RECORDING", trajNode.name);
            Assert.Equal(RecordingStore.CurrentRecordingFormatVersion.ToString(CultureInfo.InvariantCulture),
                trajNode.GetValue("version"));
            Assert.Equal("abc123", trajNode.GetValue("recordingId"));
            Assert.Equal(2, trajNode.GetNodes("POINT").Length);
            Assert.Single(trajNode.GetNodes("ORBIT_SEGMENT"));
            Assert.Single(trajNode.GetNodes("PART_EVENT"));
        }

        [Fact]
        public void RecordingBuilder_WithCustomFormatVersion_PreservesVersion()
        {
            var builder = new RecordingBuilder("Custom Version Test")
                .WithRecordingId("customvertest")
                .WithFormatVersion(42)
                .AddPoint(100, 0, 0, 0)
                .AddPoint(103, 0.1, 0.1, 100);

            var trajNode = builder.BuildTrajectoryNode();
            Assert.Equal("42", trajNode.GetValue("version"));

            var metaNode = builder.BuildV3Metadata();
            Assert.Equal("42", metaNode.GetValue("recordingFormatVersion"));
        }

        [Fact]
        public void ScenarioWriter_V3Format_ProducesTreeNodes()
        {
            var writer = new ScenarioWriter().WithV3Format();
            writer.AddRecordingAsTree(KscHopper());

            var scenarioNode = writer.BuildScenarioNode();
            Assert.Empty(scenarioNode.GetNodes("RECORDING"));
            Assert.Single(scenarioNode.GetNodes("RECORDING_TREE"));

            var treeNode = scenarioNode.GetNodes("RECORDING_TREE")[0];
            Assert.NotNull(treeNode.GetValue("treeName"));
            Assert.Equal("KSC Hopper", treeNode.GetValue("treeName"));
        }

        [Fact]
        public void LightShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = LightShowcaseRecordings(baseUT: 17000);
            Assert.Equal(10, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Lights v1", first.GetValue("vesselName"));
            Assert.Equal("9", first.GetValue("pointCount"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            // #412: builder derives the interval from the 24 s static showcase trajectory so
            // playback loops seamlessly at the recording's own length instead of storing 0
            // (which would spam ResolveLoopInterval's clamp warning at playback time).
            Assert.Equal("24", first.GetValue("loopIntervalSeconds"));
            Assert.Equal(7, first.GetNodes("PART_EVENT").Length);

            var ghost = first.GetNode("GHOST_VISUAL_SNAPSHOT");
            Assert.NotNull(ghost);
            var parts = ghost.GetNodes("PART");
            Assert.True(parts.Length >= 1);
            Assert.Equal("domeLight1", parts[0].GetValue("name"));
            Assert.Equal("0,-0.7071068,0,0.7071068", parts[0].GetValue("rotation"));
        }

        [Fact]
        public void DeployableShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = DeployableShowcaseRecordings(baseUT: 17000);
            Assert.Equal(18, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Solar Tracking", first.GetValue("vesselName"));
            Assert.Equal("9", first.GetValue("pointCount"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            // Verify event types alternate DeployableExtended / DeployableRetracted
            var events = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.DeployableExtended).ToString(), events[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.DeployableRetracted).ToString(), events[1].GetValue("type"));

            // Event PID must match the ghost part's persistentId for playback to find it
            var ghost = first.GetNode("GHOST_VISUAL_SNAPSHOT");
            Assert.NotNull(ghost);
            Assert.Equal("solarPanels4", ghost.GetNodes("PART")[0].GetValue("name"));
            string ghostPartPid = ghost.GetNodes("PART")[0].GetValue("persistentId");
            Assert.Equal(ghostPartPid, events[0].GetValue("pid"));

            var names = new[]
            {
                "solarPanels4", "largeSolarPanel", "LgRadialSolarPanel", "solarPanelOX10C", "solarPanelOX10L",
                "solarPanels1", "solarPanels2", "solarPanels3", "solarPanels5", "solarPanelSP10C",
                "solarPanelSP10L", "longAntenna", "commDish", "HighGainAntenna", "HighGainAntenna5",
                "HighGainAntenna5.v2", "mediumDishAntenna", "foldingRadSmall"
            };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], g.GetNodes("PART")[0].GetValue("name"));
            }
        }

        [Fact]
        public void GearShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = GearShowcaseRecordings(baseUT: 17000);
            Assert.Equal(7, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Gear Bay", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            var events = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.GearDeployed).ToString(), events[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.GearRetracted).ToString(), events[1].GetValue("type"));

            var ghost = first.GetNode("GHOST_VISUAL_SNAPSHOT");
            Assert.NotNull(ghost);
            Assert.Equal("SmallGearBay", ghost.GetNodes("PART")[0].GetValue("name"));
            Assert.Equal(ghost.GetNodes("PART")[0].GetValue("persistentId"), events[0].GetValue("pid"));

            var names = new[] { "SmallGearBay", "GearSmall", "GearMedium", "GearLarge",
                "landingLeg1", "landingLeg1-2", "miniLandingLeg" };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], g.GetNodes("PART")[0].GetValue("name"));
            }
        }

        [Fact]
        public void CargoBayShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = CargoBayShowcaseRecordings(baseUT: 17000);
            Assert.Equal(11, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Service Bay", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            var events = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.CargoBayOpened).ToString(), events[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.CargoBayClosed).ToString(), events[1].GetValue("type"));

            // Uses dot-form part name (KSP converts underscores to dots at runtime)
            var ghost = first.GetNode("GHOST_VISUAL_SNAPSHOT");
            Assert.NotNull(ghost);
            Assert.Equal("ServiceBay.125.v2", ghost.GetNodes("PART")[0].GetValue("name"));
            Assert.Equal(ghost.GetNodes("PART")[0].GetValue("persistentId"), events[0].GetValue("pid"));

            var names = new[]
            {
                "ServiceBay.125.v2", "ServiceBay.250.v2", "ServiceModule18", "ServiceModule25", "Size1to0ServiceModule",
                "mk2CargoBayS", "mk2CargoBayL", "mk3CargoBayS", "mk3CargoBayM", "mk3CargoBayL", "mk3CargoRamp"
            };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], g.GetNodes("PART")[0].GetValue("name"));
            }
        }

        [Fact]
        public void EngineShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = EngineShowcaseRecordings(baseUT: 17000);
            Assert.Equal(47, recordings.Length);

            // First entry: liquid with shroud (LV-T30) → 8 events, first is ShroudJettisoned
            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - LV-T30", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            var events = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.ShroudJettisoned).ToString(), events[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.EngineIgnited).ToString(), events[1].GetValue("type"));
            Assert.Equal("0.3", events[1].GetValue("value"));
            Assert.Equal(((int)PartEventType.EngineThrottle).ToString(), events[2].GetValue("type"));

            var ghost = first.GetNode("GHOST_VISUAL_SNAPSHOT");
            Assert.NotNull(ghost);
            Assert.Equal("liquidEngine", ghost.GetNodes("PART")[0].GetValue("name"));
            Assert.Equal(ghost.GetNodes("PART")[0].GetValue("persistentId"), events[0].GetValue("pid"));

            // SRB with shroud (index 16 = Flea v2) → 3 events
            var srbShroud = recordings[16].Build();
            Assert.Equal("Part Showcase - Flea v2", srbShroud.GetValue("vesselName"));
            Assert.Equal(3, srbShroud.GetNodes("PART_EVENT").Length);
            var srbEvents = srbShroud.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.ShroudJettisoned).ToString(), srbEvents[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.EngineIgnited).ToString(), srbEvents[1].GetValue("type"));
            Assert.Equal("1", srbEvents[1].GetValue("value"));
            Assert.Equal(((int)PartEventType.EngineShutdown).ToString(), srbEvents[2].GetValue("type"));

            // Liquid flame-only (index 20 = Ant) → 8 events, first is EngineIgnited
            var flameOnly = recordings[20].Build();
            Assert.Equal("Part Showcase - Ant", flameOnly.GetValue("vesselName"));
            Assert.Equal(8, flameOnly.GetNodes("PART_EVENT").Length);
            var flameEvents = flameOnly.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.EngineIgnited).ToString(), flameEvents[0].GetValue("type"));
            Assert.Equal("0.3", flameEvents[0].GetValue("value"));

            // Late large-liquid rows also use shroud+jettison (indices 26-28).
            var mainsail = recordings[26].Build();
            Assert.Equal("Part Showcase - Mainsail", mainsail.GetValue("vesselName"));
            Assert.Equal(8, mainsail.GetNodes("PART_EVENT").Length);
            Assert.Equal(((int)PartEventType.ShroudJettisoned).ToString(), mainsail.GetNodes("PART_EVENT")[0].GetValue("type"));

            var skipper = recordings[27].Build();
            Assert.Equal("Part Showcase - Skipper", skipper.GetValue("vesselName"));
            Assert.Equal(8, skipper.GetNodes("PART_EVENT").Length);
            Assert.Equal(((int)PartEventType.ShroudJettisoned).ToString(), skipper.GetNodes("PART_EVENT")[0].GetValue("type"));

            var ssme = recordings[28].Build();
            Assert.Equal("Part Showcase - SSME", ssme.GetValue("vesselName"));
            Assert.Equal(8, ssme.GetNodes("PART_EVENT").Length);
            Assert.Equal(((int)PartEventType.ShroudJettisoned).ToString(), ssme.GetNodes("PART_EVENT")[0].GetValue("type"));

            // SRB flame-only (index 33 = Thumper) → 2 events
            var srbFlame = recordings[33].Build();
            Assert.Equal("Part Showcase - Thumper", srbFlame.GetValue("vesselName"));
            Assert.Equal(2, srbFlame.GetNodes("PART_EVENT").Length);
            var srbFlameEvents = srbFlame.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.EngineIgnited).ToString(), srbFlameEvents[0].GetValue("type"));
            Assert.Equal("1", srbFlameEvents[0].GetValue("value"));
            Assert.Equal(((int)PartEventType.EngineShutdown).ToString(), srbFlameEvents[1].GetValue("type"));

            // Jet (index 39 = Juno) → 8 events
            var jet = recordings[39].Build();
            Assert.Equal("Part Showcase - Juno", jet.GetValue("vesselName"));
            Assert.Equal(8, jet.GetNodes("PART_EVENT").Length);

            // Ion (index 44) → 8 events
            var ion = recordings[44].Build();
            Assert.Equal("Part Showcase - Ion", ion.GetValue("vesselName"));
            Assert.Equal(8, ion.GetNodes("PART_EVENT").Length);
        }

        [Fact]
        public void EngineShowcaseRecordings_AllEntriesFollowExpectedEventProfiles()
        {
            var recordings = EngineShowcaseRecordings(baseUT: 17000);
            Assert.Equal(47, recordings.Length);

            for (int i = 0; i < recordings.Length; i++)
            {
                ConfigNode built = recordings[i].Build();
                ConfigNode[] events = built.GetNodes("PART_EVENT");
                Assert.True(events.Length == 2 || events.Length == 3 || events.Length == 8,
                    $"Unexpected event count {events.Length} for '{built.GetValue("vesselName")}'");

                ConfigNode ghost = built.GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.NotNull(ghost);
                ConfigNode[] parts = ghost.GetNodes("PART");
                Assert.Single(parts);
                string expectedPid = parts[0].GetValue("persistentId");

                double previousUt = double.MinValue;
                for (int e = 0; e < events.Length; e++)
                {
                    Assert.Equal(expectedPid, events[e].GetValue("pid"));
                    double ut = double.Parse(events[e].GetValue("ut"), CultureInfo.InvariantCulture);
                    Assert.True(ut > previousUt,
                        $"Non-monotonic UT in '{built.GetValue("vesselName")}' at event {e}");
                    previousUt = ut;
                }

                if (events.Length == 2)
                {
                    Assert.Equal(((int)PartEventType.EngineIgnited).ToString(), events[0].GetValue("type"));
                    Assert.Equal("1", events[0].GetValue("value"));
                    Assert.Equal(((int)PartEventType.EngineShutdown).ToString(), events[1].GetValue("type"));
                    continue;
                }

                if (events.Length == 3)
                {
                    Assert.Equal(((int)PartEventType.ShroudJettisoned).ToString(), events[0].GetValue("type"));
                    Assert.Equal(((int)PartEventType.EngineIgnited).ToString(), events[1].GetValue("type"));
                    Assert.Equal("1", events[1].GetValue("value"));
                    Assert.Equal(((int)PartEventType.EngineShutdown).ToString(), events[2].GetValue("type"));
                    continue;
                }

                // RAPIER mode-switch showcase has a custom event profile (3 ignite/3 shutdown).
                string vesselName = built.GetValue("vesselName");
                if (string.Equals(vesselName, "Part Showcase - RAPIER", System.StringComparison.Ordinal))
                    continue;

                int shroudCount = 0;
                int igniteCount = 0;
                int throttleCount = 0;
                int shutdownCount = 0;
                int firstIgniteIndex = -1;
                for (int e = 0; e < events.Length; e++)
                {
                    int eventType = int.Parse(events[e].GetValue("type"), CultureInfo.InvariantCulture);
                    if (eventType == (int)PartEventType.ShroudJettisoned)
                        shroudCount++;
                    else if (eventType == (int)PartEventType.EngineIgnited)
                    {
                        igniteCount++;
                        if (firstIgniteIndex < 0)
                            firstIgniteIndex = e;
                    }
                    else if (eventType == (int)PartEventType.EngineThrottle)
                        throttleCount++;
                    else if (eventType == (int)PartEventType.EngineShutdown)
                        shutdownCount++;
                }

                Assert.True(shroudCount == 0 || shroudCount == 1);
                Assert.Equal(2, igniteCount);
                Assert.Equal(2, shutdownCount);
                Assert.Equal(shroudCount == 1 ? 3 : 4, throttleCount);
                Assert.True(firstIgniteIndex >= 0);
                Assert.Equal("0.3", events[firstIgniteIndex].GetValue("value"));

                int expectedFirstType = shroudCount == 1
                    ? (int)PartEventType.ShroudJettisoned
                    : (int)PartEventType.EngineIgnited;
                Assert.Equal(expectedFirstType.ToString(CultureInfo.InvariantCulture), events[0].GetValue("type"));
            }
        }

        [Fact]
        public void EngineShowcaseRecordings_KickbackMatchesThumperSrbProfile()
        {
            var recordings = EngineShowcaseRecordings(baseUT: 17000);
            ConfigNode thumper = null;
            ConfigNode kickback = null;

            for (int i = 0; i < recordings.Length; i++)
            {
                ConfigNode built = recordings[i].Build();
                string name = built.GetValue("vesselName");
                if (name == "Part Showcase - Thumper")
                    thumper = built;
                else if (name == "Part Showcase - Kickback")
                    kickback = built;
            }

            Assert.NotNull(thumper);
            Assert.NotNull(kickback);

            ConfigNode[] thumperEvents = thumper.GetNodes("PART_EVENT");
            ConfigNode[] kickbackEvents = kickback.GetNodes("PART_EVENT");
            Assert.Equal(2, thumperEvents.Length);
            Assert.Equal(2, kickbackEvents.Length);

            for (int i = 0; i < 2; i++)
            {
                Assert.Equal(thumperEvents[i].GetValue("type"), kickbackEvents[i].GetValue("type"));
                Assert.Equal(thumperEvents[i].GetValue("value") ?? "", kickbackEvents[i].GetValue("value") ?? "");
            }

            double thumperDuration = double.Parse(thumperEvents[1].GetValue("ut"), CultureInfo.InvariantCulture) -
                double.Parse(thumperEvents[0].GetValue("ut"), CultureInfo.InvariantCulture);
            double kickbackDuration = double.Parse(kickbackEvents[1].GetValue("ut"), CultureInfo.InvariantCulture) -
                double.Parse(kickbackEvents[0].GetValue("ut"), CultureInfo.InvariantCulture);

            Assert.Equal(thumperDuration, kickbackDuration, 6);
        }

        [Fact]
        public void EngineShowcaseRecordings_RapierModeSwitchHasCorrectEventProfile()
        {
            var recordings = EngineShowcaseRecordings(baseUT: 17000);
            ConfigNode rapier = null;
            for (int i = 0; i < recordings.Length; i++)
            {
                ConfigNode built = recordings[i].Build();
                if (built.GetValue("vesselName") == "Part Showcase - RAPIER")
                {
                    rapier = built;
                    break;
                }
            }
            Assert.NotNull(rapier);

            var events = rapier.GetNodes("PART_EVENT");
            Assert.Equal(8, events.Length);

            // Verify all events target the primary part
            var primaryPart = rapier.GetNode("GHOST_VISUAL_SNAPSHOT").GetNodes("PART")[0];
            string expectedPid = primaryPart.GetValue("persistentId");
            for (int i = 0; i < events.Length; i++)
                Assert.Equal(expectedPid, events[i].GetValue("pid"));

            // Verify UTs are monotonically increasing
            double previousUt = double.MinValue;
            for (int i = 0; i < events.Length; i++)
            {
                double ut = double.Parse(events[i].GetValue("ut"), CultureInfo.InvariantCulture);
                Assert.True(ut > previousUt, $"Non-monotonic UT at event {i}");
                previousUt = ut;
            }

            // Verify event type/moduleIndex sequence:
            // jet ignite(0), jet throttle(0), jet shutdown(0),
            // rocket ignite(1), rocket throttle(1), rocket shutdown(1),
            // jet ignite(0), jet shutdown(0)
            var expectedTypes = new[]
            {
                PartEventType.EngineIgnited,  PartEventType.EngineThrottle, PartEventType.EngineShutdown,
                PartEventType.EngineIgnited,  PartEventType.EngineThrottle, PartEventType.EngineShutdown,
                PartEventType.EngineIgnited,  PartEventType.EngineShutdown
            };
            var expectedMidx = new[] { 0, 0, 0, 1, 1, 1, 0, 0 };
            for (int i = 0; i < events.Length; i++)
            {
                Assert.Equal(((int)expectedTypes[i]).ToString(CultureInfo.InvariantCulture),
                    events[i].GetValue("type"));
                Assert.Equal(expectedMidx[i].ToString(CultureInfo.InvariantCulture),
                    events[i].GetValue("midx"));
            }

            // Verify throttle values on ignite events
            Assert.Equal("0.5", events[0].GetValue("value"));  // jet ignite at 50%
            Assert.Equal("0.8", events[3].GetValue("value"));  // rocket ignite at 80%
            Assert.Equal("1", events[6].GetValue("value"));    // jet re-ignite at 100%
        }

        [Fact]
        public void RcsShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = RcsShowcaseRecordings(baseUT: 17000);
            Assert.Equal(5, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - RCS RV-105", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            var events = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.RCSActivated).ToString(), events[0].GetValue("type"));
            Assert.Equal("1", events[0].GetValue("value"));
            Assert.Equal("0", events[0].GetValue("midx"));
            Assert.Equal(((int)PartEventType.RCSStopped).ToString(), events[1].GetValue("type"));
            Assert.Equal("0", events[1].GetValue("value"));

            var ghost = first.GetNode("GHOST_VISUAL_SNAPSHOT");
            Assert.NotNull(ghost);
            Assert.Equal("RCSBlock.v2", ghost.GetNodes("PART")[0].GetValue("name"));
            Assert.Equal(ghost.GetNodes("PART")[0].GetValue("persistentId"), events[0].GetValue("pid"));

            var names = new[] { "RCSBlock.v2", "RCSblock.01.small", "RCSLinearSmall", "linearRcs", "vernierEngine" };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], g.GetNodes("PART")[0].GetValue("name"));
            }
        }

        [Fact]
        public void RcsShowcaseRecordings_AllEntriesUseAlternatingCadenceAndPidBinding()
        {
            var recordings = RcsShowcaseRecordings(baseUT: 17000);
            Assert.Equal(5, recordings.Length);

            for (int i = 0; i < recordings.Length; i++)
            {
                ConfigNode built = recordings[i].Build();
                ConfigNode[] events = built.GetNodes("PART_EVENT");
                Assert.Equal(8, events.Length);
                // Every entry starts ON at the recording start (baseUT + 30).
                Assert.Equal(17030.0,
                    double.Parse(events[0].GetValue("ut"), CultureInfo.InvariantCulture), 3);

                ConfigNode ghost = built.GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.NotNull(ghost);
                ConfigNode[] parts = ghost.GetNodes("PART");
                Assert.Single(parts);
                string expectedPid = parts[0].GetValue("persistentId");

                for (int e = 0; e < events.Length; e++)
                {
                    bool onEvent = (e % 2) == 0;
                    Assert.Equal(expectedPid, events[e].GetValue("pid"));
                    Assert.Equal("0", events[e].GetValue("midx"));
                    Assert.Equal((onEvent ? (int)PartEventType.RCSActivated : (int)PartEventType.RCSStopped)
                        .ToString(CultureInfo.InvariantCulture), events[e].GetValue("type"));
                    Assert.Equal(onEvent ? "1" : "0", events[e].GetValue("value"));
                }

                for (int e = 1; e < events.Length; e++)
                {
                    double prevUt = double.Parse(events[e - 1].GetValue("ut"), CultureInfo.InvariantCulture);
                    double curUt = double.Parse(events[e].GetValue("ut"), CultureInfo.InvariantCulture);
                    double expectedStep = ((e - 1) % 2) == 0 ? 4.5 : 1.5;
                    Assert.Equal(expectedStep, curUt - prevUt, 3);
                }
            }
        }

        [Fact]
        public void FairingShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = FairingShowcaseRecordings(baseUT: 17000);
            Assert.Equal(5, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Fairing Size 1", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            var events = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.FairingJettisoned).ToString(), events[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.FairingJettisoned).ToString(), events[1].GetValue("type"));

            var ghost = first.GetNode("GHOST_VISUAL_SNAPSHOT");
            Assert.NotNull(ghost);
            Assert.Equal("fairingSize1", ghost.GetNodes("PART")[0].GetValue("name"));
            Assert.Equal(ghost.GetNodes("PART")[0].GetValue("persistentId"), events[0].GetValue("pid"));
            Assert.NotNull(ghost.GetNodes("PART")[0].GetNode("MODULE"));

            var names = new[] { "fairingSize1", "fairingSize1p5", "fairingSize2", "fairingSize3", "fairingSize4" };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], g.GetNodes("PART")[0].GetValue("name"));
            }
        }

        [Fact]
        public void RadiatorShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = RadiatorShowcaseRecordings(baseUT: 17000);
            Assert.Equal(2, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Radiator Medium", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            var events = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.DeployableExtended).ToString(), events[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.DeployableRetracted).ToString(), events[1].GetValue("type"));

            var names = new[] { "foldingRadMed", "foldingRadLarge" };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], g.GetNodes("PART")[0].GetValue("name"));
            }
        }

        [Fact]
        public void DrillShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = DrillShowcaseRecordings(baseUT: 17000);
            Assert.Equal(2, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Drill Junior", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));

            // MINE-0: each deploy span carries a converter run, so the ghost's drill
            // loop has an edge to apply: deploy, start, stop, retract, four times.
            for (int r = 0; r < recordings.Length; r++)
                AssertNestedConverterCycles(recordings[r].Build());

            var names = new[] { "MiniDrill", "RadialDrill" };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], g.GetNodes("PART")[0].GetValue("name"));
            }
        }

        [Fact]
        public void DeployedScienceShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = DeployedScienceShowcaseRecordings(baseUT: 17000);
            Assert.Equal(8, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Deployed Central Station", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            var events = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.DeployableExtended).ToString(), events[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.DeployableRetracted).ToString(), events[1].GetValue("type"));

            var ghost = first.GetNode("GHOST_VISUAL_SNAPSHOT");
            Assert.NotNull(ghost);
            var parts = ghost.GetNodes("PART");
            Assert.Single(parts);
            Assert.Equal("DeployedCentralStation", parts[0].GetValue("name"));
            Assert.Equal(parts[0].GetValue("persistentId"), events[0].GetValue("pid"));

            var names = new[]
            {
                "DeployedCentralStation", "DeployedGoExOb", "DeployedIONExp", "DeployedRTG",
                "DeployedSatDish", "DeployedSeismicSensor", "DeployedSolarPanel", "DeployedWeatherStn"
            };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                var gParts = g.GetNodes("PART");
                Assert.Single(gParts);
                Assert.Equal(names[i], gParts[0].GetValue("name"));
            }
        }

        [Fact]
        public void AnimationGroupShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = AnimationGroupShowcaseRecordings(baseUT: 17000);
            Assert.Equal(4, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Ground Anchor", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            var events = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.DeployableExtended).ToString(), events[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.DeployableRetracted).ToString(), events[1].GetValue("type"));

            var names = new[] { "groundAnchor", "SurveyScanner", "ISRU", "OrbitalScanner" };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], g.GetNodes("PART")[0].GetValue("name"));
            }

            // MINE-0: only the ISRU row runs a converter; the others keep one pair.
            AssertNestedConverterCycles(recordings[2].Build());
            Assert.Equal(8, recordings[1].Build().GetNodes("PART_EVENT").Length);
            Assert.Equal(8, recordings[3].Build().GetNodes("PART_EVENT").Length);
        }

        /// <summary>
        /// A drill / ISRU showcase row (MINE-0): four deploy spans, each holding one
        /// converter start and stop, in strictly increasing UT and on the row's one part.
        /// </summary>
        private static void AssertNestedConverterCycles(ConfigNode recording)
        {
            var events = recording.GetNodes("PART_EVENT");
            Assert.Equal(16, events.Length);
            var cycle = new[]
            {
                PartEventType.DeployableExtended, PartEventType.ConverterActivated,
                PartEventType.ConverterDeactivated, PartEventType.DeployableRetracted
            };
            double previous = double.NegativeInfinity;
            for (int i = 0; i < events.Length; i++)
            {
                Assert.Equal(((int)cycle[i % 4]).ToString(CultureInfo.InvariantCulture),
                    events[i].GetValue("type"));
                Assert.Equal(SinglePartPid.ToString(CultureInfo.InvariantCulture), events[i].GetValue("pid"));
                double ut = double.Parse(events[i].GetValue("ut"), CultureInfo.InvariantCulture);
                Assert.True(ut > previous, $"event {i} at {ut} is not after {previous}");
                previous = ut;
            }
        }

        [Fact]
        public void ParachuteShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = ParachuteShowcaseRecordings(baseUT: 17000);
            Assert.Equal(5, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Parachute Mk16", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(9, first.GetNodes("PART_EVENT").Length); // 3 cycles × 3 events (semi, deploy, cut)

            var events = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.ParachuteSemiDeployed).ToString(), events[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.ParachuteDeployed).ToString(), events[1].GetValue("type"));
            Assert.Equal(((int)PartEventType.ParachuteCut).ToString(), events[2].GetValue("type"));

            var names = new[] { "parachuteSingle", "parachuteRadial", "parachuteDrogue", "radialDrogue", "parachuteLarge" };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], g.GetNodes("PART")[0].GetValue("name"));
            }
        }

        [Fact]
        public void ChuteRepackShowcaseRecording_CarriesTheCutToRepackTransitionTheOldEncodingCouldNotRepresent()
        {
            var rec = ChuteRepackShowcaseRecording(baseUT: 17000).Build();

            Assert.Equal("Part Showcase - Parachute Repack Mk16", rec.GetValue("vesselName"));
            Assert.Equal("True", rec.GetValue("loopPlayback"));
            Assert.Equal(9, rec.GetNodes("POINT").Length);

            var events = rec.GetNodes("PART_EVENT");
            Assert.Equal(6, events.Length); // 2 cycles x (deploy, cut, repack)
            var expected = new[]
            {
                PartEventType.ParachuteDeployed, PartEventType.ParachuteCut,
                PartEventType.ParachuteRepacked, PartEventType.ParachuteDeployed,
                PartEventType.ParachuteCut, PartEventType.ParachuteRepacked
            };
            for (int i = 0; i < expected.Length; i++)
                Assert.Equal(((int)expected[i]).ToString(), events[i].GetValue("type"));

            // THE POINT OF THE FIXTURE: at least one ParachuteRepacked, always PRECEDED by a cut.
            // The old three-state encoding folded stowed / active / cut together, so CUT -> STOWED
            // was indistinguishable from a cut and no fixture could carry this pair.
            Assert.Contains(events,
                e => e.GetValue("type") == ((int)PartEventType.ParachuteRepacked).ToString());

            var ghost = rec.GetNode("GHOST_VISUAL_SNAPSHOT");
            var parts = ghost.GetNodes("PART");
            Assert.Single(parts);
            Assert.Equal("parachuteSingle", parts[0].GetValue("name"));
            // Ghost-event <-> snapshot PID rule: a single-part showcase must use 100000.
            Assert.Equal(SinglePartPid.ToString(), parts[0].GetValue("persistentId"));
            foreach (var e in events)
                Assert.Equal(SinglePartPid.ToString(), e.GetValue("pid"));
        }

        [Fact]
        public void SurfaceRoverDriveRecording_MovesAcrossTheGroundWithNoPartEventsAndASurfaceSection()
        {
            var rec = SurfaceRoverDriveRecording(baseUT: 17000).Build();

            Assert.Equal("Surface Rover Drive", rec.GetValue("vesselName"));

            // (1) ZERO part events. Wheel spin is derived from motion now, and a recording with no
            //     part events is exactly the case that used to reach no UpdateActiveRobotics call.
            Assert.Empty(rec.GetNodes("PART_EVENT"));

            // (2) It actually MOVES: longitude advances monotonically at the fixture ground speed.
            var points = rec.GetNodes("POINT");
            Assert.Equal(SurfaceRoverDrivePointCount + 1, points.Length);
            double firstLon = double.Parse(points[0].GetValue("lon"), CultureInfo.InvariantCulture);
            double lastLon = double.Parse(
                points[points.Length - 1].GetValue("lon"), CultureInfo.InvariantCulture);
            Assert.True(lastLon > firstLon, "the rover must travel east, not sit still");
            const double metersPerDegree = (2.0 * Math.PI * 600000.0) / 360.0;
            double travelledMeters = (lastLon - firstLon) * metersPerDegree;
            Assert.Equal(
                SurfaceRoverGroundSpeedMetersPerSecond * SurfaceRoverDriveDurationSeconds,
                travelledMeters, 1);
            double prevLon = firstLon;
            for (int i = 1; i < points.Length; i++)
            {
                double lon = double.Parse(points[i].GetValue("lon"), CultureInfo.InvariantCulture);
                Assert.True(lon > prevLon, $"point {i} did not advance east");
                prevLon = lon;
            }

            // (3) A SurfaceMobile TrackSection over the whole span - the ground-contact gate's only
            //     input. Without it the gate would (correctly) hold the wheels still, and the
            //     fixture would look exactly like the bug it exists to rule out.
            var sections = rec.GetNodes("TRACK_SECTION");
            Assert.Single(sections);
            Assert.Equal(((int)SegmentEnvironment.SurfaceMobile).ToString(), sections[0].GetValue("env"));

            // (4) Real wheels on the ghost, at the pids VesselSnapshotBuilder assigns.
            var parts = rec.GetNode("GHOST_VISUAL_SNAPSHOT").GetNodes("PART");
            Assert.Equal(5, parts.Length);
            Assert.Equal("probeCoreOcto", parts[0].GetValue("name"));
            for (int i = 1; i < parts.Length; i++)
            {
                Assert.Equal("roverWheel1", parts[i].GetValue("name"));
                Assert.Equal((100000 + i * 1111).ToString(), parts[i].GetValue("persistentId"));
            }
        }

        [Fact]
        public void SpecialDeployAnimationShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = SpecialDeployAnimationShowcaseRecordings(baseUT: 17000);
            Assert.Equal(12, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Rover Wheel M1-F", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            var firstEvents = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.GearDeployed).ToString(), firstEvents[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.GearRetracted).ToString(), firstEvents[1].GetValue("type"));

            var secondEvents = recordings[1].Build().GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.DeployableExtended).ToString(), secondEvents[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.DeployableRetracted).ToString(), secondEvents[1].GetValue("type"));

            var heatShieldEvents = recordings[4].Build().GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.ShroudJettisoned).ToString(), heatShieldEvents[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.DeployableExtended).ToString(), heatShieldEvents[1].GetValue("type"));
            Assert.Equal(((int)PartEventType.DeployableRetracted).ToString(), heatShieldEvents[2].GetValue("type"));

            var names = new[]
            {
                "roverWheelM1-F", "GooExperiment", "science_module", "Magnetometer", "InflatableHeatShield", "InflatableAirlock",
                "dockingPort1", "dockingPortLateral", "GrapplingDevice", "smallClaw", "mk2DockingPort", "mk2LanderCabin_v2"
            };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], g.GetNodes("PART")[0].GetValue("name"));
            }
        }

        [Fact]
        public void RoboticsShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = RoboticsShowcaseRecordings(baseUT: 17000);
            Assert.Equal(21, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Robotics Hinge G-11", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            var events = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.RoboticMotionStarted).ToString(), events[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.RoboticMotionStopped).ToString(), events[1].GetValue("type"));

            var names = new[]
            {
                "hinge.01", "hinge.01.s", "hinge.03", "hinge.03.s", "hinge.04",
                "piston.01", "piston.02", "piston.03", "piston.04",
                "rotoServo.00", "rotoServo.02", "rotoServo.03", "rotoServo.04",
                "rotor.01", "rotor.01s", "rotor.02", "rotor.02s", "rotor.03", "rotor.03s",
                "RotorEngine.02", "RotorEngine.03"
            };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], g.GetNodes("PART")[0].GetValue("name"));
            }
        }

        [Fact]
        public void JettisonShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = JettisonShowcaseRecordings(baseUT: 17000);
            Assert.Equal(9, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Engine Plate 1.5", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            var events = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.ShroudJettisoned).ToString(), events[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.ShroudJettisoned).ToString(), events[1].GetValue("type"));

            var names = new[]
            {
                "EnginePlate1p5", "EnginePlate2", "EnginePlate3", "EnginePlate4", "EnginePlate5",
                "HeatShield1", "HeatShield2", "HeatShield3", "HeatShield1p5"
            };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], g.GetNodes("PART")[0].GetValue("name"));
            }
        }

        [Fact]
        public void AeroSurfaceShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = AeroSurfaceShowcaseRecordings(baseUT: 17000);
            Assert.Single(recordings);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Airbrake", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            var events = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.DeployableExtended).ToString(), events[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.DeployableRetracted).ToString(), events[1].GetValue("type"));

            var ghost = first.GetNode("GHOST_VISUAL_SNAPSHOT");
            Assert.NotNull(ghost);
            var part = ghost.GetNodes("PART")[0];
            Assert.Equal("airbrake1", part.GetValue("name"));
            Assert.Equal(part.GetValue("persistentId"), events[0].GetValue("pid"));
        }

        [Fact]
        public void RobotArmScannerShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = RobotArmScannerShowcaseRecordings(baseUT: 17000);
            Assert.Equal(3, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Robot Arm Scanner S1", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            var events = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.DeployableExtended).ToString(), events[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.DeployableRetracted).ToString(), events[1].GetValue("type"));

            var names = new[] { "RobotArmScanner_S1", "RobotArmScanner_S2", "RobotArmScanner_S3" };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], g.GetNodes("PART")[0].GetValue("name"));
            }
        }

        [Fact]
        public void ControlSurfaceShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = ControlSurfaceShowcaseRecordings(baseUT: 17000);
            Assert.Equal(24, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Control Surface Advanced Canard", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            var events = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.DeployableExtended).ToString(), events[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.DeployableRetracted).ToString(), events[1].GetValue("type"));

            var names = new[]
            {
                "AdvancedCanard", "airlinerCtrlSrf", "airlinerTailFin", "CanardController",
                "elevon2", "elevon3", "elevon5", "largeFanBlade", "largeHeliBlade", "largePropeller",
                "mediumFanBlade", "mediumHeliBlade", "mediumPropeller", "R8winglet", "smallCtrlSrf",
                "smallFanBlade", "smallHeliBlade", "smallPropeller", "StandardCtrlSrf", "tailfin",
                "winglet3", "wingShuttleElevon1", "wingShuttleElevon2", "wingShuttleRudder"
            };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], g.GetNodes("PART")[0].GetValue("name"));
            }
        }

        [Fact]
        public void WheelDynamicsShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = WheelDynamicsShowcaseRecordings(baseUT: 17000);
            Assert.Equal(6, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - Wheel Dynamics Gear Fixed", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(8, first.GetNodes("PART_EVENT").Length);

            var firstEvents = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.RoboticMotionStarted).ToString(), firstEvents[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.RoboticMotionStopped).ToString(), firstEvents[1].GetValue("type"));
            Assert.Equal("0", firstEvents[0].GetValue("midx"));

            var motorEvents = recordings[2].Build().GetNodes("PART_EVENT");
            Assert.Equal("2", motorEvents[0].GetValue("midx"));
            Assert.Equal("180", motorEvents[0].GetValue("value"));

            var names = new[]
            {
                "GearFixed", "GearFree", "roverWheel1", "roverWheel2", "roverWheel3", "wheelMed"
            };
            for (int i = 0; i < recordings.Length; i++)
            {
                var g = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], g.GetNodes("PART")[0].GetValue("name"));
            }
        }

        [Fact]
        public void AnimateHeatShowcaseRecordings_BuildExpectedShape()
        {
            var recordings = AnimateHeatShowcaseRecordings(baseUT: 17000);
            Assert.Equal(13, recordings.Length);

            var first = recordings[0].Build();
            Assert.Equal("Part Showcase - AnimateHeat Airplane Tail", first.GetValue("vesselName"));
            Assert.Equal("True", first.GetValue("loopPlayback"));
            Assert.Equal(10, first.GetNodes("PART_EVENT").Length);

            var firstEvents = first.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.ThermalAnimationMedium).ToString(), firstEvents[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.ThermalAnimationHot).ToString(), firstEvents[1].GetValue("type"));
            Assert.Equal(((int)PartEventType.ThermalAnimationMedium).ToString(), firstEvents[2].GetValue("type"));
            Assert.Equal(((int)PartEventType.ThermalAnimationCold).ToString(), firstEvents[3].GetValue("type"));
            Assert.Equal("0.5", firstEvents[0].GetValue("value"));

            var names = new[]
            {
                "airplaneTail",
                "airplaneTailB",
                "avionicsNoseCone",
                "CircularIntake",
                "MK1IntakeFuselage",
                "nacelleBody",
                "noseConeAdapter",
                "pointyNoseConeA",
                "pointyNoseConeB",
                "radialEngineBody",
                "ramAirIntake",
                "shockConeIntake",
                "standardNoseCone"
            };

            for (int i = 0; i < recordings.Length; i++)
            {
                var ghost = recordings[i].Build().GetNode("GHOST_VISUAL_SNAPSHOT");
                Assert.Equal(names[i], ghost.GetNodes("PART")[0].GetValue("name"));
            }
        }

        [Fact]
        public void InventoryPlacementShowcaseRecording_BuildExpectedShape()
        {
            var rec = InventoryPlacementShowcaseRecording(baseUT: 17000).Build();
            Assert.Equal("Part Showcase - Inventory Placement", rec.GetValue("vesselName"));
            Assert.Equal("True", rec.GetValue("loopPlayback"));
            Assert.Equal(8, rec.GetNodes("PART_EVENT").Length);

            var events = rec.GetNodes("PART_EVENT");
            Assert.Equal(((int)PartEventType.InventoryPartPlaced).ToString(), events[0].GetValue("type"));
            Assert.Equal(((int)PartEventType.DeployableExtended).ToString(), events[1].GetValue("type"));
            Assert.Equal(((int)PartEventType.DeployableRetracted).ToString(), events[2].GetValue("type"));
            Assert.Equal(((int)PartEventType.InventoryPartRemoved).ToString(), events[3].GetValue("type"));

            var ghost = rec.GetNode("GHOST_VISUAL_SNAPSHOT");
            Assert.NotNull(ghost);
            var parts = ghost.GetNodes("PART");
            Assert.Equal(2, parts.Length);
            Assert.Equal("DeployedWeatherStn", parts[0].GetValue("name"));
            Assert.Equal("kerbalEVA", parts[1].GetValue("name"));
            Assert.Equal(parts[0].GetValue("persistentId"), events[0].GetValue("pid"));
        }

        [Fact]
        public void ShowcaseRecordings_PrimaryPartRotationIsConsistent()
        {
            var allShowcases = new[]
            {
                LightShowcaseRecordings(17000),
                DeployableShowcaseRecordings(17000),
                GearShowcaseRecordings(17000),
                CargoBayShowcaseRecordings(17000),
                EngineShowcaseRecordings(17000),
                LadderShowcaseRecordings(17000),
                RcsShowcaseRecordings(17000),
                FairingShowcaseRecordings(17000),
                RadiatorShowcaseRecordings(17000),
                DrillShowcaseRecordings(17000),
                DeployedScienceShowcaseRecordings(17000),
                AnimationGroupShowcaseRecordings(17000),
                ParachuteShowcaseRecordings(17000),
                SpecialDeployAnimationShowcaseRecordings(17000),
                JettisonShowcaseRecordings(17000),
                RoboticsShowcaseRecordings(17000),
                AeroSurfaceShowcaseRecordings(17000),
                RobotArmScannerShowcaseRecordings(17000),
                ControlSurfaceShowcaseRecordings(17000),
                WheelDynamicsShowcaseRecordings(17000),
                AnimateHeatShowcaseRecordings(17000),
                ColorChangerShowcaseRecordings(17000),
                new[] { ChuteRepackShowcaseRecording(17000) },
                new[] { InventoryPlacementShowcaseRecording(17000) }
            };

            foreach (var category in allShowcases)
            {
                foreach (var rb in category)
                {
                    var rec = rb.Build();
                    var ghost = rec.GetNode("GHOST_VISUAL_SNAPSHOT");
                    Assert.NotNull(ghost);
                    var primaryPart = ghost.GetNodes("PART")[0];
                    Assert.Equal(ShowcasePrimaryRotation, primaryPart.GetValue("rotation"));
                }
            }
        }

        [Fact]
        public void ShowcaseToggleRecordings_DefaultCadenceCategoriesUseExpectedStateMachine()
        {
            var categories = new[]
            {
                new
                {
                    Recordings = DeployableShowcaseRecordings(17000),
                    OnEvent = PartEventType.DeployableExtended,
                    OffEvent = PartEventType.DeployableRetracted
                },
                new
                {
                    Recordings = GearShowcaseRecordings(17000),
                    OnEvent = PartEventType.GearDeployed,
                    OffEvent = PartEventType.GearRetracted
                },
                new
                {
                    Recordings = CargoBayShowcaseRecordings(17000),
                    OnEvent = PartEventType.CargoBayOpened,
                    OffEvent = PartEventType.CargoBayClosed
                },
                new
                {
                    Recordings = LadderShowcaseRecordings(17000),
                    OnEvent = PartEventType.DeployableExtended,
                    OffEvent = PartEventType.DeployableRetracted
                },
                new
                {
                    Recordings = RadiatorShowcaseRecordings(17000),
                    OnEvent = PartEventType.DeployableExtended,
                    OffEvent = PartEventType.DeployableRetracted
                }
            };

            foreach (var category in categories)
            {
                foreach (var rb in category.Recordings)
                {
                    AssertAlternatingPartEvents(
                        rb.Build(),
                        category.OnEvent,
                        category.OffEvent,
                        firstEventOffsetSeconds: 3.0,
                        onDurationSeconds: 3.0,
                        offDurationSeconds: 3.0,
                        expectedOnValue: 0f);
                }
            }
        }

        [Fact]
        public void ShowcaseToggleRecordings_FastCadenceCategoriesUseExpectedStateMachine()
        {
            var categories = new[]
            {
                new
                {
                    Recordings = RcsShowcaseRecordings(17000),
                    OnEvent = PartEventType.RCSActivated,
                    OffEvent = PartEventType.RCSStopped,
                    OnValue = 1.0f
                },
                new
                {
                    Recordings = DrillShowcaseRecordings(17000),
                    OnEvent = PartEventType.DeployableExtended,
                    OffEvent = PartEventType.DeployableRetracted,
                    OnValue = 0f
                },
                new
                {
                    Recordings = DeployedScienceShowcaseRecordings(17000),
                    OnEvent = PartEventType.DeployableExtended,
                    OffEvent = PartEventType.DeployableRetracted,
                    OnValue = 0f
                },
                new
                {
                    Recordings = AnimationGroupShowcaseRecordings(17000),
                    OnEvent = PartEventType.DeployableExtended,
                    OffEvent = PartEventType.DeployableRetracted,
                    OnValue = 0f
                },
                new
                {
                    Recordings = AeroSurfaceShowcaseRecordings(17000),
                    OnEvent = PartEventType.DeployableExtended,
                    OffEvent = PartEventType.DeployableRetracted,
                    OnValue = 0f
                },
                new
                {
                    Recordings = RobotArmScannerShowcaseRecordings(17000),
                    OnEvent = PartEventType.DeployableExtended,
                    OffEvent = PartEventType.DeployableRetracted,
                    OnValue = 0f
                },
                new
                {
                    Recordings = ControlSurfaceShowcaseRecordings(17000),
                    OnEvent = PartEventType.DeployableExtended,
                    OffEvent = PartEventType.DeployableRetracted,
                    OnValue = 0f
                },
                // AnimateHeat showcases use 3-state cycle (Cold/Medium/Hot), not simple alternating.
                // Their shape is validated in AnimateHeatShowcaseRecordings_BuildExpectedShape.
            };

            foreach (var category in categories)
            {
                foreach (var rb in category.Recordings)
                {
                    // The drill / ISRU rows nest a converter pair inside each deploy span
                    // (MINE-0, pinned by AssertNestedConverterCycles); the outer deploy
                    // cadence is what this test pins.
                    AssertAlternatingPartEvents(
                        WithoutConverterEvents(rb.Build()),
                        category.OnEvent,
                        category.OffEvent,
                        firstEventOffsetSeconds: 0.0,
                        onDurationSeconds: 4.5,
                        offDurationSeconds: 1.5,
                        expectedOnValue: category.OnValue);
                }
            }
        }

        private static ConfigNode WithoutConverterEvents(ConfigNode recording)
        {
            ConfigNode copy = recording.CreateCopy();
            copy.RemoveNodes("PART_EVENT");
            string activated = ((int)PartEventType.ConverterActivated).ToString(CultureInfo.InvariantCulture);
            string deactivated = ((int)PartEventType.ConverterDeactivated).ToString(CultureInfo.InvariantCulture);
            foreach (ConfigNode evt in recording.GetNodes("PART_EVENT"))
            {
                string type = evt.GetValue("type");
                if (type == activated || type == deactivated)
                    continue;
                copy.AddNode(evt.CreateCopy());
            }
            return copy;
        }

        [Fact]
        public void SpecialDeployAnimationShowcases_NonHeatShieldEntriesUseFastAlternatingStateMachine()
        {
            var recordings = SpecialDeployAnimationShowcaseRecordings(17000);
            Assert.Equal(12, recordings.Length);

            foreach (var rb in recordings)
            {
                var rec = rb.Build();
                string vesselName = rec.GetValue("vesselName");
                if (vesselName == "Part Showcase - Inflatable Heat Shield")
                    continue;

                PartEventType onEvent = vesselName == "Part Showcase - Rover Wheel M1-F"
                    ? PartEventType.GearDeployed
                    : PartEventType.DeployableExtended;
                PartEventType offEvent = vesselName == "Part Showcase - Rover Wheel M1-F"
                    ? PartEventType.GearRetracted
                    : PartEventType.DeployableRetracted;

                AssertAlternatingPartEvents(
                    rec,
                    onEvent,
                    offEvent,
                    firstEventOffsetSeconds: 0.0,
                    onDurationSeconds: 4.5,
                    offDurationSeconds: 1.5,
                    expectedOnValue: 0f);
            }
        }

        [Fact]
        public void SpecialDeployAnimationShowcases_InflatableHeatShieldUsesExpectedSequence()
        {
            var recordings = SpecialDeployAnimationShowcaseRecordings(17000);
            ConfigNode heatShield = null;

            foreach (var rb in recordings)
            {
                var rec = rb.Build();
                if (rec.GetValue("vesselName") == "Part Showcase - Inflatable Heat Shield")
                {
                    heatShield = rec;
                    break;
                }
            }

            Assert.NotNull(heatShield);
            var events = heatShield.GetNodes("PART_EVENT");
            Assert.Equal(8, events.Length);

            var expectedTypes = new[]
            {
                PartEventType.ShroudJettisoned,
                PartEventType.DeployableExtended,
                PartEventType.DeployableRetracted,
                PartEventType.DeployableExtended,
                PartEventType.DeployableRetracted,
                PartEventType.DeployableExtended,
                PartEventType.DeployableRetracted,
                PartEventType.DeployableExtended
            };
            var expectedOffsets = new[] { 0.5, 1.0, 4.5, 7.5, 10.5, 13.5, 16.5, 19.5 };

            var ghost = heatShield.GetNode("GHOST_VISUAL_SNAPSHOT");
            var primaryPart = ghost.GetNodes("PART")[0];
            double baseUt = ParseInvariantDouble(events[0].GetValue("ut")) - expectedOffsets[0];

            for (int i = 0; i < events.Length; i++)
            {
                Assert.Equal(((int)expectedTypes[i]).ToString(CultureInfo.InvariantCulture), events[i].GetValue("type"));
                AssertEventTargetsPrimaryPart(events[i], primaryPart);
                Assert.Equal("0", events[i].GetValue("midx"));
                AssertFloatClose(0f, ParseInvariantFloat(events[i].GetValue("value")));
                Assert.Equal(baseUt + expectedOffsets[i], ParseInvariantDouble(events[i].GetValue("ut")), 6);
            }
        }

        [Fact]
        public void FairingShowcaseRecordings_UseExpectedModulesAndJettisonCadence()
        {
            var expectedBaseRadius = new Dictionary<string, float>
            {
                ["Part Showcase - Fairing Size 1"] = 0.625f,
                ["Part Showcase - Fairing Size 1.5"] = 0.9375f,
                ["Part Showcase - Fairing Size 2"] = 1.25f,
                ["Part Showcase - Fairing Size 3"] = 1.875f,
                ["Part Showcase - Fairing Size 4"] = 2.5f
            };
            var expectedTopHeight = new Dictionary<string, float>
            {
                ["Part Showcase - Fairing Size 1"] = 2.0f,
                ["Part Showcase - Fairing Size 1.5"] = 2.8f,
                ["Part Showcase - Fairing Size 2"] = 3.2f,
                ["Part Showcase - Fairing Size 3"] = 4.5f,
                ["Part Showcase - Fairing Size 4"] = 6.0f
            };

            foreach (var rb in FairingShowcaseRecordings(17000))
            {
                var rec = rb.Build();
                AssertAlternatingPartEvents(
                    rec,
                    PartEventType.FairingJettisoned,
                    PartEventType.FairingJettisoned,
                    firstEventOffsetSeconds: 3.0,
                    onDurationSeconds: 3.0,
                    offDurationSeconds: 3.0,
                    expectedOnValue: 0f);

                var part = rec.GetNode("GHOST_VISUAL_SNAPSHOT").GetNodes("PART")[0];
                ConfigNode fairingModule = null;
                foreach (var module in part.GetNodes("MODULE"))
                {
                    if (module.GetValue("name") == "ModuleProceduralFairing")
                    {
                        fairingModule = module;
                        break;
                    }
                }

                Assert.NotNull(fairingModule);
                var xsections = fairingModule.GetNodes("XSECTION");
                Assert.Equal(2, xsections.Length);
                AssertFloatClose(0f, ParseInvariantFloat(xsections[0].GetValue("h")));
                AssertFloatClose(expectedBaseRadius[rec.GetValue("vesselName")], ParseInvariantFloat(xsections[0].GetValue("r")));
                AssertFloatClose(expectedTopHeight[rec.GetValue("vesselName")], ParseInvariantFloat(xsections[1].GetValue("h")));
                AssertFloatClose(0f, ParseInvariantFloat(xsections[1].GetValue("r")));
            }
        }

        [Fact]
        public void JettisonShowcaseRecordings_UseRepeatedShroudJettisonCadence()
        {
            foreach (var rb in JettisonShowcaseRecordings(17000))
            {
                AssertAlternatingPartEvents(
                    rb.Build(),
                    PartEventType.ShroudJettisoned,
                    PartEventType.ShroudJettisoned,
                    firstEventOffsetSeconds: 3.0,
                    onDurationSeconds: 3.0,
                    offDurationSeconds: 3.0,
                    expectedOnValue: 0f);
            }
        }

        [Fact]
        public void LightShowcaseRecordings_AllEntriesFollowExpectedBlinkStateMachine()
        {
            var expectedTypes = new[]
            {
                PartEventType.LightOn,
                PartEventType.LightBlinkEnabled,
                PartEventType.LightBlinkDisabled,
                PartEventType.LightBlinkEnabled,
                PartEventType.LightBlinkRate,
                PartEventType.LightBlinkDisabled,
                PartEventType.LightOff
            };
            var expectedValues = new[] { 0f, 0.5f, 0f, 2.0f, 5.0f, 0f, 0f };
            var expectedOffsets = new[] { 0.0, 6.0, 12.0, 15.0, 18.0, 21.0, 22.0 };

            foreach (var rb in LightShowcaseRecordings(17000))
            {
                var rec = rb.Build();
                var events = rec.GetNodes("PART_EVENT");
                Assert.Equal(7, events.Length);
                var primaryPart = rec.GetNode("GHOST_VISUAL_SNAPSHOT").GetNodes("PART")[0];
                double baseUt = ParseInvariantDouble(events[0].GetValue("ut"));

                for (int i = 0; i < events.Length; i++)
                {
                    Assert.Equal(((int)expectedTypes[i]).ToString(CultureInfo.InvariantCulture), events[i].GetValue("type"));
                    AssertEventTargetsPrimaryPart(events[i], primaryPart);
                    Assert.Equal("0", events[i].GetValue("midx"));
                    AssertFloatClose(expectedValues[i], ParseInvariantFloat(events[i].GetValue("value")));
                    Assert.Equal(baseUt + expectedOffsets[i], ParseInvariantDouble(events[i].GetValue("ut")), 6);
                }
            }
        }

        [Fact]
        public void ParachuteShowcaseRecordings_AllEntriesFollowThreePhaseStateCycle()
        {
            var expectedTypes = new[]
            {
                PartEventType.ParachuteSemiDeployed,
                PartEventType.ParachuteDeployed,
                PartEventType.ParachuteCut,
                PartEventType.ParachuteSemiDeployed,
                PartEventType.ParachuteDeployed,
                PartEventType.ParachuteCut,
                PartEventType.ParachuteSemiDeployed,
                PartEventType.ParachuteDeployed,
                PartEventType.ParachuteCut
            };
            var expectedOffsets = new[] { 0.0, 3.0, 6.0, 8.0, 11.0, 14.0, 16.0, 19.0, 22.0 };

            foreach (var rb in ParachuteShowcaseRecordings(17000))
            {
                var rec = rb.Build();
                var events = rec.GetNodes("PART_EVENT");
                Assert.Equal(9, events.Length);

                var primaryPart = rec.GetNode("GHOST_VISUAL_SNAPSHOT").GetNodes("PART")[0];
                double baseUt = ParseInvariantDouble(events[0].GetValue("ut"));
                for (int i = 0; i < events.Length; i++)
                {
                    Assert.Equal(((int)expectedTypes[i]).ToString(CultureInfo.InvariantCulture), events[i].GetValue("type"));
                    AssertEventTargetsPrimaryPart(events[i], primaryPart);
                    Assert.Equal("0", events[i].GetValue("midx"));
                    AssertFloatClose(0f, ParseInvariantFloat(events[i].GetValue("value")));
                    Assert.Equal(baseUt + expectedOffsets[i], ParseInvariantDouble(events[i].GetValue("ut")), 6);
                }
            }
        }

        [Fact]
        public void InventoryPlacementShowcaseRecording_UsesRepeatableLifecycleStateMachine()
        {
            var rec = InventoryPlacementShowcaseRecording(17000).Build();
            var events = rec.GetNodes("PART_EVENT");
            Assert.Equal(8, events.Length);

            var expectedTypes = new[]
            {
                PartEventType.InventoryPartPlaced,
                PartEventType.DeployableExtended,
                PartEventType.DeployableRetracted,
                PartEventType.InventoryPartRemoved,
                PartEventType.InventoryPartPlaced,
                PartEventType.DeployableExtended,
                PartEventType.DeployableRetracted,
                PartEventType.InventoryPartRemoved
            };
            var expectedOffsets = new[] { 0.5, 1.0, 4.0, 4.5, 12.5, 13.0, 16.0, 16.5 };
            var primaryPart = rec.GetNode("GHOST_VISUAL_SNAPSHOT").GetNodes("PART")[0];
            double baseUt = ParseInvariantDouble(events[0].GetValue("ut")) - expectedOffsets[0];

            for (int i = 0; i < events.Length; i++)
            {
                Assert.Equal(((int)expectedTypes[i]).ToString(CultureInfo.InvariantCulture), events[i].GetValue("type"));
                AssertEventTargetsPrimaryPart(events[i], primaryPart);
                Assert.Equal("0", events[i].GetValue("midx"));
                AssertFloatClose(0f, ParseInvariantFloat(events[i].GetValue("value")));
                Assert.Equal(baseUt + expectedOffsets[i], ParseInvariantDouble(events[i].GetValue("ut")), 6);
            }
        }

        [Fact]
        public void EngineShowcaseRecordings_AllEntriesUseDeterministicTimelineAndValues()
        {
            var recordings = EngineShowcaseRecordings(17000);
            Assert.Equal(47, recordings.Length);

            var withShroudTypes = new[]
            {
                PartEventType.ShroudJettisoned,
                PartEventType.EngineIgnited,
                PartEventType.EngineThrottle,
                PartEventType.EngineThrottle,
                PartEventType.EngineShutdown,
                PartEventType.EngineIgnited,
                PartEventType.EngineThrottle,
                PartEventType.EngineShutdown
            };
            var withShroudOffsets = new[] { 0.5, 3.0, 6.0, 9.0, 12.0, 15.0, 18.0, 21.0 };
            var withShroudValues = new[] { 0f, 0.3f, 0.7f, 1.0f, 0f, 1.0f, 0.5f, 0f };

            var flameOnlyTypes = new[]
            {
                PartEventType.EngineIgnited,
                PartEventType.EngineThrottle,
                PartEventType.EngineThrottle,
                PartEventType.EngineShutdown,
                PartEventType.EngineIgnited,
                PartEventType.EngineThrottle,
                PartEventType.EngineThrottle,
                PartEventType.EngineShutdown
            };
            var flameOnlyOffsets = new[] { 0.0, 3.0, 6.0, 9.0, 12.0, 15.0, 18.0, 21.0 };
            var flameOnlyValues = new[] { 0.3f, 0.7f, 1.0f, 0f, 1.0f, 0.5f, 0.15f, 0f };

            foreach (var rb in recordings)
            {
                var rec = rb.Build();
                string vesselName = rec.GetValue("vesselName");
                var events = rec.GetNodes("PART_EVENT");

                // RAPIER mode-switch showcase has a custom multi-midx event profile.
                if (string.Equals(vesselName, "Part Showcase - RAPIER", System.StringComparison.Ordinal))
                    continue;

                Assert.True(
                    events.Length == 2 || events.Length == 3 || events.Length == 8,
                    $"Unexpected event count {events.Length} for {vesselName}");

                var primaryPart = rec.GetNode("GHOST_VISUAL_SNAPSHOT").GetNodes("PART")[0];

                if (events.Length == 2)
                {
                    double baseUt = ParseInvariantDouble(events[0].GetValue("ut"));
                    var expectedTypes = new[] { PartEventType.EngineIgnited, PartEventType.EngineShutdown };
                    var expectedOffsets = new[] { 0.0, 12.0 };
                    var expectedValues = new[] { 1.0f, 0f };
                    for (int i = 0; i < events.Length; i++)
                    {
                        Assert.Equal(((int)expectedTypes[i]).ToString(CultureInfo.InvariantCulture), events[i].GetValue("type"));
                        AssertEventTargetsPrimaryPart(events[i], primaryPart);
                        Assert.Equal("0", events[i].GetValue("midx"));
                        AssertFloatClose(expectedValues[i], ParseInvariantFloat(events[i].GetValue("value")));
                        Assert.Equal(baseUt + expectedOffsets[i], ParseInvariantDouble(events[i].GetValue("ut")), 6);
                    }
                    continue;
                }

                if (events.Length == 3)
                {
                    double baseUt = ParseInvariantDouble(events[0].GetValue("ut")) - 0.5;
                    var expectedTypes = new[] { PartEventType.ShroudJettisoned, PartEventType.EngineIgnited, PartEventType.EngineShutdown };
                    var expectedOffsets = new[] { 0.5, 3.0, 15.0 };
                    var expectedValues = new[] { 0f, 1.0f, 0f };
                    for (int i = 0; i < events.Length; i++)
                    {
                        Assert.Equal(((int)expectedTypes[i]).ToString(CultureInfo.InvariantCulture), events[i].GetValue("type"));
                        AssertEventTargetsPrimaryPart(events[i], primaryPart);
                        Assert.Equal("0", events[i].GetValue("midx"));
                        AssertFloatClose(expectedValues[i], ParseInvariantFloat(events[i].GetValue("value")));
                        Assert.Equal(baseUt + expectedOffsets[i], ParseInvariantDouble(events[i].GetValue("ut")), 6);
                    }
                    continue;
                }

                bool hasShroud = events[0].GetValue("type") ==
                    ((int)PartEventType.ShroudJettisoned).ToString(CultureInfo.InvariantCulture);
                var expectedTypes8 = hasShroud ? withShroudTypes : flameOnlyTypes;
                var expectedOffsets8 = hasShroud ? withShroudOffsets : flameOnlyOffsets;
                var expectedValues8 = hasShroud ? withShroudValues : flameOnlyValues;
                double baseUt8 = ParseInvariantDouble(events[0].GetValue("ut")) - expectedOffsets8[0];

                for (int i = 0; i < events.Length; i++)
                {
                    Assert.Equal(((int)expectedTypes8[i]).ToString(CultureInfo.InvariantCulture), events[i].GetValue("type"));
                    AssertEventTargetsPrimaryPart(events[i], primaryPart);
                    Assert.Equal("0", events[i].GetValue("midx"));
                    AssertFloatClose(expectedValues8[i], ParseInvariantFloat(events[i].GetValue("value")));
                    Assert.Equal(baseUt8 + expectedOffsets8[i], ParseInvariantDouble(events[i].GetValue("ut")), 6);
                }
            }
        }

        [Fact]
        public void RoboticsShowcaseRecordings_UseExpectedMotionTargetsAndCadence()
        {
            var expectedOnValueByVessel = new Dictionary<string, float>
            {
                ["Part Showcase - Robotics Hinge G-11"] = 45f,
                ["Part Showcase - Robotics Hinge G-00"] = 45f,
                ["Part Showcase - Robotics Hinge M-12"] = 45f,
                ["Part Showcase - Robotics Hinge M-06"] = 45f,
                ["Part Showcase - Robotics Hinge XL"] = 45f,
                ["Part Showcase - Robotics Piston 3P6"] = 0.3f,
                ["Part Showcase - Robotics Piston 1P2"] = 0.2f,
                ["Part Showcase - Robotics Piston 1P4"] = 0.4f,
                ["Part Showcase - Robotics Piston 3P12"] = 0.9f,
                ["Part Showcase - Robotics Rotation Servo M-06"] = 90f,
                ["Part Showcase - Robotics Rotation Servo M-12"] = 90f,
                ["Part Showcase - Robotics Rotation Servo F-12"] = 90f,
                ["Part Showcase - Robotics Rotation Servo F-33"] = 90f,
                ["Part Showcase - Robotics Rotor EM-16"] = 240f,
                ["Part Showcase - Robotics Rotor EM-16S"] = 240f,
                ["Part Showcase - Robotics Rotor EM-32"] = 240f,
                ["Part Showcase - Robotics Rotor EM-32S"] = 240f,
                ["Part Showcase - Robotics Rotor EM-64"] = 240f,
                ["Part Showcase - Robotics Rotor EM-64S"] = 240f,
                ["Part Showcase - Robotics Rotor Motor R121"] = 240f,
                ["Part Showcase - Robotics Rotor Motor R7000"] = 240f
            };

            foreach (var rb in RoboticsShowcaseRecordings(17000))
            {
                var rec = rb.Build();
                string vesselName = rec.GetValue("vesselName");
                Assert.True(expectedOnValueByVessel.ContainsKey(vesselName), $"Missing expected motion target for {vesselName}");
                AssertAlternatingPartEvents(
                    rec,
                    PartEventType.RoboticMotionStarted,
                    PartEventType.RoboticMotionStopped,
                    firstEventOffsetSeconds: 0.0,
                    onDurationSeconds: 4.5,
                    offDurationSeconds: 1.5,
                    expectedOnValue: expectedOnValueByVessel[vesselName]);
            }
        }

        [Fact]
        public void WheelDynamicsShowcaseRecordings_UseExpectedModulesAndMotionTargets()
        {
            var expectedOnValueByVessel = new Dictionary<string, float>
            {
                ["Part Showcase - Wheel Dynamics Gear Fixed"] = 0.08f,
                ["Part Showcase - Wheel Dynamics Gear Free"] = 24f,
                ["Part Showcase - Wheel Dynamics Rover M1"] = 180f,
                ["Part Showcase - Wheel Dynamics Rover S2"] = 180f,
                ["Part Showcase - Wheel Dynamics Rover XL3"] = 120f,
                ["Part Showcase - Wheel Dynamics TR-2L"] = 180f
            };
            var expectedModuleIndexByVessel = new Dictionary<string, int>
            {
                ["Part Showcase - Wheel Dynamics Gear Fixed"] = 0,
                ["Part Showcase - Wheel Dynamics Gear Free"] = 1,
                ["Part Showcase - Wheel Dynamics Rover M1"] = 2,
                ["Part Showcase - Wheel Dynamics Rover S2"] = 2,
                ["Part Showcase - Wheel Dynamics Rover XL3"] = 1,
                ["Part Showcase - Wheel Dynamics TR-2L"] = 2
            };

            foreach (var rb in WheelDynamicsShowcaseRecordings(17000))
            {
                var rec = rb.Build();
                string vesselName = rec.GetValue("vesselName");
                Assert.True(expectedOnValueByVessel.ContainsKey(vesselName), $"Missing expected wheel target for {vesselName}");
                Assert.True(expectedModuleIndexByVessel.ContainsKey(vesselName), $"Missing expected wheel module for {vesselName}");
                AssertAlternatingPartEvents(
                    rec,
                    PartEventType.RoboticMotionStarted,
                    PartEventType.RoboticMotionStopped,
                    firstEventOffsetSeconds: 0.0,
                    onDurationSeconds: 4.5,
                    offDurationSeconds: 1.5,
                    expectedOnValue: expectedOnValueByVessel[vesselName],
                    expectedModuleIndex: expectedModuleIndexByVessel[vesselName]);
            }
        }

        [Fact]
        public void AllShowcaseRecordings_EventPidMatchesGhostPartPid()
        {
            // Verify the critical invariant: every showcase recording's event PIDs
            // match the ghost part's persistentId, so playback can find the part.
            var allShowcases = new[]
            {
                LightShowcaseRecordings(17000),
                DeployableShowcaseRecordings(17000),
                GearShowcaseRecordings(17000),
                CargoBayShowcaseRecordings(17000),
                EngineShowcaseRecordings(17000),
                LadderShowcaseRecordings(17000),
                RcsShowcaseRecordings(17000),
                FairingShowcaseRecordings(17000),
                RadiatorShowcaseRecordings(17000),
                DrillShowcaseRecordings(17000),
                DeployedScienceShowcaseRecordings(17000),
                AnimationGroupShowcaseRecordings(17000),
                ParachuteShowcaseRecordings(17000),
                SpecialDeployAnimationShowcaseRecordings(17000),
                JettisonShowcaseRecordings(17000),
                RoboticsShowcaseRecordings(17000),
                AeroSurfaceShowcaseRecordings(17000),
                RobotArmScannerShowcaseRecordings(17000),
                ControlSurfaceShowcaseRecordings(17000),
                WheelDynamicsShowcaseRecordings(17000),
                AnimateHeatShowcaseRecordings(17000),
                ColorChangerShowcaseRecordings(17000),
                new[] { ChuteRepackShowcaseRecording(17000) }
            };

            foreach (var category in allShowcases)
            {
                foreach (var rb in category)
                {
                    var rec = rb.Build();
                    var ghost = rec.GetNode("GHOST_VISUAL_SNAPSHOT");
                    Assert.NotNull(ghost);
                    string partPid = ghost.GetNodes("PART")[0].GetValue("persistentId");

                    var events = rec.GetNodes("PART_EVENT");
                    Assert.True(events.Length > 0, $"{rec.GetValue("vesselName")} has no events");
                    foreach (var evt in events)
                    {
                        Assert.True(partPid == evt.GetValue("pid"),
                            $"Event PID mismatch in '{rec.GetValue("vesselName")}': " +
                            $"event pid={evt.GetValue("pid")} but ghost part pid={partPid}");
                    }
                }
            }
        }

        [Fact]
        public void AllShowcaseRecordings_HaveUniquePositions()
        {
            // Every showcase ghost must have a distinct (lat, lon) so they don't overlap.
            var allShowcases = new[]
            {
                LightShowcaseRecordings(17000),
                DeployableShowcaseRecordings(17000),
                GearShowcaseRecordings(17000),
                CargoBayShowcaseRecordings(17000),
                EngineShowcaseRecordings(17000),
                LadderShowcaseRecordings(17000),
                RcsShowcaseRecordings(17000),
                FairingShowcaseRecordings(17000),
                RadiatorShowcaseRecordings(17000),
                DrillShowcaseRecordings(17000),
                DeployedScienceShowcaseRecordings(17000),
                AnimationGroupShowcaseRecordings(17000),
                ParachuteShowcaseRecordings(17000),
                SpecialDeployAnimationShowcaseRecordings(17000),
                JettisonShowcaseRecordings(17000),
                RoboticsShowcaseRecordings(17000),
                AeroSurfaceShowcaseRecordings(17000),
                RobotArmScannerShowcaseRecordings(17000),
                ControlSurfaceShowcaseRecordings(17000),
                WheelDynamicsShowcaseRecordings(17000),
                AnimateHeatShowcaseRecordings(17000),
                ColorChangerShowcaseRecordings(17000),
                new[] { ChuteRepackShowcaseRecording(17000) },
                new[] { InventoryPlacementShowcaseRecording(17000) }
            };

            var positions = new HashSet<string>();
            int expectedCount = 0;
            foreach (var category in allShowcases)
            {
                expectedCount += category.Length;
                foreach (var rb in category)
                {
                    var rec = rb.Build();
                    var pts = rec.GetNodes("POINT");
                    string key = pts[0].GetValue("lat") + "," + pts[0].GetValue("lon");
                    Assert.True(positions.Add(key),
                        $"Duplicate position in '{rec.GetValue("vesselName")}': {key}");
                }
            }
            Assert.Equal(expectedCount, positions.Count);
        }

        [Fact]
        public void ScenarioWriter_V3Format_WritesSidecarFiles()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "parsek_sidecar_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var writer = new ScenarioWriter().WithV3Format();
                var flight = FleaFlight();
                writer.AddRecordingAsTree(flight);

                writer.WriteSidecarFiles(tempDir);

                string id = flight.GetRecordingId();
                string recDir = Path.Combine(tempDir, "Parsek", "Recordings");

                // .prec file exists and has correct content
                string precPath = Path.Combine(recDir, $"{id}.prec");
                Assert.True(File.Exists(precPath), $"Expected .prec file at {precPath}");
                TrajectorySidecarProbe probe;
                Assert.True(RecordingSidecarStore.TryProbeTrajectorySidecar(precPath, out probe));
                Assert.Equal(TrajectorySidecarEncoding.BinaryV0, probe.Encoding);
                Assert.Equal(id, probe.RecordingId);

                var restored = new Recording { RecordingId = id };
                Assert.True(RecordingSidecarStore.LoadTrajectorySidecarForTesting(precPath, restored));
                Assert.True(restored.Points.Count >= 2, "Expected binary sidecar to preserve trajectory points");

                // _vessel.craft file exists and has vessel data
                string vesselPath = Path.Combine(recDir, $"{id}_vessel.craft");
                Assert.True(File.Exists(vesselPath), $"Expected _vessel.craft at {vesselPath}");
                SnapshotSidecarProbe vesselProbe;
                Assert.True(SnapshotSidecarCodec.TryProbe(vesselPath, out vesselProbe));
                Assert.Equal(SnapshotSidecarEncoding.DeflateV1, vesselProbe.Encoding);

                ConfigNode vesselSnapshot;
                Assert.True(RecordingSidecarStore.LoadSnapshotSidecarForTesting(vesselPath, out vesselSnapshot));
                Assert.Equal("Flea Flight", vesselSnapshot.GetValue("name"));
                Assert.True(File.Exists(precPath + ".txt"), $"Expected readable .prec mirror at {precPath}.txt");
                Assert.True(File.Exists(vesselPath + ".txt"), $"Expected readable vessel mirror at {vesselPath}.txt");

                // FleaFlight only has a vessel snapshot, so sidecar writing aliases the
                // effective ghost snapshot to _vessel.craft instead of writing _ghost.craft.
                string ghostPath = Path.Combine(recDir, $"{id}_ghost.craft");
                Assert.False(File.Exists(ghostPath), $"Did not expect _ghost.craft at {ghostPath}");
                Assert.False(File.Exists(ghostPath + ".txt"), $"Did not expect readable _ghost.craft mirror at {ghostPath}.txt");

                ConfigNode scenarioNode = writer.BuildScenarioNode();
                ConfigNode[] trees = scenarioNode.GetNodes("RECORDING_TREE");
                Assert.Single(trees);
                ConfigNode[] recordings = trees[0].GetNodes("RECORDING");
                Assert.Single(recordings);
                Assert.Equal("AliasVessel", recordings[0].GetValue("ghostSnapshotMode"));
            }
            finally
            {
                Directory.Delete(tempDir, true);
            }
        }

        [Fact]
        public void ScenarioWriter_AddRecordingsAsTree_V3Format_WritesSidecarFilesForEverySegment()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "parsek_sidecar_chain_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var writer = new ScenarioWriter().WithV3Format();
                var segments = EvaWalkChain();
                for (int i = 0; i < segments.Length; i++)
                    segments[i].WithLoopPlayback().WithRecordingGroup("Synthetic");
                writer.AddRecordingsAsTree(segments);

                writer.WriteSidecarFiles(tempDir);

                string recDir = Path.Combine(tempDir, "Parsek", "Recordings");
                for (int i = 0; i < segments.Length; i++)
                {
                    string id = segments[i].GetRecordingId();
                    Assert.True(File.Exists(Path.Combine(recDir, $"{id}.prec")),
                        $"Expected .prec sidecar for segment {id}");
                    Assert.True(File.Exists(Path.Combine(recDir, $"{id}.prec.txt")),
                        $"Expected readable .prec mirror for segment {id}");

                    var snapshotModeRecording = new Recording
                    {
                        VesselSnapshot = segments[i].GetVesselSnapshot()?.CreateCopy(),
                        GhostVisualSnapshot = segments[i].GetGhostVisualSnapshot()?.CreateCopy(),
                    };
                    bool expectGhostSidecar =
                        RecordingSidecarStore.DetermineGhostSnapshotMode(snapshotModeRecording) == GhostSnapshotMode.Separate;
                    Assert.Equal(expectGhostSidecar, File.Exists(Path.Combine(recDir, $"{id}_ghost.craft")));
                    Assert.Equal(expectGhostSidecar, File.Exists(Path.Combine(recDir, $"{id}_ghost.craft.txt")));
                }
            }
            finally
            {
                Directory.Delete(tempDir, true);
            }
        }

        [Fact]
        public void ScenarioWriter_PurgeRecordingSidecars_RemovesStaleFilesFromPreviousInject()
        {
            // Simulates the InjectAllRecordings re-run scenario: an earlier inject
            // with GUID A writes sidecars to Parsek/Recordings/, then a later
            // inject with a DIFFERENT GUID B runs. Without the purge, A's sidecars
            // would linger on disk as orphans that KSP's load-time orphan sweep
            // later deletes — causing the "showcases disappeared" playtest symptom.
            string tempDir = Path.Combine(
                Path.GetTempPath(), "parsek_purge_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            // Minimal stock save skeleton with a FLIGHTSTATE anchor
            // (ScenarioWriter.InjectIntoSave inserts the ParsekScenario before it).
            string fakeSave =
                "GAME\n{\n" +
                "\tFLIGHTSTATE\n\t{\n\t\tversion = 1.12.5\n\t}\n" +
                "}\n";

            try
            {
                string savePath = Path.Combine(tempDir, "persistent.sfs");
                string tempPath = savePath + ".tmp";
                File.WriteAllText(savePath, fakeSave);

                string recDir = Path.Combine(tempDir, "Parsek", "Recordings");

                // --- First inject with fixed GUID A -----------------------------
                string guidA = "aaaaaaaa00000000aaaaaaaa00000000";
                var writerA = new ScenarioWriter().WithV3Format();
                writerA.AddRecordingAsTree(FleaFlight().WithRecordingId(guidA));
                writerA.InjectIntoSaveFile(savePath, tempPath);
                File.Copy(tempPath, savePath, overwrite: true);
                File.Delete(tempPath);

                // Sanity: A's sidecars landed on disk
                Assert.True(File.Exists(Path.Combine(recDir, $"{guidA}.prec")),
                    "First inject should have written GUID A .prec");

                // --- Second inject with a DIFFERENT GUID B (no purge) -----------
                // Without PurgeRecordingSidecars, A's files survive on disk.
                string guidB = "bbbbbbbb11111111bbbbbbbb11111111";
                var writerB = new ScenarioWriter().WithV3Format();
                writerB.AddRecordingAsTree(FleaFlight().WithRecordingId(guidB));
                writerB.InjectIntoSaveFile(savePath, tempPath);

                // Guard: after plain re-inject, both A and B sidecars coexist ⇒
                // this is the bug. We rely on this to prove the purge is needed.
                Assert.True(File.Exists(Path.Combine(recDir, $"{guidA}.prec")),
                    "A's stale .prec should still be on disk before purge (the bug)");
                Assert.True(File.Exists(Path.Combine(recDir, $"{guidB}.prec")),
                    "B's fresh .prec should have been written");

                // --- Now purge and re-run the second inject --------------------
                File.Copy(tempPath, savePath, overwrite: true);
                File.Delete(tempPath);
                writerB.PurgeRecordingSidecars(tempDir);
                writerB.InjectIntoSaveFile(savePath, tempPath);
                File.Copy(tempPath, savePath, overwrite: true);
                File.Delete(tempPath);

                // Only B's sidecars should remain. No .prec or snapshot files
                // whose filename starts with GUID A (which would have been swept
                // by KSP's orphan cleanup on next load).
                string[] allFiles = Directory.GetFiles(recDir);
                int aFiles = 0;
                int bFiles = 0;
                for (int i = 0; i < allFiles.Length; i++)
                {
                    string name = Path.GetFileName(allFiles[i]);
                    if (name.StartsWith(guidA, StringComparison.Ordinal)) aFiles++;
                    if (name.StartsWith(guidB, StringComparison.Ordinal)) bFiles++;
                }
                Assert.Equal(0, aFiles);
                Assert.True(bFiles > 0,
                    $"Expected B's sidecar files to be present after purge+reinject, found {bFiles} in {recDir}");

                // The only .prec file is B's.
                string[] precFiles = Directory.GetFiles(recDir, "*.prec");
                Assert.Single(precFiles);
                Assert.Equal($"{guidB}.prec", Path.GetFileName(precFiles[0]));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void ScenarioWriter_PurgeRecordingSidecars_IsNoOpOnMissingDirectory()
        {
            // PurgeRecordingSidecars should silently succeed when the target
            // Parsek/Recordings directory does not exist (fresh save dir).
            string tempDir = Path.Combine(
                Path.GetTempPath(), "parsek_purge_missing_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var writer = new ScenarioWriter();
                writer.PurgeRecordingSidecars(tempDir);
                Assert.False(Directory.Exists(Path.Combine(tempDir, "Parsek", "Recordings")));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void InjectAllRecordings_RefusesWhenKspLogLocked_NoOps()
        {
            string tempDir = Path.Combine(
                Path.GetTempPath(), "parsek_purge_locked_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string saveDir = Path.Combine(tempDir, "test-save");
            string recordingsDir = Path.Combine(saveDir, "Parsek", "Recordings");
            Directory.CreateDirectory(recordingsDir);
            string sentinelPath = Path.Combine(recordingsDir, "sentinel.prec");
            File.WriteAllText(sentinelPath, "keep me");

            string kspLogPath = Path.Combine(tempDir, "KSP.log");
            File.WriteAllText(kspLogPath, "locked");

            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            try
            {
                using (File.Open(kspLogPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    var writer = new ScenarioWriter();
                    bool purged = writer.TryPurgeRecordingSidecarsForInject(
                        saveDir,
                        kspLogPath,
                        out string refusalMessage);

                    Assert.False(purged);
                    Assert.False(string.IsNullOrWhiteSpace(refusalMessage));
                    Assert.True(Directory.Exists(recordingsDir));
                    Assert.True(File.Exists(sentinelPath));
                    Assert.Contains("refused to purge", refusalMessage);
                    Assert.Contains("Close KSP", refusalMessage);
                    Assert.Contains(logLines, line =>
                        line.Contains("[Parsek][ERROR][SyntheticInjector]") &&
                        line.Contains("refused to purge") &&
                        line.Contains("KSP.log"));
                }
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                ParsekLog.SuppressLogging = true;
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void InjectAllRecordings_RefusesWhenKspLogLocked_EvenWithoutPurgeTarget()
        {
            string tempDir = Path.Combine(
                Path.GetTempPath(), "parsek_guard_only_locked_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string kspLogPath = Path.Combine(tempDir, "KSP.log");
            File.WriteAllText(kspLogPath, "locked");

            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            try
            {
                using (File.Open(kspLogPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    var writer = new ScenarioWriter();
                    bool allowed = writer.TryPurgeRecordingSidecarsForInject(
                        saveDir: null,
                        kspLogPath: kspLogPath,
                        out string refusalMessage);

                    Assert.False(allowed);
                    Assert.Contains("(purge skipped)", refusalMessage);
                    Assert.Contains(logLines, line =>
                        line.Contains("[Parsek][ERROR][SyntheticInjector]") &&
                        line.Contains("(purge skipped)") &&
                        line.Contains("KSP.log"));
                }
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                ParsekLog.SuppressLogging = true;
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        [Fact]
        public void RecordingPaths_ValidateRecordingId_RejectsInvalidIds()
        {
            Assert.False(RecordingPaths.ValidateRecordingId(null, RecordingIdValidationLogContext.Test));
            Assert.False(RecordingPaths.ValidateRecordingId("", RecordingIdValidationLogContext.Test));
            Assert.False(RecordingPaths.ValidateRecordingId("abc/def", RecordingIdValidationLogContext.Test));
            Assert.False(RecordingPaths.ValidateRecordingId("abc\\def", RecordingIdValidationLogContext.Test));
            Assert.False(RecordingPaths.ValidateRecordingId("abc..def", RecordingIdValidationLogContext.Test));
            Assert.True(RecordingPaths.ValidateRecordingId("abc123def"));
            Assert.True(RecordingPaths.ValidateRecordingId("a1b2c3d4e5f6"));
        }

        [Fact]
        public void RecordingPaths_BuildPaths_CorrectFormat()
        {
            string id = "testid123";
            Assert.Contains("testid123.prec", RecordingPaths.BuildTrajectoryRelativePath(id));
            Assert.Contains("testid123_vessel.craft", RecordingPaths.BuildVesselSnapshotRelativePath(id));
            Assert.Contains("testid123_ghost.craft", RecordingPaths.BuildGhostSnapshotRelativePath(id));
            Assert.Contains("testid123.prec.txt", RecordingPaths.BuildReadableTrajectoryMirrorRelativePath(id));
            Assert.Contains("testid123_vessel.craft.txt", RecordingPaths.BuildReadableVesselSnapshotMirrorRelativePath(id));
            Assert.Contains("testid123_ghost.craft.txt", RecordingPaths.BuildReadableGhostSnapshotMirrorRelativePath(id));

            // All paths are under Parsek/Recordings/
            Assert.StartsWith("Parsek", RecordingPaths.BuildTrajectoryRelativePath(id));
            Assert.StartsWith("Parsek", RecordingPaths.BuildVesselSnapshotRelativePath(id));
            Assert.StartsWith("Parsek", RecordingPaths.BuildGhostSnapshotRelativePath(id));
            Assert.StartsWith("Parsek", RecordingPaths.BuildReadableTrajectoryMirrorRelativePath(id));
            Assert.StartsWith("Parsek", RecordingPaths.BuildReadableVesselSnapshotMirrorRelativePath(id));
            Assert.StartsWith("Parsek", RecordingPaths.BuildReadableGhostSnapshotMirrorRelativePath(id));
        }

        #endregion

        #region Save File Injection (manual — requires save file)

        /// <summary>
        /// Read UT from FLIGHTSTATE in a save file.
        /// </summary>
        private static double ReadUTFromSave(string savePath)
        {
            string content = File.ReadAllText(savePath);
            var match = Regex.Match(content, @"FLIGHTSTATE\s*\{[^}]*?UT\s*=\s*([0-9.eE+\-]+)",
                RegexOptions.Singleline);
            if (match.Success &&
                double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double ut))
                return ut;
            return 0;
        }

        private static bool IsTruthy(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;
            return value == "1" || value.Equals("true", System.StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Remove ALL VESSEL blocks from FLIGHTSTATE. A fresh pad vessel is
        /// injected afterward by EnsurePadVesselInFlightState so that KSP can
        /// enter flight without bouncing to Space Center (which would load
        /// persistent.sfs with stale vessels).
        /// </summary>
        private static string RemoveVesselBlocksFromFlightState(string content)
        {
            var lines = content.Split(new[] { "\r\n", "\n" }, System.StringSplitOptions.None);
            var result = new System.Collections.Generic.List<string>(lines.Length);
            bool inFlightState = false;
            int flightStateDepth = 0;
            int i = 0;
            while (i < lines.Length)
            {
                string trimmed = lines[i].Trim();

                // Track FLIGHTSTATE scope
                if (!inFlightState && trimmed == "FLIGHTSTATE")
                {
                    inFlightState = true;
                    flightStateDepth = 0;
                    result.Add(lines[i]);
                    i++;
                    continue;
                }

                if (inFlightState)
                {
                    if (trimmed == "{") flightStateDepth++;
                    else if (trimmed == "}")
                    {
                        flightStateDepth--;
                        if (flightStateDepth <= 0) inFlightState = false;
                    }

                    // Strip all VESSEL blocks at depth 1 (direct children of FLIGHTSTATE)
                    if (flightStateDepth == 1 && trimmed == "VESSEL")
                    {
                        i++;
                        int depth = 0;
                        while (i < lines.Length)
                        {
                            string t = lines[i].Trim();
                            if (t == "{") depth++;
                            else if (t == "}")
                            {
                                depth--;
                                if (depth <= 0) { i++; break; }
                            }
                            i++;
                        }
                        continue;
                    }
                }

                result.Add(lines[i]);
                i++;
            }

            string sep = content.Contains("\r\n") ? "\r\n" : "\n";
            return string.Join(sep, result);
        }

        /// <summary>
        /// Ensure FLIGHTSTATE has at least one VESSEL (a minimal pad rocket).
        /// KSP bounces to Space Center if FLIGHTSTATE has no vessels, which
        /// loads persistent.sfs — carrying over stale spawned vessels.
        /// </summary>
        /// <summary>
        /// Reset activeVessel to -1 so KSP loads directly into Space Center
        /// instead of attempting Flight (which bounces to Space Center via
        /// persistent.sfs when FLIGHTSTATE has no vessels).
        /// </summary>
        private static string ResetActiveVessel(string content)
        {
            var m = Regex.Match(content,
                @"(activeVessel\s*=\s*)(-?\d+)",
                RegexOptions.None);
            if (!m.Success) return content;
            return content.Substring(0, m.Groups[2].Index)
                 + "-1"
                 + content.Substring(m.Groups[2].Index + m.Groups[2].Length);
        }

        /// <summary>
        /// Upgrade all KSC facilities to max level (lvl = 2) so that
        /// Tracking Station supports vessel switching from map view.
        /// </summary>
        private static string MaxFacilityLevels(string content)
        {
            var lines = content.Split(new[] { "\r\n", "\n" }, System.StringSplitOptions.None);
            bool inFacilities = false;
            int facDepth = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (!inFacilities && trimmed == "name = ScenarioUpgradeableFacilities")
                {
                    inFacilities = true;
                    continue;
                }
                if (inFacilities)
                {
                    if (trimmed == "{") facDepth++;
                    else if (trimmed == "}")
                    {
                        facDepth--;
                        if (facDepth < 0) inFacilities = false;
                    }
                    else if (trimmed.StartsWith("lvl = ", System.StringComparison.Ordinal))
                    {
                        lines[i] = lines[i].Replace(trimmed, "lvl = 2");
                    }
                }
            }
            string sep = content.Contains("\r\n") ? "\r\n" : "\n";
            return string.Join(sep, lines);
        }

        /// <summary>
        /// Reads all RDNode IDs from the ModuleManager-merged tech tree file
        /// and ensures every one is present as state=Available in the save's
        /// ResearchAndDevelopment scenario.  Handles Community Tech Tree and
        /// similar mods that add nodes the stock save doesn't contain.
        /// </summary>
        private static string UnlockAllTechNodes(string content, string kspRoot)
        {
            string techTreePath = Path.Combine(kspRoot, "GameData", "ModuleManager.TechTree");
            if (!File.Exists(techTreePath))
                return content; // no merged tech tree — nothing to do

            // Parse all RDNode IDs and costs from the merged tech tree
            var techTreeLines = File.ReadAllLines(techTreePath);
            var allNodes = new System.Collections.Generic.Dictionary<string, int>(); // id → cost
            bool inRDNode = false;
            string currentId = null;
            int currentCost = 0;
            for (int i = 0; i < techTreeLines.Length; i++)
            {
                string t = techTreeLines[i].Trim();
                if (t == "RDNode" || t == "RDNode {" || t.StartsWith("RDNode"))
                {
                    inRDNode = true;
                    currentId = null;
                    currentCost = 0;
                    if (t == "RDNode {") { } // inline brace — handled below
                    continue;
                }
                if (!inRDNode) continue;
                if (t == "{") continue;
                if (t == "}" || t.StartsWith("}"))
                {
                    if (currentId != null && !allNodes.ContainsKey(currentId))
                        allNodes[currentId] = currentCost;
                    inRDNode = false;
                    continue;
                }
                if (t.StartsWith("id = ", System.StringComparison.Ordinal))
                    currentId = t.Substring(5).Trim();
                else if (t.StartsWith("cost = ", System.StringComparison.Ordinal))
                    int.TryParse(t.Substring(7).Trim(), out currentCost);
            }

            if (allNodes.Count == 0)
                return content;

            // Find existing Tech node IDs in the ResearchAndDevelopment scenario
            var saveLines = content.Split(new[] { "\r\n", "\n" }, System.StringSplitOptions.None);
            var existingIds = new System.Collections.Generic.HashSet<string>();
            bool inRD = false;
            int rdDepth = 0;
            int rdCloseLineIdx = -1; // line index of the closing brace of R&D scenario

            for (int i = 0; i < saveLines.Length; i++)
            {
                string t = saveLines[i].Trim();
                if (!inRD && t == "name = ResearchAndDevelopment")
                {
                    inRD = true;
                    continue;
                }
                if (inRD)
                {
                    if (t == "{") rdDepth++;
                    else if (t == "}")
                    {
                        rdDepth--;
                        if (rdDepth < 0)
                        {
                            rdCloseLineIdx = i;
                            inRD = false;
                        }
                    }
                    else if (t.StartsWith("id = ", System.StringComparison.Ordinal) && rdDepth > 0)
                    {
                        existingIds.Add(t.Substring(5).Trim());
                    }
                }
            }

            if (rdCloseLineIdx < 0)
                return content; // no ResearchAndDevelopment scenario found

            // Build Tech blocks for missing nodes
            var missing = new System.Text.StringBuilder();
            foreach (var kv in allNodes)
            {
                if (existingIds.Contains(kv.Key))
                    continue;
                missing.AppendLine("\t\tTech");
                missing.AppendLine("\t\t{");
                missing.AppendLine($"\t\t\tid = {kv.Key}");
                missing.AppendLine("\t\t\tstate = Available");
                missing.AppendLine($"\t\t\tcost = {kv.Value}");
                missing.AppendLine("\t\t}");
            }

            if (missing.Length == 0)
                return content; // all nodes already present

            // Insert before the closing brace of the R&D scenario
            var result = new System.Collections.Generic.List<string>(saveLines.Length + 100);
            for (int i = 0; i < saveLines.Length; i++)
            {
                if (i == rdCloseLineIdx)
                {
                    // Insert missing Tech blocks before the closing brace
                    string[] newLines = missing.ToString().Split(
                        new[] { "\r\n", "\n" }, System.StringSplitOptions.RemoveEmptyEntries);
                    for (int j = 0; j < newLines.Length; j++)
                        result.Add(newLines[j]);
                }
                result.Add(saveLines[i]);
            }

            string sep = content.Contains("\r\n") ? "\r\n" : "\n";
            return string.Join(sep, result);
        }

        private static string RemoveSpawnedPidLines(string content)
        {
            var lines = content.Split(new[] { "\r\n", "\n" }, System.StringSplitOptions.None);
            var result = new System.Collections.Generic.List<string>(lines.Length);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("spawnedPid =",
                    System.StringComparison.Ordinal))
                    continue;
                result.Add(lines[i]);
            }
            string sep = content.Contains("\r\n") ? "\r\n" : "\n";
            return string.Join(sep, result);
        }

        /// <summary>
        /// Remove non-veteran Crew kerbals from inside the ROSTER node only.
        /// These are stale entries left by previous test runs (synthetic crew
        /// like Tedorf, hired replacements like Jedeny). Keeps stock veterans
        /// (Jeb/Bill/Bob/Val) and all Applicants. KERBAL blocks outside ROSTER
        /// (e.g. inside VESSEL crew manifests) are left intact.
        /// </summary>
        private static string RemoveNonVeteranCrewFromRoster(string content)
        {
            var lines = content.Split(new[] { "\r\n", "\n" }, System.StringSplitOptions.None);
            var result = new System.Collections.Generic.List<string>(lines.Length);
            bool inRoster = false;
            int rosterDepth = 0;
            int i = 0;
            while (i < lines.Length)
            {
                string trimmed = lines[i].Trim();

                // Track ROSTER scope
                if (!inRoster && trimmed == "ROSTER")
                {
                    inRoster = true;
                    rosterDepth = 0;
                    result.Add(lines[i]);
                    i++;
                    continue;
                }

                if (inRoster)
                {
                    if (trimmed == "{") rosterDepth++;
                    else if (trimmed == "}")
                    {
                        rosterDepth--;
                        if (rosterDepth <= 0) inRoster = false;
                    }

                    // Only inspect KERBAL blocks at depth 1 (direct children of ROSTER)
                    if (rosterDepth == 1 && trimmed == "KERBAL")
                    {
                        var block = new System.Collections.Generic.List<string>();
                        block.Add(lines[i]);
                        i++;
                        int depth = 0;
                        while (i < lines.Length)
                        {
                            block.Add(lines[i]);
                            string t = lines[i].Trim();
                            if (t == "{") depth++;
                            else if (t == "}")
                            {
                                depth--;
                                if (depth <= 0) { i++; break; }
                            }
                            i++;
                        }

                        bool isCrew = false;
                        bool isVeteran = false;
                        foreach (string line in block)
                        {
                            string l = line.Trim();
                            if (l == "type = Crew") isCrew = true;
                            if (l == "veteran = True") isVeteran = true;
                        }

                        if (isCrew && !isVeteran)
                            continue; // drop this block

                        result.AddRange(block);
                        continue;
                    }
                }

                result.Add(lines[i]);
                i++;
            }

            string sep = content.Contains("\r\n") ? "\r\n" : "\n";
            return string.Join(sep, result);
        }

        /// <summary>
        /// Reset veteran crew status from Missing/Assigned to Available.
        /// After --clean-start removes vessels, crew may be orphaned as Missing
        /// or still Assigned to a non-existent vessel. This fixes them.
        /// </summary>
        private static string ResetVeteranCrewStatus(string content)
        {
            // Fix state = Missing/Assigned → Available for veteran crew
            // Only affects lines inside KERBAL blocks that are veteran = True
            var lines = content.Split(new[] { "\r\n", "\n" }, System.StringSplitOptions.None);
            bool inRoster = false;
            int rosterDepth = 0;
            bool inKerbal = false;
            int kerbalStart = -1;
            int kerbalDepth = 0;

            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();

                if (!inRoster && trimmed == "ROSTER")
                {
                    inRoster = true;
                    rosterDepth = 0;
                    continue;
                }

                if (inRoster)
                {
                    if (trimmed == "{") rosterDepth++;
                    else if (trimmed == "}")
                    {
                        rosterDepth--;
                        if (rosterDepth <= 0) inRoster = false;
                    }

                    if (rosterDepth == 1 && trimmed == "KERBAL")
                    {
                        inKerbal = true;
                        kerbalStart = i;
                        kerbalDepth = 0;
                        continue;
                    }

                    if (inKerbal)
                    {
                        if (trimmed == "{") kerbalDepth++;
                        else if (trimmed == "}")
                        {
                            kerbalDepth--;
                            if (kerbalDepth <= 0)
                            {
                                inKerbal = false;
                                // Check if this was a veteran crew and fix state.
                                // Only check top-level values (depth 1) — sub-nodes
                                // like EVACHUTE/INVENTORY have their own "state = 0".
                                bool isVeteran = false;
                                int stateLine = -1;
                                int todLine = -1;
                                int idxLine = -1;
                                int scanDepth = 0;
                                for (int j = kerbalStart; j <= i; j++)
                                {
                                    string l = lines[j].Trim();
                                    if (l == "{") scanDepth++;
                                    else if (l == "}") scanDepth--;

                                    if (scanDepth != 1) continue;
                                    if (l == "veteran = True") isVeteran = true;
                                    if (l.StartsWith("state = ", System.StringComparison.Ordinal)) stateLine = j;
                                    if (l.StartsWith("ToD = ", System.StringComparison.Ordinal)) todLine = j;
                                    if (l.StartsWith("idx = ", System.StringComparison.Ordinal)) idxLine = j;
                                }

                                if (isVeteran && stateLine >= 0)
                                {
                                    string stateVal = lines[stateLine].Trim();
                                    if (stateVal == "state = Missing" || stateVal == "state = Assigned")
                                    {
                                        string indent = lines[stateLine].Substring(0, lines[stateLine].Length - lines[stateLine].TrimStart().Length);
                                        lines[stateLine] = indent + "state = Available";
                                        if (todLine >= 0)
                                        {
                                            indent = lines[todLine].Substring(0, lines[todLine].Length - lines[todLine].TrimStart().Length);
                                            lines[todLine] = indent + "ToD = 0";
                                        }
                                        if (idxLine >= 0)
                                        {
                                            indent = lines[idxLine].Substring(0, lines[idxLine].Length - lines[idxLine].TrimStart().Length);
                                            lines[idxLine] = indent + "idx = -1";
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }

            string sep = content.Contains("\r\n") ? "\r\n" : "\n";
            return string.Join(sep, lines);
        }

        /// <summary>
        /// Set the FLIGHTSTATE UT to a fixed value.
        /// KSC sunrise ≈ phase 15180, noon ≈ 20580, sunset ≈ 25980 (mod 21600).
        /// Default 17000 → mid-morning at KSC, good lighting.
        /// Using a fixed value makes injection idempotent across re-runs.
        /// </summary>
        private static string SetUT(string content, double newUT)
        {
            var m = Regex.Match(content,
                @"(FLIGHTSTATE\s*\{[^}]*?UT\s*=\s*)([0-9.eE+\-]+)",
                RegexOptions.Singleline);
            if (!m.Success) return content;

            return content.Substring(0, m.Groups[2].Index)
                 + newUT.ToString("R", CultureInfo.InvariantCulture)
                 + content.Substring(m.Groups[2].Index + m.Groups[2].Length);
        }

        // KSC mid-morning UT (phase 17000 mod 21600 ≈ 30 min after sunrise)
        private const double KscMorningUT = 17000;

        private static void CleanSaveStart(string savePath)
        {
            if (!File.Exists(savePath))
                return;

            string content = File.ReadAllText(savePath);
            content = RemoveVesselBlocksFromFlightState(content);
            content = ResetActiveVessel(content);
            content = RemoveSpawnedPidLines(content);
            content = RemoveNonVeteranCrewFromRoster(content);
            content = ResetVeteranCrewStatus(content);
            content = SetUT(content, KscMorningUT);
            content = MaxFacilityLevels(content);
            string kspRoot = ResolveKspRoot();
            content = UnlockAllTechNodes(content, kspRoot);
            File.WriteAllText(savePath, content);

            // Stale sidecar file cleanup lives in InjectAllRecordings via the
            // guarded ScenarioWriter purge helper so the delete happens exactly
            // once per save directory, even when CleanSaveStart is invoked for
            // both persistent.sfs and the test-target save that share a dir.
        }

        /// <summary>
        /// Injects the AUTOMERGE-ON-BY-DEFAULT pending-Limbo fixture: ONE recording
        /// tree written under the production <c>isActive</c> RECORDING_TREE marker,
        /// which is the only on-disk shape that restores as a NON-Finalized pending
        /// tree (<c>ParsekScenario.TryRestoreActiveTreeNode</c> -&gt;
        /// <c>PendingTreeState.Limbo</c>). Harness-callable via
        /// <c>dotnet test --filter InjectPendingLimboTree</c> (the
        /// <c>pending-limbo-tree</c> injection preset). Same env contract as
        /// <see cref="InjectAllRecordings"/> (PARSEK_INJECT_SAVE_NAME / _TARGET_SAVE /
        /// _CLEAN_START); no RewindPoint and therefore no RP quicksave sidecar.
        ///
        /// <para>See <see cref="Generators.PendingLimboTreeFixture"/> for why the
        /// marker IS the fixture, and the S0.9 scenario for what a run of it reads.</para>
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("pending-limbo-tree-fixture")]
        public void InjectPendingLimboTree()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "pending-limbo-tree-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            // Same guarded purge as InjectAllRecordings: refuse when KSP.log is
            // locked by a live session so the inject never races the game.
            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string limboRefusalMessage))
                throw new Xunit.Sdk.SkipException(limboRefusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            double limboBaseUT = ReadUTFromSave(targetPath);

            var writer = new ScenarioWriter().WithV3Format();
            Generators.PendingLimboTreeFixture.PopulateWriter(writer, limboBaseUT);

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    Assert.Contains(
                        "vesselName = " + Generators.PendingLimboTreeFixture.RootVesselName, content);
                    Assert.Contains(
                        "vesselName = " + Generators.PendingLimboTreeFixture.ChildVesselName, content);
                    // The marker IS the fixture: without this key the tree round-trips
                    // as a plain committed node and the run measures nothing. Asserted
                    // on the written bytes, not on the builder, so a ScenarioWriter
                    // regression that dropped the marker reds HERE rather than turning
                    // the driven read silently vacuous.
                    Assert.Contains(
                        Generators.PendingLimboTreeFixture.TreeMarkerKey + " = True", content);

                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }

            // Fail-closed postcondition mirror: run.py checks the .prec sidecars for
            // this preset, so assert here too that the injector actually wrote them.
            string recordingsDir = Path.Combine(saveDir, "Parsek", "Recordings");
            Assert.True(
                File.Exists(Path.Combine(
                    recordingsDir, Generators.PendingLimboTreeFixture.RootRecordingId + ".prec")),
                "pending-limbo-tree root sidecar missing under " + recordingsDir);
            Assert.True(
                File.Exists(Path.Combine(
                    recordingsDir, Generators.PendingLimboTreeFixture.ChildRecordingId + ".prec")),
                "pending-limbo-tree child sidecar missing under " + recordingsDir);
        }

        /// <summary>
        /// Injects the B9 rewindable-tree fixture (committed tree with a crashed
        /// booster sibling + a Rewind-to-Separation RewindPoint) into the target
        /// save, the way <see cref="InjectAllRecordings"/> injects the full corpus.
        /// Harness-callable via <c>dotnet test --filter InjectRewindB9</c> (the
        /// <c>rewind-b9</c> injection preset). The RP quicksave sidecar is a
        /// purpose-built scene state carrying one controllable VESSEL per child slot
        /// stamped with the slot's mapped pids (cloned from the host save's command
        /// vessel when present), so the re-fly's pre-load scrub / post-load strip keep
        /// the selected slot and Activate succeeds. Uses the same env contract as
        /// <see cref="InjectAllRecordings"/> (PARSEK_INJECT_SAVE_NAME / _TARGET_SAVE /
        /// _CLEAN_START).
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("rewind-b9-fixture")]
        public void InjectRewindB9()
        {
            // Distinct default save name (NOT "test career") so a bare `dotnet test`
            // full-suite run no-ops here (the save does not exist -> early return)
            // rather than purging the corpus InjectAllRecordings sets up in the
            // shared "test career" save. The harness always sets PARSEK_INJECT_SAVE_NAME
            // to the staged run save, so its inject path is unaffected.
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "rewind-b9-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            // Same guarded purge as InjectAllRecordings: refuse when KSP.log is
            // locked by a live session so the inject never races the game.
            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            double baseUT = ReadUTFromSave(targetPath);

            var writer = new ScenarioWriter().WithV3Format();
            RewindB9Fixture.PopulateWriter(writer, baseUT);

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    Assert.Contains("vesselName = B9 Stack", content);
                    Assert.Contains("vesselName = B9 Upper B", content);
                    Assert.Contains("vesselName = B9 Booster A", content);
                    Assert.Contains("REWIND_POINTS", content);
                    Assert.Contains("rewindPointId = " + RewindB9Fixture.RewindPointId, content);

                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }

            // The RP quicksave sidecar must exist on disk or CanInvoke declines.
            string rpSidecar = Path.Combine(
                saveDir, "Parsek", "RewindPoints", RewindB9Fixture.RewindPointId + ".sfs");
            Assert.True(File.Exists(rpSidecar),
                $"B9 RP quicksave sidecar missing: {rpSidecar}");
        }

        /// <summary>
        /// Injects the CREW-LOSS rewindable-tree fixture (CL stage B) into the target
        /// save: a committed tree whose re-fly target slot is a CREWED pod destroyed
        /// with its kerbal aboard, plus the split RewindPoint. Harness-callable via
        /// <c>dotnet test --filter InjectRewindCrewLoss</c> (the
        /// <c>rewind-crew-loss</c> injection preset).
        ///
        /// <para>
        /// Sibling of <see cref="InjectRewindB9"/> and deliberately identical to it
        /// except for the fixture populated and the slot-name prefix; see
        /// <see cref="RewindCrewLossFixture"/> for why the pod carries a ghost-visual
        /// snapshot and no vessel snapshot. Same env contract
        /// (PARSEK_INJECT_SAVE_NAME / _TARGET_SAVE / _CLEAN_START).
        /// </para>
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("rewind-crew-loss-fixture")]
        public void InjectRewindCrewLoss()
        {
            // Distinct default save name so a bare `dotnet test` full-suite run
            // no-ops here rather than purging another fixture's corpus.
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "rewind-crew-loss-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            // Same guarded purge as InjectAllRecordings: refuse when KSP.log is
            // locked by a live session so the inject never races the game.
            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            double baseUT = ReadUTFromSave(targetPath);

            var writer = new ScenarioWriter().WithV3Format();
            // Distinct sidecar slot names so a CL log is never mistaken for a B9 one.
            writer.RewindSlotVesselNamePrefix = "CL Slot ";
            RewindCrewLossFixture.PopulateWriter(writer, baseUT);

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    Assert.Contains("vesselName = CL Stack", content);
                    Assert.Contains("vesselName = CL Probe B", content);
                    Assert.Contains("vesselName = CL Pod A", content);
                    Assert.Contains("REWIND_POINTS", content);
                    Assert.Contains("rewindPointId = " + RewindCrewLossFixture.RewindPointId, content);

                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }

            // The RP quicksave sidecar must exist on disk or CanInvoke declines.
            string rpSidecar = Path.Combine(
                saveDir, "Parsek", "RewindPoints", RewindCrewLossFixture.RewindPointId + ".sfs");
            Assert.True(File.Exists(rpSidecar),
                $"Crew-loss RP quicksave sidecar missing: {rpSidecar}");
        }

        /// <summary>
        /// Injects the WORLD-PRESERVATION rewindable-tree fixture into the target
        /// save: the same rewindable shape as <see cref="InjectRewindB9"/> PLUS an
        /// unrelated fleet inside the RP quicksave (a Station, the host save's own
        /// asteroids/comets re-admitted verbatim, a Flag, and a Probe + Debris pair
        /// both name-colliding with the re-flown craft). Harness-callable via
        /// <c>dotnet test --filter InjectReFlyWorldPreservation</c> (the
        /// <c>refly-world-preservation</c> injection preset consumed by
        /// <c>S4.2-refly-world-preservation</c>).
        ///
        /// <para>
        /// Sibling of the two injectors above and deliberately identical to them
        /// except for the fixture populated; the slot-name prefix and the
        /// unrelated-world author are both set by
        /// <see cref="ReFlyWorldPreservationFixture.PopulateWriter"/> rather than
        /// here, because the fleet and the prefix belong to the fixture's contract.
        /// Same env contract (PARSEK_INJECT_SAVE_NAME / _TARGET_SAVE / _CLEAN_START).
        /// </para>
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("refly-world-preservation-fixture")]
        public void InjectReFlyWorldPreservation()
        {
            // Distinct default save name so a bare `dotnet test` full-suite run
            // no-ops here rather than purging another fixture's corpus.
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "refly-world-preservation-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            // Same guarded purge as the sibling injectors: refuse when KSP.log is
            // locked by a live session so the inject never races the game.
            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            double baseUT = ReadUTFromSave(targetPath);

            var writer = new ScenarioWriter().WithV3Format();
            ReFlyWorldPreservationFixture.PopulateWriter(writer, baseUT);

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    Assert.Contains("vesselName = WP Stack", content);
                    Assert.Contains("vesselName = WP Upper B", content);
                    Assert.Contains(
                        "vesselName = " + ReFlyWorldPreservationFixture.BoosterVesselName,
                        content);
                    Assert.Contains("REWIND_POINTS", content);
                    Assert.Contains(
                        "rewindPointId = " + ReFlyWorldPreservationFixture.RewindPointId, content);

                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }

            // The RP quicksave sidecar must exist on disk or CanInvoke declines, and
            // it is ALSO the ground truth the in-game ReFlyWorldPreservation cells
            // read back, so its absence would turn that whole category into skips.
            string rpSidecar = Path.Combine(
                saveDir, "Parsek", "RewindPoints",
                ReFlyWorldPreservationFixture.RewindPointId + ".sfs");
            Assert.True(File.Exists(rpSidecar),
                $"World-preservation RP quicksave sidecar missing: {rpSidecar}");
        }

        /// <summary>
        /// Injects the LOOPED-INTERPLANETARY corpus into the target save: ONE
        /// looped recording whose OrbitSegment chain is the REAL flown
        /// duna-direct Kerbin -> Sun -> Duna geometry, byte-pinned (see
        /// <see cref="LoopedInterplanetaryFixture"/> for the provenance and
        /// the deliberate no-rebase contract). Harness-callable via
        /// <c>dotnet test --filter InjectLoopedInterplanetary</c> (the
        /// <c>looped-interplanetary</c> injection preset consumed by the
        /// S1.8 SoiCrossingPlayback lane).
        ///
        /// <para>
        /// Same env contract and guarded purge as the sibling injectors
        /// (PARSEK_INJECT_SAVE_NAME / _TARGET_SAVE / _CLEAN_START); distinct
        /// default save name so a bare full-suite run no-ops here. Unlike the
        /// rewind presets there is NO RP sidecar: the fixture is a committed
        /// tree only, and the harness postcondition for this preset checks
        /// the recording sidecars alone.
        /// </para>
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("looped-interplanetary-fixture")]
        public void InjectLoopedInterplanetary()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "looped-interplanetary-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            var writer = new ScenarioWriter().WithV3Format();
            LoopedInterplanetaryFixture.PopulateWriter(writer);

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    Assert.Contains(
                        "vesselName = " + LoopedInterplanetaryFixture.VesselName,
                        content);
                    Assert.Contains(LoopedInterplanetaryFixture.RecordingId, content);

                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }
        }

        /// <summary>
        /// Injects the RELATIVE-LOOP corpus (the <c>relative-loop</c> preset behind
        /// <c>RL-1-relative-loop-live-anchor</c>, the D3 <c>relative-loop</c> claim): ONE looped
        /// recording whose RELATIVE sections are anchored to a LIVE vessel through
        /// <see cref="Recording.LoopAnchorVesselId"/>. See <see cref="RelativeLoopAnchorFixture"/>
        /// for why the anchor is <c>pad-runway-pair</c>'s non-active runway rover.
        ///
        /// <para>
        /// Same env contract and guarded purge as the sibling injectors
        /// (PARSEK_INJECT_SAVE_NAME / _TARGET_SAVE / _CLEAN_START), with its own default save
        /// name so a bare full-suite run no-ops here. The recording is timed off the target
        /// save's own UT (it ends <see cref="RelativeLoopAnchorFixture.EndBeforeSaveSeconds"/>
        /// before it), and the fact refuses a target that does not carry the anchor vessel: the
        /// anchor pid is baked into the fixture, so on any other save the lane would boot a
        /// ghost whose anchor never loads. No RP sidecar (run.py RP_SIDECAR_BY_PRESET maps the
        /// preset to None).
        /// </para>
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("relative-loop-fixture")]
        public void InjectRelativeLoopAnchor()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "relative-loop-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            string anchorToken = "persistentId = "
                + RelativeLoopAnchorFixture.AnchorPid.ToString(CultureInfo.InvariantCulture);
            Assert.True(File.ReadAllText(targetPath).Contains(anchorToken),
                "relative-loop preset needs a host save carrying the anchor vessel '"
                + RelativeLoopAnchorFixture.AnchorVesselName + "' (" + anchorToken
                + "), i.e. pad-runway-pair: " + targetPath);

            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            double saveUT = ReadUTFromSave(targetPath);
            var writer = new ScenarioWriter().WithV3Format();
            RelativeLoopAnchorFixture.PopulateWriter(writer, saveUT);

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    Assert.Contains("vesselName = " + RelativeLoopAnchorFixture.VesselName, content);
                    Assert.Contains(RelativeLoopAnchorFixture.RecordingId, content);
                    Assert.Contains(
                        "loopAnchorPid = "
                        + RelativeLoopAnchorFixture.AnchorPid.ToString(CultureInfo.InvariantCulture),
                        content);

                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }
        }

        /// <summary>
        /// Injects ONLY the part-showcase corpus (the <c>part-showcase</c> preset behind
        /// <c>S1.9-part-showcase-render</c>): every auto-generated
        /// "Part Showcase - &lt;part&gt;" row and nothing else - no flight recordings, no
        /// chains, no trees, no game actions, no RewindPoint sidecar.
        ///
        /// <para>
        /// WHY A DEDICATED PRESET RATHER THAN REUSING <c>all-synthetic</c>. The showcase
        /// lane's whole statement is a per-recording CENSUS ("every showcase row renders a
        /// ghost mesh"), and on the all-synthetic corpus that census is diluted by 30-odd
        /// non-showcase rows whose ghosts live on other bodies, in orbit, or in windows the
        /// pad scene never opens - so a missing showcase mesh and a legitimately-absent
        /// Mun-transfer mesh would be indistinguishable in one number. Injecting the
        /// showcase set alone makes EVERY MeshSpawned line a showcase line and the
        /// ghostLifecycle `spawned` facet exactly comparable with the corpus size.
        /// </para>
        ///
        /// <para>
        /// Same env contract and guarded purge as every sibling injector
        /// (PARSEK_INJECT_SAVE_NAME / _TARGET_SAVE / _CLEAN_START), with its own default
        /// save name so a bare full-suite run no-ops here. Like
        /// <see cref="InjectLoopedInterplanetary"/> there is NO RP sidecar, so the harness
        /// postcondition for this preset checks the recording sidecars alone
        /// (run.py RP_SIDECAR_BY_PRESET maps it to None).
        /// </para>
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("part-showcase-fixture")]
        public void InjectPartShowcase()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "part-showcase-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            double baseUT = ReadUTFromSave(targetPath);

            var writer = new ScenarioWriter().WithV3Format();
            AddPartShowcaseRecordings(writer, baseUT, kspRoot, nameof(InjectPartShowcase));

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    // One probe per showcase FAMILY, so a category silently dropped out of
                    // AddPartShowcaseRecordings fails the injector instead of quietly
                    // shrinking the lane's census pin. These are the same 26 names the
                    // S1.9 spec's required MeshSpawned tokens pin, character for character
                    // - a renamed row therefore reds in `dotnet test` rather than costing a
                    // whole KSP boot to discover.
                    Assert.Contains("vesselName = Part Showcase - Lights v1", content);
                    Assert.Contains("vesselName = Part Showcase - Solar Tracking", content);
                    Assert.Contains("vesselName = Part Showcase - Gear Bay", content);
                    Assert.Contains("vesselName = Part Showcase - Service Bay", content);
                    Assert.Contains("vesselName = Part Showcase - LV-T30", content);
                    Assert.Contains("vesselName = Part Showcase - Ladder Bay", content);
                    Assert.Contains("vesselName = Part Showcase - RCS RV-105", content);
                    Assert.Contains("vesselName = Part Showcase - Fairing Size 1", content);
                    Assert.Contains("vesselName = Part Showcase - Radiator Large", content);
                    Assert.Contains("vesselName = Part Showcase - Drill-O-Matic", content);
                    Assert.Contains("vesselName = Part Showcase - Deployed Central Station", content);
                    Assert.Contains("vesselName = Part Showcase - ISRU", content);
                    Assert.Contains("vesselName = Part Showcase - Parachute Mk16", content);
                    Assert.Contains("vesselName = Part Showcase - Docking Port Shielded", content);
                    Assert.Contains("vesselName = Part Showcase - Heat Shield 1", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Hinge G-11", content);
                    Assert.Contains("vesselName = Part Showcase - Airbrake", content);
                    Assert.Contains("vesselName = Part Showcase - Robot Arm Scanner S1", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Airliner", content);
                    Assert.Contains("vesselName = Part Showcase - Wheel Dynamics Rover M1", content);
                    Assert.Contains("vesselName = Part Showcase - AnimateHeat Nacelle Body", content);
                    Assert.Contains("vesselName = Part Showcase - ColorChanger Cupola", content);
                    Assert.Contains("vesselName = Part Showcase - Parachute Repack Mk16", content);
                    Assert.Contains("vesselName = Part Showcase - Inventory Placement", content);
                    Assert.Contains("vesselName = Part Showcase - Flag Plant", content);
                    // The one showcase-band row whose vesselName is NOT prefixed
                    // "Part Showcase - " (the 2026-08-09 recorded-signal rover fixture).
                    Assert.Contains("vesselName = Surface Rover Drive", content);
                    // The NEGATIVE half of "showcase rows only": a row that belongs to the
                    // all-synthetic corpus and NOT to the showcase set must be absent, or
                    // the preset has quietly become a second all-synthetic.
                    Assert.DoesNotContain("vesselName = Pad Walk", content);
                    Assert.DoesNotContain("vesselName = Orbit-1", content);

                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }
        }

        /// <summary>
        /// Adds EVERY part-showcase row to <paramref name="writer"/> - the auto-generated
        /// "Part Showcase - &lt;part&gt;" corpus that stands in rows 200-260 m in front of the
        /// KSC pad, plus the two 2026-08-09 recorded-signal fixtures that share the same
        /// row band (chute repack, surface rover).
        ///
        /// <para>
        /// SHARED BY TWO INJECTORS ON PURPOSE. <see cref="InjectAllRecordings"/> (the
        /// <c>all-synthetic</c> preset) and <see cref="InjectPartShowcase"/> (the
        /// <c>part-showcase</c> preset) both call it, so the showcase corpus has ONE
        /// definition and the two presets cannot drift apart. Adding or removing a row here
        /// moves BOTH presets' `[expectations.recordings] count` pins - the all-synthetic
        /// consumers (S1.4 and friends, currently 274) and the part-showcase lane
        /// (S1.9-part-showcase-render) - so re-derive both in the same commit.
        /// </para>
        ///
        /// <para>
        /// The ReStock+ tail stays install-conditional exactly as it was: snapshots naming
        /// parts that are not installed would build broken showcase ghosts. On the harness
        /// <c>stock-minimal</c> profile the gate is closed, so both presets count the STOCK
        /// rows only. <paramref name="logContext"/> is the calling fact's name, so the two
        /// ReStock+ decision lines keep naming which injector made the call.
        /// </para>
        /// </summary>
        internal static void AddPartShowcaseRecordings(
            ScenarioWriter writer, double baseUT, string kspRoot, string logContext)
        {
            var lightShowcases = LightShowcaseRecordings(baseUT);
            for (int i = 0; i < lightShowcases.Length; i++)
                writer.AddRecordingAsTree(lightShowcases[i]);

            var deployableShowcases = DeployableShowcaseRecordings(baseUT);
            for (int i = 0; i < deployableShowcases.Length; i++)
                writer.AddRecordingAsTree(deployableShowcases[i]);

            var gearShowcases = GearShowcaseRecordings(baseUT);
            for (int i = 0; i < gearShowcases.Length; i++)
                writer.AddRecordingAsTree(gearShowcases[i]);

            var cargoBayShowcases = CargoBayShowcaseRecordings(baseUT);
            for (int i = 0; i < cargoBayShowcases.Length; i++)
                writer.AddRecordingAsTree(cargoBayShowcases[i]);

            var engineShowcases = EngineShowcaseRecordings(baseUT);
            for (int i = 0; i < engineShowcases.Length; i++)
                writer.AddRecordingAsTree(engineShowcases[i]);

            var ladderShowcases = LadderShowcaseRecordings(baseUT);
            for (int i = 0; i < ladderShowcases.Length; i++)
                writer.AddRecordingAsTree(ladderShowcases[i]);

            var rcsShowcases = RcsShowcaseRecordings(baseUT);
            for (int i = 0; i < rcsShowcases.Length; i++)
                writer.AddRecordingAsTree(rcsShowcases[i]);

            var fairingShowcases = FairingShowcaseRecordings(baseUT);
            for (int i = 0; i < fairingShowcases.Length; i++)
                writer.AddRecordingAsTree(fairingShowcases[i]);

            var radiatorShowcases = RadiatorShowcaseRecordings(baseUT);
            for (int i = 0; i < radiatorShowcases.Length; i++)
                writer.AddRecordingAsTree(radiatorShowcases[i]);

            var drillShowcases = DrillShowcaseRecordings(baseUT);
            for (int i = 0; i < drillShowcases.Length; i++)
                writer.AddRecordingAsTree(drillShowcases[i]);

            var deployedScienceShowcases = DeployedScienceShowcaseRecordings(baseUT);
            for (int i = 0; i < deployedScienceShowcases.Length; i++)
                writer.AddRecordingAsTree(deployedScienceShowcases[i]);
            var animationGroupShowcases = AnimationGroupShowcaseRecordings(baseUT);
            for (int i = 0; i < animationGroupShowcases.Length; i++)
                writer.AddRecordingAsTree(animationGroupShowcases[i]);
            var parachuteShowcases = ParachuteShowcaseRecordings(baseUT);
            for (int i = 0; i < parachuteShowcases.Length; i++)
                writer.AddRecordingAsTree(parachuteShowcases[i]);
            // Recorded-signal fixtures (2026-08-09 part-action audit). EACH ADDS EXACTLY ONE ROW,
            // which is why every harness `[expectations.recordings] count` pin over the
            // all-synthetic corpus moved 272 -> 274 in the same commit: run.py's count_recordings
            // counts `.prec` files, ScenarioWriter.WriteSidecarFiles writes one per v3 builder, and
            // AddRecordingAsTree adds one builder. Adding a row here without re-deriving those pins
            // reds every corpus-backed spec on the next nightly.
            writer.AddRecordingAsTree(ChuteRepackShowcaseRecording(baseUT));
            writer.AddRecordingAsTree(SurfaceRoverDriveRecording(baseUT));
            var specialDeployAnimationShowcases = SpecialDeployAnimationShowcaseRecordings(baseUT);
            for (int i = 0; i < specialDeployAnimationShowcases.Length; i++)
                writer.AddRecordingAsTree(specialDeployAnimationShowcases[i]);
            var jettisonShowcases = JettisonShowcaseRecordings(baseUT);
            for (int i = 0; i < jettisonShowcases.Length; i++)
                writer.AddRecordingAsTree(jettisonShowcases[i]);
            var roboticsShowcases = RoboticsShowcaseRecordings(baseUT);
            for (int i = 0; i < roboticsShowcases.Length; i++)
                writer.AddRecordingAsTree(roboticsShowcases[i]);
            var aeroSurfaceShowcases = AeroSurfaceShowcaseRecordings(baseUT);
            for (int i = 0; i < aeroSurfaceShowcases.Length; i++)
                writer.AddRecordingAsTree(aeroSurfaceShowcases[i]);
            var robotArmScannerShowcases = RobotArmScannerShowcaseRecordings(baseUT);
            for (int i = 0; i < robotArmScannerShowcases.Length; i++)
                writer.AddRecordingAsTree(robotArmScannerShowcases[i]);
            var controlSurfaceShowcases = ControlSurfaceShowcaseRecordings(baseUT);
            for (int i = 0; i < controlSurfaceShowcases.Length; i++)
                writer.AddRecordingAsTree(controlSurfaceShowcases[i]);
            var wheelDynamicsShowcases = WheelDynamicsShowcaseRecordings(baseUT);
            for (int i = 0; i < wheelDynamicsShowcases.Length; i++)
                writer.AddRecordingAsTree(wheelDynamicsShowcases[i]);
            var animateHeatShowcases = AnimateHeatShowcaseRecordings(baseUT);
            for (int i = 0; i < animateHeatShowcases.Length; i++)
                writer.AddRecordingAsTree(animateHeatShowcases[i]);
            var colorChangerShowcases = ColorChangerShowcaseRecordings(baseUT);
            for (int i = 0; i < colorChangerShowcases.Length; i++)
                writer.AddRecordingAsTree(colorChangerShowcases[i]);
            writer.AddRecordingAsTree(InventoryPlacementShowcaseRecording(baseUT));
            writer.AddRecordingAsTree(FlagPlantShowcaseRecording(baseUT));

            // ReStock+ showcases are install-conditional: snapshots referencing parts
            // that are not installed would produce broken showcase ghosts.
            if (IsRestockPlusInstalled(kspRoot))
            {
                var restockPlusShowcases = RestockPlusShowcaseRecordings(baseUT);
                for (int i = 0; i < restockPlusShowcases.Length; i++)
                    writer.AddRecordingAsTree(restockPlusShowcases[i]);
                ParsekLog.Info("ReStockCompat",
                    $"{logContext}: ReStock+ detected; injected {restockPlusShowcases.Length} RS+ showcase rows");
            }
            else
            {
                ParsekLog.Info("ReStockCompat",
                    $"{logContext}: ReStock+ not installed; RS+ showcase rows skipped");
            }
        }

        /// <summary>
        /// The <c>single-point-hold</c> fixture's host: <c>harness/fixtures/saves/eva2-lko-crewed</c>,
        /// whose <c>Kerbal X Probe</c> (persistentId 2614652043) coasts about 16 m from the
        /// focused <c>Kerbal X</c> in LKO. These are that probe's saved <c>lat</c> / <c>lon</c> /
        /// <c>alt</c> and <c>ORBIT</c> node, verbatim, at the save's own UT
        /// (<see cref="SinglePointHoldSaveUT"/>, which is also the orbit's EPH).
        /// </summary>
        internal const double SinglePointHoldSaveUT = 421.193416442782;
        internal const double SinglePointHoldProbeLat = -0.080617814295024959;
        internal const double SinglePointHoldProbeLon = -28.896605991822462;
        internal const double SinglePointHoldProbeAlt = 101774.99340352404;
        internal const double SinglePointHoldProbeSma = 699708.45530144661;
        internal const double SinglePointHoldProbeEcc = 0.0095837474865322;
        internal const double SinglePointHoldProbeInc = 0.083914572868543175;
        internal const double SinglePointHoldProbeLpe = 177.66401089976026;
        internal const double SinglePointHoldProbeLan = 142.01712445106614;
        internal const double SinglePointHoldProbeMna = 1.8747254586706035;
        internal const string SinglePointHoldVesselName = "Single Point Holder";
        internal const string SinglePointHoldRecordingId = "single-point-hold-rec";

        /// <summary>Seconds of orbit tail after the single point: the ghost's live window.</summary>
        internal const double SinglePointHoldWindowSeconds = 20.0;

        /// <summary>
        /// Mean-anomaly lead (radians) of the recorded orbit over the probe's: about 70 m
        /// ahead along track. Parsek's map-presence ghost ProtoVessel sits on the ghost's
        /// orbit and, parked exactly on the probe, collided with it when both unpacked
        /// (reading 2026-09-23_2103: the probe broke into 7 debris, which the overlap check
        /// filters as Debris, so the spawn read CLEAR). The lead keeps every ghost surface
        /// clear of the probe while the widened spawn box still covers it.
        /// </summary>
        internal const double SinglePointHoldMnaLead = 1.0e-4;

        /// <summary>
        /// Outrigger distance (metres, on each axis) of the <c>single-point-hold</c> preset's two
        /// extra parts (SPW-11's host): a box about 155 m half-extent.
        /// </summary>
        internal const string SinglePointHoldOutriggerMeters = "150";

        /// <summary>
        /// Outrigger distance of the <c>single-point-hold-wide</c> preset (EX-2's host): past the
        /// orbit-route phase search's 1000 m bound plus the 70 m lead and the drift.
        /// </summary>
        internal const string SinglePointHoldWideOutriggerMeters = "1300";

        /// <summary>
        /// A ONE-POINT recording whose Orbiting end sits on the loaded, non-active
        /// <c>Kerbal X Probe</c>: the shape that holds a ghost past EndUT on the non-chain
        /// path (design <c>docs/parsek-flight-recorder-design.md</c> 13.5; todo
        /// D18-GHOST-EXTENSION-SINGLE-POINT-HOST).
        ///
        /// <para>
        /// Each piece is load-bearing (re-derived from source, not from comments):
        /// ONE flat point, so <c>VesselSpawner.CheckSpawnCollisions</c> cannot walk back
        /// (walkback needs <c>Points.Count &gt; 1</c>, and an exhausted walkback ABANDONS with
        /// <c>VesselSpawned = true</c>, which the policy reads as settled and never holds) and
        /// takes the single-point retry path instead, leaving <c>VesselSpawned</c> false.
        /// An ORBIT TAIL after that point, because ghost activation starts at the first
        /// playable payload sample: a point-only one-point recording has StartUT == EndUT, is
        /// never live, and <c>HandlePlaybackCompleted</c> holds only a ghost that was live
        /// (<c>GhostWasActive</c>). Past the point the engine positions the ghost from the
        /// orbit tail (<c>TryFindOrbitTailPlaybackSegment</c>), so it stays beside the probe,
        /// inside the focused vessel's visual zone.
        /// An ORBITING terminal carrying the recorded terminal orbit, so the spawn propagates
        /// the probe's own orbit to the current UT (<c>ShouldUseRecordedTerminalOrbitSpawnState</c>)
        /// and the collision box lands on the probe whenever EndUT is crossed.
        /// The names differ, so the #112 duplicate-blocker recovery leaves the probe alone (the
        /// focused Kerbal X blocks too, GC9-SPAWN-IGNORES-ACTIVE-VESSEL).
        /// </para>
        /// <para>
        /// Since the orbit-route spawn clearance (owner ruling 2026-11-21, todo
        /// SPAWN-ORBITAL-WALKBACK-NOT-WHERE-IT-SPAWNS) a blocked orbit spawn moves along its own
        /// orbit by up to <see cref="OrbitSpawnClearance.PhaseShiftMaxMeters"/> before it is
        /// held. With this preset's 155 m box it clears and spawns (the <c>single-point-hold</c>
        /// host of SPW-11, whose pins read a spawn). EX-2's hold is the
        /// <see cref="SinglePointOrbitalHoldWide"/> twin (<c>single-point-hold-wide</c>), reached
        /// through the orbit route's no-clear-spot branch (<c>VesselSpawner.BlockOrbitRouteSpawn</c>,
        /// VesselSpawned false like the single-point branch): its outrigger box is wider than every
        /// phase candidate, so the probe stays inside it at every shift. A non-orbit spawn in LKO cannot host the
        /// single-point branch itself (its body-fixed spawn point and the 2.2 km/s probe part in
        /// a fraction of a second), so that branch is read by the in-game
        /// <c>OrbitSpawnClearance</c> cell <c>SinglePointSpawnWithNoTerminalOrbit_KeepsTheSinglePointRetry</c>.
        /// </para>
        /// </summary>
        internal static RecordingBuilder SinglePointOrbitalHold(double baseUT)
        {
            return SinglePointOrbitalHoldWithOutriggers(baseUT, SinglePointHoldOutriggerMeters);
        }

        /// <summary>
        /// <see cref="SinglePointOrbitalHold"/> with the outriggers at
        /// <see cref="SinglePointHoldWideOutriggerMeters"/> (about 1306 m half-extent), so no orbit
        /// phase candidate clears the probe and the end spawn is held: the
        /// <c>single-point-hold-wide</c> preset behind <c>EX-2-single-point-held-ghost</c>.
        /// </summary>
        internal static RecordingBuilder SinglePointOrbitalHoldWide(double baseUT)
        {
            return SinglePointOrbitalHoldWithOutriggers(baseUT, SinglePointHoldWideOutriggerMeters);
        }

        private static RecordingBuilder SinglePointOrbitalHoldWithOutriggers(double baseUT, string outriggerMeters)
        {
            double t = baseUT;
            var b = new RecordingBuilder(SinglePointHoldVesselName)
                .WithRecordingId(SinglePointHoldRecordingId);
            b.AddPoint(t, SinglePointHoldProbeLat, SinglePointHoldProbeLon, SinglePointHoldProbeAlt);
            double mna = SinglePointHoldProbeMna + SinglePointHoldMnaLead;
            b.AddOrbitSegment(t, t + SinglePointHoldWindowSeconds,
                inc: SinglePointHoldProbeInc, ecc: SinglePointHoldProbeEcc,
                sma: SinglePointHoldProbeSma, lan: SinglePointHoldProbeLan,
                argPe: SinglePointHoldProbeLpe, mna: mna,
                epoch: SinglePointHoldSaveUT);
            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit("Kerbin", SinglePointHoldProbeSma, SinglePointHoldProbeEcc,
                SinglePointHoldProbeInc, SinglePointHoldProbeLan, SinglePointHoldProbeLpe,
                mna, SinglePointHoldSaveUT);
            // Two outrigger parts widen the spawn collision box (padding included) to about
            // 155 m half-extent, covering the probe 70 m behind the propagated terminal orbit
            // and the drift between that orbit and the probe's physics orbit (0.6 m/s on
            // reading 2026-09-23_2054, where a one-part box grazed the probe at 13.4 m and
            // cleared on the 1 s retry); or, wide, to about 1306 m, covering every candidate
            // of the orbit-route phase search too (up to 1000 m along the orbit).
            b.WithVesselSnapshot(
                VesselSnapshotBuilder.ProbeShip(SinglePointHoldVesselName, pid: 71000001)
                    .AddPart("probeCoreSphere", position: "-" + outriggerMeters + ",-" +
                        outriggerMeters + ",-" + outriggerMeters)
                    .AddPart("probeCoreSphere", position: outriggerMeters + "," +
                        outriggerMeters + "," + outriggerMeters)
                    .AsOrbiting(SinglePointHoldProbeSma, SinglePointHoldProbeEcc,
                        SinglePointHoldProbeInc, lan: SinglePointHoldProbeLan,
                        argPe: SinglePointHoldProbeLpe, mna: mna,
                        epoch: SinglePointHoldSaveUT));
            return b;
        }

        [Fact]
        public void SinglePointOrbitalHold_MaterializesTheHoldShape()
        {
            // The tree record carries the metadata (terminal orbit, snapshot); the
            // trajectory travels in the sidecar, so load it the production way.
            RecordingBuilder builder = SinglePointOrbitalHold(SinglePointHoldSaveUT);
            RecordingTree tree = ScenarioWriter.MaterializeTree(new[] { builder });
            Recording rec = tree.Recordings[SinglePointHoldRecordingId];
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(builder.BuildTrajectoryNode(), rec);

            Assert.Single(rec.Points);
            Assert.Single(rec.OrbitSegments);
            Assert.Equal(SinglePointHoldSaveUT, rec.Points[0].ut);
            Assert.Equal(SinglePointHoldSaveUT + SinglePointHoldWindowSeconds, rec.EndUT);
            // A live window: activation is the point, EndUT the orbit tail's end, and the
            // engine positions the ghost from that tail up to EndUT.
            Assert.True(rec.TryGetGhostActivationStartUT(out double activationUT));
            Assert.Equal(SinglePointHoldSaveUT, activationUT);
            Assert.True(GhostPlaybackEngine.TryFindOrbitTailPlaybackSegment(
                rec, SinglePointHoldSaveUT + SinglePointHoldWindowSeconds, out _, out _));
            // The terminal orbit and state must survive the production tree-record codec,
            // which is what the injected save carries.
            var recNode = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(recNode, rec);
            var reloaded = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(recNode, reloaded);
            Assert.Equal(TerminalState.Orbiting, reloaded.TerminalStateValue);
            Assert.Equal("Kerbin", reloaded.TerminalOrbitBody);
            Assert.Equal(SinglePointHoldProbeSma, reloaded.TerminalOrbitSemiMajorAxis);
            Assert.Equal(SinglePointHoldSaveUT, reloaded.TerminalOrbitEpoch);
            Assert.Equal(TerminalState.Orbiting, rec.TerminalStateValue);
            Assert.True(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec));
            Assert.NotNull(rec.VesselSnapshot);
            // SPW-11's host keeps the 155 m box it was live-proven with: it covers the probe at
            // the propagated point, and the orbit phase search can step past it.
            Bounds holdBounds = SpawnCollisionDetector.ComputeVesselBounds(rec.VesselSnapshot);
            foreach (float extent in new[] { holdBounds.extents.x, holdBounds.extents.y, holdBounds.extents.z })
            {
                Assert.True(extent >= 150f, "the box must cover the probe 70 m behind, extent=" + extent);
                Assert.True(extent < OrbitSpawnClearance.PhaseShiftMaxMeters,
                    "the narrow box stays inside the orbit phase search, extent=" + extent);
            }
            Assert.Equal(SinglePointHoldProbeMna + SinglePointHoldMnaLead,
                reloaded.TerminalOrbitMeanAnomalyAtEpoch);
        }

        [Fact]
        public void SinglePointOrbitalHoldWide_IsTheSameShapeWithABoxPastThePhaseSearch()
        {
            RecordingBuilder narrowBuilder = SinglePointOrbitalHold(SinglePointHoldSaveUT);
            RecordingBuilder wideBuilder = SinglePointOrbitalHoldWide(SinglePointHoldSaveUT);
            Recording narrow = ScenarioWriter.MaterializeTree(new[] { narrowBuilder })
                .Recordings[SinglePointHoldRecordingId];
            Recording wide = ScenarioWriter.MaterializeTree(new[] { wideBuilder })
                .Recordings[SinglePointHoldRecordingId];
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(wideBuilder.BuildTrajectoryNode(), wide);

            Assert.Equal(SinglePointHoldVesselName, wide.VesselName);
            Assert.Single(wide.Points);
            Assert.Single(wide.OrbitSegments);
            Assert.Equal(TerminalState.Orbiting, wide.TerminalStateValue);
            Assert.True(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(wide));
            Assert.Equal(narrow.TerminalOrbitSemiMajorAxis, wide.TerminalOrbitSemiMajorAxis);
            Assert.Equal(narrow.TerminalOrbitMeanAnomalyAtEpoch, wide.TerminalOrbitMeanAnomalyAtEpoch);
            // EX-2's hold: every phase candidate (up to 1000 m along the orbit) still covers the
            // probe 70 m behind, so the orbit-route clearance finds no clear spot.
            Bounds wideBounds = SpawnCollisionDetector.ComputeVesselBounds(wide.VesselSnapshot);
            foreach (float extent in new[] { wideBounds.extents.x, wideBounds.extents.y, wideBounds.extents.z })
                Assert.True(extent > OrbitSpawnClearance.PhaseShiftMaxMeters + 200.0,
                    "the wide box must outreach the orbit phase search, extent=" + extent);
        }

        [Fact]
        public void SinglePointOrbitalHold_SidecarRoundTripKeepsOnePoint()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            string dir = Path.Combine(Path.GetTempPath(), "parsek-sp-hold-" + Guid.NewGuid().ToString("N"));
            try
            {
                var writer = new ScenarioWriter().WithV3Format();
                writer.AddRecordingAsTree(SinglePointOrbitalHold(SinglePointHoldSaveUT));
                try
                {
                    writer.WriteSidecarFiles(dir);
                }
                catch (InvalidOperationException ex)
                {
                    throw new InvalidOperationException(
                        ex.Message + "\n" + string.Join("\n", logLines), ex);
                }

                string recDir = Path.Combine(dir, "Parsek", "Recordings");
                var loaded = new Recording { RecordingId = SinglePointHoldRecordingId };
                Assert.True(RecordingSidecarStore.LoadRecordingFilesFromPathsForTesting(
                    loaded,
                    Path.Combine(recDir, SinglePointHoldRecordingId + ".prec"),
                    Path.Combine(recDir, SinglePointHoldRecordingId + "_vessel.craft"),
                    Path.Combine(recDir, SinglePointHoldRecordingId + "_ghost.craft")));
                Assert.Single(loaded.Points);
                Assert.Single(loaded.OrbitSegments);
                Assert.Equal(SinglePointHoldSaveUT + SinglePointHoldWindowSeconds, loaded.EndUT);
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
        }

        /// <summary>
        /// Injects ONLY <see cref="SinglePointOrbitalHold"/> (the <c>single-point-hold</c>
        /// preset behind <c>SPW-11-rsc-warp-orbital-held-target</c>; EX-2 takes the
        /// <c>single-point-hold-wide</c> twin since 2026-11-21): one committed
        /// single-recording tree, no RewindPoint sidecar. Same env contract and guarded
        /// purge as every sibling injector. The recording is authored against
        /// <c>eva2-lko-crewed</c>'s probe, so a target save at any other UT is refused
        /// rather than injected with a point the probe is not at.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("single-point-hold-fixture")]
        public void InjectSinglePointHold()
        {
            InjectSinglePointHoldPreset("single-point-hold-fixture", "single-point-hold", SinglePointOrbitalHold);
        }

        /// <summary>
        /// Injects ONLY <see cref="SinglePointOrbitalHoldWide"/> (the <c>single-point-hold-wide</c>
        /// preset behind <c>EX-2-single-point-held-ghost</c>): the <c>single-point-hold</c> shape
        /// with a spawn box past the orbit phase search, same contract and host check.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("single-point-hold-wide-fixture")]
        public void InjectSinglePointHoldWide()
        {
            InjectSinglePointHoldPreset("single-point-hold-wide-fixture", "single-point-hold-wide", SinglePointOrbitalHoldWide);
        }

        private void InjectSinglePointHoldPreset(
            string defaultSaveName, string presetName, Func<double, RecordingBuilder> build)
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? defaultSaveName;
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            double baseUT = ReadUTFromSave(targetPath);
            Assert.True(Math.Abs(baseUT - SinglePointHoldSaveUT) < 1e-3,
                presetName + " is authored against eva2-lko-crewed (UT="
                + SinglePointHoldSaveUT.ToString("R", CultureInfo.InvariantCulture)
                + "); target save UT is "
                + baseUT.ToString("R", CultureInfo.InvariantCulture));

            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            var writer = new ScenarioWriter().WithV3Format();
            writer.AddRecordingAsTree(build(baseUT));

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    Assert.Contains("vesselName = " + SinglePointHoldVesselName, content);
                    Assert.Contains(SinglePointHoldRecordingId, content);

                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }
        }

        /// <summary>
        /// Injects ONLY <see cref="OverlapCapFixture"/> (the <c>overlap-cap</c> preset behind
        /// <c>OC-1-overlap-cap-per-recording</c>): one committed single-recording tree whose
        /// recording loops on its OWN toggle with a period below span/20, no RewindPoint
        /// sidecar. Same env contract and guarded purge as every sibling injector. The
        /// recording is timed off <c>pad-runway-pair</c>'s clock and sits beside its pad, so a
        /// target save at any other UT is refused rather than injected with a loop that
        /// starts somewhere the lane never looks.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("overlap-cap-fixture")]
        public void InjectOverlapCap()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "overlap-cap-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            double saveUT = ReadUTFromSave(targetPath);
            Assert.True(Math.Abs(saveUT - OverlapCapFixture.HostSaveUT) < 1e-3,
                "overlap-cap is authored against pad-runway-pair (UT="
                + OverlapCapFixture.HostSaveUT.ToString("R", CultureInfo.InvariantCulture)
                + "); target save UT is "
                + saveUT.ToString("R", CultureInfo.InvariantCulture));

            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            var writer = new ScenarioWriter().WithV3Format();
            OverlapCapFixture.PopulateWriter(writer, saveUT);

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    Assert.Contains("vesselName = " + OverlapCapFixture.VesselName, content);
                    Assert.Contains(OverlapCapFixture.RecordingId, content);
                    Assert.Contains("loopPlayback = True", content);

                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }
        }

        /// <summary>
        /// Injects ONLY <see cref="StandaloneLoopMapFixture"/> (the <c>standalone-loop-map</c>
        /// preset behind <c>SLM-1-standalone-loop-map-position</c>): one committed
        /// single-recording tree whose orbital recording loops on its OWN toggle with a period
        /// longer than its duration, no RewindPoint sidecar. Same env contract and guarded
        /// purge as every sibling injector. The recording is timed off <c>pad-runway-pair</c>'s
        /// clock, so a target save at any other UT is refused rather than injected with a loop
        /// whose cycles land where the lane never looks.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("standalone-loop-map-fixture")]
        public void InjectStandaloneLoopMap()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "standalone-loop-map-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            double saveUT = ReadUTFromSave(targetPath);
            Assert.True(Math.Abs(saveUT - StandaloneLoopMapFixture.HostSaveUT) < 1e-3,
                "standalone-loop-map is authored against pad-runway-pair (UT="
                + StandaloneLoopMapFixture.HostSaveUT.ToString("R", CultureInfo.InvariantCulture)
                + "); target save UT is "
                + saveUT.ToString("R", CultureInfo.InvariantCulture));

            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            var writer = new ScenarioWriter().WithV3Format();
            StandaloneLoopMapFixture.PopulateWriter(writer, saveUT);

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    Assert.Contains("vesselName = " + StandaloneLoopMapFixture.VesselName, content);
                    Assert.Contains(StandaloneLoopMapFixture.RecordingId, content);
                    Assert.Contains("loopPlayback = True", content);

                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }
        }

        /// <summary>
        /// Injects ONLY <see cref="StandaloneLoopEndsFixture"/> (the <c>standalone-loop-ends</c>
        /// preset behind <c>SLE-1-standalone-loop-shows-every-pass</c>): two committed
        /// single-recording trees looped on their own toggles, one ending in a crash and one with a
        /// wait between runs, no RewindPoint sidecar. Same env contract and guarded purge as every
        /// sibling injector; timed off <c>pad-runway-pair</c>'s clock, so a target save at any other
        /// UT is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("standalone-loop-ends-fixture")]
        public void InjectStandaloneLoopEnds()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "standalone-loop-ends-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            double saveUT = ReadUTFromSave(targetPath);
            Assert.True(Math.Abs(saveUT - StandaloneLoopEndsFixture.HostSaveUT) < 1e-3,
                "standalone-loop-ends is authored against pad-runway-pair (UT="
                + StandaloneLoopEndsFixture.HostSaveUT.ToString("R", CultureInfo.InvariantCulture)
                + "); target save UT is "
                + saveUT.ToString("R", CultureInfo.InvariantCulture));

            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            var writer = new ScenarioWriter().WithV3Format();
            StandaloneLoopEndsFixture.PopulateWriter(writer);

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    Assert.Contains("vesselName = " + StandaloneLoopEndsFixture.CrashVesselName, content);
                    Assert.Contains("vesselName = " + StandaloneLoopEndsFixture.WaitVesselName, content);
                    Assert.Contains(StandaloneLoopEndsFixture.CrashRecordingId, content);
                    Assert.Contains(StandaloneLoopEndsFixture.WaitRecordingId, content);
                    Assert.Contains("loopPlayback = True", content);

                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }
        }

        /// <summary>
        /// Injects ONLY <see cref="LowCaptureOrbitFixture"/> (the <c>low-capture-orbit</c> preset behind
        /// <c>LCO-1-dres-low-capture-orbit-loop</c>): one committed recording of a flight to Dres at the UTs
        /// it was computed for, so a target save whose clock is past the flight's start is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("low-capture-orbit-fixture")]
        public void InjectLowCaptureOrbit()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "low-capture-orbit-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            double saveUT = ReadUTFromSave(targetPath);
            Assert.True(saveUT < LowCaptureOrbitFixture.BuildChain().LaunchUT,
                "low-capture-orbit flies after the host's clock; target save UT is "
                + saveUT.ToString("R", CultureInfo.InvariantCulture));

            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            var writer = new ScenarioWriter().WithV3Format();
            LowCaptureOrbitFixture.PopulateWriter(writer);

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    Assert.Contains("vesselName = " + LowCaptureOrbitFixture.VesselName, content);
                    Assert.Contains(LowCaptureOrbitFixture.RecordingId, content);

                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }
        }

        /// <summary>
        /// Injects the REWIND-READBACK fixture (<see cref="RewindReadbackFixture"/>, the
        /// <c>rewind-readback</c> preset behind <c>RB-1-rewind-readback-divergence</c> and
        /// <c>RB-3-refly-hold-redrawn-after-reload</c>): a crewless two-slot rewindable tree
        /// split before <c>career-science-pad</c>'s clock, plus its RewindPoint, whose
        /// quicksave re-admits the host's own Jumping Flea verbatim. Same env contract and
        /// guarded purge as the sibling rewind injectors. The Flea's identity is baked into
        /// the fixture, so a target save at another UT, or one without that Flea, is refused
        /// rather than injected with an RP that resurrects nothing.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("rewind-readback-fixture")]
        public void InjectRewindReadback()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "rewind-readback-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            double saveUT = ReadUTFromSave(targetPath);
            Assert.True(Math.Abs(saveUT - RewindReadbackFixture.HostSaveUT) < 1e-3,
                "rewind-readback is authored against career-science-pad (UT="
                + RewindReadbackFixture.HostSaveUT.ToString("R", CultureInfo.InvariantCulture)
                + "); target save UT is "
                + saveUT.ToString("R", CultureInfo.InvariantCulture));
            string fleaToken = "persistentId = "
                + RewindReadbackFixture.HostFleaPersistentId.ToString(CultureInfo.InvariantCulture);
            Assert.True(File.ReadAllText(targetPath).Contains(fleaToken),
                "rewind-readback needs career-science-pad's Jumping Flea (" + fleaToken + "): "
                + targetPath);

            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            var writer = new ScenarioWriter().WithV3Format();
            RewindReadbackFixture.PopulateWriter(writer, saveUT);

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    Assert.Contains("vesselName = RB Stack", content);
                    Assert.Contains("vesselName = RB Booster A", content);
                    Assert.Contains("REWIND_POINTS", content);
                    Assert.Contains("rewindPointId = " + RewindReadbackFixture.RewindPointId, content);

                    File.Copy(tempPath, savePath, overwrite: true);
                    Assert.True(RewindReadbackFixture.AppendParkedRelayVessel(savePath),
                        "rewind-readback could not append the parked relay: " + savePath);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }

            string rpSidecar = Path.Combine(
                saveDir, "Parsek", "RewindPoints", RewindReadbackFixture.RewindPointId + ".sfs");
            Assert.True(File.Exists(rpSidecar),
                $"Rewind-readback RP quicksave sidecar missing: {rpSidecar}");
            Assert.Contains(RewindReadbackFixture.HostFleaLaunchGuid, File.ReadAllText(rpSidecar));
        }

        // ---------------------------------------------------------------------------------
        // spawn-safety preset (SS-1-spawn-safety-corrections): two committed single-recording
        // trees on the same eva2-lko-crewed host EX-2 uses, each driving one D13 spawn-safety
        // path end to end in a flight scene. Both recordings start at the save UT, end inside
        // the lane's first rails warp (so both spawns are warp-deferred), and sit far from the
        // focused Kerbal X, the Kerbal X Probe and the KSC exclusion circles.
        // ---------------------------------------------------------------------------------

        /// <summary>Body radius and gravitational parameter of stock Kerbin.</summary>
        internal const double SpawnSafetyKerbinRadius = 600000.0;
        internal const double SpawnSafetyKerbinMu = 3.5316e12;

        /// <summary>
        /// The Landed recording's rest position: KSC grassland about 2.9 km west of the pad and
        /// 1.2 km from the runway's west threshold, so neither 50 m KSC exclusion circle (#1783
        /// retirement) contains it. The rover fixtures park on the same grass at about 66 m
        /// (<c>rover-relay-recorded</c>'s rovers read 65.95 m at lon -74.82 / -74.80);
        /// <c>VesselSpawner.ClampAltitudeForLanded</c> lifts the spawn if the PQS surface here
        /// is higher.
        /// </summary>
        internal const double SituationCorrectionLat = -0.1000;
        internal const double SituationCorrectionLon = -74.8300;
        internal const double SituationCorrectionAlt = 66.0;
        internal const string SituationCorrectionVesselName = "Situation Hopper";
        internal const string SituationCorrectionRecordingId = "situation-correction-rec";

        /// <summary>Seconds from the save UT to the Landed recording's EndUT.</summary>
        internal const double SituationCorrectionWindowSeconds = 100.0;

        /// <summary>
        /// The Orbiting recording's terminal orbit: periapsis 71 km, apoapsis 90 km over
        /// Kerbin, near equatorial. Kerbin's atmosphere top is 70 km, so the periapsis clears
        /// the <c>OrbitClearance</c> periapsis floor and commit classification calls this orbit
        /// Orbiting (a state real play produces), but it dips into the 5 km
        /// <c>TerminalOrbitSpawnSafety.DefaultSafetyMarginMeters</c> band: a spawn attempt
        /// while the vessel is under the 75 km safe altitude defers until it climbs back above
        /// it, and then spawns (operator ruling 2026-09-27: any orbit Parsek calls Orbiting
        /// will spawn). Periapsis passage is <see cref="TerminalOrbitPeriapsisLeadSeconds"/>
        /// after the save UT; the orbit is under 75 km from about UT 440 to about UT 1002.6.
        /// argPe is placed so the vessel stays on the far side of Kerbin from the focused
        /// Kerbal X for the whole lane.
        /// </summary>
        internal const double TerminalOrbitSma = 680500.0;
        internal const double TerminalOrbitEcc = 19000.0 / 1361000.0;
        internal const double TerminalOrbitInc = 0.1;
        internal const double TerminalOrbitLan = 0.0;
        internal const double TerminalOrbitArgPe = 303.32825538401545;
        internal const double TerminalOrbitMnaAtSaveUT = 5.278882181174997;
        internal const double TerminalOrbitPeriapsisLeadSeconds = 300.0;

        /// <summary>
        /// The recording's single flat point: where the orbit puts the vessel at the save
        /// UT, in Kerbin body-fixed coordinates. Derived from the Kerbal X Probe's saved
        /// position and ORBIT node on the same host (its element-frame longitude minus its
        /// body-fixed longitude is the frame offset at the save UT; lat / lon follow the
        /// orbit's argument of latitude at that UT), so it is the ghost's first pose, not a
        /// physics-exact state; the spawn never reads it (an Orbiting terminal spawns from the
        /// recorded terminal orbit propagated to the spawn UT).
        /// </summary>
        internal const double TerminalOrbitPointLat = -0.0902;
        internal const double TerminalOrbitPointLon = 147.3878;
        internal const double TerminalOrbitPointAlt = 75497.1;
        internal const string TerminalOrbitVesselName = "Low Perigee Probe";
        internal const string TerminalOrbitRecordingId = "terminal-orbit-safety-rec";

        /// <summary>Seconds from the save UT to the Orbiting recording's EndUT (alt about 72.7 km).</summary>
        internal const double TerminalOrbitWindowSeconds = 120.0;

        /// <summary>
        /// The two absolute <c>WarpToUT</c> targets SS-1 pins. The first warp crosses both
        /// EndUTs (so both spawns are warp-deferred) and stops at about periapsis, with the
        /// terminal orbit under the safe altitude; the second crosses the orbit's next safe
        /// UT (about 1002.6), where the deferred spawn re-evaluates and spawns.
        /// </summary>
        internal const double SpawnSafetyFirstWarpUT = 715.0;
        internal const double SpawnSafetySecondWarpUT = 1100.0;

        /// <summary>
        /// Game seconds before a <c>WarpToUT</c> target at which the rails rate is back at
        /// index 0 (stock's lowest non-1x rung, 5x, needs 0.5 real seconds before the target:
        /// <c>TestCommandWarpToUT.BottomRungMinRealSeconds</c>). The first 1x frame, where the
        /// deferred queue flushes, is inside this span before the target.
        /// </summary>
        internal const double SpawnSafetyWarpRampDownSeconds =
            5.0 * Parsek.TestCommands.TestCommandWarpToUT.BottomRungMinRealSeconds;

        internal static RecordingBuilder SpawnSafetySituationCorrection(double baseUT)
        {
            string id = SituationCorrectionRecordingId;
            var b = new RecordingBuilder(SituationCorrectionVesselName)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(id));
            // A short settling hop onto the grass, ending at rest on the snapshot position.
            b.AddPoint(baseUT, SituationCorrectionLat, SituationCorrectionLon, SituationCorrectionAlt + 25.0);
            b.AddPoint(baseUT + SituationCorrectionWindowSeconds * 0.5,
                SituationCorrectionLat, SituationCorrectionLon, SituationCorrectionAlt + 8.0);
            b.AddPoint(baseUT + SituationCorrectionWindowSeconds,
                SituationCorrectionLat, SituationCorrectionLon, SituationCorrectionAlt);
            b.WithTerminalState((int)TerminalState.Landed);
            // The #169 shape: the terminal snapshot still says FLYING (landed = False) at the
            // rest position. Snapshot pid and launch guid are the ones the tree record
            // carries (VesselPersistentId is FNV-1a of the id; RecordedVesselGuid above).
            b.WithVesselSnapshot(
                VesselSnapshotBuilder.ProbeShip(SituationCorrectionVesselName,
                        pid: ScenarioWriter.DeriveVesselPersistentId(id))
                    .WithLaunchGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                    .AsFlyingAtSurface(SituationCorrectionLat, SituationCorrectionLon,
                        SituationCorrectionAlt));
            return b;
        }

        internal static RecordingBuilder SpawnSafetyTerminalOrbit(double baseUT)
        {
            string id = TerminalOrbitRecordingId;
            var b = new RecordingBuilder(TerminalOrbitVesselName)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(id));
            b.AddPoint(baseUT, TerminalOrbitPointLat, TerminalOrbitPointLon, TerminalOrbitPointAlt);
            b.AddOrbitSegment(baseUT, baseUT + TerminalOrbitWindowSeconds,
                inc: TerminalOrbitInc, ecc: TerminalOrbitEcc, sma: TerminalOrbitSma,
                lan: TerminalOrbitLan, argPe: TerminalOrbitArgPe,
                mna: TerminalOrbitMnaAtSaveUT, epoch: SinglePointHoldSaveUT);
            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit("Kerbin", TerminalOrbitSma, TerminalOrbitEcc, TerminalOrbitInc,
                TerminalOrbitLan, TerminalOrbitArgPe, TerminalOrbitMnaAtSaveUT, SinglePointHoldSaveUT);
            b.WithVesselSnapshot(
                VesselSnapshotBuilder.ProbeShip(TerminalOrbitVesselName,
                        pid: ScenarioWriter.DeriveVesselPersistentId(id))
                    .WithLaunchGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                    .AsOrbiting(TerminalOrbitSma, TerminalOrbitEcc, TerminalOrbitInc,
                        lan: TerminalOrbitLan, argPe: TerminalOrbitArgPe,
                        mna: TerminalOrbitMnaAtSaveUT, epoch: SinglePointHoldSaveUT));
            return b;
        }

        /// <summary>
        /// Altitude over Kerbin of the terminal orbit at <paramref name="ut"/>: a plain Kepler
        /// solve (the radius depends on a, e and M only, so no element frame is involved).
        /// </summary>
        internal static double TerminalOrbitAltitudeAt(double ut)
        {
            double n = Math.Sqrt(SpawnSafetyKerbinMu / Math.Pow(TerminalOrbitSma, 3));
            double m = TerminalOrbitMnaAtSaveUT + n * (ut - SinglePointHoldSaveUT);
            double e = TerminalOrbitEcc;
            double eccAnomaly = m;
            for (int i = 0; i < 50; i++)
                eccAnomaly -= (eccAnomaly - e * Math.Sin(eccAnomaly) - m) / (1.0 - e * Math.Cos(eccAnomaly));
            return TerminalOrbitSma * (1.0 - e * Math.Cos(eccAnomaly)) - SpawnSafetyKerbinRadius;
        }

        internal static Recording MaterializeSpawnSafetyRecording(RecordingBuilder builder, string id)
        {
            RecordingTree tree = ScenarioWriter.MaterializeTree(new[] { builder });
            Recording rec = tree.Recordings[id];
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(builder.BuildTrajectoryNode(), rec);
            return rec;
        }

        private static Recording RoundTripTreeRecord(Recording rec)
        {
            var recNode = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(recNode, rec);
            var reloaded = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(recNode, reloaded);
            return reloaded;
        }

        [Fact]
        public void SpawnSafetySituationCorrection_IsTheBug169ShapeOutsideTheKscCircles()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            try
            {
                Recording rec = MaterializeSpawnSafetyRecording(
                    SpawnSafetySituationCorrection(SinglePointHoldSaveUT), SituationCorrectionRecordingId);

                Assert.Equal(3, rec.Points.Count);
                Assert.Equal(SinglePointHoldSaveUT + SituationCorrectionWindowSeconds, rec.EndUT);
                Recording reloaded = RoundTripTreeRecord(rec);
                Assert.Equal(TerminalState.Landed, reloaded.TerminalStateValue);

                ConfigNode snap = rec.VesselSnapshot;
                Assert.NotNull(snap);
                Assert.Equal("FLYING", snap.GetValue("sit"));
                Assert.Equal("False", snap.GetValue("landed"));
                // Production-shaped identity: the snapshot's pid / guid are the recording's.
                Assert.Equal(rec.VesselPersistentId.ToString(CultureInfo.InvariantCulture),
                    snap.GetValue("persistentId"));
                Assert.Equal(rec.RecordedVesselGuid, snap.GetValue("pid"));
                Assert.Equal(ScenarioWriter.DeriveVesselLaunchGuid(SituationCorrectionRecordingId),
                    reloaded.RecordedVesselGuid);
                // The last point is the rest position the snapshot carries.
                TrajectoryPoint last = rec.Points[rec.Points.Count - 1];
                Assert.Equal(SituationCorrectionAlt, last.altitude);
                Assert.Equal(SituationCorrectionAlt,
                    double.Parse(snap.GetValue("alt"), CultureInfo.InvariantCulture));

                // Not a KSC retirement (#1783): outside both 50 m circles.
                Assert.Equal(KscExclusionZone.None, SpawnCollisionDetector.ClassifyKscExclusionZone(
                    SituationCorrectionLat, SituationCorrectionLon, SpawnSafetyKerbinRadius,
                    SpawnCollisionDetector.DefaultKscExclusionRadiusMeters));

                // The production correction fires on exactly this snapshot and terminal.
                Assert.Equal("LANDED",
                    VesselSnapshotOps.ComputeCorrectedSituation(snap.GetValue("sit"), rec.TerminalStateValue));
                ConfigNode copy = snap.CreateCopy();
                Assert.True(VesselSnapshotOps.CorrectUnsafeSnapshotSituation(copy, rec.TerminalStateValue));
                Assert.Equal("LANDED", copy.GetValue("sit"));
                Assert.Contains(logLines, l => l.Contains("[Spawner]")
                    && l.Contains("Corrected unsafe snapshot situation: FLYING -> LANDED (terminal=Landed)"));
                // A Landed terminal never takes the terminal-orbit spawn route.
                Assert.False(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        [Fact]
        public void SpawnSafetyTerminalOrbit_DefersAtTheFirstWarpAndSpawnsAtTheSecond()
        {
            Recording rec = MaterializeSpawnSafetyRecording(
                SpawnSafetyTerminalOrbit(SinglePointHoldSaveUT), TerminalOrbitRecordingId);

            Assert.Single(rec.Points);
            Assert.Single(rec.OrbitSegments);
            Assert.Equal(SinglePointHoldSaveUT + TerminalOrbitWindowSeconds, rec.EndUT);
            Assert.True(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec));
            Recording reloaded = RoundTripTreeRecord(rec);
            Assert.Equal(TerminalState.Orbiting, reloaded.TerminalStateValue);
            Assert.Equal("Kerbin", reloaded.TerminalOrbitBody);
            Assert.Equal(TerminalOrbitSma, reloaded.TerminalOrbitSemiMajorAxis);
            Assert.Equal(TerminalOrbitEcc, reloaded.TerminalOrbitEccentricity);
            Assert.Equal(TerminalOrbitMnaAtSaveUT, reloaded.TerminalOrbitMeanAnomalyAtEpoch);
            Assert.True(VesselSpawner.HasRecordedTerminalOrbit(reloaded));
            Assert.Equal(rec.RecordedVesselGuid, rec.VesselSnapshot.GetValue("pid"));
            Assert.Equal(rec.VesselPersistentId.ToString(CultureInfo.InvariantCulture),
                rec.VesselSnapshot.GetValue("persistentId"));
            Assert.Equal("ORBITING", rec.VesselSnapshot.GetValue("sit"));

            double pe = TerminalOrbitSma * (1.0 - TerminalOrbitEcc) - SpawnSafetyKerbinRadius;
            double ap = TerminalOrbitSma * (1.0 + TerminalOrbitEcc) - SpawnSafetyKerbinRadius;
            Assert.Equal(71000.0, pe, 6);
            Assert.Equal(90000.0, ap, 6);
            Assert.Equal(71000.0, TerminalOrbitAltitudeAt(
                SinglePointHoldSaveUT + TerminalOrbitPeriapsisLeadSeconds), 1);
            // The recorded point sits at the orbit's own altitude at the save UT.
            Assert.Equal(TerminalOrbitPointAlt, TerminalOrbitAltitudeAt(SinglePointHoldSaveUT), 0);

            // A state real play produces: commit classification calls a 71 km periapsis over
            // Kerbin's deletion altitude Orbiting (the shared OrbitClearance floor).
            Assert.Equal(TerminalState.Orbiting, RecordingTree.DetermineTerminalStateFromOrbitEvidence(
                32, TerminalOrbitEcc, TerminalOrbitSma * (1.0 - TerminalOrbitEcc),
                SpawnSafetyKerbinRadius, OrbitClearanceTestValues.KerbinDeletionAltitude));

            // Both EndUTs fall well inside the first warp, with the orbit already under
            // 75 km at the Orbiting EndUT, so a spawn attempt anywhere between that EndUT
            // and the first warp's 1x dwell (a held-ghost retry during the warp, or the
            // deferred flush after it) takes the DeferUntilSafe branch.
            Assert.True(SinglePointHoldSaveUT + SituationCorrectionWindowSeconds < SpawnSafetyFirstWarpUT - 100.0);
            Assert.True(SinglePointHoldSaveUT + TerminalOrbitWindowSeconds < SpawnSafetyFirstWarpUT - 100.0);
            double safe = TerminalOrbitSpawnSafety.ComputeSafeAltitude(
                70000.0, TerminalOrbitSpawnSafety.DefaultSafetyMarginMeters);
            Assert.Equal(75000.0, safe);
            for (double ut = SinglePointHoldSaveUT + TerminalOrbitWindowSeconds;
                 ut <= SpawnSafetyFirstWarpUT + 60.0; ut += 5.0)
            {
                var d = VesselSpawner.EvaluateTerminalOrbitSpawnSafetyGeometry(
                    true, 70000.0, TerminalOrbitAltitudeAt(ut), pe, ap, 0.0, OrbitClearanceTestValues.KerbinDeletionAltitude);
                Assert.Equal(TerminalOrbitSpawnSafetyAction.DeferUntilSafe, d.Action);
                Assert.Equal(TerminalOrbitSpawnSafety.ReasonCurrentAltitudeBelowSafeAltitude, d.ReasonCode);
            }

            // The next safe UT (the first UT after EndUT with the orbit back at 75 km) lies
            // after the first warp's 1x dwell and before the second warp's flush: the hold is
            // in force through the dwell and has expired by the second flush.
            double secondFlushUT = SpawnSafetySecondWarpUT - SpawnSafetyWarpRampDownSeconds;
            double nextSafeUT = double.NaN;
            for (double ut = SinglePointHoldSaveUT + TerminalOrbitWindowSeconds; ut < secondFlushUT; ut += 0.01)
            {
                if (TerminalOrbitAltitudeAt(ut) >= safe)
                {
                    nextSafeUT = ut;
                    break;
                }
            }
            Assert.False(double.IsNaN(nextSafeUT));
            Assert.InRange(nextSafeUT, SpawnSafetyFirstWarpUT + 60.0, secondFlushUT);
            Assert.InRange(nextSafeUT, 1002.0, 1003.0);

            // Past the next safe UT the re-evaluation clears the altitude check and the
            // periapsis clears the atmosphere top, so the deferred Orbiting spawn materializes
            // (operator ruling 2026-09-27: any orbit Parsek calls Orbiting will spawn).
            foreach (double ut in new[] { 1002.7, secondFlushUT })
            {
                var spawn = VesselSpawner.EvaluateTerminalOrbitSpawnSafetyGeometry(
                    true, 70000.0, TerminalOrbitAltitudeAt(ut), pe, ap, 0.0, OrbitClearanceTestValues.KerbinDeletionAltitude);
                Assert.Equal(TerminalOrbitSpawnSafetyAction.SpawnNow, spawn.Action);
                Assert.Equal(TerminalOrbitSpawnSafety.ReasonAboveSafeAltitude, spawn.ReasonCode);
            }
        }

        [Fact]
        public void SpawnSafety_SidecarRoundTripKeepsBothShapes()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            string dir = Path.Combine(Path.GetTempPath(), "parsek-spawn-safety-" + Guid.NewGuid().ToString("N"));
            try
            {
                var writer = new ScenarioWriter().WithV3Format();
                writer.AddRecordingAsTree(SpawnSafetySituationCorrection(SinglePointHoldSaveUT));
                writer.AddRecordingAsTree(SpawnSafetyTerminalOrbit(SinglePointHoldSaveUT));
                try
                {
                    writer.WriteSidecarFiles(dir);
                }
                catch (InvalidOperationException ex)
                {
                    throw new InvalidOperationException(
                        ex.Message + "\n" + string.Join("\n", logLines), ex);
                }

                string recDir = Path.Combine(dir, "Parsek", "Recordings");
                var landed = new Recording { RecordingId = SituationCorrectionRecordingId };
                Assert.True(RecordingSidecarStore.LoadRecordingFilesFromPathsForTesting(
                    landed,
                    Path.Combine(recDir, SituationCorrectionRecordingId + ".prec"),
                    Path.Combine(recDir, SituationCorrectionRecordingId + "_vessel.craft"),
                    Path.Combine(recDir, SituationCorrectionRecordingId + "_ghost.craft")));
                Assert.Equal(3, landed.Points.Count);
                Assert.Equal("FLYING", landed.VesselSnapshot.GetValue("sit"));

                var orbiting = new Recording { RecordingId = TerminalOrbitRecordingId };
                Assert.True(RecordingSidecarStore.LoadRecordingFilesFromPathsForTesting(
                    orbiting,
                    Path.Combine(recDir, TerminalOrbitRecordingId + ".prec"),
                    Path.Combine(recDir, TerminalOrbitRecordingId + "_vessel.craft"),
                    Path.Combine(recDir, TerminalOrbitRecordingId + "_ghost.craft")));
                Assert.Single(orbiting.Points);
                Assert.Single(orbiting.OrbitSegments);
                Assert.Equal(SinglePointHoldSaveUT + TerminalOrbitWindowSeconds, orbiting.EndUT);
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
        }

        /// <summary>
        /// Injects the <c>spawn-safety</c> preset behind <c>SS-1-spawn-safety-corrections</c>:
        /// <see cref="SpawnSafetySituationCorrection"/> and <see cref="SpawnSafetyTerminalOrbit"/>
        /// as two committed single-recording trees, no RewindPoint sidecar. Same env contract
        /// and guarded purge as every sibling injector. Authored against
        /// <c>eva2-lko-crewed</c> (the orbit's phase is keyed to its save UT and its Kerbal X),
        /// so a target save at any other UT is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("spawn-safety-fixture")]
        public void InjectSpawnSafety()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "spawn-safety-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            double baseUT = ReadUTFromSave(targetPath);
            Assert.True(Math.Abs(baseUT - SinglePointHoldSaveUT) < 1e-3,
                "spawn-safety is authored against eva2-lko-crewed (UT="
                + SinglePointHoldSaveUT.ToString("R", CultureInfo.InvariantCulture)
                + "); target save UT is "
                + baseUT.ToString("R", CultureInfo.InvariantCulture));

            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            var writer = new ScenarioWriter().WithV3Format();
            writer.AddRecordingAsTree(SpawnSafetySituationCorrection(baseUT));
            writer.AddRecordingAsTree(SpawnSafetyTerminalOrbit(baseUT));

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    Assert.Contains("vesselName = " + SituationCorrectionVesselName, content);
                    Assert.Contains("vesselName = " + TerminalOrbitVesselName, content);
                    Assert.Contains(SituationCorrectionRecordingId, content);
                    Assert.Contains(TerminalOrbitRecordingId, content);

                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }
        }

        // ----- spawn-control-target: one Real Spawn Control candidate near the pad -----

        internal const string SpawnControlTargetVesselName = "Spawn Control Target";
        internal const string SpawnControlTargetRecordingId = "rsc-target-0001";
        // ~52 m north and ~72 m east of the Launch Pad (-0.0972078, -74.5576834), 89 m in all: inside
        // Real Spawn Control's 100 m Warp limit from a vessel on the pad, outside the 50 m
        // KSC pad exclusion circle, and clear of the part-showcase lines.
        internal const double SpawnControlTargetLat = -0.0922;
        internal const double SpawnControlTargetLon = -74.5508;
        internal const double SpawnControlTargetAlt = 70.0;
        internal const double SpawnControlTargetStartOffsetSeconds = 1.0;
        internal const double SpawnControlTargetDurationSeconds = 600.0;
        private const double LaunchPadLat = -0.097207788489110061;
        private const double LaunchPadLon = -74.557683401431589;

        /// <summary>
        /// A stationary landed probe whose committed recording is IN PROGRESS at the host
        /// save's UT: it starts <see cref="SpawnControlTargetStartOffsetSeconds"/> after the
        /// save's clock and ends <see cref="SpawnControlTargetDurationSeconds"/> later, so its
        /// ghost is active, sits still (relative speed ~0) inside Real Spawn Control's
        /// 100 m / 1 m/s warp gates from a vessel on the Launch Pad, and has a future EndUT -
        /// the shape <c>ParsekFlight.CollectNearbySpawnCandidates</c> admits with the row's
        /// "Warp to Spawn" button ENABLED. Not a loop, not debris, Landed terminal with a
        /// vessel snapshot, so the warp ends in a real spawn. Consumer:
        /// <c>RSC-1-real-spawn-control-warp</c> (the <c>spawn-control-target</c> preset).
        /// </summary>
        internal static RecordingBuilder SpawnControlTargetRecording(double baseUT)
            => LandedSpawnControlProbe(baseUT, SpawnControlTargetRecordingId,
                SpawnControlTargetVesselName, SpawnControlTargetDurationSeconds);

        internal const string SpawnControlLoopVesselName = "Spawn Control Loop";
        internal const string SpawnControlLoopRecordingId = "rsc-loop-0001";
        internal const double SpawnControlLoopDurationSeconds = 60.0;
        internal const double SpawnControlLoopPeriodSeconds = 20.0;
        internal const double SpawnControlLoopTrimSeconds = 15.0;
        internal const string SpawnControlOverlapVesselName = "Spawn Control Overlap";
        internal const string SpawnControlOverlapRecordingId = "rsc-loop-0002";
        internal const double SpawnControlOverlapLat = -0.1022;

        /// <summary>
        /// The same probe with the Recordings-tab Loop on and trimmed: a
        /// <see cref="SpawnControlLoopDurationSeconds"/> flight whose first
        /// <see cref="SpawnControlLoopTrimSeconds"/> repeat every
        /// <see cref="SpawnControlLoopPeriodSeconds"/>. Its second copy flies while the recording's
        /// own end is still ahead and no first run is out, so Real Spawn Control must list it as a replay
        /// that never becomes real. Consumer: <c>RSC-4-loop-replay-not-listed</c> (the <c>spawn-control-loop</c> preset). The
        /// surface phase is what <c>Recording.IsLoopableRecording</c> admits.
        /// </summary>
        internal static RecordingBuilder SpawnControlLoopRecording(double baseUT)
            => LandedSpawnControlProbe(baseUT, SpawnControlLoopRecordingId,
                    SpawnControlLoopVesselName, SpawnControlLoopDurationSeconds)
                .WithSegmentPhase("surface")
                .WithLoopPlayback(true, SpawnControlLoopPeriodSeconds)
                .WithLoopEndUT(baseUT + SpawnControlTargetStartOffsetSeconds + SpawnControlLoopTrimSeconds);

        /// <summary>
        /// Its untrimmed neighbour, as far from the pad on its south side (~105 m from it): the whole flight relaunched every
        /// <see cref="SpawnControlLoopPeriodSeconds"/>, so the first run is still out when the
        /// second and third copies launch, and Real Spawn Control must keep its row.
        /// </summary>
        internal static RecordingBuilder SpawnControlOverlapRecording(double baseUT)
            => LandedSpawnControlProbe(baseUT, SpawnControlOverlapRecordingId,
                    SpawnControlOverlapVesselName, SpawnControlLoopDurationSeconds, SpawnControlOverlapLat)
                .WithSegmentPhase("surface")
                .WithLoopPlayback(true, SpawnControlLoopPeriodSeconds);

        private static RecordingBuilder LandedSpawnControlProbe(
            double baseUT, string id, string vesselName, double durationSeconds,
            double lat = SpawnControlTargetLat)
        {
            double t0 = baseUT + SpawnControlTargetStartOffsetSeconds;
            double tEnd = t0 + durationSeconds;
            var b = new RecordingBuilder(vesselName)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithRecordingGroup("Synthetic");
            const int pointCount = 10;
            for (int i = 0; i <= pointCount; i++)
            {
                double ut = t0 + i * (durationSeconds / pointCount);
                b.AddPoint(ut, lat, SpawnControlTargetLon, SpawnControlTargetAlt);
            }
            b.AddTrackSection(
                SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute,
                TrackSectionSource.Active, t0, tEnd, sampleRateHz: 1.0f);
            b.WithTerminalState((int)TerminalState.Landed);
            b.WithTerrainHeightAtEnd(SpawnControlTargetAlt - 2.0);
            // Production-shaped identity: the snapshot pid and launch guid are the ones the
            // tree record carries (VesselPersistentId is FNV-1a of the id; RecordedVesselGuid
            // above), as on the spawn-safety siblings.
            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.ProbeShip(vesselName,
                        pid: ScenarioWriter.DeriveVesselPersistentId(id))
                    .WithLaunchGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                    .AsLanded(lat, SpawnControlTargetLon, SpawnControlTargetAlt));
            b.WithVesselSnapshot(
                VesselSnapshotBuilder.ProbeShip(vesselName,
                        pid: ScenarioWriter.DeriveVesselPersistentId(id))
                    .WithLaunchGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                    .AsLanded(lat, SpawnControlTargetLon, SpawnControlTargetAlt));
            return b;
        }

        [Theory]
        [InlineData(SpawnControlTargetLat)]
        [InlineData(SpawnControlOverlapLat)]
        public void SpawnControlTarget_SitsInsideTheWarpRadiusAndOutsideThePadExclusion(double lat)
        {
            double dist = SpawnCollisionDetector.SurfaceDistance(
                LaunchPadLat, LaunchPadLon,
                lat, SpawnControlTargetLon, 600000.0);
            Assert.InRange(dist, SpawnCollisionDetector.DefaultKscExclusionRadiusMeters + 30.0,
                ParsekFlight.SpawnWarpRadius - 8.0);
        }

        [Fact]
        public void SpawnControlTarget_IsAnInProgressLandedSpawnableRecording()
        {
            const double saveUT = 21.16;
            ConfigNode node = SpawnControlTargetRecording(saveUT).Build();
            Assert.Equal(SpawnControlTargetVesselName, node.GetValue("vesselName"));
            Assert.Equal(((int)TerminalState.Landed).ToString(CultureInfo.InvariantCulture),
                node.GetValue("terminalState"));
            Assert.Equal("False", node.GetValue("loopPlayback"));
            ConfigNode[] points = node.GetNodes("POINT");
            Assert.Equal(11, points.Length);
            double first = double.Parse(points[0].GetValue("ut"), CultureInfo.InvariantCulture);
            double last = double.Parse(points[points.Length - 1].GetValue("ut"), CultureInfo.InvariantCulture);
            Assert.True(first > saveUT, "the ghost must start after the save clock");
            Assert.True(last - saveUT > 300.0, "EndUT must stay in the future through the lane");
            Assert.NotNull(node.GetNode("VESSEL_SNAPSHOT"));
        }

        [Fact]
        public void SpawnControlTarget_SnapshotIdentityIsTheTreeRecordsIdentity()
        {
            Recording rec = MaterializeSpawnSafetyRecording(
                SpawnControlTargetRecording(21.16), SpawnControlTargetRecordingId);
            ConfigNode snap = rec.VesselSnapshot;
            Assert.NotNull(snap);
            Assert.Equal(rec.VesselPersistentId.ToString(CultureInfo.InvariantCulture),
                snap.GetValue("persistentId"));
            Assert.Equal(rec.RecordedVesselGuid, snap.GetValue("pid"));
            Assert.Equal(ScenarioWriter.DeriveVesselLaunchGuid(SpawnControlTargetRecordingId),
                RoundTripTreeRecord(rec).RecordedVesselGuid);
        }

        [Fact]
        public void SpawnControlTarget_SidecarRoundTripKeepsItsPointsAndSnapshot()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            string dir = Path.Combine(Path.GetTempPath(), "parsek-rsc-" + Guid.NewGuid().ToString("N"));
            try
            {
                var writer = new ScenarioWriter().WithV3Format();
                writer.AddRecordingAsTree(SpawnControlTargetRecording(21.16));
                try
                {
                    writer.WriteSidecarFiles(dir);
                }
                catch (InvalidOperationException ex)
                {
                    throw new InvalidOperationException(
                        ex.Message + "\n" + string.Join("\n", logLines), ex);
                }

                string recDir = Path.Combine(dir, "Parsek", "Recordings");
                var loaded = new Recording { RecordingId = SpawnControlTargetRecordingId };
                Assert.True(RecordingSidecarStore.LoadRecordingFilesFromPathsForTesting(
                    loaded,
                    Path.Combine(recDir, SpawnControlTargetRecordingId + ".prec"),
                    Path.Combine(recDir, SpawnControlTargetRecordingId + "_vessel.craft"),
                    Path.Combine(recDir, SpawnControlTargetRecordingId + "_ghost.craft")));
                Assert.Equal(11, loaded.Points.Count);
                Assert.NotNull(loaded.VesselSnapshot);
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
        }

        /// <summary>
        /// Injects ONLY <see cref="SpawnControlTargetRecording"/> (the
        /// <c>spawn-control-target</c> preset behind <c>RSC-1-real-spawn-control-warp</c>):
        /// one committed single-recording tree, no RewindPoint sidecar. Same env contract and
        /// guarded purge as every sibling injector. Authored against a host whose active
        /// vessel sits on the Launch Pad (<c>gloops-airshow</c>); the recording's clock is
        /// read off the target save, so it is in progress at load on any such host.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("spawn-control-target-fixture")]
        public void InjectSpawnControlTarget()
        {
            InjectSingleSubjectPreset("spawn-control-target-fixture",
                (writer, baseUT) => writer.AddRecordingAsTree(SpawnControlTargetRecording(baseUT)),
                content =>
                {
                    Assert.Contains("vesselName = " + SpawnControlTargetVesselName, content);
                    Assert.Contains(SpawnControlTargetRecordingId, content);
                });
        }

        // ----- parked-hopper: the same spot, and a ship that flies away from it (RSC-8) -----

        internal const string ParkedHopperVesselName = "Parked Hopper";
        internal const string ParkedHopperRecordingId = "rsc8-hopper";
        internal const double ParkedHopperLiftOffSeconds = 101.0;
        internal const double ParkedHopperTouchDownSeconds = 151.0;
        internal const double ParkedHopperEndSeconds = 211.0;
        // 4 km west of the spot, beyond the 2 km a player on the ground reaches.
        internal const double ParkedHopperEndLon = SpawnControlTargetLon - 0.382;

        /// <summary>
        /// One flight that stands on spawn-control-target's spot until +101 s, hops 4 km west and stands there
        /// from +151 s to its end.
        /// </summary>
        internal static RecordingBuilder ParkedHopperRecording(double baseUT)
        {
            string id = ParkedHopperRecordingId;
            var b = new RecordingBuilder(ParkedHopperVesselName)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithSplitRuleVersion(SplitRuleV4.Version)
                .WithRecordingGroup("Synthetic");
            void Stretch(SegmentEnvironment environment, double from, double to, double step)
            {
                var frames = new List<TrajectoryPoint>();
                int steps = (int)Math.Round((to - from) / step);
                for (int i = 0; i <= steps; i++)
                {
                    double at = from + i * step;
                    double way = Math.Min(1.0, Math.Max(0.0, (at - ParkedHopperLiftOffSeconds)
                        / (ParkedHopperTouchDownSeconds - ParkedHopperLiftOffSeconds)));
                    var p = new TrajectoryPoint
                    {
                        ut = baseUT + at,
                        latitude = SpawnControlTargetLat,
                        longitude = SpawnControlTargetLon
                            + (ParkedHopperEndLon - SpawnControlTargetLon) * way * way * (3.0 - 2.0 * way),
                        altitude = SpawnControlTargetAlt + 900.0 * Math.Pow(Math.Sin(Math.PI * way), 2.0),
                        rotation = new UnityEngine.Quaternion(KscRotX, KscRotY, KscRotZ, KscRotW),
                        bodyName = "Kerbin",
                    };
                    frames.Add(p);
                    if (i > 0 || environment == SegmentEnvironment.SurfaceStationary && way <= 0.0)
                        b.AddPoint(p.ut, p.latitude, p.longitude, p.altitude);
                }
                b.AddTrackSection(environment, ReferenceFrame.Absolute, TrackSectionSource.Active,
                    baseUT + from, baseUT + to, frames, sampleRateHz: (float)(1.0 / step));
            }
            Stretch(SegmentEnvironment.SurfaceStationary, SpawnControlTargetStartOffsetSeconds, ParkedHopperLiftOffSeconds, 10.0);
            Stretch(SegmentEnvironment.Atmospheric, ParkedHopperLiftOffSeconds, ParkedHopperTouchDownSeconds, 1.0);
            Stretch(SegmentEnvironment.SurfaceStationary, ParkedHopperTouchDownSeconds, ParkedHopperEndSeconds, 10.0);
            b.WithTerminalState((int)TerminalState.Landed);
            b.WithTerrainHeightAtEnd(SpawnControlTargetAlt - 2.0);
            VesselSnapshotBuilder Ship(double lon) => VesselSnapshotBuilder.ProbeShip(ParkedHopperVesselName,
                    pid: ScenarioWriter.DeriveVesselPersistentId(id))
                .WithLaunchGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                .AsLanded(SpawnControlTargetLat, lon, SpawnControlTargetAlt);
            b.WithGhostVisualSnapshot(Ship(SpawnControlTargetLon));
            b.WithVesselSnapshot(Ship(ParkedHopperEndLon));
            return b;
        }

        // The player on the pad: it becomes real out of their reach, so its lift-off is what Warp goes to. The
        // load keeps the flight in one piece and its end where it is.
        [Fact]
        public void ParkedHopper_LeavesAtItsLiftOff_BeforeAndAfterTheLoadsPass()
        {
            const double baseUT = 21.16;
            Recording rec = MaterializeSpawnSafetyRecording(ParkedHopperRecording(baseUT), ParkedHopperRecordingId);
            rec.SplitRuleVersion = SplitRuleV4.Version;
            Assert.Equal(3, rec.TrackSections.Count);
            Assert.All(rec.TrackSections, s => Assert.True(s.frames.Count > 2));

            void LeavesAtLiftOff(IReadOnlyList<Recording> flights)
            {
                Assert.Equal(MoveRefusal.ElsewhereThen, TimeJumpManager.EvaluateSurfaceReadyGate(
                    flights[flights.Count - 1], "Kerbin", 600000.0, LaunchPadLat, LaunchPadLon).Refusal);
                Assert.True(GroundDepartureFinder.TryFind(flights, 26.0, "Kerbin", 600000.0, out ShipDeparture d));
                Assert.Equal(baseUT + ParkedHopperLiftOffSeconds, d.DepartureUT, 6);
                Assert.Equal(DepartureKind.OtherPlace, d.Kind);
            }
            LeavesAtLiftOff(new[] { rec });

            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            try
            {
                OptimizerSplitShapes.CommitAlone(rec);
                CommittedListOptimizer.RunOptimizationPass();
                Recording loaded = Assert.Single(RecordingStore.CommittedRecordings);
                Assert.Equal(baseUT + ParkedHopperEndSeconds, loaded.EndUT, 6);
                LeavesAtLiftOff(new[] { loaded });
            }
            finally
            {
                RecordingStore.ResetForTesting();
            }
        }

        /// <summary>Injects ONLY <see cref="ParkedHopperRecording"/> (the <c>parked-hopper</c> preset behind
        /// <c>RSC-8-parked-ship-that-leaves</c>), as <see cref="InjectSpawnControlTarget"/> does.</summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("parked-hopper-fixture")]
        public void InjectParkedHopper()
        {
            InjectSingleSubjectPreset("parked-hopper-fixture",
                (writer, baseUT) => writer.AddRecordingAsTree(ParkedHopperRecording(baseUT)),
                content =>
                {
                    Assert.Contains("vesselName = " + ParkedHopperVesselName, content);
                    Assert.Contains(ParkedHopperRecordingId, content);
                });
        }

        [Fact]
        public void SpawnControlLoop_OnlyTheTrimmedLoopIsWithoutAFirstRunAtItsSecondCopy()
        {
            const double saveUT = 21.16;
            double secondCopyUT = saveUT + SpawnControlTargetStartOffsetSeconds
                + SpawnControlLoopPeriodSeconds + 5.0;
            foreach (bool trimmed in new[] { true, false })
            {
                Recording rec = trimmed
                    ? MaterializeSpawnSafetyRecording(
                        SpawnControlLoopRecording(saveUT), SpawnControlLoopRecordingId)
                    : MaterializeSpawnSafetyRecording(
                        SpawnControlOverlapRecording(saveUT), SpawnControlOverlapRecordingId);
                Assert.True(Recording.IsLoopableRecording(rec));
                Assert.Equal(rec.LoopEndUT, RoundTripTreeRecord(rec).LoopEndUT);
                Assert.True(GhostPlaybackEngine.ShouldLoopPlayback(rec));
                Assert.Equal(trimmed ? SpawnControlLoopTrimSeconds : SpawnControlLoopDurationSeconds,
                    GhostPlaybackEngine.EffectiveLoopDuration(rec), 3);
                Assert.True(rec.EndUT > secondCopyUT + SpawnControlLoopPeriodSeconds);

                var committed = new List<Recording> { rec };
                Assert.False(GhostPlaybackLogic.IsLoopReplay(0, committed, null, 30.0, saveUT + 6.0, 0));
                Assert.True(GhostPlaybackLogic.IsLoopReplay(0, committed, null, 30.0, secondCopyUT, 1));
                Assert.Equal(trimmed,
                    GhostPlaybackLogic.IsLoopReplay(0, committed, null, 30.0, secondCopyUT, 0));
            }
        }

        /// <summary>
        /// Injects <see cref="SpawnControlLoopRecording"/> and
        /// <see cref="SpawnControlOverlapRecording"/> (the <c>spawn-control-loop</c> preset behind
        /// <c>RSC-4-loop-replay-not-listed</c>): two committed single-recording trees, no
        /// RewindPoint sidecar, timed off the target save's clock like
        /// <see cref="InjectSpawnControlTarget"/>.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("spawn-control-loop-fixture")]
        public void InjectSpawnControlLoop()
        {
            InjectSingleSubjectPreset("spawn-control-loop-fixture",
                (writer, baseUT) => writer
                    .AddRecordingAsTree(SpawnControlLoopRecording(baseUT))
                    .AddRecordingAsTree(SpawnControlOverlapRecording(baseUT)),
                content =>
                {
                    Assert.Contains("vesselName = " + SpawnControlLoopVesselName, content);
                    Assert.Contains(SpawnControlLoopRecordingId, content);
                    Assert.Contains(SpawnControlOverlapRecordingId, content);
                    Assert.Contains("loopPlayback = True", content);
                    Assert.Contains("loopEndUT = ", content);
                });
        }

        // ----- spawn-stack: two landed deliveries that end on the same spot -----
        //
        // The subject of TSS-3-two-deliveries-same-spot-ts. Two committed single-recording
        // trees, "Stack Probe A" and "Stack Probe B", each a ProbeShip that settles onto the
        // SAME rest point on the KSC grass and ends Landed there, B 20 s after A. Both carry a
        // TerminalPosition (what a live Landed commit writes), so the LeafVesselPlacement cell
        // compares both spawns. Three points each and no TrackSections, so the load-time
        // TrimBoringTail pass skips them and the windows keep their authored ends. Both start
        // after the host save's clock (the first load latches them into replay scope) and end
        // far enough past it that a Tracking Station warp from the save's clock is at a high
        // rate when it crosses them, so one handoff pass sees both ends.

        internal const string SpawnStackVesselNameA = "Stack Probe A";
        internal const string SpawnStackVesselNameB = "Stack Probe B";
        internal const string SpawnStackRecordingIdA = "spawn-stack-a";
        internal const string SpawnStackRecordingIdB = "spawn-stack-b";
        /// <summary>The shared rest point: SS-1's KSC grass spot, outside both 50 m KSC circles.</summary>
        internal const double SpawnStackLat = -0.1000;
        internal const double SpawnStackLon = -74.8300;
        internal const double SpawnStackAlt = 66.0;
        /// <summary>Both recordings open this long after the save's clock.</summary>
        internal const double SpawnStackStartOffsetSeconds = 60.0;
        /// <summary>A's window; B's is <see cref="SpawnStackEndStaggerSeconds"/> longer.</summary>
        internal const double SpawnStackWindowSeconds = 30000.0;
        internal const double SpawnStackEndStaggerSeconds = 20.0;

        internal static RecordingBuilder SpawnStackRecording(double baseUT, bool second)
        {
            string id = second ? SpawnStackRecordingIdB : SpawnStackRecordingIdA;
            string name = second ? SpawnStackVesselNameB : SpawnStackVesselNameA;
            double t0 = baseUT + SpawnStackStartOffsetSeconds;
            double tEnd = t0 + SpawnStackWindowSeconds + (second ? SpawnStackEndStaggerSeconds : 0.0);
            var b = new RecordingBuilder(name)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                .WithRecordingGroup("Synthetic");
            // A short settling hop onto the grass, ending at rest on the shared point.
            b.AddPoint(t0, SpawnStackLat, SpawnStackLon, SpawnStackAlt + 20.0);
            b.AddPoint(t0 + (tEnd - t0) * 0.5, SpawnStackLat, SpawnStackLon, SpawnStackAlt + 2.0);
            b.AddPoint(tEnd, SpawnStackLat, SpawnStackLon, SpawnStackAlt);
            b.WithTerminalState((int)TerminalState.Landed);
            b.WithTerminalPosition("Kerbin", SpawnStackLat, SpawnStackLon, SpawnStackAlt);
            b.WithTerrainHeightAtEnd(SpawnStackAlt - 2.0);
            // Production-shaped identity, as on the spawn-safety siblings.
            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.ProbeShip(name, pid: ScenarioWriter.DeriveVesselPersistentId(id))
                    .WithLaunchGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                    .AsLanded(SpawnStackLat, SpawnStackLon, SpawnStackAlt));
            b.WithVesselSnapshot(
                VesselSnapshotBuilder.ProbeShip(name, pid: ScenarioWriter.DeriveVesselPersistentId(id))
                    .WithLaunchGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                    .AsLanded(SpawnStackLat, SpawnStackLon, SpawnStackAlt));
            return b;
        }

        // Two long planes in the same preset (todo SPAWN-AT-SPACE-CENTER-FIXED-GAP): "Stack Plane A"
        // and "Stack Plane B" are uncrewed copies of the stock Mallard of `mallard-splashed` (30 m,
        // 24 m of it behind the cockpit), landed in line, B's cockpit 20 m behind A's. That is past
        // the fixed 15 m gap and well inside A's fuselage, so only the ships' own size moves B. They
        // stand 3 km north of the probes, so the lane's flight visit to a probe never loads them.

        internal const string SpawnStackPlaneNameA = "Stack Plane A";
        internal const string SpawnStackPlaneNameB = "Stack Plane B";
        internal const string SpawnStackPlaneIdA = "spawn-stack-plane-a";
        internal const string SpawnStackPlaneIdB = "spawn-stack-plane-b";
        internal const double SpawnStackPlaneLat = 0.1900;
        internal const double SpawnStackPlaneLon = -74.8300;
        /// <summary>B's cockpit lies this far behind A's, over the fixed 15 m gap.</summary>
        internal const double SpawnStackPlaneGapMeters = 20.0;

        private static ConfigNode SpawnStackMallard()
        {
            ConfigNode save = FixtureCorpus.LoadNode(Path.Combine(
                FixtureCorpus.HarnessSavesRoot(), "mallard-splashed", "persistent.sfs"));
            return (save.GetNode("GAME") ?? save).GetNode("FLIGHTSTATE").GetNodes("VESSEL")
                .First(v => v.GetValue("name") == "Mallard");
        }

        /// <summary>Where one of the two planes stands: A at the shared spot, B behind it on the
        /// planes' own heading (the root cockpit's local +Y is the nose).</summary>
        internal static (double lat, double lon) SpawnStackPlaneSpot(Quaternion attitude, bool second)
        {
            if (!second)
                return (SpawnStackPlaneLat, SpawnStackPlaneLon);
            LandedFootprint nose = SpawnCollisionDetector.BuildLandedFootprint(
                new Bounds(new Vector3(0f, 1f, 0f), Vector3.zero), attitude, SpawnStackPlaneLat, SpawnStackPlaneLon);
            double length = Math.Sqrt(nose.CenterEast * nose.CenterEast + nose.CenterNorth * nose.CenterNorth);
            double perDegree = Math.PI * 600000.0 / 180.0;
            return (SpawnStackPlaneLat - SpawnStackPlaneGapMeters * nose.CenterNorth / length / perDegree,
                SpawnStackPlaneLon - SpawnStackPlaneGapMeters * nose.CenterEast / length
                    / (perDegree * Math.Cos(SpawnStackPlaneLat * Math.PI / 180.0)));
        }

        private static ConfigNode SpawnStackPlaneSnapshot(
            ConfigNode donor, string id, string name, double lat, double lon, uint idOffset, double alt = SpawnStackAlt)
        {
            var ic = CultureInfo.InvariantCulture;
            ConfigNode v = donor.CreateCopy();
            v.SetValue("pid", ScenarioWriter.DeriveVesselLaunchGuid(id));
            v.SetValue("persistentId", ScenarioWriter.DeriveVesselPersistentId(id).ToString(ic));
            v.SetValue("name", name);
            v.SetValue("sit", "LANDED");
            v.SetValue("landed", "True");
            v.SetValue("splashed", "False");
            v.SetValue("lat", lat.ToString("R", ic));
            v.SetValue("lon", lon.ToString("R", ic));
            v.SetValue("alt", alt.ToString("R", ic));
            v.SetValue("ref", (uint.Parse(v.GetValue("ref"), ic) + idOffset).ToString(ic));
            foreach (ConfigNode part in v.GetNodes("PART"))
            {
                part.RemoveValues("crew");
                part.SetValue("uid", (uint.Parse(part.GetValue("uid"), ic) + idOffset).ToString(ic));
                part.SetValue("persistentId", (uint.Parse(part.GetValue("persistentId"), ic) + idOffset).ToString(ic));
            }
            return v;
        }

        internal static RecordingBuilder SpawnStackPlaneRecording(double baseUT, bool second)
        {
            string id = second ? SpawnStackPlaneIdB : SpawnStackPlaneIdA;
            string name = second ? SpawnStackPlaneNameB : SpawnStackPlaneNameA;
            ConfigNode mallard = SpawnStackMallard();
            Assert.True(GhostVisualBuilder.TryParseQuaternion(mallard.GetValue("rot"), out Quaternion rot));
            (double lat, double lon) = SpawnStackPlaneSpot(rot, second);
            double t0 = baseUT + SpawnStackStartOffsetSeconds;
            double tEnd = t0 + SpawnStackWindowSeconds + (second ? SpawnStackEndStaggerSeconds : 0.0);
            ConfigNode snapshot = SpawnStackPlaneSnapshot(mallard, id, name, lat, lon, second ? 2u : 1u);
            var b = new RecordingBuilder(name)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                .WithRecordingGroup("Synthetic")
                .WithDefaultRotation(rot.x, rot.y, rot.z, rot.w);
            b.AddPoint(t0, lat, lon, SpawnStackAlt + 20.0);
            b.AddPoint(t0 + (tEnd - t0) * 0.5, lat, lon, SpawnStackAlt + 2.0);
            b.AddPoint(tEnd, lat, lon, SpawnStackAlt);
            b.WithTerminalState((int)TerminalState.Landed);
            b.WithTerminalPosition("Kerbin", lat, lon, SpawnStackAlt);
            b.WithTerrainHeightAtEnd(SpawnStackAlt - 2.0);
            b.WithGhostVisualSnapshot(snapshot);
            b.WithVesselSnapshot(snapshot.CreateCopy());
            return b;
        }

        [Fact]
        public void SpawnStackPlanes_StandPastTheFixedGapAndInsideEachOther()
        {
            const double radius = 600000.0;
            Recording a = MaterializeSpawnSafetyRecording(SpawnStackPlaneRecording(21.16, second: false), SpawnStackPlaneIdA);
            Recording b = MaterializeSpawnSafetyRecording(SpawnStackPlaneRecording(21.16, second: true), SpawnStackPlaneIdB);
            TrajectoryPoint endA = a.Points.Last(), endB = b.Points.Last();
            Assert.Equal(SpawnStackPlaneGapMeters, SpawnCollisionDetector.SurfaceDistance(
                endA.latitude, endA.longitude, endB.latitude, endB.longitude, radius), 2);
            // Farther from the probes than a landed craft loads at (2.5 km).
            Assert.True(SpawnCollisionDetector.SurfaceDistance(
                endB.latitude, endB.longitude, SpawnStackLat, SpawnStackLon, radius) > 2800.0);
            foreach (Recording rec in new[] { a, b })
            {
                Assert.False(SpawnCollisionDetector.IsWithinKscExclusionZone(
                    endA.latitude, endA.longitude, radius, SpawnCollisionDetector.DefaultKscExclusionRadiusMeters));
                Assert.Equal(TerminalState.Landed, rec.TerminalStateValue);
                Assert.Empty(rec.TrackSections);
                Assert.All(rec.VesselSnapshot.GetNodes("PART"), p => Assert.False(p.HasValue("crew")));
            }
            Assert.NotEqual(a.VesselPersistentId, b.VesselPersistentId);

            LandedFootprint footB = VesselSpawner.ResolveSpawnFootprint(
                b, b.VesselSnapshot, endB, endB.latitude, endB.longitude);
            LandedFootprint footA = VesselSpawner.ResolveSpawnFootprint(
                a, a.VesselSnapshot, endA, endB.latitude, endB.longitude);
            var standing = new List<LandedSpot> { new LandedSpot(endA.latitude, endA.longitude, footA) };
            const double gap = SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters;
            Assert.False(SpawnCollisionDetector.ComputeDeOverlappedLandedSpawn(
                endB.latitude, endB.longitude, standing, gap, radius).Nudged);
            var bySize = SpawnCollisionDetector.ComputeDeOverlappedLandedSpawn(
                endB.latitude, endB.longitude, standing, gap, radius, footB);
            Assert.True(bySize.Nudged && bySize.NudgedForSize && !bySize.Exhausted);
            // The lane's LeafVesselPlacement cell allows 100 m from the recorded end.
            Assert.InRange(bySize.NudgeMeters, 10.0, 60.0);
            // Their own shapes, read part by part, meet too: that is what makes the place taken.
            PlacedShape Placed(Recording rec, TrajectoryPoint end) => new PlacedShape
            {
                Shape = SpawnCollisionDetector.ReadStandingShape(rec.VesselSnapshot), Rotation = end.rotation,
                Lat = end.latitude, Lon = end.longitude, Alt = end.altitude,
            };
            Assert.Equal(true, SpawnCollisionDetector.StandingShapesMeet(
                Placed(b, endB), Placed(a, endA), radius, SpawnCollisionDetector.OwnShapeMarginMeters));
        }

        [Fact]
        public void SpawnStack_BothEndOnOneSpotOutsideTheKscCircles()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            try
            {
                Assert.False(SpawnCollisionDetector.IsWithinKscExclusionZone(
                    SpawnStackLat, SpawnStackLon, 600000.0,
                    SpawnCollisionDetector.DefaultKscExclusionRadiusMeters));
                const double saveUT = 21.16;
                Recording a = MaterializeSpawnSafetyRecording(
                    SpawnStackRecording(saveUT, second: false), SpawnStackRecordingIdA);
                Recording b = MaterializeSpawnSafetyRecording(
                    SpawnStackRecording(saveUT, second: true), SpawnStackRecordingIdB);
                foreach (Recording rec in new[] { a, b })
                {
                    Assert.Equal(TerminalState.Landed, rec.TerminalStateValue);
                    Assert.True(rec.TerminalPosition.HasValue);
                    Assert.Equal("Kerbin", rec.TerminalPosition.Value.body);
                    Assert.Equal(SpawnStackLat, rec.TerminalPosition.Value.latitude);
                    Assert.Equal(SpawnStackLon, rec.TerminalPosition.Value.longitude);
                    Assert.Equal(SpawnStackLat, rec.Points[rec.Points.Count - 1].latitude);
                    Assert.Equal(SpawnStackLon, rec.Points[rec.Points.Count - 1].longitude);
                    Assert.Empty(rec.TrackSections);
                    Assert.True(rec.StartUT > saveUT, "the load must see the playhead before the start");
                }
                Assert.Equal(SpawnStackEndStaggerSeconds, b.EndUT - a.EndUT, 6);
                Assert.True(a.EndUT - saveUT > 10000.0, "the end must be crossed at a high warp rate");
                Assert.NotEqual(a.VesselPersistentId, b.VesselPersistentId);
                Assert.NotEqual(a.RecordedVesselGuid, b.RecordedVesselGuid);
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        [Fact]
        public void SpawnStack_TreeRecordRoundTripKeepsTheTerminalPosition()
        {
            Recording a = MaterializeSpawnSafetyRecording(
                SpawnStackRecording(21.16, second: false), SpawnStackRecordingIdA);
            Recording reloaded = RoundTripTreeRecord(a);
            Assert.True(reloaded.TerminalPosition.HasValue);
            Assert.Equal(SpawnStackLat, reloaded.TerminalPosition.Value.latitude);
            Assert.Equal(SpawnStackLon, reloaded.TerminalPosition.Value.longitude);
            Assert.Equal(SpawnStackAlt, reloaded.TerminalPosition.Value.altitude);
            Assert.Equal(SurfaceSituation.Landed, reloaded.TerminalPosition.Value.situation);
            Assert.Equal(ScenarioWriter.DeriveVesselLaunchGuid(SpawnStackRecordingIdA),
                reloaded.RecordedVesselGuid);
        }

        [Fact]
        public void SpawnStack_SidecarRoundTripKeepsBothRecordings()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            string dir = Path.Combine(Path.GetTempPath(), "parsek-spawn-stack-" + Guid.NewGuid().ToString("N"));
            try
            {
                var writer = new ScenarioWriter().WithV3Format();
                writer.AddRecordingAsTree(SpawnStackRecording(21.16, second: false));
                writer.AddRecordingAsTree(SpawnStackRecording(21.16, second: true));
                try
                {
                    writer.WriteSidecarFiles(dir);
                }
                catch (InvalidOperationException ex)
                {
                    throw new InvalidOperationException(
                        ex.Message + "\n" + string.Join("\n", logLines), ex);
                }

                string recDir = Path.Combine(dir, "Parsek", "Recordings");
                foreach (string id in new[] { SpawnStackRecordingIdA, SpawnStackRecordingIdB })
                {
                    var loaded = new Recording { RecordingId = id };
                    Assert.True(RecordingSidecarStore.LoadRecordingFilesFromPathsForTesting(
                        loaded,
                        Path.Combine(recDir, id + ".prec"),
                        Path.Combine(recDir, id + "_vessel.craft"),
                        Path.Combine(recDir, id + "_ghost.craft")));
                    Assert.Equal(3, loaded.Points.Count);
                    Assert.NotNull(loaded.VesselSnapshot);
                }
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
        }

        /// <summary>
        /// Injects the <c>spawn-stack</c> preset behind <c>TSS-3-two-deliveries-same-spot-ts</c>:
        /// <see cref="SpawnStackRecording"/> A and B, then <see cref="SpawnStackPlaneRecording"/>
        /// A and B, as four committed single-recording trees, no RewindPoint sidecar. Same env contract and guarded purge as every sibling
        /// injector. The clock is read off the target save, so it fits any host whose KSC
        /// grass at the shared point is clear (<c>gloops-airshow</c>).
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("spawn-stack-fixture")]
        public void InjectSpawnStack()
        {
            InjectSingleSubjectPreset("spawn-stack-fixture",
                (writer, baseUT) =>
                {
                    writer.AddRecordingAsTree(SpawnStackRecording(baseUT, second: false));
                    writer.AddRecordingAsTree(SpawnStackRecording(baseUT, second: true));
                    writer.AddRecordingAsTree(SpawnStackPlaneRecording(baseUT, second: false));
                    writer.AddRecordingAsTree(SpawnStackPlaneRecording(baseUT, second: true));
                },
                content =>
                {
                    Assert.Contains("vesselName = " + SpawnStackVesselNameA, content);
                    Assert.Contains("vesselName = " + SpawnStackVesselNameB, content);
                    Assert.Contains("vesselName = " + SpawnStackPlaneNameA, content);
                    Assert.Contains("vesselName = " + SpawnStackPlaneNameB, content);
                    Assert.Contains(SpawnStackRecordingIdA, content);
                    Assert.Contains(SpawnStackRecordingIdB, content);
                    Assert.Contains("TERMINAL_POSITION", content);
                });
        }

        // ----- base-modules: two ships 6 m apart that come back while the player is away -----
        //
        // The subject of H86-base-modules-back-while-away. Two committed single-recording trees, "Base
        // Module A" and "Base Module B": copies of the parked rover of `miner-rover-landed`, side by
        // side with it, 6 and 12 m from it, at its own height and attitude on the same flat grass. So
        // the player's own ship and the two stand 6 m apart in a row, the snapshots are the game's own,
        // and every one of the three is well inside the 15 m that used to push the later ones away.

        internal const double BaseModuleGapMeters = 6.0;
        internal const double BaseModuleWindowSeconds = 3000.0;

        internal static string BaseModuleId(bool second) => second ? "base-module-b" : "base-module-a";
        internal static string BaseModuleName(bool second) => second ? "Base Module B" : "Base Module A";

        internal static ConfigNode BaseModuleHost()
        {
            ConfigNode save = FixtureCorpus.LoadNode(Path.Combine(
                FixtureCorpus.HarnessSavesRoot(), "miner-rover-landed", "persistent.sfs"));
            return (save.GetNode("GAME") ?? save).GetNode("FLIGHTSTATE").GetNodes("VESSEL")
                .First(v => v.GetValue("name") == "Mining Rover RC");
        }

        internal static RecordingBuilder BaseModuleRecording(double baseUT, bool second)
        {
            var ic = CultureInfo.InvariantCulture;
            string id = BaseModuleId(second), name = BaseModuleName(second);
            ConfigNode rover = BaseModuleHost();
            Assert.True(GhostVisualBuilder.TryParseQuaternion(rover.GetValue("rot"), out Quaternion rot));
            double roverLat = double.Parse(rover.GetValue("lat"), ic), roverLon = double.Parse(rover.GetValue("lon"), ic);
            double alt = double.Parse(rover.GetValue("alt"), ic);
            double ground = alt - double.Parse(rover.GetValue("hgt"), ic);
            // The rover's own +X is its right side.
            LandedFootprint side = SpawnCollisionDetector.BuildLandedFootprint(
                new Bounds(new Vector3(1f, 0f, 0f), Vector3.zero), rot, roverLat, roverLon);
            double length = Math.Sqrt(side.CenterEast * side.CenterEast + side.CenterNorth * side.CenterNorth);
            double away = BaseModuleGapMeters * (second ? 2.0 : 1.0), perDegree = Math.PI * 600000.0 / 180.0;
            double lat = roverLat + away * side.CenterNorth / length / perDegree;
            double lon = roverLon + away * side.CenterEast / length / (perDegree * Math.Cos(roverLat * Math.PI / 180.0));
            double t0 = baseUT + SpawnStackStartOffsetSeconds;
            double tEnd = t0 + BaseModuleWindowSeconds + (second ? SpawnStackEndStaggerSeconds : 0.0);
            ConfigNode snapshot = SpawnStackPlaneSnapshot(rover, id, name, lat, lon, second ? 2u : 1u, alt);
            var b = new RecordingBuilder(name)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                .WithRecordingGroup("Synthetic")
                .WithDefaultRotation(rot.x, rot.y, rot.z, rot.w);
            b.AddPoint(t0, lat, lon, alt);
            b.AddPoint(t0 + (tEnd - t0) * 0.5, lat, lon, alt);
            b.AddPoint(tEnd, lat, lon, alt);
            b.WithTerminalState((int)TerminalState.Landed);
            b.WithTerminalPosition("Kerbin", lat, lon, alt);
            b.WithTerrainHeightAtEnd(ground);
            b.WithGhostVisualSnapshot(snapshot);
            b.WithVesselSnapshot(snapshot.CreateCopy());
            return b;
        }

        [Fact]
        public void BaseModules_StandSixMetresApartAndClearOfEachOther()
        {
            const double radius = 600000.0;
            var ic = CultureInfo.InvariantCulture;
            ConfigNode rover = BaseModuleHost();
            Assert.True(GhostVisualBuilder.TryParseQuaternion(rover.GetValue("rot"), out Quaternion rot));
            PlacedShape Placed(ConfigNode ship, double lat, double lon, double alt) => new PlacedShape
                { Shape = SpawnCollisionDetector.ReadStandingShape(ship), Rotation = rot, Lat = lat, Lon = lon, Alt = alt };
            var row = new List<PlacedShape> { Placed(rover, double.Parse(rover.GetValue("lat"), ic),
                double.Parse(rover.GetValue("lon"), ic), double.Parse(rover.GetValue("alt"), ic)) };
            foreach (bool second in new[] { false, true })
            {
                Recording rec = MaterializeSpawnSafetyRecording(BaseModuleRecording(30.0, second), BaseModuleId(second));
                SurfacePosition end = rec.TerminalPosition.Value;
                Assert.Equal(BaseModuleGapMeters, SpawnCollisionDetector.SurfaceDistance(
                    row.Last().Lat, row.Last().Lon, end.latitude, end.longitude, radius), 2);
                Assert.Equal(1.05, end.altitude - rec.TerrainHeightAtEnd, 2);
                Assert.Empty(rec.TrackSections);
                Assert.StartsWith(InGameTests.ShipPlaceInGameTests.BaseModulePrefix, rec.VesselName);
                PlacedShape module = Placed(rec.VesselSnapshot, end.latitude, end.longitude, end.altitude);
                foreach (PlacedShape other in row)
                    Assert.Equal(false, SpawnCollisionDetector.StandingShapesMeet(
                        module, other, radius, SpawnCollisionDetector.OwnShapeMarginMeters));
                // The 15 m rule it had before would have pushed it away.
                Assert.True(SpawnCollisionDetector.ComputeDeOverlappedLandedSpawn(end.latitude, end.longitude,
                    row.Select(o => new LandedSpot(o.Lat, o.Lon)).ToList(),
                    SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters, radius).Nudged);
                row.Add(module);
            }
        }

        /// <summary>
        /// Injects the <c>base-modules</c> preset behind <c>H86-base-modules-back-while-away</c>:
        /// <see cref="BaseModuleRecording"/> A and B as two committed single-recording trees, no
        /// RewindPoint sidecar. Fits <c>miner-rover-landed</c> only: they stand beside its rover.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("base-modules-fixture")]
        public void InjectBaseModules()
        {
            InjectSingleSubjectPreset("base-modules-fixture",
                (writer, baseUT) =>
                {
                    writer.AddRecordingAsTree(BaseModuleRecording(baseUT, second: false));
                    writer.AddRecordingAsTree(BaseModuleRecording(baseUT, second: true));
                },
                content =>
                {
                    Assert.Contains("vesselName = " + BaseModuleName(false), content);
                    Assert.Contains("vesselName = " + BaseModuleName(true), content);
                    Assert.Contains("TERMINAL_POSITION", content);
                });
        }

        // ----- spawn-missing-part: one landed ship with a part no install has -----
        //
        // The S14-G1 subject of CI-13. One committed single-recording tree, "Missing Part
        // Lander": a crewed pod that settles onto the KSC grass (spawn-stack's spot, outside both
        // KSC circles) and ends Landed. Its ghost snapshot is the pod alone, so the ghost builds;
        // its end snapshot carries one more part whose name no part config has, the shape a save
        // keeps after a parts mod is removed. The end must hold the ship before stock sees it.

        internal const string SpawnMissingPartVesselName = "Missing Part Lander";
        internal const string SpawnMissingPartRecordingId = "spawn-missing-part-a";
        internal const string SpawnMissingPartPartName = "parsekTest.missingPart";
        internal const string SpawnMissingPartCrew = "Bill Kerman";
        /// <summary>Opens and ends this long after the save's clock.</summary>
        internal const double SpawnMissingPartStartOffsetSeconds = 20.0;
        internal const double SpawnMissingPartEndOffsetSeconds = 32.0;

        internal static RecordingBuilder SpawnMissingPartRecording(double baseUT)
        {
            const string id = SpawnMissingPartRecordingId;
            double t0 = baseUT + SpawnMissingPartStartOffsetSeconds;
            double tEnd = baseUT + SpawnMissingPartEndOffsetSeconds;
            var b = new RecordingBuilder(SpawnMissingPartVesselName)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                .WithRecordingGroup("Synthetic");
            b.AddPoint(t0, SpawnStackLat, SpawnStackLon, SpawnStackAlt + 20.0);
            b.AddPoint((t0 + tEnd) * 0.5, SpawnStackLat, SpawnStackLon, SpawnStackAlt + 2.0);
            b.AddPoint(tEnd, SpawnStackLat, SpawnStackLon, SpawnStackAlt);
            b.WithTerminalState((int)TerminalState.Landed);
            b.WithTerminalPosition("Kerbin", SpawnStackLat, SpawnStackLon, SpawnStackAlt);
            b.WithTerrainHeightAtEnd(SpawnStackAlt - 2.0);
            b.WithGhostVisualSnapshot(SpawnMissingPartShip());
            b.WithVesselSnapshot(SpawnMissingPartShip()
                .AddPart(SpawnMissingPartPartName, position: "0,-1,0"));
            return b;
        }

        private static VesselSnapshotBuilder SpawnMissingPartShip() =>
            VesselSnapshotBuilder.CrewedShip(SpawnMissingPartVesselName, SpawnMissingPartCrew,
                    pid: ScenarioWriter.DeriveVesselPersistentId(SpawnMissingPartRecordingId))
                .WithLaunchGuid(ScenarioWriter.DeriveVesselLaunchGuid(SpawnMissingPartRecordingId))
                .AsLanded(SpawnStackLat, SpawnStackLon, SpawnStackAlt);

        [Fact]
        public void SpawnMissingPart_EndSnapshotHoldsAPartNoInstallHasAndTheGhostDoesNot()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting =
                name => name != SpawnMissingPartPartName;
            VesselSpawner.ResetMissingPartsAnnouncedForTesting();
            string dir = Path.Combine(Path.GetTempPath(), "parsek-spawn-missing-part-" + Guid.NewGuid().ToString("N"));
            try
            {
                const double saveUT = 30.0;
                Recording rec = MaterializeSpawnSafetyRecording(
                    SpawnMissingPartRecording(saveUT), SpawnMissingPartRecordingId);
                Assert.Equal(TerminalState.Landed, rec.TerminalStateValue);
                Assert.True(rec.StartUT > saveUT, "the load must see the playhead before the start");
                Assert.False(RewindInvoker.PartLoaderPrecondition.TryFindMissingParts(
                    rec.GhostVisualSnapshot, out _), "the ghost must build");

                // The same bytes the injector writes, read back.
                var writer = new ScenarioWriter().WithV3Format();
                writer.AddRecordingAsTree(SpawnMissingPartRecording(saveUT));
                writer.WriteSidecarFiles(dir);
                string recDir = Path.Combine(dir, "Parsek", "Recordings");
                var loaded = new Recording { RecordingId = SpawnMissingPartRecordingId };
                Assert.True(RecordingSidecarStore.LoadRecordingFilesFromPathsForTesting(
                    loaded,
                    Path.Combine(recDir, SpawnMissingPartRecordingId + ".prec"),
                    Path.Combine(recDir, SpawnMissingPartRecordingId + "_vessel.craft"),
                    Path.Combine(recDir, SpawnMissingPartRecordingId + "_ghost.craft")));
                loaded.VesselName = rec.VesselName;
                loaded.TerminalStateValue = rec.TerminalStateValue;

                // The line CI-13 requires, from the gate itself.
                Assert.True(VesselSpawner.TryHoldEndSpawnForMissingParts(loaded, 0, "FLIGHT"));
                Assert.Contains(logLines, l => l.Contains(
                    "End spawn held for missing parts (FLIGHT) #0 \"" + SpawnMissingPartVesselName +
                    "\" rec=" + SpawnMissingPartRecordingId + ": missing=1 [" + SpawnMissingPartPartName +
                    "] - no attempt counted (attempts=0), crew untouched, playerTold=now"));
            }
            finally
            {
                VesselSpawner.ResetMissingPartsAnnouncedForTesting();
                RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = null;
                ParsekLog.ResetTestOverrides();
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
        }

        /// <summary>
        /// Injects the <c>spawn-missing-part</c> preset behind <c>CI-13</c>:
        /// <see cref="SpawnMissingPartRecording"/> as one committed single-recording tree, no
        /// RewindPoint sidecar. Same env contract and guarded purge as every sibling injector.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("spawn-missing-part-fixture")]
        public void InjectSpawnMissingPart()
        {
            InjectSingleSubjectPreset("spawn-missing-part-fixture",
                (writer, baseUT) => writer.AddRecordingAsTree(SpawnMissingPartRecording(baseUT)),
                content =>
                {
                    Assert.Contains("vesselName = " + SpawnMissingPartVesselName, content);
                    Assert.Contains(SpawnMissingPartRecordingId, content);
                });
        }

        // ----- spawn-below-zero: one lander on Mun ground below zero altitude -----
        //
        // The subject of TSS-4 (todo SPAWN-BELOW-ZERO-ALTITUDE). One committed single-recording
        // tree, "Basin Lander", Landed on the Mun at 35.34, -76.64, ground that lies below the
        // zero-altitude datum. The ground's exact height is not known headless, so the recorded
        // height is put far below any ground: the end spawn then raises the ship to the ground
        // height it reads plus 2 m and logs that height. Read with stock's clamped call it is 0
        // and the ship hangs in the air at 2 m; read as it is, it is negative.

        internal const string SpawnBelowZeroVesselName = "Basin Lander";
        internal const string SpawnBelowZeroRecordingId = "spawn-below-zero-a";
        internal const double SpawnBelowZeroLat = 35.34;
        internal const double SpawnBelowZeroLon = -76.64;
        /// <summary>Below every ground height of the Mun, so the landed floor always answers.</summary>
        internal const double SpawnBelowZeroAlt = -9000.0;
        internal const int MunFlightGlobalsIndex = 2;
        internal const double SpawnBelowZeroStartOffsetSeconds = 60.0;
        internal const double SpawnBelowZeroWindowSeconds = 600.0;

        internal static RecordingBuilder SpawnBelowZeroRecording(double baseUT)
        {
            const string id = SpawnBelowZeroRecordingId;
            double t0 = baseUT + SpawnBelowZeroStartOffsetSeconds;
            double tEnd = t0 + SpawnBelowZeroWindowSeconds;
            var b = new RecordingBuilder(SpawnBelowZeroVesselName)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                .WithRecordingGroup("Synthetic");
            b.AddPoint(t0, SpawnBelowZeroLat, SpawnBelowZeroLon, SpawnBelowZeroAlt + 20.0, "Mun");
            b.AddPoint((t0 + tEnd) * 0.5, SpawnBelowZeroLat, SpawnBelowZeroLon, SpawnBelowZeroAlt + 2.0, "Mun");
            b.AddPoint(tEnd, SpawnBelowZeroLat, SpawnBelowZeroLon, SpawnBelowZeroAlt, "Mun");
            b.WithTerminalState((int)TerminalState.Landed);
            b.WithTerminalPosition("Mun", SpawnBelowZeroLat, SpawnBelowZeroLon, SpawnBelowZeroAlt);
            b.WithTerrainHeightAtEnd(SpawnBelowZeroAlt - 2.0);
            b.WithGhostVisualSnapshot(SpawnBelowZeroShip());
            b.WithVesselSnapshot(SpawnBelowZeroShip());
            return b;
        }

        private static VesselSnapshotBuilder SpawnBelowZeroShip() =>
            VesselSnapshotBuilder.FlatProbeLander(SpawnBelowZeroVesselName,
                    pid: ScenarioWriter.DeriveVesselPersistentId(SpawnBelowZeroRecordingId))
                .WithLaunchGuid(ScenarioWriter.DeriveVesselLaunchGuid(SpawnBelowZeroRecordingId))
                .AsLanded(SpawnBelowZeroLat, SpawnBelowZeroLon, SpawnBelowZeroAlt, MunFlightGlobalsIndex);

        [Theory]
        [InlineData(-310.0, true)]
        [InlineData(0.0, false)]
        public void SpawnBelowZero_TheGroundReadDecidesTheHeightAndTheLanesLine(double groundRead, bool matches)
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            try
            {
                Recording rec = MaterializeSpawnSafetyRecording(
                    SpawnBelowZeroRecording(21.16), SpawnBelowZeroRecordingId);
                Assert.Equal(TerminalState.Landed, rec.TerminalStateValue);
                Assert.Equal("Mun", rec.TerminalPosition.Value.body);
                Assert.Equal("2", rec.VesselSnapshot.GetNode("ORBIT").GetValue("REF"));

                VesselSpawner.SpawnCoordinateSource source = VesselSpawner.SelectSpawnCoordinates(
                    rec, rec.Points[rec.Points.Count - 1], out string body, out _, out _, out double alt);
                Assert.Equal(VesselSpawner.SpawnCoordinateSource.Snapshot, source);
                Assert.Equal("Mun", body);
                double put = VesselSpawner.ClampAltitudeForLanded(alt, groundRead, 0, rec.VesselName);
                Assert.Equal(groundRead + 2.0, put);

                string spec = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", "..", "..", "..", "..", "harness", "scenarios",
                    "TSS-4-lander-below-zero-altitude-ground.toml"));
                Match pin = Regex.Match(spec, "\"(Clamped altitude for LANDED spawn [^\\r\\n]*)\",");
                Assert.True(pin.Success, "the lane pins the clamp line");
                string line = Assert.Single(logLines, l => l.Contains("Clamped altitude for LANDED spawn"));
                Assert.Equal(matches, Regex.IsMatch(line, pin.Groups[1].Value.Replace("\\\\", "\\")));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        /// <summary>
        /// Injects the <c>spawn-below-zero</c> preset behind <c>TSS-4</c>:
        /// <see cref="SpawnBelowZeroRecording"/> as one committed single-recording tree, no
        /// RewindPoint sidecar. Same env contract and guarded purge as every sibling injector.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("spawn-below-zero-fixture")]
        public void InjectSpawnBelowZero()
        {
            InjectSingleSubjectPreset("spawn-below-zero-fixture",
                (writer, baseUT) => writer.AddRecordingAsTree(SpawnBelowZeroRecording(baseUT)),
                content =>
                {
                    Assert.Contains("vesselName = " + SpawnBelowZeroVesselName, content);
                    Assert.Contains(SpawnBelowZeroRecordingId, content);
                });
        }

        // ----- landed-piece-no-sample: a dropped piece that kept no ground sample -----
        //
        // The subject of TSS-5 (todo LANDED-SPAWN-HANGS-IN-THE-AIR). One committed
        // single-recording tree, "Dropped Stage", Landed 310 m from the launch pad. Spot, height
        // and stored ground height are those of the stage lane KSS-1 dropped there (2026-12-26_1748),
        // whose stored ground height is the one the end spawn read, so the lane knows the ground.
        // No point carries a ground clearance: that stage left physics range 0.7 s after it landed.

        internal const string LandedPieceVesselName = "Dropped Stage";
        internal const string LandedPieceRecordingId = "landed-piece-no-sample-a";
        internal const double LandedPieceLat = -0.0869510456698222;
        internal const double LandedPieceLon = -74.528141744227369;
        internal const double LandedPieceAlt = 63.907537650782615;
        internal const double LandedPieceGroundAtEnd = 63.32245324307587;
        internal const double LandedPieceStartOffsetSeconds = 60.0;
        internal const double LandedPieceWindowSeconds = 60.0;

        internal static RecordingBuilder LandedPieceRecording(double baseUT)
        {
            const string id = LandedPieceRecordingId;
            double t0 = baseUT + LandedPieceStartOffsetSeconds;
            double tEnd = t0 + LandedPieceWindowSeconds;
            var b = new RecordingBuilder(LandedPieceVesselName)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                .WithRecordingGroup("Synthetic");
            b.AddPoint(t0, LandedPieceLat, LandedPieceLon, LandedPieceAlt + 200.0);
            b.AddPoint((t0 + tEnd) * 0.5, LandedPieceLat, LandedPieceLon, LandedPieceAlt + 100.0);
            b.AddPoint(tEnd, LandedPieceLat, LandedPieceLon, LandedPieceAlt);
            b.WithTerminalState((int)TerminalState.Landed);
            b.WithTerminalPosition("Kerbin", LandedPieceLat, LandedPieceLon, LandedPieceAlt);
            b.WithTerrainHeightAtEnd(LandedPieceGroundAtEnd);
            b.WithGhostVisualSnapshot(LandedPieceShip());
            b.WithVesselSnapshot(LandedPieceShip());
            return b;
        }

        private static VesselSnapshotBuilder LandedPieceShip() =>
            VesselSnapshotBuilder.FlatProbeLander(LandedPieceVesselName,
                    pid: ScenarioWriter.DeriveVesselPersistentId(LandedPieceRecordingId))
                .WithLaunchGuid(ScenarioWriter.DeriveVesselLaunchGuid(LandedPieceRecordingId))
                .AsLanded(LandedPieceLat, LandedPieceLon, LandedPieceAlt);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void LandedPiece_KeepsItsHeightAndPrintsTheLanesLine(bool groundStored)
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            try
            {
                Recording rec = MaterializeSpawnSafetyRecording(
                    LandedPieceRecording(21.16), LandedPieceRecordingId);
                Assert.Equal(TerminalState.Landed, rec.TerminalStateValue);
                Assert.All(rec.Points, p => Assert.True(double.IsNaN(p.recordedGroundClearance)));
                if (!groundStored) // As every build before the fix read it.
                    rec.TerrainHeightAtEnd = double.NaN;

                VesselSpawner.SelectSpawnCoordinates(rec, rec.Points[rec.Points.Count - 1],
                    out _, out double lat, out double lon, out double alt);
                double put = VesselSpawner.ClampAltitudeForLanded(alt, LandedPieceGroundAtEnd, 0, rec.VesselName,
                    VesselSpawner.ResolveRecordedRestClearance(rec, lat, lon, alt));
                Assert.Equal(groundStored ? LandedPieceAlt : LandedPieceGroundAtEnd + 2.0, put, 6);

                string spec = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", "..", "..", "..", "..", "harness", "scenarios",
                    "TSS-5-dropped-piece-keeps-its-height.toml"));
                Match keeps = Regex.Match(spec, "\"(LANDED spawn [^\\r\\n]*keeps its recorded height[^\\r\\n]*)\",");
                Match raised = Regex.Match(spec, "\"(Clamped altitude for LANDED spawn [^\\r\\n]*)\",");
                Assert.True(keeps.Success && raised.Success, "the lane pins both height lines");
                string line = Assert.Single(logLines, l => l.Contains("LANDED spawn #0 (Dropped Stage)"));
                Assert.Equal(groundStored, Regex.IsMatch(line, keeps.Groups[1].Value.Replace("\\\\", "\\")));
                Assert.Equal(!groundStored, Regex.IsMatch(line, raised.Groups[1].Value.Replace("\\\\", "\\")));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        /// <summary>
        /// Injects the <c>landed-piece-no-sample</c> preset behind <c>TSS-5</c>:
        /// <see cref="LandedPieceRecording"/> as one committed single-recording tree, no
        /// RewindPoint sidecar. Same env contract and guarded purge as every sibling injector.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("landed-piece-no-sample-fixture")]
        public void InjectLandedPieceNoSample()
        {
            InjectSingleSubjectPreset("landed-piece-no-sample-fixture",
                (writer, baseUT) => writer.AddRecordingAsTree(LandedPieceRecording(baseUT)),
                content =>
                {
                    Assert.Contains("vesselName = " + LandedPieceVesselName, content);
                    Assert.Contains(LandedPieceRecordingId, content);
                    Assert.Contains("terrainHeightAtEnd", content);
                    Assert.Contains("TERMINAL_POSITION", content);
                });
        }

        /// <summary>Injects <see cref="DepotDockedElsewhereFixture"/> (the <c>depot-docked-elsewhere</c> preset behind
        /// <c>CI-16</c>): two committed trees, authored on eva2-lko-crewed's orbit, so any other clock is refused.</summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("depot-docked-elsewhere-fixture")]
        public void InjectDepotDockedElsewhere()
        {
            InjectSingleSubjectPreset("depot-docked-elsewhere-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - DepotDockedElsewhereFixture.HostSaveUT) < 1e-3, "another host: UT "
                        + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    DepotDockedElsewhereFixture.PopulateWriter(writer);
                },
                content =>
                {
                    Assert.Contains("vesselName = " + DepotDockedElsewhereFixture.DepotName, content);
                    Assert.Contains(DepotDockedElsewhereFixture.JoinedId, content);
                });
        }

        // ----- resumed-spawn-dock (CI-14) and hold-copy-refly (CI-15): DriftDockPresets -----

        /// <summary>
        /// Injects the <c>resumed-spawn-dock</c> preset behind <c>CI-14</c>
        /// (<see cref="DriftDockPresets.PopulateResumedSpawnDock"/>), then turns the save's CommNet
        /// on. Authored on dkn-drift-dock-lko's ships, so any other clock is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("resumed-spawn-dock-fixture")]
        public void InjectResumedSpawnDock()
        {
            InjectSingleSubjectPreset("resumed-spawn-dock-fixture",
                (writer, baseUT) =>
                {
                    AssertDriftDockHost(baseUT);
                    DriftDockPresets.PopulateResumedSpawnDock(writer);
                },
                content =>
                {
                    Assert.Contains("vesselName = " + DriftDockPresets.TugName, content);
                    Assert.Contains("to = " + DriftDockPresets.OriginalLaunchGuid, content);
                    Assert.Contains("pid = " + DriftDockPresets.TugGuid, content);
                });

            string saveDir = Path.Combine(ResolveKspRoot(), "saves",
                System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME") ?? "resumed-spawn-dock-fixture");
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE") ?? "1.sfs";
            foreach (string file in new[] { "persistent.sfs", targetSave }.Distinct())
            {
                string savePath = Path.Combine(saveDir, file);
                if (File.Exists(savePath))
                    File.WriteAllText(savePath, DriftDockPresets.EnableCommNet(File.ReadAllText(savePath)));
            }
        }

        /// <summary>
        /// Injects the <c>hold-copy-refly</c> preset behind <c>CI-15</c>
        /// (<see cref="DriftDockPresets.PopulateHoldCopyReFly"/>): the split tree and its rewind
        /// point, whose quicksave must hold the host's own tug.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("hold-copy-refly-fixture")]
        public void InjectHoldCopyReFly()
        {
            InjectSingleSubjectPreset("hold-copy-refly-fixture",
                (writer, baseUT) =>
                {
                    AssertDriftDockHost(baseUT);
                    DriftDockPresets.PopulateHoldCopyReFly(writer);
                },
                content => Assert.Contains("rewindPointId = " + DriftDockPresets.RewindPointId, content));

            string rpSidecar = Path.Combine(ResolveKspRoot(), "saves",
                System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME") ?? "hold-copy-refly-fixture",
                "Parsek", "RewindPoints", DriftDockPresets.RewindPointId + ".sfs");
            Assert.True(File.Exists(rpSidecar), "rewind point quicksave missing: " + rpSidecar);
            Assert.Contains(DriftDockPresets.TugGuid, File.ReadAllText(rpSidecar));
        }

        private static void AssertDriftDockHost(double baseUT) =>
            Assert.True(Math.Abs(baseUT - DriftDockPresets.HostSaveUT) < 1e-3,
                "this preset is authored on dkn-drift-dock-lko (UT="
                + DriftDockPresets.HostSaveUT.ToString("R", CultureInfo.InvariantCulture)
                + "); the target save reads UT=" + baseUT.ToString("R", CultureInfo.InvariantCulture));

        // ----- ksc-missing-part-loop: a looped craft made only of a part no install has -----
        //
        // The subject of KSG-1 (todo PAT-4). Two committed single-recording trees beside the
        // Launch Pad, each 8 s long and looped every 10 s: "Removed Mod Probe", whose one part has
        // a name no part config has, so its ghost can never be built, and "Ordinary Probe", which
        // builds. Neither carries an end snapshot, so no real vessel comes of the first runs.

        internal const string KscMissingPartLoopVesselName = "Removed Mod Probe";
        internal const string KscMissingPartLoopRecordingId = "ksc-missing-part-loop-a";
        internal const string KscOrdinaryLoopVesselName = "Ordinary Probe";
        internal const string KscOrdinaryLoopRecordingId = "ksc-missing-part-loop-b";
        internal const double KscMissingPartLoopDurationSeconds = 8.0;
        internal const double KscMissingPartLoopPeriodSeconds = 10.0;
        internal const double KscMissingPartLoopLat = -0.0900;
        internal const double KscOrdinaryLoopLat = -0.0871;
        internal const double KscMissingPartLoopLon = -74.5477;

        internal static RecordingBuilder KscMissingPartLoopRecording(double baseUT)
            => KscLoopedProbe(baseUT, KscMissingPartLoopRecordingId, KscMissingPartLoopVesselName,
                KscMissingPartLoopLat, ship => ship.AddPart(SpawnMissingPartPartName));

        internal static RecordingBuilder KscOrdinaryLoopRecording(double baseUT)
            => KscLoopedProbe(baseUT, KscOrdinaryLoopRecordingId, KscOrdinaryLoopVesselName,
                KscOrdinaryLoopLat, null);

        private static RecordingBuilder KscLoopedProbe(
            double baseUT, string id, string vesselName, double lat, Action<VesselSnapshotBuilder> onlyParts)
        {
            double t0 = baseUT + SpawnControlTargetStartOffsetSeconds;
            double tEnd = t0 + KscMissingPartLoopDurationSeconds;
            var b = new RecordingBuilder(vesselName)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithSegmentPhase("surface")
                .WithLoopPlayback(true, KscMissingPartLoopPeriodSeconds)
                .WithRecordingGroup("Synthetic");
            for (int i = 0; i <= 8; i++)
                b.AddPoint(t0 + i * (KscMissingPartLoopDurationSeconds / 8), lat,
                    KscMissingPartLoopLon, SpawnControlTargetAlt);
            b.AddTrackSection(
                SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute,
                TrackSectionSource.Active, t0, tEnd, sampleRateHz: 1.0f);
            b.WithTerminalState((int)TerminalState.Landed);
            b.WithTerrainHeightAtEnd(SpawnControlTargetAlt - 2.0);
            uint pid = ScenarioWriter.DeriveVesselPersistentId(id);
            VesselSnapshotBuilder ship = onlyParts == null
                ? VesselSnapshotBuilder.ProbeShip(vesselName, pid: pid)
                : new VesselSnapshotBuilder().WithName(vesselName).WithPersistentId(pid);
            onlyParts?.Invoke(ship);
            b.WithGhostVisualSnapshot(ship
                .WithLaunchGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                .AsLanded(lat, KscMissingPartLoopLon, SpawnControlTargetAlt));
            return b;
        }

        [Fact]
        public void KscMissingPartLoop_OneProbeCannotBeBuilt_BothLoopWithAGap_AndTheLaneReadsTheProductsLine()
        {
            const double saveUT = 21.16;
            Recording gone = MaterializeSpawnSafetyRecording(
                KscMissingPartLoopRecording(saveUT), KscMissingPartLoopRecordingId);
            Recording ordinary = MaterializeSpawnSafetyRecording(
                KscOrdinaryLoopRecording(saveUT), KscOrdinaryLoopRecordingId);

            ConfigNode part = Assert.Single(gone.GhostVisualSnapshot.GetNodes("PART"));
            Assert.Equal(SpawnMissingPartPartName, part.GetValue("name"));
            Assert.DoesNotContain(ordinary.GhostVisualSnapshot.GetNodes("PART"),
                p => p.GetValue("name") == SpawnMissingPartPartName);
            foreach (Recording rec in new[] { gone, ordinary })
            {
                Assert.Null(rec.VesselSnapshot);
                Assert.True(GhostPlaybackEngine.ShouldLoopPlayback(rec));
                Assert.True(ParsekKSC.ShouldShowInKSC(rec));
                double duration = GhostPlaybackEngine.EffectiveLoopDuration(rec);
                Assert.Equal(KscMissingPartLoopDurationSeconds, duration, 3);
                Assert.False(GhostPlaybackLogic.IsOverlapLoop(KscMissingPartLoopPeriodSeconds, duration));
            }

            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            try
            {
                ParsekKSC.RememberFailedKscGhostBuild(new PlaybackEntryFailurePause(), 0, gone, 3);
                string spec = File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", "..", "..", "..", "..", "harness", "scenarios",
                    "KSG-1-looped-craft-of-a-missing-part.toml"));
                Match pin = Regex.Match(spec, "\"(Ghost #[^\r\n]*its build made no ghost[^\r\n]*)\",");
                Assert.True(pin.Success, "the lane pins the memo's line");
                Assert.Matches(pin.Groups[1].Value.Replace("\\\\", "\\"), Assert.Single(logLines));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        /// <summary>
        /// Injects the <c>ksc-missing-part-loop</c> preset behind <c>KSG-1</c>:
        /// <see cref="KscMissingPartLoopRecording"/> and <see cref="KscOrdinaryLoopRecording"/> as two
        /// committed single-recording trees, no RewindPoint sidecar. Same env contract and guarded
        /// purge as every sibling injector.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("ksc-missing-part-loop-fixture")]
        public void InjectKscMissingPartLoop()
        {
            InjectSingleSubjectPreset("ksc-missing-part-loop-fixture",
                (writer, baseUT) => writer
                    .AddRecordingAsTree(KscMissingPartLoopRecording(baseUT))
                    .AddRecordingAsTree(KscOrdinaryLoopRecording(baseUT)),
                content =>
                {
                    Assert.Contains("vesselName = " + KscMissingPartLoopVesselName, content);
                    Assert.Contains("vesselName = " + KscOrdinaryLoopVesselName, content);
                    Assert.Contains("loopPlayback = True", content);
                });
        }

        // ----- future-recording-map: one recording that starts well after the save's clock -----
        //
        // The subject of FRM-1-future-recording-draws-nothing-early (todo
        // MAP-FUTURE-RECORDING-PATH-DRAWN-EARLY). ONE committed, NON-looped single-recording
        // tree that opens FutureRecordingMapStartOffsetSeconds after the host save's clock: an
        // Orbit-1-shaped ascent from the KSC (eleven flat points, no TrackSections, so the
        // polyline builder makes one ascent leg) and one Kerbin orbit segment after it. Load
        // gives that segment an OrbitalCheckpoint section (boring), so the load-time
        // TrimBoringTail pass would cut the whole recording back to its second point; one
        // ControllerChange SegmentEvent at the orbit's end (no ghost rebuild) is the last
        // interesting UT, so the trim skips it (`buffer-not-met`) and the orbit stays. While the clock is before its start the
        // recording has no ghost, so the map / Tracking Station must draw none of its path;
        // before the fix the forward render run painted the ascent leg from load on.

        internal const string FutureRecordingMapVesselName = "FRM Future Orbiter";
        internal const string FutureRecordingMapRecordingId = "frm-future-orbiter";
        /// <summary>The recording opens this long after the save's clock.</summary>
        internal const double FutureRecordingMapStartOffsetSeconds = 600.0;
        /// <summary>The ascent (the one non-orbital leg) lasts this long; the orbit follows.</summary>
        internal const double FutureRecordingMapAscentSeconds = 500.0;
        internal const double FutureRecordingMapOrbitSeconds = 2500.0;

        internal static RecordingBuilder FutureRecordingMapRecording(double baseUT)
        {
            string id = FutureRecordingMapRecordingId;
            string name = FutureRecordingMapVesselName;
            double t = baseUT + FutureRecordingMapStartOffsetSeconds;
            var b = new RecordingBuilder(name)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                .WithRecordingGroup("Synthetic");
            double lat = -0.0972;
            double lon = -74.5575;
            b.AddPoint(t,       lat,         lon,        77,    rotZ: 0f,     rotW: 1f);
            b.AddPoint(t + 50,  lat,         lon + 0.005, 5000, rotZ: 0.131f, rotW: 0.991f);
            b.AddPoint(t + 100, lat + 0.005, lon + 0.02, 15000, rotZ: 0.259f, rotW: 0.966f);
            b.AddPoint(t + 150, lat + 0.01,  lon + 0.05, 30000, rotZ: 0.383f, rotW: 0.924f);
            b.AddPoint(t + 200, lat + 0.015, lon + 0.1,  45000, rotZ: 0.500f, rotW: 0.866f);
            b.AddPoint(t + 250, lat + 0.02,  lon + 0.16, 58000, rotZ: 0.588f, rotW: 0.809f);
            b.AddPoint(t + 300, lat + 0.025, lon + 0.24, 68000, rotZ: 0.643f, rotW: 0.766f);
            b.AddPoint(t + 350, lat + 0.03,  lon + 0.34, 75000, rotZ: 0.683f, rotW: 0.731f);
            b.AddPoint(t + 400, lat + 0.035, lon + 0.46, 79000, rotZ: 0.700f, rotW: 0.714f);
            b.AddPoint(t + 450, lat + 0.04,  lon + 0.55, 80000, rotZ: 0.707f, rotW: 0.707f);
            b.AddPoint(t + FutureRecordingMapAscentSeconds,
                lat + 0.045, lon + 0.60, 80000, rotZ: 0.707f, rotW: 0.707f);

            double segStart = t + FutureRecordingMapAscentSeconds;
            double segEnd = segStart + FutureRecordingMapOrbitSeconds;
            b.AddOrbitSegment(segStart, segEnd,
                inc: 28.5, ecc: 0.001, sma: 700000,
                lan: 90, argPe: 45, mna: 0, epoch: segStart,
                body: "Kerbin",
                ofrY: 1f);
            b.AddSegmentEvent(SegmentEventType.ControllerChange, segEnd, "frm-keep-orbit-tail");
            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit("Kerbin", 700000, 0.001, 28.5, 90, 45, 0, segStart);

            uint pid = ScenarioWriter.DeriveVesselPersistentId(id);
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(id);
            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.ProbeShip(name, pid: pid)
                    .WithLaunchGuid(guid)
                    .AsOrbiting(sma: 700000, ecc: 0.001, inc: 28.5,
                        lan: 90, argPe: 45, mna: 0, epoch: segStart));
            b.WithVesselSnapshot(
                VesselSnapshotBuilder.ProbeShip(name, pid: pid)
                    .WithLaunchGuid(guid)
                    .AsOrbiting(sma: 700000, ecc: 0.001, inc: 28.5,
                        lan: 90, argPe: 45, mna: 0, epoch: segStart));
            return b;
        }

        // The preset's shape is the one the guard is about: an ascent leg the polyline builder
        // draws, an orbit segment that gives the forward window an element, a run refused while
        // the clock is before the start and granted once the ghost is on the ascent leg.
        [Fact]
        public void FutureRecordingMap_DrawsNoRunBeforeItsStartAndOneAfter()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            try
            {
                const double saveUT = 21.16;
                Recording rec = MaterializeSpawnSafetyRecording(
                    FutureRecordingMapRecording(saveUT), FutureRecordingMapRecordingId);
                Assert.Equal(saveUT + FutureRecordingMapStartOffsetSeconds, rec.StartUT, 6);
                Assert.False(rec.LoopPlayback);
                Assert.Single(rec.OrbitSegments);

                // What a load does to it: the orbit segment gains its checkpoint section, and
                // the load-time tail trim must leave the recording whole.
                OrbitSegmentCheckpointBridge.EnsureCheckpointSectionsForTopLevelOrbitSegments(
                    rec, markDirty: false);
                Assert.NotEmpty(rec.TrackSections);
                double endBefore = rec.EndUT;
                Assert.False(RecordingOptimizer.TrimBoringTail(rec, new List<Recording> { rec }));
                Assert.Equal(endBefore, rec.EndUT, 6);
                Assert.Single(rec.OrbitSegments);

                var legs = Parsek.Display.GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);
                Assert.Single(legs);
                Assert.Equal(rec.StartUT, legs[0].startUT, 6);

                // The lane's first window: the clock just after load, 580 s before the start.
                var before = Parsek.ForwardRenderWindow.ComputeForwardWindow(
                    rec.OrbitSegments, saveUT + 20.0, muByBody: _ => 3.5316e12,
                    dataEndUT: rec.EndUT, dataStartUT: rec.StartUT);
                Assert.Equal(Parsek.ForwardRenderWindow.ForwardStopReason.BeforeDataStart,
                    before.Reason);
                Assert.False(before.HasForwardRange);

                // The lane's second window: the ghost on its ascent leg.
                var after = Parsek.ForwardRenderWindow.ComputeForwardWindow(
                    rec.OrbitSegments, rec.StartUT + 80.0, muByBody: _ => 3.5316e12,
                    dataEndUT: rec.EndUT, dataStartUT: rec.StartUT);
                Assert.True(after.HasForwardRange);
                Assert.Equal(double.NegativeInfinity, after.RunStartUT);
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        /// <summary>
        /// Injects the <c>future-recording-map</c> preset behind
        /// <c>FRM-1-future-recording-draws-nothing-early</c>: <see cref="FutureRecordingMapRecording"/>
        /// as one committed single-recording tree, no RewindPoint sidecar. The clock is read off
        /// the target save (<c>gloops-airshow</c>, UT 21.16).
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("future-recording-map-fixture")]
        public void InjectFutureRecordingMap()
        {
            InjectSingleSubjectPreset("future-recording-map-fixture",
                (writer, baseUT) => writer.AddRecordingAsTree(FutureRecordingMapRecording(baseUT)),
                content =>
                {
                    Assert.Contains("vesselName = " + FutureRecordingMapVesselName, content);
                    Assert.Contains(FutureRecordingMapRecordingId, content);
                });
        }

        // ----- passed-segments-map: a ghost that leaves its parking orbit for a high orbit -----
        //
        // The subject of FRM-2-map-draws-no-passed-segments (todo MAP-PASSED-SEGMENTS-DRAWN, the
        // owner's Steam playtest 2026-12-01: "Minmus III - SPL" on its transfer still drew the
        // parking-orbit arcs it had left). ONE committed, NON-looped single-recording tree opening
        // PassedSegmentsMapStartOffsetSeconds after the host save's clock: a short KSC ascent
        // (one polyline leg), two PARTIAL parking-orbit arcs, the long transfer arc and one more
        // partial arc after it, all Kerbin, contiguous and none a full revolution, so nothing
        // bounds the render run behind the icon. With the ghost on the transfer arc the map must
        // draw that arc (stock) and the one ahead of it, never the two parking arcs behind it.
        // One ControllerChange SegmentEvent at the end keeps the load-time tail trim off.

        internal const string PassedSegmentsMapVesselName = "FRM Passed Orbits";
        internal const string PassedSegmentsMapRecordingId = "frm-passed-orbits";
        internal const double PassedSegmentsMapStartOffsetSeconds = 60.0;
        internal const double PassedSegmentsMapAscentSeconds = 200.0;
        /// <summary>Each parking arc lasts this long (well under the ~1960 s LKO period).</summary>
        internal const double PassedSegmentsMapParkingArcSeconds = 300.0;
        /// <summary>The transfer arc and the arc after it last this long each.</summary>
        internal const double PassedSegmentsMapHighArcSeconds = 900.0;

        internal static RecordingBuilder PassedSegmentsMapRecording(double baseUT)
        {
            string id = PassedSegmentsMapRecordingId;
            string name = PassedSegmentsMapVesselName;
            double t = baseUT + PassedSegmentsMapStartOffsetSeconds;
            var b = new RecordingBuilder(name)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                .WithRecordingGroup("Synthetic");
            double lat = -0.0972;
            double lon = -74.5575;
            b.AddPoint(t,       lat,         lon,         77,    rotZ: 0f,     rotW: 1f);
            b.AddPoint(t + 40,  lat,         lon + 0.005, 8000,  rotZ: 0.131f, rotW: 0.991f);
            b.AddPoint(t + 80,  lat + 0.005, lon + 0.03,  25000, rotZ: 0.259f, rotW: 0.966f);
            b.AddPoint(t + 120, lat + 0.01,  lon + 0.08,  45000, rotZ: 0.500f, rotW: 0.866f);
            b.AddPoint(t + 160, lat + 0.02,  lon + 0.20,  65000, rotZ: 0.643f, rotW: 0.766f);
            b.AddPoint(t + PassedSegmentsMapAscentSeconds,
                lat + 0.03, lon + 0.35, 80000, rotZ: 0.707f, rotW: 0.707f);

            double a0 = t + PassedSegmentsMapAscentSeconds;
            double a1 = a0 + PassedSegmentsMapParkingArcSeconds;
            double a2 = a1 + PassedSegmentsMapParkingArcSeconds;
            double a3 = a2 + PassedSegmentsMapHighArcSeconds;
            double a4 = a3 + PassedSegmentsMapHighArcSeconds;
            b.AddOrbitSegment(a0, a1, inc: 28.5, ecc: 0.001, sma: 700000,
                lan: 90, argPe: 45, mna: 0, epoch: a0, body: "Kerbin", ofrY: 1f);
            b.AddOrbitSegment(a1, a2, inc: 28.5, ecc: 0.02, sma: 720000,
                lan: 90, argPe: 60, mna: 1.0, epoch: a1, body: "Kerbin", ofrY: 1f);
            b.AddOrbitSegment(a2, a3, inc: 28.5, ecc: 0.9, sma: 8000000,
                lan: 90, argPe: 80, mna: 0, epoch: a2, body: "Kerbin", ofrY: 1f);
            b.AddOrbitSegment(a3, a4, inc: 28.5, ecc: 0.88, sma: 8200000,
                lan: 90, argPe: 80, mna: 0.4, epoch: a3, body: "Kerbin", ofrY: 1f);
            b.AddSegmentEvent(SegmentEventType.ControllerChange, a4, "frm2-keep-orbit-tail");
            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit("Kerbin", 8200000, 0.88, 28.5, 90, 80, 0.4, a3);

            uint pid = ScenarioWriter.DeriveVesselPersistentId(id);
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(id);
            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.ProbeShip(name, pid: pid)
                    .WithLaunchGuid(guid)
                    .AsOrbiting(sma: 8200000, ecc: 0.88, inc: 28.5,
                        lan: 90, argPe: 80, mna: 0.4, epoch: a3));
            b.WithVesselSnapshot(
                VesselSnapshotBuilder.ProbeShip(name, pid: pid)
                    .WithLaunchGuid(guid)
                    .AsOrbiting(sma: 8200000, ecc: 0.88, inc: 28.5,
                        lan: 90, argPe: 80, mna: 0.4, epoch: a3));
            return b;
        }

        // The preset's shape is what the lane reads: after a load, four conics and one ascent leg
        // survive, no conic is a full revolution (so the run reaches back to -inf), and with the
        // head on the transfer arc the draw window selects no arc: the parking arcs are behind it
        // and the arc after it is a future orbit, drawn once the ghost is on it.
        [Fact]
        public void PassedSegmentsMap_HeadOnTransfer_DrawsNoOtherArc()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            try
            {
                const double saveUT = 21.16;
                Recording rec = MaterializeSpawnSafetyRecording(
                    PassedSegmentsMapRecording(saveUT), PassedSegmentsMapRecordingId);
                Assert.False(rec.LoopPlayback);
                Assert.Equal(4, rec.OrbitSegments.Count);

                OrbitSegmentCheckpointBridge.EnsureCheckpointSectionsForTopLevelOrbitSegments(
                    rec, markDirty: false);
                double endBefore = rec.EndUT;
                Assert.False(RecordingOptimizer.TrimBoringTail(rec, new List<Recording> { rec }));
                Assert.Equal(endBefore, rec.EndUT, 6);
                Assert.Equal(4, rec.OrbitSegments.Count);

                var legs = Parsek.Display.GhostTrajectoryPolylineRenderer.BuildLegsForRecording(rec);
                Assert.Single(legs);

                List<OrbitSegment> segs = TrajectoryMath.CoalesceSameOrbitFragments(rec.OrbitSegments);
                Assert.Equal(4, segs.Count);
                double headUT = segs[2].startUT + 300.0; // on the transfer arc
                var window = Parsek.ForwardRenderWindow.ComputeForwardWindow(
                    segs, headUT, muByBody: _ => 3.5316e12,
                    dataEndUT: rec.EndUT, dataStartUT: rec.StartUT);
                Assert.True(window.HasForwardRange);
                Assert.Equal(2, window.CurrentIndex);
                Assert.Equal(double.NegativeInfinity, window.RunStartUT);
                Assert.Equal(double.PositiveInfinity, window.StopUT);

                double drawFrom = Parsek.ForwardRenderWindow.ResolveDrawFromUT(window.RunStartUT, headUT);
                double drawStop = Parsek.Display.GhostTrajectoryPolylineRenderer.ResolveDrawStopUT(
                    segs, headUT, window.StopUT, surface: null);
                Assert.Equal(segs[3].startUT, drawStop, 6);
                List<int> arcs = Parsek.Display.GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                    segs, drawFrom, drawStop, headUT, surface: null);
                Assert.Empty(arcs);
                Assert.False(Parsek.Display.GhostTrajectoryPolylineRenderer.ShouldDrawForwardLeg(
                    legs[0].startUT, legs[0].endUT, drawFrom, drawStop, headUT));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        /// <summary>
        /// Injects the <c>passed-segments-map</c> preset behind
        /// <c>FRM-2-map-draws-no-passed-segments</c>: <see cref="PassedSegmentsMapRecording"/> as
        /// one committed single-recording tree, no RewindPoint sidecar. The clock is read off the
        /// target save (<c>gloops-airshow</c>, UT 21.16).
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("passed-segments-map-fixture")]
        public void InjectPassedSegmentsMap()
        {
            InjectSingleSubjectPreset("passed-segments-map-fixture",
                (writer, baseUT) => writer.AddRecordingAsTree(PassedSegmentsMapRecording(baseUT)),
                content =>
                {
                    Assert.Contains("vesselName = " + PassedSegmentsMapVesselName, content);
                    Assert.Contains(PassedSegmentsMapRecordingId, content);
                });
        }

        // ----- profile-sections-map: a Mun flight whose map line has one group per section -----
        //
        // The subject of FRM-3-map-lines-by-section (design-map-lines-by-section.md 7.3). ONE
        // committed, NON-looped single-recording tree opening ProfileSectionsMapStartOffsetSeconds
        // after the host save's clock (FRM-2's host, gloops-airshow, UT 21.16): an ascent (flat
        // points and two sections), a circularization burn, a Kerbin parking orbit stored over more
        // than one period, a plane-change burn, a SHORT second parking orbit stored over 1,200 s
        // (under its 1,958 s period), a transfer burn, the Kerbin transfer conic to the Mun's sphere
        // of influence, the Mun hyperbola, a capture burn at its periapsis and a Mun orbit stored
        // over more than one period, ending Orbiting. Every burn is an ExoPropulsive section sampled
        // every 5 s from the conic before into the conic after, with an engine ignition and shutdown event on
        // the snapshot's Spark (pid 101111), so the Profile reads each burn.
        //
        // The conics are placed, not arbitrary: the transfer's argument of periapsis (341.6 deg)
        // puts it at the stock Mun's sphere of influence (sma 12,000 km, mean anomaly 1.7 at
        // epoch 0) at ProfileSectionsMapSoiEntrySeconds, and the hyperbola is that crossing's
        // Mun-relative state (periapsis 346 km at ProfileSectionsMapMunPeriapsisSeconds), so
        // the icon meets the Mun where the map draws it. The parking orbits are phased to the
        // transfer burn and the plane change sits on the first orbit's node. The ascent is not
        // phased to the Space Center: its last point is the first parking conic's ground track
        // at 80 km. The cell ProfileSectionsMap_ProfileReadsTheIntendedSections reads the groups
        // the lane's marks assume; ProfileSectionsMap_ConicsMeetAtTheSoiChange the placement.

        internal const string ProfileSectionsMapVesselName = "FRM Profile Sections";
        internal const string ProfileSectionsMapRecordingId = "frm-profile-sections";
        internal const double ProfileSectionsMapStartOffsetSeconds = 60.0;
        // Section boundaries, seconds after the recording's start.
        internal const double ProfileSectionsMapAscentEnd = 180.0;
        internal const double ProfileSectionsMapCircEnd = 210.0;
        internal const double ProfileSectionsMapPlaneStart = 2500.0;
        internal const double ProfileSectionsMapPlaneEnd = 2530.0;
        internal const double ProfileSectionsMapTransferStart = 3730.0;
        internal const double ProfileSectionsMapTransferEnd = 3870.0;
        internal const double ProfileSectionsMapSoiEntrySeconds = 16697.1;
        internal const double ProfileSectionsMapMunPeriapsisSeconds = 21705.4;
        internal const double ProfileSectionsMapCaptureStart = 21690.4;
        internal const double ProfileSectionsMapCaptureEnd = 21720.4;
        internal const double ProfileSectionsMapEnd = 27720.4;
        internal const double ProfileSectionsMapParkingSma = 700000.0;
        internal const double ProfileSectionsMapTransferSma = 6600000.0;
        internal const double ProfileSectionsMapTransferArgPe = 341.6;
        internal const double ProfileSectionsMapHyperbolaSma = -465221.8;
        internal const double ProfileSectionsMapHyperbolaEcc = 1.744547;
        internal const double ProfileSectionsMapHyperbolaArgPe = 44.3837;
        internal const double ProfileSectionsMapMunOrbitSma = 349878.2;
        internal const uint ProfileSectionsMapEnginePid = 101111;

        internal static readonly TrajectoryMath.BoundaryFrame.BodyRotation ProfileSectionsMapKerbin =
            new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = "Kerbin", Radius = 600000.0, GravParameter = 3.5316e12,
                RotationPeriod = 21549.425, InitialRotationDeg = 90.0, Rotates = true,
            };
        internal static readonly TrajectoryMath.BoundaryFrame.BodyRotation ProfileSectionsMapMun =
            new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = "Mun", Radius = 200000.0, GravParameter = 6.5138398e10,
                RotationPeriod = 138984.38, InitialRotationDeg = 230.0, Rotates = true,
            };

        /// <summary>The preset's conics in order (absolute UTs from <paramref name="t0"/>, the
        /// recording's start): parking 1, parking 2, transfer, hyperbola, Mun orbit.</summary>
        internal static OrbitSegment[] ProfileSectionsMapConics(double t0)
        {
            double tEcc = 1.0 - ProfileSectionsMapParkingSma / ProfileSectionsMapTransferSma;
            return new[]
            {
                Conic(t0 + ProfileSectionsMapCircEnd, t0 + ProfileSectionsMapPlaneStart, "Kerbin",
                    ProfileSectionsMapParkingSma, 0.001, inc: 6.0, lan: 92.4846, argPe: 0.0,
                    mna: 5.170154, epoch: t0 + ProfileSectionsMapCircEnd),
                Conic(t0 + ProfileSectionsMapPlaneEnd, t0 + ProfileSectionsMapTransferStart, "Kerbin",
                    ProfileSectionsMapParkingSma, 0.001, inc: 0.0, lan: 0.0, argPe: 0.0,
                    mna: 1.662292, epoch: t0 + ProfileSectionsMapPlaneEnd),
                Conic(t0 + ProfileSectionsMapTransferEnd, t0 + ProfileSectionsMapSoiEntrySeconds, "Kerbin",
                    ProfileSectionsMapTransferSma, tEcc, inc: 0.0, lan: 0.0,
                    argPe: ProfileSectionsMapTransferArgPe, mna: 0.0, epoch: t0 + ProfileSectionsMapTransferEnd),
                Conic(t0 + ProfileSectionsMapSoiEntrySeconds, t0 + ProfileSectionsMapCaptureStart, "Mun",
                    ProfileSectionsMapHyperbolaSma, ProfileSectionsMapHyperbolaEcc, inc: 0.0, lan: 0.0,
                    argPe: ProfileSectionsMapHyperbolaArgPe, mna: 0.0,
                    epoch: t0 + ProfileSectionsMapMunPeriapsisSeconds),
                Conic(t0 + ProfileSectionsMapCaptureEnd, t0 + ProfileSectionsMapEnd, "Mun",
                    ProfileSectionsMapMunOrbitSma, 0.01, inc: 0.0, lan: 0.0,
                    argPe: ProfileSectionsMapHyperbolaArgPe, mna: 0.0,
                    epoch: t0 + ProfileSectionsMapMunPeriapsisSeconds),
            };
        }

        private static OrbitSegment Conic(double startUT, double endUT, string body, double sma, double ecc,
            double inc, double lan, double argPe, double mna, double epoch)
        {
            return new OrbitSegment
            {
                startUT = startUT, endUT = endUT, bodyName = body, semiMajorAxis = sma, eccentricity = ecc,
                inclination = inc, longitudeOfAscendingNode = lan, argumentOfPeriapsis = argPe,
                meanAnomalyAtEpoch = mna, epoch = epoch,
            };
        }

        /// <summary>The conic's body-fixed point at <paramref name="ut"/> (stored element frame,
        /// lowered with the body's stock rotation; <c>TrajectoryMath.BoundaryFrame</c>).</summary>
        internal static TrajectoryPoint ProfileSectionsMapConicPoint(OrbitSegment seg, double ut)
        {
            TrajectoryMath.BoundaryFrame.BodyRotation body =
                seg.bodyName == "Mun" ? ProfileSectionsMapMun : ProfileSectionsMapKerbin;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                seg, body.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit));
            orbit.GetStateAtUT(ut, out Vector3d pos, out Vector3d vel);
            Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                pos, body, ut, out double lat, out double lon, out double alt));
            return new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = seg.bodyName,
                rotation = Quaternion.identity, velocity = ProfileSectionsMapRecordedVelocity(vel),
            };
        }

        /// <summary>The velocity a recorder writes for a stored-frame (z polar) inertial
        /// velocity: Y-up world axes (<c>v.obt_velocity = orbit.vel.xzy</c>). The world yaw and
        /// the frame (inertial or surface-relative) are not stored; the reseed fits both from
        /// the point pair (<c>RecordedTailVelocityResolver</c>).</summary>
        internal static Vector3 ProfileSectionsMapRecordedVelocity(Vector3d storedFrameVelocity)
            => new Vector3((float)storedFrameVelocity.x, (float)storedFrameVelocity.z, (float)storedFrameVelocity.y);

        /// <summary>The stored-frame (inertial, z polar) position of a body-fixed point at
        /// <paramref name="ut"/>: the inverse of <c>TryStoredFrameToBodyFixed</c>.</summary>
        internal static Vector3d ProfileSectionsMapInertialPosition(double lat, double lon, double alt,
            TrajectoryMath.BoundaryFrame.BodyRotation body, double ut)
            => TrajectoryMath.BoundaryFrame.BodyFixedCartesian(lat,
                lon + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body, ut), alt, body.Radius);

        internal static RecordingBuilder ProfileSectionsMapRecording(double baseUT)
        {
            string id = ProfileSectionsMapRecordingId;
            string name = ProfileSectionsMapVesselName;
            double t0 = baseUT + ProfileSectionsMapStartOffsetSeconds;
            OrbitSegment[] c = ProfileSectionsMapConics(t0);
            var b = new RecordingBuilder(name)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                .WithRecordingGroup("Synthetic")
                .WithLaunchIdentity("LaunchPad");

            var sections = new List<TrackSection>();
            AddProfileSectionsMapFlightToTransfer(b, sections, c, t0);
            AddProfileSectionsMapBurn(b, sections, c[3], c[4], t0 + ProfileSectionsMapCaptureStart, t0 + ProfileSectionsMapCaptureEnd);

            // The conics as on-rails checkpoint sections; the flat points and orbit segments are
            // rebuilt from the sections at load, as from a recorder's.
            foreach (OrbitSegment s in c)
                sections.Add(ProfileSectionsMapOnRails(s));
            sections.Sort((x, y) => x.startUT.CompareTo(y.startUT));
            foreach (TrackSection sec in sections)
                b.AddTrackSection(sec);

            OrbitSegment last = c[c.Length - 1];
            b.AddSegmentEvent(SegmentEventType.ControllerChange, last.endUT, "frm3-keep-orbit-tail");
            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit("Mun", last.semiMajorAxis, last.eccentricity, last.inclination,
                last.longitudeOfAscendingNode, last.argumentOfPeriapsis, last.meanAnomalyAtEpoch, last.epoch);

            uint pid = ScenarioWriter.DeriveVesselPersistentId(id);
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(id);
            for (int k = 0; k < 2; k++)
            {
                VesselSnapshotBuilder snap = VesselSnapshotBuilder.FlatProbeLander(name, pid: pid)
                    .WithLaunchGuid(guid)
                    .AsOrbiting(sma: last.semiMajorAxis, ecc: last.eccentricity, inc: last.inclination,
                        lan: last.longitudeOfAscendingNode, argPe: last.argumentOfPeriapsis,
                        mna: last.meanAnomalyAtEpoch, epoch: last.epoch, refBody: 2);
                if (k == 0) b.WithGhostVisualSnapshot(snap);
                else b.WithVesselSnapshot(snap);
            }
            return b;
        }

        /// <summary>The flown (physics) part from the pad to the transfer burn's end: the ascent,
        /// the circularization, the plane change and the transfer burn.</summary>
        private static void AddProfileSectionsMapFlightToTransfer(
            RecordingBuilder b, List<TrackSection> sections, OrbitSegment[] c, double t0)
        {
            AddProfileSectionsMapFlightToParking(b, sections, c, t0);
            AddProfileSectionsMapBurn(b, sections, c[1], c[2], t0 + ProfileSectionsMapTransferStart, t0 + ProfileSectionsMapTransferEnd);
        }

        /// <summary>The same up to the plane change's end, on the second parking orbit.</summary>
        private static void AddProfileSectionsMapFlightToParking(
            RecordingBuilder b, List<TrackSection> sections, OrbitSegment[] c, double t0)
        {
            // Ascent: from the pad to the first parking conic's ground track at 80 km.
            TrajectoryPoint top = ProfileSectionsMapConicPoint(c[0], t0 + ProfileSectionsMapAscentEnd);
            double lat0 = -0.0972, lon0 = -74.5575;
            // Ascent nodes (rel s, altitude m); the path between them is a smooth (Catmull-Rom)
            // altitude with lat / lon linear in time, sampled every 5 s as a recorder samples.
            double[] ts = { 0, 40, 80, 120, 150, ProfileSectionsMapAscentEnd };
            double[] alts = { 77, 8000, 25000, 45000, 70000, 80000 };
            double dLon = TrajectoryMath.BoundaryFrame.WrapLongitudeDeg(top.longitude - lon0);
            Func<double, double> altAt = t =>
            {
                double tc = System.Math.Max(0.0, System.Math.Min(ProfileSectionsMapAscentEnd, t));
                int k = 0;
                while (k < ts.Length - 2 && tc > ts[k + 1]) k++;
                double h = ts[k + 1] - ts[k], u = (tc - ts[k]) / h;
                double m0 = k == 0 ? (alts[1] - alts[0]) / (ts[1] - ts[0])
                    : (alts[k + 1] - alts[k - 1]) / (ts[k + 1] - ts[k - 1]);
                double m1 = k + 2 >= ts.Length ? (alts[k + 1] - alts[k]) / h
                    : (alts[k + 2] - alts[k]) / (ts[k + 2] - ts[k]);
                double u2 = u * u, u3 = u2 * u;
                return (2 * u3 - 3 * u2 + 1) * alts[k] + (u3 - 2 * u2 + u) * h * m0
                    + (-2 * u3 + 3 * u2) * alts[k + 1] + (u3 - u2) * h * m1;
            };
            Func<double, Vector3d> ascentAt = t =>
            {
                double tc = System.Math.Max(0.0, System.Math.Min(ProfileSectionsMapAscentEnd, t));
                double ff = tc / ProfileSectionsMapAscentEnd;
                return ProfileSectionsMapInertialPosition(lat0 + (top.latitude - lat0) * ff, lon0 + dLon * ff,
                    altAt(tc), ProfileSectionsMapKerbin, t0 + t);
            };
            var atmo = new List<TrajectoryPoint>();
            var exo = new List<TrajectoryPoint>();
            for (double rel = 0; rel <= ProfileSectionsMapAscentEnd + 1e-6; rel += 5.0)
            {
                double f = rel / ProfileSectionsMapAscentEnd;
                double lo = System.Math.Max(0.0, rel - 0.5), hi = System.Math.Min(ProfileSectionsMapAscentEnd, rel + 0.5);
                Vector3d pLo = ascentAt(lo), pHi = ascentAt(hi);
                var p = new TrajectoryPoint
                {
                    ut = t0 + rel, latitude = lat0 + (top.latitude - lat0) * f,
                    longitude = lon0 + dLon * f,
                    altitude = altAt(rel), bodyName = "Kerbin", rotation = Quaternion.identity,
                    velocity = ProfileSectionsMapRecordedVelocity(new Vector3d(
                        (pHi.x - pLo.x) / (hi - lo), (pHi.y - pLo.y) / (hi - lo), (pHi.z - pLo.z) / (hi - lo))),
                };
                if (rel <= 150) atmo.Add(p);
                if (rel >= 150) exo.Add(p);
            }
            b.AddPartEvent(t0 + 1, ProfileSectionsMapEnginePid, (int)PartEventType.EngineIgnited,
                "liquidEngineMini.v2", 1f);
            b.AddPartEvent(t0 + 150, ProfileSectionsMapEnginePid, (int)PartEventType.EngineShutdown,
                "liquidEngineMini.v2", 0f);
            sections.Add(ProfileSectionsMapSection(SegmentEnvironment.Atmospheric, atmo));
            // Every split-rule version (1, 2 and 3 alike) cuts this ascent at the atmosphere exit
            // (persisted phase change at 150 s) into a second row with a fresh id, so no stamped
            // version keeps it one recording. The seam flag (read by the optimizer only, not by
            // the Profile or the map) keeps the lane's tree one recording, as 7.3 asks, so its
            // rec= pins name one id.
            TrackSection coast = ProfileSectionsMapSection(SegmentEnvironment.ExoBallistic, exo);
            coast.isBoundarySeam = true;
            sections.Add(coast);

            // Burns: points every 5 s blended from the conic before into the conic after, so the
            // ends lie on the conics (the map draws a burn's interior samples as its leg).
            AddProfileSectionsMapBurn(b, sections, c[0], c[0], t0 + ProfileSectionsMapAscentEnd, t0 + ProfileSectionsMapCircEnd);
            AddProfileSectionsMapBurn(b, sections, c[0], c[1], t0 + ProfileSectionsMapPlaneStart, t0 + ProfileSectionsMapPlaneEnd);
        }

        /// <summary>A conic flown on rails, as its checkpoint section.</summary>
        private static TrackSection ProfileSectionsMapOnRails(OrbitSegment s)
            => new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                source = TrackSectionSource.Checkpoint, startUT = s.startUT, endUT = s.endUT,
                frames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment> { s },
                minAltitude = float.NaN, maxAltitude = float.NaN, sampleRateHz = 0.1f,
            };

        private static TrackSection ProfileSectionsMapSection(SegmentEnvironment env, List<TrajectoryPoint> frames)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (TrajectoryPoint p in frames)
            {
                lo = System.Math.Min(lo, p.altitude);
                hi = System.Math.Max(hi, p.altitude);
            }
            return new TrackSection
            {
                environment = env, referenceFrame = ReferenceFrame.Absolute, source = TrackSectionSource.Active,
                startUT = frames[0].ut, endUT = frames[frames.Count - 1].ut, frames = frames,
                checkpoints = new List<OrbitSegment>(), minAltitude = (float)lo, maxAltitude = (float)hi,
                sampleRateHz = 1f,
            };
        }

        private static void AddProfileSectionsMapBurn(RecordingBuilder b, List<TrackSection> sections,
            OrbitSegment before, OrbitSegment after, double startUT, double endUT)
        {
            var frames = new List<TrajectoryPoint>();
            for (double ut = startUT; ut <= endUT + 1e-6; ut += 5.0)
            {
                double f = (ut - startUT) / (endUT - startUT);
                frames.Add(ProfileSectionsMapBlendPoint(before, after, System.Math.Min(ut, endUT), f, endUT - startUT));
            }
            sections.Add(ProfileSectionsMapSection(SegmentEnvironment.ExoPropulsive, frames));
            b.AddPartEvent(startUT, ProfileSectionsMapEnginePid, (int)PartEventType.EngineIgnited,
                "liquidEngineMini.v2", 1f);
            b.AddPartEvent(endUT, ProfileSectionsMapEnginePid, (int)PartEventType.EngineShutdown,
                "liquidEngineMini.v2", 0f);
        }

        /// <summary>The point <paramref name="f"/> of the way from <paramref name="before"/>'s
        /// position to <paramref name="after"/>'s at <paramref name="ut"/> (stored frame, both on
        /// one body), lowered to the body-fixed frame.</summary>
        private static TrajectoryPoint ProfileSectionsMapBlendPoint(OrbitSegment before, OrbitSegment after, double ut, double f,
            double duration)
        {
            TrajectoryMath.BoundaryFrame.BodyRotation body =
                before.bodyName == "Mun" ? ProfileSectionsMapMun : ProfileSectionsMapKerbin;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                before, body.GravParameter, out BallisticExtrapolator.TwoBodyOrbit a));
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                after, body.GravParameter, out BallisticExtrapolator.TwoBodyOrbit z));
            a.GetStateAtUT(ut, out Vector3d pa, out Vector3d va);
            z.GetStateAtUT(ut, out Vector3d pz, out Vector3d vz);
            var rel = new Vector3d(pa.x + (pz.x - pa.x) * f, pa.y + (pz.y - pa.y) * f, pa.z + (pz.z - pa.z) * f);
            // d/dt of the blend: the blended velocities plus the blend's own sweep from one
            // conic's position to the other's.
            double df = 1.0 / duration;
            var vel = new Vector3d(
                va.x + (vz.x - va.x) * f + (pz.x - pa.x) * df,
                va.y + (vz.y - va.y) * f + (pz.y - pa.y) * df,
                va.z + (vz.z - va.z) * f + (pz.z - pa.z) * df);
            Assert.True(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                rel, body, ut, out double lat, out double lon, out double alt));
            return new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = before.bodyName,
                rotation = Quaternion.identity, velocity = ProfileSectionsMapRecordedVelocity(vel),
            };
        }

        // The Profile reads the preset into the groups FRM-3's marks assume (7.3): the real
        // analyzer and the map's group build over the loaded recording (checkpoint sections
        // bridged as at load), not over a hand-built line, and the version-1 split rules leave it
        // one recording (no candidate), so the lane's injected tree is the line the cell reads.
        [Fact]
        public void ProfileSectionsMap_ProfileReadsTheIntendedSections()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            try
            {
                Recording rec = LoadedProfileSectionsMap(out double t0);
                Assert.Empty(RecordingOptimizer.FindSplitCandidatesForOptimizer(new List<Recording> { rec }));

                PhasePlan plan = MissionPhaseAnalyzerTests.Analyze(rec);
                RecordingSectionLine line = RecordingSections.LineOfPlan(rec.RecordingId, plan, "Kerbin", new[] { rec });
                MapLineGroup[] g = MapLineGroups.Build(line, RecordingOptimizer.StockBodyFacts, out string why);
                Assert.True(why == null, why + " " + MissionPhaseAnalyzerTests.Trace(plan));
                var got = new List<string>();
                foreach (MapLineGroup x in g)
                    got.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1} {2:F1} {3:F1}",
                        x.Rule, x.Body, x.StartUT - t0, x.EndUT - t0));
                string all = string.Join(" | ", got) + " :: " + MissionPhaseAnalyzerTests.Trace(plan);
                Assert.True(got.Count == 6, all);
                Assert.Equal("Launch Kerbin 0.0 " + ProfileSectionsMapCircEnd.ToString("F1", CultureInfo.InvariantCulture), got[0]);
                Assert.True(got[1] == "Orbit Kerbin 210.0 2530.0", all);
                Assert.True(got[2] == "Orbit Kerbin 2530.0 3730.0", all);
                Assert.True(got[3] == "Transfer Kerbin 3730.0 16697.1", all);
                Assert.True(got[4] == "Transfer Mun 16697.1 21720.4", all);
                Assert.True(got[5] == "Orbit Mun 21720.4 27720.4", all);
                Assert.True(g[1].HasStayElements && g[2].HasStayElements && g[5].HasStayElements, all);
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        // The placement (above): the transfer conic ends inside the Mun's sphere of influence at
        // the stock Mun's position, and the hyperbola starts there, so the icon does not jump at
        // the SOI change; every burn's points lie on the conics either side.
        [Fact]
        public void ProfileSectionsMap_ConicsMeetAtTheSoiChange()
        {
            double t0 = 21.16 + ProfileSectionsMapStartOffsetSeconds;
            OrbitSegment[] c = ProfileSectionsMapConics(t0);
            double ut = t0 + ProfileSectionsMapSoiEntrySeconds;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                c[2], ProfileSectionsMapKerbin.GravParameter, out BallisticExtrapolator.TwoBodyOrbit transfer));
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                c[3], ProfileSectionsMapMun.GravParameter, out BallisticExtrapolator.TwoBodyOrbit hyperbola));
            var mun = new OrbitSegment
            {
                bodyName = "Kerbin", semiMajorAxis = 12000000.0, eccentricity = 0.0, meanAnomalyAtEpoch = 1.7,
                epoch = 0.0, startUT = 0.0, endUT = 1e9,
            };
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                mun, ProfileSectionsMapKerbin.GravParameter, out BallisticExtrapolator.TwoBodyOrbit munOrbit));
            Vector3d ship = transfer.GetPositionAtUT(ut);
            Vector3d munAt = munOrbit.GetPositionAtUT(ut);
            Vector3d rel = hyperbola.GetPositionAtUT(ut);
            Vector3d fromMun = new Vector3d(ship.x - munAt.x, ship.y - munAt.y, ship.z - munAt.z);
            double soi = System.Math.Sqrt(fromMun.x * fromMun.x + fromMun.y * fromMun.y + fromMun.z * fromMun.z);
            Assert.InRange(soi, 2429559.1 - 5000.0, 2429559.1 + 5000.0);
            double gap = System.Math.Sqrt((fromMun.x - rel.x) * (fromMun.x - rel.x)
                + (fromMun.y - rel.y) * (fromMun.y - rel.y) + (fromMun.z - rel.z) * (fromMun.z - rel.z));
            Assert.True(gap < 20000.0, "gap=" + gap.ToString("F0", CultureInfo.InvariantCulture));
            // The hyperbola's periapsis is above the Mun's surface and the capture sits on it.
            Assert.InRange(c[3].semiMajorAxis * (1.0 - c[3].eccentricity), 300000.0, 400000.0);
            Assert.Equal(ProfileSectionsMapMunPeriapsisSeconds,
                (ProfileSectionsMapCaptureStart + ProfileSectionsMapCaptureEnd) / 2.0, 6);
        }

        // catches (FRM-3 run 2026-12-05_0215): a preset point with no velocity. The map vessel's
        // reseed reads the recorded velocity of the points the ghost is between; a zero one gave
        // stock a NaN orbit, stock removed the OrbitDriver, and the ghost lost its map line for
        // the session. Every point carries a velocity the reseed's own pair fit
        // (RecordedTailVelocityResolver, the frame and yaw a recorder does not store) accepts.
        [Fact]
        public void ProfileSectionsMap_EveryPointCarriesARecordedVelocity()
        {
            Recording rec = LoadedProfileSectionsMap(out _);
            int pairs = 0;
            Assert.True(rec.Points.Count > 20);
            for (int i = 0; i < rec.Points.Count; i++)
            {
                TrajectoryPoint p = rec.Points[i];
                Vector3 v = p.velocity;
                Assert.True(!float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z)
                    && !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z),
                    "non-finite velocity at ut=" + p.ut.ToString("R", CultureInfo.InvariantCulture));
                double speed = System.Math.Sqrt((double)v.x * v.x + (double)v.y * v.y + (double)v.z * v.z);
                Assert.True(speed > 1.0, "no velocity at ut=" + p.ut.ToString("R", CultureInfo.InvariantCulture));
                if (i == 0) continue;
                TrajectoryPoint q = rec.Points[i - 1];
                // A section boundary repeats its sample (no gap); a pair across a gap the
                // reseed does not pair is not read either.
                if (q.bodyName != p.bodyName || p.ut - q.ut < RecordedTailVelocityResolver.MinPairGapSeconds
                    || p.ut - q.ut > RecordedTailVelocityResolver.MaxPairGapSeconds) continue;
                TrajectoryMath.BoundaryFrame.BodyRotation body =
                    p.bodyName == "Mun" ? ProfileSectionsMapMun : ProfileSectionsMapKerbin;
                Assert.True(RecordedTailVelocityResolver.TryResolve(
                    YUp(TrajectoryMath.BoundaryFrame.BodyFixedCartesian(q.latitude, q.longitude, q.altitude, body.Radius)),
                    q.ut, new Vector3d(q.velocity.x, q.velocity.y, q.velocity.z),
                    YUp(TrajectoryMath.BoundaryFrame.BodyFixedCartesian(p.latitude, p.longitude, p.altitude, body.Radius)),
                    p.ut, new Vector3d(p.velocity.x, p.velocity.y, p.velocity.z),
                    body.RotationPeriod, false, out RecordedTailVelocityResolution res),
                    "pair at ut=" + p.ut.ToString("R", CultureInfo.InvariantCulture) + " declined: " + res.DeclineReason
                    + " residual=" + res.Residual.ToString("R", CultureInfo.InvariantCulture));
                Assert.False(res.SampleWasRotatingFrame);
                pairs++;
            }
            Assert.True(pairs >= 20, "pairs=" + pairs);
        }

        private static Vector3d YUp(Vector3d zUp) => new Vector3d(zUp.x, zUp.z, zUp.y);

        internal static Recording LoadedProfileSectionsMapForTests(out double t0) => LoadedProfileSectionsMap(out t0);

        private static Recording LoadedProfileSectionsMap(out double t0)
        {
            const double saveUT = 21.16;
            t0 = saveUT + ProfileSectionsMapStartOffsetSeconds;
            Recording rec = MaterializeSpawnSafetyRecording(
                ProfileSectionsMapRecording(saveUT), ProfileSectionsMapRecordingId);
            Assert.False(rec.LoopPlayback);
            OrbitSegmentCheckpointBridge.EnsureCheckpointSectionsForTopLevelOrbitSegments(rec, markDirty: false);
            double endBefore = rec.EndUT;
            Assert.False(RecordingOptimizer.TrimBoringTail(rec, new List<Recording> { rec }));
            Assert.Equal(endBefore, rec.EndUT, 6);
            Assert.Equal(5, rec.OrbitSegments.Count);
            return rec;
        }

        /// <summary>
        /// Injects the <c>profile-sections-map</c> preset behind
        /// <c>FRM-3-map-lines-by-section</c>: <see cref="ProfileSectionsMapRecording"/> as one
        /// committed single-recording tree, no RewindPoint sidecar. The clock is read off the
        /// target save (<c>gloops-airshow</c>, UT 21.16).
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("profile-sections-map-fixture")]
        public void InjectProfileSectionsMap()
        {
            InjectSingleSubjectPreset("profile-sections-map-fixture",
                (writer, baseUT) => writer.AddRecordingAsTree(ProfileSectionsMapRecording(baseUT)),
                content =>
                {
                    Assert.Contains("vesselName = " + ProfileSectionsMapVesselName, content);
                    Assert.Contains(ProfileSectionsMapRecordingId, content);
                });
        }

        // ----- eva-coast-map: the profile-sections-map flight with an EVA in its transfer coast -----
        //
        // The subject of FRM-5-map-line-across-eva (design-map-lines-by-section.md 2.6 / 3.8, todo
        // MAP-LINE-ENDS-AT-EVA). ONE committed, NON-looped four-recording tree, FRM-3's Mun flight
        // on FRM-3's host with a kerbal out and back in half way down the Kerbin transfer, cut as
        // the recorder cuts it: the ship before the EVA (the ascent to the transfer burn, the
        // transfer on rails, then physics points with the ship off rails for the EVA), the ship
        // during it and the kerbal (physics points only, no orbit segment in either), and the ship
        // after he boarded (a few physics points, the same transfer on rails to the Mun's sphere of
        // influence, and FRM-3's Mun half). Every physics point of the four lies on the one
        // transfer conic (nobody thrusts), body-fixed at its own instant.

        internal const string EvaCoastMapVesselName = "FRM Eva Coast";
        internal const string EvaCoastMapKerbalName = "Bob Kerman";
        internal const string EvaCoastMapBeforeId = "frm-eva-before";
        internal const string EvaCoastMapDuringId = "frm-eva-during";
        internal const string EvaCoastMapKerbalId = "frm-eva-kerbal";
        internal const string EvaCoastMapAfterId = "frm-eva-after";
        internal const uint EvaCoastMapKerbalPid = 71000905u;
        // Seconds after the first recording's start.
        internal const double EvaCoastMapOffRails = 8000.0;
        internal const double EvaCoastMapEvaStart = 8020.0;
        internal const double EvaCoastMapBoard = 8050.0;
        internal const double EvaCoastMapOnRailsAgain = 8056.0;
        /// <summary>The physics frames a branch point leaves between its two sides.</summary>
        internal const double EvaCoastMapBranchGap = 0.04;

        internal static (RecordingBuilder[] builders, BranchPoint[] branchPoints) EvaCoastMapPreset(double baseUT)
        {
            double t0 = baseUT + ProfileSectionsMapStartOffsetSeconds;
            OrbitSegment[] c = ProfileSectionsMapConics(t0);
            OrbitSegment transfer = c[2];
            OrbitSegment last = c[c.Length - 1];
            uint pid = ScenarioWriter.DeriveVesselPersistentId(EvaCoastMapBeforeId);
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(EvaCoastMapBeforeId);
            double eva = t0 + EvaCoastMapEvaStart, board = t0 + EvaCoastMapBoard;

            Func<string, RecordingBuilder> ship = id => new RecordingBuilder(EvaCoastMapVesselName)
                .WithRecordingId(id).WithVesselPersistentId(pid).WithRecordedVesselGuid(guid)
                .WithSplitRuleVersion(SplitRuleV4.Version).WithRecordingGroup("Synthetic");
            Func<double, double, TrackSection> physics = (from, to) =>
            {
                var pts = new List<TrajectoryPoint>();
                for (double ut = from; ut < to - 1e-6; ut += 1.0) pts.Add(ProfileSectionsMapConicPoint(transfer, ut));
                pts.Add(ProfileSectionsMapConicPoint(transfer, to));
                return ProfileSectionsMapSection(SegmentEnvironment.ExoBallistic, pts);
            };
            Func<OrbitSegment, VesselSnapshotBuilder> shipSnapshot = o =>
                VesselSnapshotBuilder.FlatProbeLander(EvaCoastMapVesselName, pid: pid).WithLaunchGuid(guid)
                    .AsOrbiting(sma: o.semiMajorAxis, ecc: o.eccentricity, inc: o.inclination,
                        lan: o.longitudeOfAscendingNode, argPe: o.argumentOfPeriapsis,
                        mna: o.meanAnomalyAtEpoch, epoch: o.epoch, refBody: o.bodyName == "Mun" ? 2 : 1);

            RecordingBuilder before = ship(EvaCoastMapBeforeId).WithLaunchIdentity("LaunchPad");
            var sections = new List<TrackSection>();
            AddProfileSectionsMapFlightToTransfer(before, sections, c, t0);
            sections.Add(ProfileSectionsMapOnRails(c[0]));
            sections.Add(ProfileSectionsMapOnRails(c[1]));
            OrbitSegment toEva = transfer;
            toEva.endUT = t0 + EvaCoastMapOffRails;
            sections.Add(ProfileSectionsMapOnRails(toEva));
            sections.Add(physics(toEva.endUT, eva));
            AddProfileSectionsMapSorted(before, sections);
            before.WithGhostVisualSnapshot(shipSnapshot(transfer));

            RecordingBuilder during = ship(EvaCoastMapDuringId);
            during.AddTrackSection(physics(eva + EvaCoastMapBranchGap, board));
            during.WithGhostVisualSnapshot(shipSnapshot(transfer));

            RecordingBuilder kerbal = new RecordingBuilder(EvaCoastMapKerbalName)
                .WithRecordingId(EvaCoastMapKerbalId).WithVesselPersistentId(EvaCoastMapKerbalPid)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(EvaCoastMapKerbalId))
                .WithSplitRuleVersion(SplitRuleV4.Version).WithRecordingGroup("Synthetic")
                .WithEvaCrewName(EvaCoastMapKerbalName).WithParentRecordingId(EvaCoastMapDuringId);
            kerbal.AddTrackSection(physics(eva + EvaCoastMapBranchGap, board));
            kerbal.WithTerminalState((int)TerminalState.Boarded);
            kerbal.WithGhostVisualSnapshot(VesselSnapshotBuilder.EvaKerbal(EvaCoastMapKerbalName, EvaCoastMapKerbalPid)
                .AsOrbiting(sma: transfer.semiMajorAxis, ecc: transfer.eccentricity, inc: transfer.inclination,
                    lan: transfer.longitudeOfAscendingNode, argPe: transfer.argumentOfPeriapsis,
                    mna: transfer.meanAnomalyAtEpoch, epoch: transfer.epoch, refBody: 1));

            RecordingBuilder after = ship(EvaCoastMapAfterId);
            sections = new List<TrackSection>();
            OrbitSegment fromEva = transfer;
            fromEva.startUT = t0 + EvaCoastMapOnRailsAgain;
            sections.Add(physics(board + EvaCoastMapBranchGap, fromEva.startUT));
            sections.Add(ProfileSectionsMapOnRails(fromEva));
            sections.Add(ProfileSectionsMapOnRails(c[3]));
            sections.Add(ProfileSectionsMapOnRails(c[4]));
            AddProfileSectionsMapBurn(after, sections, c[3], c[4], t0 + ProfileSectionsMapCaptureStart, t0 + ProfileSectionsMapCaptureEnd);
            AddProfileSectionsMapSorted(after, sections);
            after.AddSegmentEvent(SegmentEventType.ControllerChange, last.endUT, "frm5-keep-orbit-tail");
            after.WithTerminalState((int)TerminalState.Orbiting);
            after.WithTerminalOrbit("Mun", last.semiMajorAxis, last.eccentricity, last.inclination,
                last.longitudeOfAscendingNode, last.argumentOfPeriapsis, last.meanAnomalyAtEpoch, last.epoch);
            after.WithGhostVisualSnapshot(shipSnapshot(transfer));
            after.WithVesselSnapshot(shipSnapshot(last));

            return (new[] { before, during, kerbal, after }, new[]
            {
                ScenarioWriter.EvaBranch("bp-frm-eva", EvaCoastMapBeforeId, EvaCoastMapDuringId, EvaCoastMapKerbalId, eva),
                ScenarioWriter.BoardBranch("bp-frm-board", EvaCoastMapKerbalId, EvaCoastMapDuringId, EvaCoastMapAfterId, board),
            });
        }

        private static void AddProfileSectionsMapSorted(RecordingBuilder b, List<TrackSection> sections)
        {
            sections.Sort((x, y) => x.startUT.CompareTo(y.startUT));
            foreach (TrackSection sec in sections) b.AddTrackSection(sec);
        }

        /// <summary>The preset's tree as a load gives it (checkpoint sections bridged), at the host
        /// save's clock; <paramref name="t0"/> is the first recording's start.</summary>
        internal static RecordingTree LoadedEvaCoastMapForTests(out double t0)
            => LoadedSectionsMapTree(EvaCoastMapPreset, out t0);

        private static RecordingTree LoadedSectionsMapTree(
            Func<double, (RecordingBuilder[] builders, BranchPoint[] branchPoints)> preset, out double t0)
        {
            const double saveUT = 21.16;
            t0 = saveUT + ProfileSectionsMapStartOffsetSeconds;
            var (builders, branchPoints) = preset(saveUT);
            RecordingTree tree = ScenarioWriter.MaterializeTree(builders, branchPoints: branchPoints);
            foreach (RecordingBuilder b in builders)
            {
                Recording rec = tree.Recordings[b.GetRecordingId()];
                TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(b.BuildTrajectoryNode(), rec);
                OrbitSegmentCheckpointBridge.EnsureCheckpointSectionsForTopLevelOrbitSegments(rec, markDirty: false);
            }
            return tree;
        }

        private static void AssertLoadsAsAuthored(RecordingTree tree, int recordings)
        {
            List<Recording> all = new List<Recording>(tree.Recordings.Values);
            Assert.Equal(recordings, all.Count);
            Assert.Empty(RecordingOptimizer.FindSplitCandidatesForOptimizer(all));
            foreach (Recording rec in all)
            {
                double end = rec.EndUT;
                Assert.False(RecordingOptimizer.TrimBoringTail(rec, all), rec.RecordingId);
                Assert.Equal(end, rec.EndUT, 6);
            }
        }

        // The load passes leave the lane's four recordings as authored: nothing to split (the
        // lane's rec= pins and its recordings count), no tail trimmed.
        [Fact]
        public void EvaCoastMap_LoadsAsFourRecordings()
        {
            RecordingTree tree = LoadedEvaCoastMapForTests(out _);
            AssertLoadsAsAuthored(tree, 4);
            Assert.Empty(tree.Recordings[EvaCoastMapDuringId].OrbitSegments);
            Assert.Empty(tree.Recordings[EvaCoastMapKerbalId].OrbitSegments);
        }

        /// <summary>
        /// Injects the <c>eva-coast-map</c> preset behind <c>FRM-5-map-line-across-eva</c>:
        /// <see cref="EvaCoastMapPreset"/> as one committed tree of four recordings, no RewindPoint
        /// sidecar. The clock is read off the target save (<c>gloops-airshow</c>, UT 21.16).
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("eva-coast-map-fixture")]
        public void InjectEvaCoastMap()
        {
            InjectSingleSubjectPreset("eva-coast-map-fixture",
                (writer, baseUT) =>
                {
                    var (builders, branchPoints) = EvaCoastMapPreset(baseUT);
                    writer.AddRecordingsAsTree(builders, branchPoints: branchPoints);
                },
                content =>
                {
                    Assert.Contains("vesselName = " + EvaCoastMapVesselName, content);
                    Assert.Contains(EvaCoastMapAfterId, content);
                });
        }

        // ----- docked-pair-map: the profile-sections-map flight, docked in its parking orbit -----
        //
        // The subject of FRM-7-map-docked-pair-leaves (design-map-lines-by-section.md 4.1 G7,
        // design-mission-profile.md 4.5, todo S11-G1). ONE committed, NON-looped two-recording
        // tree, FRM-3's Mun flight on FRM-3's host: the ship docks with a tanker in its second
        // Kerbin parking orbit (the tanker is of no recording here, as one launched before the
        // save's first recording), and the two fly on together, never undocking: the rest of the
        // parking orbit, the transfer burn, the Mun. Cut as the recorder cuts it: the ship before
        // the dock and the joined ship after it, a few physics points on the parking conic on
        // either side. The joined stay is stored for 1,074 s, under its 1,958 s period.

        internal const string DockedPairMapVesselName = "FRM Docked Pair";
        internal const string DockedPairMapBeforeId = "frm-dock-before";
        internal const string DockedPairMapJoinedId = "frm-dock-joined";
        internal const string DockedPairMapTankerId = "frm-dock-tanker";
        // Seconds after the first recording's start.
        internal const double DockedPairMapOffRails = 2640.0;
        internal const double DockedPairMapDock = 2650.0;
        internal const double DockedPairMapOnRailsAgain = 2656.0;

        internal static (RecordingBuilder[] builders, BranchPoint[] branchPoints) DockedPairMapPreset(double baseUT)
        {
            double t0 = baseUT + ProfileSectionsMapStartOffsetSeconds;
            OrbitSegment[] c = ProfileSectionsMapConics(t0);
            OrbitSegment parking = c[1];
            OrbitSegment last = c[c.Length - 1];
            uint pid = ScenarioWriter.DeriveVesselPersistentId(DockedPairMapBeforeId);
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(DockedPairMapBeforeId);
            double dock = t0 + DockedPairMapDock;

            Func<string, RecordingBuilder> ship = id => new RecordingBuilder(DockedPairMapVesselName)
                .WithRecordingId(id).WithVesselPersistentId(pid).WithRecordedVesselGuid(guid)
                .WithSplitRuleVersion(SplitRuleV4.Version).WithRecordingGroup("Synthetic");
            Func<double, double, TrackSection> physics = (from, to) =>
            {
                var pts = new List<TrajectoryPoint>();
                for (double ut = from; ut < to - 1e-6; ut += 1.0) pts.Add(ProfileSectionsMapConicPoint(parking, ut));
                pts.Add(ProfileSectionsMapConicPoint(parking, to));
                return ProfileSectionsMapSection(SegmentEnvironment.ExoBallistic, pts);
            };
            Func<OrbitSegment, VesselSnapshotBuilder> shipSnapshot = o =>
                VesselSnapshotBuilder.FlatProbeLander(DockedPairMapVesselName, pid: pid).WithLaunchGuid(guid)
                    .AsOrbiting(sma: o.semiMajorAxis, ecc: o.eccentricity, inc: o.inclination,
                        lan: o.longitudeOfAscendingNode, argPe: o.argumentOfPeriapsis,
                        mna: o.meanAnomalyAtEpoch, epoch: o.epoch, refBody: o.bodyName == "Mun" ? 2 : 1);

            RecordingBuilder before = ship(DockedPairMapBeforeId).WithLaunchIdentity("LaunchPad");
            RecordingBuilder joined = ship(DockedPairMapJoinedId);
            var sections = new List<TrackSection>();
            AddProfileSectionsMapFlightToParking(before, sections, c, t0);
            sections.Add(ProfileSectionsMapOnRails(c[0]));
            OrbitSegment toDock = parking;
            toDock.endUT = t0 + DockedPairMapOffRails;
            sections.Add(ProfileSectionsMapOnRails(toDock));
            sections.Add(physics(toDock.endUT, dock));
            AddProfileSectionsMapSorted(before, sections);
            before.WithGhostVisualSnapshot(shipSnapshot(parking));

            sections = new List<TrackSection>();
            OrbitSegment fromDock = parking;
            fromDock.startUT = t0 + DockedPairMapOnRailsAgain;
            sections.Add(physics(dock + EvaCoastMapBranchGap, fromDock.startUT));
            sections.Add(ProfileSectionsMapOnRails(fromDock));
            AddProfileSectionsMapBurn(joined, sections, c[1], c[2], t0 + ProfileSectionsMapTransferStart, t0 + ProfileSectionsMapTransferEnd);
            sections.Add(ProfileSectionsMapOnRails(c[2]));
            sections.Add(ProfileSectionsMapOnRails(c[3]));
            sections.Add(ProfileSectionsMapOnRails(c[4]));
            AddProfileSectionsMapBurn(joined, sections, c[3], c[4], t0 + ProfileSectionsMapCaptureStart, t0 + ProfileSectionsMapCaptureEnd);
            AddProfileSectionsMapSorted(joined, sections);
            joined.AddSegmentEvent(SegmentEventType.ControllerChange, last.endUT, "frm7-keep-orbit-tail");
            joined.WithTerminalState((int)TerminalState.Orbiting);
            joined.WithTerminalOrbit("Mun", last.semiMajorAxis, last.eccentricity, last.inclination,
                last.longitudeOfAscendingNode, last.argumentOfPeriapsis, last.meanAnomalyAtEpoch, last.epoch);
            joined.WithGhostVisualSnapshot(shipSnapshot(parking));
            joined.WithVesselSnapshot(shipSnapshot(last));

            return (new[] { before, joined }, new[]
            {
                ScenarioWriter.DockBranch("bp-frm-dock", new[] { DockedPairMapBeforeId }, DockedPairMapJoinedId, dock,
                    ScenarioWriter.DeriveVesselPersistentId(DockedPairMapTankerId),
                    ScenarioWriter.DeriveVesselLaunchGuid(DockedPairMapTankerId)),
            });
        }

        /// <summary>The preset's tree as a load gives it, at the host save's clock;
        /// <paramref name="t0"/> is the first recording's start.</summary>
        internal static RecordingTree LoadedDockedPairMapForTests(out double t0)
            => LoadedSectionsMapTree(DockedPairMapPreset, out t0);

        // The load passes leave the lane's two recordings as authored: nothing to split (the
        // lane's rec= pins and its recordings count), no tail trimmed.
        [Fact]
        public void DockedPairMap_LoadsAsTwoRecordings()
            => AssertLoadsAsAuthored(LoadedDockedPairMapForTests(out _), 2);

        /// <summary>
        /// Injects the <c>docked-pair-map</c> preset behind <c>FRM-7-map-docked-pair-leaves</c>:
        /// <see cref="DockedPairMapPreset"/> as one committed tree of two recordings, no RewindPoint
        /// sidecar. The clock is read off the target save (<c>gloops-airshow</c>, UT 21.16).
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("docked-pair-map-fixture")]
        public void InjectDockedPairMap()
        {
            InjectSingleSubjectPreset("docked-pair-map-fixture",
                (writer, baseUT) =>
                {
                    var (builders, branchPoints) = DockedPairMapPreset(baseUT);
                    writer.AddRecordingsAsTree(builders, branchPoints: branchPoints);
                },
                content =>
                {
                    Assert.Contains("vesselName = " + DockedPairMapVesselName, content);
                    Assert.Contains(DockedPairMapJoinedId, content);
                });
        }

        // ----- measured-stay-map: a Kerbin parking orbit flown as physics points only -----
        //
        // The subject of FRM-4-measured-stay-ellipse (design-map-lines-by-section.md 3.5, todo
        // MAP-STAY-ELLIPSE-FROM-MEASURED-ORBIT). ONE committed, NON-looped single-recording tree
        // opening MeasuredStayMapStartOffsetSeconds after the host save's clock (FRM-3's host,
        // gloops-airshow, UT 21.16): FRM-3's ascent shape (flat points and two sections, the last
        // point on the parking orbit), a circularization burn, then the Kerbin parking orbit
        // (100 x 120 km, inclined 25 deg) flown for 1,500 s as an ExoBallistic Absolute PHYSICS
        // section only, a point every 5 s at the exact Kepler position (body-fixed at the point's
        // own instant, the recorder's Absolute frame) with the velocity the recorder writes, and
        // NO orbit segment or on-rails checkpoint over it; a periapsis burn raising the apoapsis
        // to 400 km; and the raised orbit as an on-rails checkpoint to the end, Orbiting. The
        // Profile has no stored elements for the stay, so it measures them (the two-position
        // solve, MeasuredOrbit) and the stay's map group starts on a measured-only orbit: the
        // case the map's measured stay ellipse (MeasuredOrbitStoredFrame) draws and no other
        // lane has. Every burn is an ExoPropulsive section sampled every 5 s with an engine
        // ignition and shutdown on the snapshot's Spark (pid 101111).
        //
        // The raise burn is centred on the parking orbit's periapsis and the raised orbit shares
        // that periapsis passage, so the burn's points move smoothly from one conic to the other.
        // The cell MeasuredStayMap_ProfileReadsAMeasuredOnlyStay reads the groups the lane
        // assumes; MissionProfileSectionsMapTests.MeasuredStay_Frm4Preset_MarkReadings the lane's
        // stay ellipse.

        internal const string MeasuredStayMapVesselName = "FRM Measured Stay";
        internal const string MeasuredStayMapRecordingId = "frm-measured-stay";
        internal const double MeasuredStayMapStartOffsetSeconds = 60.0;
        // Section boundaries, seconds after the recording's start.
        internal const double MeasuredStayMapAscentEnd = 180.0;
        internal const double MeasuredStayMapCircEnd = 210.0;
        internal const double MeasuredStayMapRaiseStart = 1710.0;
        internal const double MeasuredStayMapRaiseEnd = 1740.0;
        internal const double MeasuredStayMapEnd = 4740.0;
        internal const double MeasuredStayMapParkingPeriapsis = 700000.0;
        internal const double MeasuredStayMapParkingApoapsis = 720000.0;
        internal const double MeasuredStayMapRaisedApoapsis = 1000000.0;
        internal const double MeasuredStayMapInclination = 25.0;
        internal const double MeasuredStayMapLan = 40.0;
        internal const double MeasuredStayMapArgPe = 30.0;
        internal const double MeasuredStayMapPointSpacingSeconds = 5.0;

        /// <summary>The preset's two conics (absolute UTs from <paramref name="t0"/>, the
        /// recording's start): [0] the parking orbit (the TRUTH the stay's points are sampled
        /// from, never stored in the recording), [1] the raised orbit (stored, on rails). Both
        /// pass periapsis at the raise burn's middle.</summary>
        internal static OrbitSegment[] MeasuredStayMapConics(double t0)
        {
            double mu = ProfileSectionsMapKerbin.GravParameter;
            double periapsisUT = t0 + 0.5 * (MeasuredStayMapRaiseStart + MeasuredStayMapRaiseEnd);
            double a0 = 0.5 * (MeasuredStayMapParkingPeriapsis + MeasuredStayMapParkingApoapsis);
            double e0 = (MeasuredStayMapParkingApoapsis - MeasuredStayMapParkingPeriapsis)
                / (MeasuredStayMapParkingApoapsis + MeasuredStayMapParkingPeriapsis);
            double a1 = 0.5 * (MeasuredStayMapParkingPeriapsis + MeasuredStayMapRaisedApoapsis);
            double e1 = (MeasuredStayMapRaisedApoapsis - MeasuredStayMapParkingPeriapsis)
                / (MeasuredStayMapRaisedApoapsis + MeasuredStayMapParkingPeriapsis);
            double n0 = Math.Sqrt(mu / (a0 * a0 * a0));
            double epoch0 = t0 + MeasuredStayMapCircEnd;
            double mna0 = (-n0 * (periapsisUT - epoch0)) % (2.0 * Math.PI);
            if (mna0 < 0) mna0 += 2.0 * Math.PI;
            return new[]
            {
                Conic(epoch0, t0 + MeasuredStayMapRaiseStart, "Kerbin", a0, e0,
                    inc: MeasuredStayMapInclination, lan: MeasuredStayMapLan, argPe: MeasuredStayMapArgPe,
                    mna: mna0, epoch: epoch0),
                Conic(t0 + MeasuredStayMapRaiseEnd, t0 + MeasuredStayMapEnd, "Kerbin", a1, e1,
                    inc: MeasuredStayMapInclination, lan: MeasuredStayMapLan, argPe: MeasuredStayMapArgPe,
                    mna: 0.0, epoch: periapsisUT),
            };
        }

        internal static RecordingBuilder MeasuredStayMapRecording(double baseUT)
        {
            string id = MeasuredStayMapRecordingId;
            string name = MeasuredStayMapVesselName;
            double t0 = baseUT + MeasuredStayMapStartOffsetSeconds;
            OrbitSegment[] c = MeasuredStayMapConics(t0);
            var b = new RecordingBuilder(name)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(id))
                .WithRecordingGroup("Synthetic")
                .WithLaunchIdentity("LaunchPad");
            var sections = new List<TrackSection>();

            // Ascent (FRM-3's shape): from the pad to the parking orbit's position at its end,
            // altitude a smooth (Hermite) curve through the nodes, lat / lon linear in time,
            // sampled every 5 s; the velocity is the motion's own (a central difference).
            TrajectoryPoint top = ProfileSectionsMapConicPoint(c[0], t0 + MeasuredStayMapAscentEnd);
            double lat0 = -0.0972, lon0 = -74.5575;
            double[] ts = { 0, 40, 80, 120, 150, MeasuredStayMapAscentEnd };
            double[] alts = { 77, 8000, 25000, 45000, 70000, top.altitude };
            double dLon = TrajectoryMath.BoundaryFrame.WrapLongitudeDeg(top.longitude - lon0);
            Func<double, double> altAt = t =>
            {
                double tc = Math.Max(0.0, Math.Min(MeasuredStayMapAscentEnd, t));
                int k = 0;
                while (k < ts.Length - 2 && tc > ts[k + 1]) k++;
                double h = ts[k + 1] - ts[k], u = (tc - ts[k]) / h;
                double m0 = k == 0 ? (alts[1] - alts[0]) / (ts[1] - ts[0])
                    : (alts[k + 1] - alts[k - 1]) / (ts[k + 1] - ts[k - 1]);
                double m1 = k + 2 >= ts.Length ? (alts[k + 1] - alts[k]) / h
                    : (alts[k + 2] - alts[k]) / (ts[k + 2] - ts[k]);
                double u2 = u * u, u3 = u2 * u;
                return (2 * u3 - 3 * u2 + 1) * alts[k] + (u3 - 2 * u2 + u) * h * m0
                    + (-2 * u3 + 3 * u2) * alts[k + 1] + (u3 - u2) * h * m1;
            };
            Func<double, Vector3d> ascentAt = t =>
            {
                double tc = Math.Max(0.0, Math.Min(MeasuredStayMapAscentEnd, t));
                double ff = tc / MeasuredStayMapAscentEnd;
                return ProfileSectionsMapInertialPosition(lat0 + (top.latitude - lat0) * ff, lon0 + dLon * ff,
                    altAt(tc), ProfileSectionsMapKerbin, t0 + t);
            };
            var atmo = new List<TrajectoryPoint>();
            var exo = new List<TrajectoryPoint>();
            for (double rel = 0; rel <= MeasuredStayMapAscentEnd + 1e-6; rel += 5.0)
            {
                double f = rel / MeasuredStayMapAscentEnd;
                double lo = Math.Max(0.0, rel - 0.5), hi = Math.Min(MeasuredStayMapAscentEnd, rel + 0.5);
                Vector3d pLo = ascentAt(lo), pHi = ascentAt(hi);
                var p = new TrajectoryPoint
                {
                    ut = t0 + rel, latitude = lat0 + (top.latitude - lat0) * f,
                    longitude = lon0 + dLon * f,
                    altitude = altAt(rel), bodyName = "Kerbin", rotation = Quaternion.identity,
                    velocity = ProfileSectionsMapRecordedVelocity(new Vector3d(
                        (pHi.x - pLo.x) / (hi - lo), (pHi.y - pLo.y) / (hi - lo), (pHi.z - pLo.z) / (hi - lo))),
                };
                if (rel <= 150) atmo.Add(p);
                if (rel >= 150) exo.Add(p);
            }
            b.AddPartEvent(t0 + 1, ProfileSectionsMapEnginePid, (int)PartEventType.EngineIgnited,
                "liquidEngineMini.v2", 1f);
            b.AddPartEvent(t0 + 150, ProfileSectionsMapEnginePid, (int)PartEventType.EngineShutdown,
                "liquidEngineMini.v2", 0f);
            sections.Add(ProfileSectionsMapSection(SegmentEnvironment.Atmospheric, atmo));
            // The seam flag keeps the atmosphere exit from splitting the ascent into a second
            // row (as in FRM-3's preset), so the lane's rec= pins name one id.
            TrackSection coast = ProfileSectionsMapSection(SegmentEnvironment.ExoBallistic, exo);
            coast.isBoundarySeam = true;
            sections.Add(coast);

            // Circularization: points on the parking orbit, the engine lit.
            AddProfileSectionsMapBurn(b, sections, c[0], c[0], t0 + MeasuredStayMapAscentEnd, t0 + MeasuredStayMapCircEnd);

            // THE STAY: physics points only, every 5 s on the parking orbit, no checkpoint.
            var stay = new List<TrajectoryPoint>();
            for (double ut = t0 + MeasuredStayMapCircEnd; ut <= t0 + MeasuredStayMapRaiseStart + 1e-6;
                 ut += MeasuredStayMapPointSpacingSeconds)
                stay.Add(ProfileSectionsMapConicPoint(c[0], Math.Min(ut, t0 + MeasuredStayMapRaiseStart)));
            TrackSection staySection = ProfileSectionsMapSection(SegmentEnvironment.ExoBallistic, stay);
            staySection.sampleRateHz = (float)(1.0 / MeasuredStayMapPointSpacingSeconds);
            sections.Add(staySection);

            // The raise burn at the periapsis, from the parking orbit onto the raised one.
            AddProfileSectionsMapBurn(b, sections, c[0], c[1], t0 + MeasuredStayMapRaiseStart, t0 + MeasuredStayMapRaiseEnd);

            // The raised orbit as an on-rails checkpoint section (stored elements).
            OrbitSegment raised = c[1];
            sections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                source = TrackSectionSource.Checkpoint, startUT = raised.startUT, endUT = raised.endUT,
                frames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment> { raised },
                minAltitude = float.NaN, maxAltitude = float.NaN, sampleRateHz = 0.1f,
            });
            sections.Sort((x, y) => x.startUT.CompareTo(y.startUT));
            foreach (TrackSection sec in sections)
                b.AddTrackSection(sec);

            b.AddSegmentEvent(SegmentEventType.ControllerChange, raised.endUT, "frm4-keep-orbit-tail");
            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit("Kerbin", raised.semiMajorAxis, raised.eccentricity, raised.inclination,
                raised.longitudeOfAscendingNode, raised.argumentOfPeriapsis, raised.meanAnomalyAtEpoch, raised.epoch);

            uint pid = ScenarioWriter.DeriveVesselPersistentId(id);
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(id);
            for (int k = 0; k < 2; k++)
            {
                VesselSnapshotBuilder snap = VesselSnapshotBuilder.FlatProbeLander(name, pid: pid)
                    .WithLaunchGuid(guid)
                    .AsOrbiting(sma: raised.semiMajorAxis, ecc: raised.eccentricity, inc: raised.inclination,
                        lan: raised.longitudeOfAscendingNode, argPe: raised.argumentOfPeriapsis,
                        mna: raised.meanAnomalyAtEpoch, epoch: raised.epoch, refBody: 1);
                if (k == 0) b.WithGhostVisualSnapshot(snap);
                else b.WithVesselSnapshot(snap);
            }
            return b;
        }

        // The Profile reads the preset as FRM-4 assumes (3.5): a Launch group, the parking stay as
        // an Orbit group whose start orbit is MEASURED ONLY (no stored element anywhere in it,
        // so the stay ellipse's third tier is the only one), closed by the raise, and the raised
        // orbit; the version-1 split rules leave it one recording. The measured orbit is the
        // truth conic's shape.
        [Fact]
        public void MeasuredStayMap_ProfileReadsAMeasuredOnlyStay()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            try
            {
                Recording rec = LoadedMeasuredStayMap(out double t0);
                Assert.Empty(RecordingOptimizer.FindSplitCandidatesForOptimizer(new List<Recording> { rec }));

                PhasePlan plan = MissionPhaseAnalyzerTests.Analyze(rec);
                RecordingSectionLine line = RecordingSections.LineOfPlan(rec.RecordingId, plan, "Kerbin", new[] { rec });
                MapLineGroup[] g = MapLineGroups.Build(line, RecordingOptimizer.StockBodyFacts, out string why);
                Assert.True(why == null, why + " " + MissionPhaseAnalyzerTests.Trace(plan));
                var got = new List<string>();
                foreach (MapLineGroup x in g)
                    got.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1} {2:F1} {3:F1}",
                        x.Rule, x.Body, x.StartUT - t0, x.EndUT - t0));
                string all = string.Join(" | ", got) + " :: " + MissionPhaseAnalyzerTests.Trace(plan);
                Assert.True(got.Count == 3, all);
                Assert.True(got[0] == "Launch Kerbin 0.0 210.0", all);
                Assert.True(got[1] == "Orbit Kerbin 210.0 1740.0", all);
                Assert.True(got[2] == "Orbit Kerbin 1740.0 4740.0", all);

                ProfileOrbit start = g[1].StartOrbit;
                Assert.True(start.IsMeasuredOnly, all);
                Assert.False(start.HasElements, all);
                Assert.Equal(ProfileEvidenceTier.Measured, start.Tier);
                Assert.Equal(ProfileOrbitKind.InOrbit, start.Kind);
                Assert.True(start.Measured.HasState, all);
                OrbitSegment truth = MeasuredStayMapConics(t0)[0];
                Assert.True(Math.Abs(start.Measured.SemiMajorAxis - truth.semiMajorAxis) <= 1e-4 * truth.semiMajorAxis,
                    "sma " + start.Measured.SemiMajorAxis.ToString("R", CultureInfo.InvariantCulture));
                Assert.True(Math.Abs(start.Measured.Eccentricity - truth.eccentricity) <= 1e-4,
                    "ecc " + start.Measured.Eccentricity.ToString("R", CultureInfo.InvariantCulture));
                Assert.True(Math.Abs(start.Measured.InclinationDeg - truth.inclination) <= 1e-3,
                    "inc " + start.Measured.InclinationDeg.ToString("R", CultureInfo.InvariantCulture));
                // The raised orbit is the only stored element of the recording.
                Assert.Single(rec.OrbitSegments);
                Assert.True(rec.OrbitSegments[0].startUT >= t0 + MeasuredStayMapRaiseEnd - 1e-6);
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        // The map presence seeds a ghost map orbit from the recorded velocity of the points the
        // ghost is between (todo GHOST-MAP-RESEED-FROM-ZERO-VELOCITY): every point of this
        // preset carries one the reseed's own pair fit accepts, the stay's included.
        [Fact]
        public void MeasuredStayMap_EveryPointCarriesARecordedVelocity()
        {
            Recording rec = LoadedMeasuredStayMap(out double t0);
            int pairs = 0, stayPairs = 0;
            Assert.True(rec.Points.Count > 300);
            for (int i = 0; i < rec.Points.Count; i++)
            {
                TrajectoryPoint p = rec.Points[i];
                Vector3 v = p.velocity;
                double speed = Math.Sqrt((double)v.x * v.x + (double)v.y * v.y + (double)v.z * v.z);
                Assert.True(!double.IsNaN(speed) && !double.IsInfinity(speed) && speed > 1.0,
                    "no velocity at ut=" + p.ut.ToString("R", CultureInfo.InvariantCulture));
                if (i == 0) continue;
                TrajectoryPoint q = rec.Points[i - 1];
                if (p.ut - q.ut < RecordedTailVelocityResolver.MinPairGapSeconds
                    || p.ut - q.ut > RecordedTailVelocityResolver.MaxPairGapSeconds) continue;
                TrajectoryMath.BoundaryFrame.BodyRotation body = ProfileSectionsMapKerbin;
                Assert.True(RecordedTailVelocityResolver.TryResolve(
                    YUp(TrajectoryMath.BoundaryFrame.BodyFixedCartesian(q.latitude, q.longitude, q.altitude, body.Radius)),
                    q.ut, new Vector3d(q.velocity.x, q.velocity.y, q.velocity.z),
                    YUp(TrajectoryMath.BoundaryFrame.BodyFixedCartesian(p.latitude, p.longitude, p.altitude, body.Radius)),
                    p.ut, new Vector3d(p.velocity.x, p.velocity.y, p.velocity.z),
                    body.RotationPeriod, false, out RecordedTailVelocityResolution res),
                    "pair at ut=" + p.ut.ToString("R", CultureInfo.InvariantCulture) + " declined: " + res.DeclineReason);
                Assert.False(res.SampleWasRotatingFrame);
                pairs++;
                if (q.ut > t0 + MeasuredStayMapCircEnd && p.ut < t0 + MeasuredStayMapRaiseStart) stayPairs++;
            }
            Assert.True(stayPairs >= 250, "stay pairs=" + stayPairs + " pairs=" + pairs);
        }

        internal static Recording LoadedMeasuredStayMapForTests(out double t0) => LoadedMeasuredStayMap(out t0);

        private static Recording LoadedMeasuredStayMap(out double t0)
        {
            const double saveUT = 21.16;
            t0 = saveUT + MeasuredStayMapStartOffsetSeconds;
            Recording rec = MaterializeSpawnSafetyRecording(
                MeasuredStayMapRecording(saveUT), MeasuredStayMapRecordingId);
            Assert.False(rec.LoopPlayback);
            OrbitSegmentCheckpointBridge.EnsureCheckpointSectionsForTopLevelOrbitSegments(rec, markDirty: false);
            double endBefore = rec.EndUT;
            Assert.False(RecordingOptimizer.TrimBoringTail(rec, new List<Recording> { rec }));
            Assert.Equal(endBefore, rec.EndUT, 6);
            return rec;
        }

        /// <summary>
        /// Injects the <c>measured-stay-map</c> preset behind
        /// <c>FRM-4-measured-stay-ellipse</c>: <see cref="MeasuredStayMapRecording"/> as one
        /// committed single-recording tree, no RewindPoint sidecar. The clock is read off the
        /// target save (<c>gloops-airshow</c>, UT 21.16).
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("measured-stay-map-fixture")]
        public void InjectMeasuredStayMap()
        {
            InjectSingleSubjectPreset("measured-stay-map-fixture",
                (writer, baseUT) => writer.AddRecordingAsTree(MeasuredStayMapRecording(baseUT)),
                content =>
                {
                    Assert.Contains("vesselName = " + MeasuredStayMapVesselName, content);
                    Assert.Contains(MeasuredStayMapRecordingId, content);
                });
        }

        // ----- ghost-commnet-relay: three copies of one relay craft on a synchronous orbit -----
        //
        // The subject of lanes CN-1 (FLIGHT) and CN-1T (TRACKSTATION), which prove the ghost
        // CommNet relay (design 15.6) against the real stock network and the operator rulings
        // on loops, hidden recordings and crewed control points. Each copy is the
        // VesselSnapshotBuilder.RelaySatellite craft (RC-L01 + RA-2) as its own committed
        // single-recording tree: ONE point at its start plus ONE Kerbin-synchronous,
        // equatorial, circular orbit segment to its end. There are no TrackSections, so the
        // load-time TrimBoringTail pass skips it (`no-track-sections`; it also needs two
        // points) and the window keeps its authored end. After the point, FLIGHT resolves the
        // node through the orbit-tail path (GhostPlaybackEngine.TryFindOrbitTailPlaybackSegment,
        // not predicted, so no continuity offset) and the Tracking Station through the map
        // ProtoVessel built from the same segment, or the segment itself when there is none.
        //
        // THE PHASE. The element-frame angle LAN + argPe + trueAnomaly of the KSC meridian at UT t
        // is read off a PRELAUNCH vessel's own ORBIT node: gloops-airshow's mk1-capsule sits at
        // apoapsis (MNA = pi, LPE = 90), so the pad is at LAN(t) + 270, and LAN advances at
        // Kerbin's sidereal rate. A relay whose element angle equals that sits over the KSC
        // meridian; every degree of true anomaly is a degree of longitude east, and a
        // synchronous period keeps it there. GhostCommNetRelay_PhaseCalibration* re-derives
        // this from three fixtures and checks it against an ORBITING fixture vessel's saved
        // longitude.

        internal const double GhostCommNetKscLon = -74.557683401431589;
        internal const double GhostCommNetKscLanAtRefUT = 105.79581171032828;
        internal const double GhostCommNetKscLanRefUT = 21.159999999999638;
        internal const double KerbinRotationPeriodSeconds = 21549.425;
        internal const double KerbinGravParameter = 3.5316e12;
        internal const double KerbinRadiusMeters = 600000.0;
        internal const string GhostCommNetRelayPilot = "Valentina Kerman";
        internal const string GhostCommNetRelayAName = "CN Relay A";
        internal const string GhostCommNetRelayBName = "CN Relay B";
        internal const string GhostCommNetRelayCName = "CN Relay C";
        /// <summary>A and B open this long after the save's clock, so the load latches them into replay scope.</summary>
        internal const double GhostCommNetRelayStartOffsetSeconds = 1.0;
        /// <summary>A and B end this long after they start: far past any lane, so nothing spawns.</summary>
        internal const double GhostCommNetRelayWindowSeconds = 100000.0;
        /// <summary>B sits this many degrees east of A (about 1,790 km apart at synchronous height).</summary>
        internal const double GhostCommNetRelayBLonOffsetDeg = 30.0;
        /// <summary>C's real run is [save - 20 s, save - 5 s]: over, and never observed in scope.</summary>
        internal const double GhostCommNetRelayCStartLeadSeconds = 20.0;
        internal const double GhostCommNetRelayCEndLeadSeconds = 5.0;
        internal const double GhostCommNetRelayCLonOffsetDeg = -30.0;

        internal static double GhostCommNetSynchronousSma()
        {
            double t = KerbinRotationPeriodSeconds;
            return Math.Pow(KerbinGravParameter * t * t / (4.0 * Math.PI * Math.PI), 1.0 / 3.0);
        }

        private static double Wrap360(double deg)
        {
            double w = deg % 360.0;
            return w < 0 ? w + 360.0 : w;
        }

        private static double Wrap180(double deg)
        {
            double w = Wrap360(deg);
            return w > 180.0 ? w - 360.0 : w;
        }

        /// <summary>The KSC meridian's LAN in the pad vessel's orbit shape (argPe 90, apoapsis) at a UT.</summary>
        internal static double GhostCommNetKscLanAt(double ut)
        {
            return Wrap360(GhostCommNetKscLanAtRefUT
                + 360.0 * (ut - GhostCommNetKscLanRefUT) / KerbinRotationPeriodSeconds);
        }

        /// <summary>Surface longitude of an equatorial point with element angle LAN + argPe + nu at a UT.</summary>
        internal static double GhostCommNetSurfaceLonOfElementAngle(double elementAngleDeg, double ut)
        {
            return Wrap180(elementAngleDeg - (GhostCommNetKscLanAt(ut) + 270.0) + GhostCommNetKscLon);
        }

        /// <summary>
        /// A committed recording of a craft on a Kerbin-synchronous equatorial circular orbit
        /// over <paramref name="surfaceLonDeg"/>: ONE point at <paramref name="startUT"/> plus
        /// ONE orbit segment to <paramref name="endUT"/>, in the pad vessel's orbit shape (LAN
        /// of the KSC meridian at the start, argPe 270, so the true anomaly at the start is the
        /// longitude offset from the KSC). <paramref name="vesselSnapshot"/> may return null
        /// (a destroyed vessel has no end snapshot); an Orbiting end also stamps the terminal
        /// orbit its spawn propagates. Snapshot factories take the derived part-vessel pid.
        /// </summary>
        internal static RecordingBuilder GhostCommNetSynchronousRecording(
            string recordingId, string vesselName, double startUT, double endUT, double surfaceLonDeg,
            Func<uint, VesselSnapshotBuilder> vesselSnapshot,
            Func<uint, VesselSnapshotBuilder> ghostVisualSnapshot,
            TerminalState terminal)
        {
            double sma = GhostCommNetSynchronousSma();
            double lan = GhostCommNetKscLanAt(startUT);
            const double argPe = 270.0;
            double mna = Wrap360(surfaceLonDeg - GhostCommNetKscLon) * Math.PI / 180.0;
            double alt = sma - KerbinRadiusMeters;
            uint pid = ScenarioWriter.DeriveVesselPersistentId(recordingId);
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(recordingId);

            var b = new RecordingBuilder(vesselName)
                .WithRecordingId(recordingId)
                .WithRecordedVesselGuid(guid)
                .WithRecordingGroup("Synthetic");
            b.AddPoint(startUT, 0.0, surfaceLonDeg, alt);
            b.AddOrbitSegment(startUT, endUT,
                inc: 0.0, ecc: 0.0, sma: sma, lan: lan, argPe: argPe, mna: mna, epoch: startUT);
            b.WithTerminalState((int)terminal);
            if (terminal == TerminalState.Orbiting)
                b.WithTerminalOrbit("Kerbin", sma, 0.0, 0.0, lan, argPe, mna, startUT);
            VesselSnapshotBuilder vessel = vesselSnapshot != null ? vesselSnapshot(pid) : null;
            if (vessel != null)
                b.WithVesselSnapshot(
                    vessel.WithLaunchGuid(guid)
                        .AsOrbiting(sma, 0.0, 0.0, lan: lan, argPe: argPe, mna: mna, epoch: startUT));
            b.WithGhostVisualSnapshot(
                ghostVisualSnapshot(pid)
                    .WithLaunchGuid(guid)
                    .AsOrbiting(sma, 0.0, 0.0, lan: lan, argPe: argPe, mna: mna, epoch: startUT));
            return b;
        }

        /// <summary>
        /// One copy of the relay craft on a Kerbin-synchronous equatorial orbit over
        /// <paramref name="surfaceLonDeg"/>. The orbit takes the pad vessel's shape (LAN of the
        /// KSC meridian at the start, argPe 270 so the true anomaly at the start is the
        /// longitude offset from the KSC). <paramref name="pilot"/> seats a roster kerbal in a
        /// Mk1 pod, which makes the RC-L01 (minimumCrew 1) a control point.
        /// </summary>
        internal static RecordingBuilder GhostCommNetRelayRecording(
            string recordingId, string vesselName, double startUT, double endUT,
            double surfaceLonDeg, string pilot, bool playbackEnabled, bool loop)
        {
            RecordingBuilder b = GhostCommNetSynchronousRecording(
                recordingId, vesselName, startUT, endUT, surfaceLonDeg,
                pid => VesselSnapshotBuilder.RelaySatellite(vesselName, pid, pilot),
                pid => VesselSnapshotBuilder.RelaySatellite(vesselName, pid, pilot),
                TerminalState.Orbiting);
            if (!playbackEnabled)
                b.WithPlaybackEnabled(false);
            if (loop)
            {
                // A pure orbital coast is not loopable, and SanitizeNonLoopableLoopPlayback
                // would clear the flag at load; a launch identity keeps it.
                b.WithLoopPlayback(true);
                b.WithLaunchIdentity("LaunchPad");
            }
            return b;
        }

        /// <summary>The three preset copies, clocked off the host save's UT.</summary>
        internal static RecordingBuilder[] GhostCommNetRelayPreset(double baseUT)
        {
            double start = baseUT + GhostCommNetRelayStartOffsetSeconds;
            double end = start + GhostCommNetRelayWindowSeconds;
            return new[]
            {
                GhostCommNetRelayRecording(
                    Parsek.InGameTests.GhostCommNetInGameTests.PresetRelayARecordingId,
                    GhostCommNetRelayAName, start, end, GhostCommNetKscLon,
                    GhostCommNetRelayPilot, playbackEnabled: true, loop: false),
                GhostCommNetRelayRecording(
                    Parsek.InGameTests.GhostCommNetInGameTests.PresetRelayBRecordingId,
                    GhostCommNetRelayBName, start, end,
                    Wrap180(GhostCommNetKscLon + GhostCommNetRelayBLonOffsetDeg),
                    null, playbackEnabled: false, loop: false),
                GhostCommNetRelayRecording(
                    Parsek.InGameTests.GhostCommNetInGameTests.PresetRelayCRecordingId,
                    GhostCommNetRelayCName,
                    baseUT - GhostCommNetRelayCStartLeadSeconds,
                    baseUT - GhostCommNetRelayCEndLeadSeconds,
                    Wrap180(GhostCommNetKscLon + GhostCommNetRelayCLonOffsetDeg),
                    null, playbackEnabled: true, loop: true),
            };
        }

        internal static string ReadFixtureVesselBlock(string fixture, string vesselName)
        {
            string path = Path.Combine(ProjectRoot, "harness", "fixtures", "saves", fixture, "persistent.sfs");
            Assert.True(File.Exists(path), "fixture save missing: " + path);
            string text = File.ReadAllText(path).Replace("\r\n", "\n");
            var m = Regex.Match(text,
                @"\n\t\tVESSEL\n\t\t\{\n\t\t\tpid = \w+\n\t\t\tpersistentId = \d+\n\t\t\tname = "
                + Regex.Escape(vesselName) + @"\n(?<body>.*?)\n\t\t\}\n",
                RegexOptions.Singleline);
            Assert.True(m.Success, "vessel '" + vesselName + "' not found in " + path);
            return m.Groups["body"].Value;
        }

        internal static double ReadVesselValue(string block, string key)
        {
            var m = Regex.Match("\n" + block, @"\n\t\t\t" + Regex.Escape(key) + @" = ([^\n]+)");
            Assert.True(m.Success, "VESSEL key missing: " + key);
            return double.Parse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        internal static double ReadOrbitValue(string block, string key)
        {
            var orbit = Regex.Match(block, @"\t\t\tORBIT\n\t\t\t\{\n(?<o>.*?)\n\t\t\t\}", RegexOptions.Singleline);
            Assert.True(orbit.Success, "VESSEL has no ORBIT node");
            var m = Regex.Match("\n" + orbit.Groups["o"].Value, @"\n\t\t\t\t" + Regex.Escape(key) + @" = ([^\n]+)");
            Assert.True(m.Success, "ORBIT key missing: " + key);
            return double.Parse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private static List<string> SnapshotCrew(ConfigNode vessel)
        {
            var crew = new List<string>();
            foreach (ConfigNode part in vessel.GetNodes("PART"))
                crew.AddRange(part.GetValues("crew"));
            return crew;
        }

        private static double TrueAnomalyDeg(double meanAnomalyRad, double ecc)
        {
            double e = meanAnomalyRad;
            for (int i = 0; i < 60; i++)
                e -= (e - ecc * Math.Sin(e) - meanAnomalyRad) / (1.0 - ecc * Math.Cos(e));
            double nu = 2.0 * Math.Atan2(Math.Sqrt(1.0 + ecc) * Math.Sin(e / 2.0),
                Math.Sqrt(1.0 - ecc) * Math.Cos(e / 2.0));
            return nu * 180.0 / Math.PI;
        }

        [Fact]
        public void GhostCommNetRelay_PhaseCalibrationIsTheGloopsPadVesselsOwnOrbit()
        {
            // The constants are the gloops-airshow pad vessel's saved values, verbatim.
            string capsule = ReadFixtureVesselBlock("gloops-airshow", "mk1-capsule");
            Assert.Equal(GhostCommNetKscLon, ReadVesselValue(capsule, "lon"));
            Assert.Equal(GhostCommNetKscLanAtRefUT, ReadOrbitValue(capsule, "LAN"));
            Assert.Equal(GhostCommNetKscLanRefUT, ReadOrbitValue(capsule, "EPH"));
            // PRELAUNCH at apoapsis with argPe 90: the pad is at element angle LAN + 270.
            Assert.Equal(Math.PI, ReadOrbitValue(capsule, "MNA"), 9);
            Assert.Equal(90.0, ReadOrbitValue(capsule, "LPE"), 5);
        }

        [Fact]
        public void GhostCommNetRelay_PhaseCalibrationPredictsOtherPadVesselsAtOtherClocks()
        {
            // LAN advances at the sidereal rate: two other fixtures' pad vessels, saved at other
            // UTs, sit where the rate puts them (to 0.002 deg, about 20 m at the surface).
            string b1 = ReadFixtureVesselBlock("b1-pad-craft", "#autoLOC_501224");
            Assert.True(Math.Abs(ReadOrbitValue(b1, "LAN")
                - GhostCommNetKscLanAt(ReadOrbitValue(b1, "EPH"))) < 0.002);
            string debris = ReadFixtureVesselBlock("eva2-lko-crewed", "Kerbal X Debris");
            Assert.True(Math.Abs(ReadOrbitValue(debris, "LAN")
                - GhostCommNetKscLanAt(ReadOrbitValue(debris, "EPH"))) < 0.002);
        }

        [Fact]
        public void GhostCommNetRelay_PhaseCalibrationPredictsAnOrbitingFixtureVesselsLongitude()
        {
            // The cross-check that matters: an ORBITING vessel in another fixture, whose saved
            // surface longitude KSP computed from its own orbit, lands where the calibration
            // says an element angle LAN + argPe + nu maps to (inclination 0.08 deg).
            string probe = ReadFixtureVesselBlock("eva2-lko-crewed", "Kerbal X Probe");
            double ut = ReadOrbitValue(probe, "EPH");
            double nu = TrueAnomalyDeg(ReadOrbitValue(probe, "MNA"), ReadOrbitValue(probe, "ECC"));
            double angle = ReadOrbitValue(probe, "LAN") + ReadOrbitValue(probe, "LPE") + nu;
            double predicted = GhostCommNetSurfaceLonOfElementAngle(angle, ut);
            double saved = ReadVesselValue(probe, "lon");
            Assert.True(Math.Abs(Wrap180(predicted - saved)) < 0.002,
                string.Format(CultureInfo.InvariantCulture,
                    "predicted lon {0:R} vs saved {1:R}", predicted, saved));
        }

        [Fact]
        public void GhostCommNetRelay_OrbitIsSynchronousAndSitsOverItsLongitude()
        {
            double sma = GhostCommNetSynchronousSma();
            double period = 2.0 * Math.PI * Math.Sqrt(sma * sma * sma / KerbinGravParameter);
            Assert.Equal(KerbinRotationPeriodSeconds, period, 6);
            Assert.InRange(sma - KerbinRadiusMeters, 2863000.0, 2864000.0);

            // At the start and 10,000 s later the element angle maps back to the authored
            // longitude (a circular orbit: nu = M).
            const double baseUT = 21.16;
            RecordingBuilder[] preset = GhostCommNetRelayPreset(baseUT);
            double[] lons =
            {
                GhostCommNetKscLon,
                Wrap180(GhostCommNetKscLon + GhostCommNetRelayBLonOffsetDeg),
                Wrap180(GhostCommNetKscLon + GhostCommNetRelayCLonOffsetDeg),
            };
            for (int i = 0; i < preset.Length; i++)
            {
                ConfigNode seg = preset[i].BuildTrajectoryNode().GetNode("ORBIT_SEGMENT");
                double epoch = double.Parse(seg.GetValue("epoch"), CultureInfo.InvariantCulture);
                double lan = double.Parse(seg.GetValue("lan"), CultureInfo.InvariantCulture);
                double argPe = double.Parse(seg.GetValue("argPe"), CultureInfo.InvariantCulture);
                double mna = double.Parse(seg.GetValue("mna"), CultureInfo.InvariantCulture);
                Assert.Equal("0", seg.GetValue("inc"));
                Assert.Equal("0", seg.GetValue("ecc"));
                foreach (double dt in new[] { 0.0, 10000.0 })
                {
                    double meanDeg = (mna + 2.0 * Math.PI * dt / period) * 180.0 / Math.PI;
                    double lon = GhostCommNetSurfaceLonOfElementAngle(lan + argPe + meanDeg, epoch + dt);
                    Assert.True(Math.Abs(Wrap180(lon - lons[i])) < 1e-6,
                        string.Format(CultureInfo.InvariantCulture,
                            "copy {0} at +{1}s sits over {2:R}, not {3:R}", i, dt, lon, lons[i]));
                }
            }
        }

        [Fact]
        public void GhostCommNetRelay_PresetCopiesCarryTheRulingShapes()
        {
            const double baseUT = 21.16;
            RecordingBuilder[] preset = GhostCommNetRelayPreset(baseUT);
            Recording a = MaterializeSpawnSafetyRecording(preset[0],
                Parsek.InGameTests.GhostCommNetInGameTests.PresetRelayARecordingId);
            Recording b = MaterializeSpawnSafetyRecording(preset[1],
                Parsek.InGameTests.GhostCommNetInGameTests.PresetRelayBRecordingId);
            Recording c = MaterializeSpawnSafetyRecording(preset[2],
                Parsek.InGameTests.GhostCommNetInGameTests.PresetRelayCRecordingId);

            // A: crewed (a pilot in the Mk1 pod), playback on, not looped, window open for the lane.
            Assert.True(a.PlaybackEnabled);
            Assert.False(a.LoopPlayback);
            Assert.Equal(baseUT + GhostCommNetRelayStartOffsetSeconds,
                GhostPlaybackEngine.ResolveGhostActivationStartUT(a), 6);
            Assert.True(a.EndUT - baseUT > 90000.0);
            Assert.Equal(new[] { GhostCommNetRelayPilot }, SnapshotCrew(a.VesselSnapshot));
            Assert.True(GhostPlaybackEngine.HasRenderableGhostData(a));

            // B: no crew, playback off, same window.
            Assert.False(b.PlaybackEnabled);
            Assert.False(b.LoopPlayback);
            Assert.Equal(a.EndUT, b.EndUT, 6);
            Assert.Empty(SnapshotCrew(b.VesselSnapshot));
            Assert.Empty(SnapshotCrew(c.VesselSnapshot));

            // C: looped and loopable (the flag survives SanitizeNonLoopableLoopPlayback), real run over.
            Assert.True(c.LoopPlayback);
            Assert.True(Recording.IsLoopableRecording(c));
            Assert.True(c.EndUT < baseUT);
            Assert.True(GhostPlaybackEngine.ResolveGhostActivationStartUT(c) > 0.0);

            // No TrackSections and one point: TrimBoringTail leaves the authored end alone.
            foreach (Recording r in new[] { a, b, c })
            {
                double endBefore = r.EndUT;
                Assert.False(RecordingOptimizer.TrimBoringTail(r, new List<Recording> { r }));
                Assert.Equal(endBefore, r.EndUT);
                Assert.Single(r.Points);
                Assert.Single(r.OrbitSegments);
            }
        }

        [Fact]
        public void GhostCommNetRelay_LoadLatchesAAndBInScopeAndLeavesCHistorical()
        {
            // The window premise the in-game rulings cell reads, through the production gates:
            // a scene that notes the playhead at the save's clock latches A and B (they start
            // 1 s later), not C (its real run ended 5 s before). A few seconds on, A and B are
            // in-window and C is excluded as historical-never-replayed (the spawn variant of
            // the scope gate, which a loop member's real run takes).
            const double baseUT = 21.16;
            RecordingBuilder[] preset = GhostCommNetRelayPreset(baseUT);
            string[] ids =
            {
                Parsek.InGameTests.GhostCommNetInGameTests.PresetRelayARecordingId,
                Parsek.InGameTests.GhostCommNetInGameTests.PresetRelayBRecordingId,
                Parsek.InGameTests.GhostCommNetInGameTests.PresetRelayCRecordingId,
            };
            PlaybackScopeTracker.ResetForTesting();
            try
            {
                var recs = new Recording[3];
                for (int i = 0; i < 3; i++)
                {
                    recs[i] = MaterializeSpawnSafetyRecording(preset[i], ids[i]);
                    PlaybackScopeTracker.NotePlayhead(ids[i], baseUT,
                        GhostPlaybackEngine.ResolveGhostActivationStartUT(recs[i]));
                }
                double now = baseUT + 5.0;
                var reasons = new string[3];
                for (int i = 0; i < 3; i++)
                {
                    Recording r = recs[i];
                    double activation = GhostPlaybackEngine.ResolveGhostActivationStartUT(r);
                    var input = new GhostCommNetEligibilityInput
                    {
                        HasRecordingId = true,
                        HasRenderableData = GhostPlaybackEngine.HasRenderableGhostData(r),
                        HistoricalNeverReplayed = GhostPlaybackLogic.ResolveHistoricalNeverReplayed(
                            r.LoopPlayback, false,
                            PlaybackScopeTracker.IsHistoricalNeverReplayed(ids[i], now, activation),
                            forSpawn: true),
                        ActivationStartUT = activation,
                        EndUT = r.EndUT,
                    };
                    reasons[i] = GhostCommNetMath.EvaluateEligibility(input, now).Reason;
                }
                Assert.Equal("in-window", reasons[0]);
                Assert.Equal("in-window", reasons[1]);
                Assert.Equal("historical-never-replayed", reasons[2]);
            }
            finally
            {
                PlaybackScopeTracker.ResetForTesting();
            }
        }

        [Fact]
        public void GhostCommNetRelay_SidecarRoundTripKeepsThePointAndTheOrbit()
        {
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            string dir = Path.Combine(Path.GetTempPath(), "parsek-cn-" + Guid.NewGuid().ToString("N"));
            try
            {
                var writer = new ScenarioWriter().WithV3Format();
                foreach (RecordingBuilder b in GhostCommNetRelayPreset(21.16))
                    writer.AddRecordingAsTree(b);
                try
                {
                    writer.WriteSidecarFiles(dir);
                }
                catch (InvalidOperationException ex)
                {
                    throw new InvalidOperationException(
                        ex.Message + "\n" + string.Join("\n", logLines), ex);
                }

                string recDir = Path.Combine(dir, "Parsek", "Recordings");
                string id = Parsek.InGameTests.GhostCommNetInGameTests.PresetRelayARecordingId;
                var loaded = new Recording { RecordingId = id };
                Assert.True(RecordingSidecarStore.LoadRecordingFilesFromPathsForTesting(
                    loaded,
                    Path.Combine(recDir, id + ".prec"),
                    Path.Combine(recDir, id + "_vessel.craft"),
                    Path.Combine(recDir, id + "_ghost.craft")));
                Assert.Single(loaded.Points);
                Assert.Single(loaded.OrbitSegments);
                Assert.Equal(GhostCommNetSynchronousSma(), loaded.OrbitSegments[0].semiMajorAxis, 3);
                Assert.NotNull(loaded.VesselSnapshot);
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
        }

        /// <summary>
        /// Injects ONLY <see cref="GhostCommNetRelayPreset"/> (the <c>ghost-commnet-relay</c>
        /// preset behind <c>CN-1-ghost-commnet-relay</c> / <c>CN-1T-ghost-commnet-relay-ts</c>):
        /// three committed single-recording trees, no RewindPoint sidecar. Authored against
        /// <c>gloops-airshow</c> (Valentina Kerman, a Pilot, is Available and on no vessel, so
        /// reserving her for relay A moves no one off the pad vessel). The clock is read off the
        /// target save; C's real run needs 20 s of history before it, so a save earlier than
        /// that is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("ghost-commnet-relay-fixture")]
        public void InjectGhostCommNetRelays()
        {
            InjectSingleSubjectPreset("ghost-commnet-relay-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(baseUT - GhostCommNetRelayCStartLeadSeconds > 0.0,
                        "ghost-commnet-relay needs a save clock past "
                        + GhostCommNetRelayCStartLeadSeconds.ToString("R", CultureInfo.InvariantCulture)
                        + " s for relay C's past real run; the save reads UT="
                        + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    foreach (RecordingBuilder b in GhostCommNetRelayPreset(baseUT))
                        writer.AddRecordingAsTree(b);
                },
                content =>
                {
                    Assert.Contains("vesselName = " + GhostCommNetRelayAName, content);
                    Assert.Contains("vesselName = " + GhostCommNetRelayBName, content);
                    Assert.Contains("vesselName = " + GhostCommNetRelayCName, content);
                    Assert.Contains(Parsek.InGameTests.GhostCommNetInGameTests.PresetRelayARecordingId, content);
                    Assert.Contains(Parsek.InGameTests.GhostCommNetInGameTests.PresetRelayBRecordingId, content);
                    Assert.Contains(Parsek.InGameTests.GhostCommNetInGameTests.PresetRelayCRecordingId, content);
                });
        }

        // ----- vessel-budget (VB-1): ghost map vessels vs the stock save-time vessel budget -----
        //
        // The subject of lane VB-1, which proves live that Parsek's ghost map ProtoVessels do not
        // count against GameSettings.MAX_VESSELS_BUDGET (Patches/FlightStateGhostBudgetPatch.cs;
        // KSP-SETTINGS-AUDIT-2026-09-26 S5). Each copy is an uncrewed ProbeShip (one
        // probeCoreSphere, type Probe) as its own committed single-recording tree on the
        // ghost-commnet-relay orbit shape: ONE point plus ONE Kerbin-synchronous equatorial
        // circular orbit segment, opening 1 s after the save's clock and running 100000 s. So in
        // the Tracking Station every copy is inside its window and gets one ghost map ProtoVessel
        // (a live, non-Debris, prst=True vessel in FlightGlobals.Vessels), and none ends during a
        // lane, so nothing spawns and the host's real vessel count stays what its FLIGHTSTATE
        // holds. The copies sit 360/N degrees apart so no two share a position. Host-agnostic:
        // the clock is read off the target save and the orbit is Kerbin's, so the lane can pick a
        // host for its real Debris vessels (VB-1 flies mun-orbit-recorded).

        internal const int VesselBudgetGhostCount = 8;
        internal const string VesselBudgetNamePrefix = "VB Probe ";
        internal const string VesselBudgetRecordingIdPrefix = "vb-probe-";

        internal static RecordingBuilder[] VesselBudgetPreset(double baseUT)
        {
            double start = baseUT + GhostCommNetRelayStartOffsetSeconds;
            double end = start + GhostCommNetRelayWindowSeconds;
            var copies = new RecordingBuilder[VesselBudgetGhostCount];
            for (int i = 0; i < VesselBudgetGhostCount; i++)
            {
                string id = VesselBudgetRecordingIdPrefix + (i + 1).ToString(CultureInfo.InvariantCulture);
                string name = VesselBudgetNamePrefix + (i + 1).ToString(CultureInfo.InvariantCulture);
                double lon = Wrap180(GhostCommNetKscLon + i * (360.0 / VesselBudgetGhostCount));
                copies[i] = GhostCommNetSynchronousRecording(
                    id, name, start, end, lon,
                    pid => VesselSnapshotBuilder.ProbeShip(name, pid),
                    pid => VesselSnapshotBuilder.ProbeShip(name, pid),
                    TerminalState.Orbiting);
            }
            return copies;
        }

        [Fact]
        public void VesselBudget_PresetCopiesAreInWindowUncrewedNonDebrisGhosts()
        {
            const double baseUT = 21745.96;
            RecordingBuilder[] preset = VesselBudgetPreset(baseUT);
            Assert.Equal(VesselBudgetGhostCount, preset.Length);
            var ids = new HashSet<string>();
            var lons = new HashSet<long>();
            for (int i = 0; i < preset.Length; i++)
            {
                string id = VesselBudgetRecordingIdPrefix + (i + 1).ToString(CultureInfo.InvariantCulture);
                Recording rec = MaterializeSpawnSafetyRecording(preset[i], id);
                Assert.True(ids.Add(rec.RecordingId));
                Assert.Equal(VesselBudgetNamePrefix + (i + 1).ToString(CultureInfo.InvariantCulture),
                    rec.VesselName);
                Assert.False(rec.IsDebris);
                Assert.True(rec.PlaybackEnabled);
                Assert.False(rec.LoopPlayback);
                Assert.Equal(baseUT + GhostCommNetRelayStartOffsetSeconds,
                    GhostPlaybackEngine.ResolveGhostActivationStartUT(rec), 6);
                Assert.True(rec.EndUT - baseUT > 90000.0, "the window must outlive any lane");
                Assert.Empty(SnapshotCrew(rec.VesselSnapshot));
                Assert.Equal("Probe", rec.VesselSnapshot.GetValue("type"));
                Assert.True(GhostPlaybackEngine.HasRenderableGhostData(rec));

                ConfigNode seg = preset[i].BuildTrajectoryNode().GetNode("ORBIT_SEGMENT");
                double mna = double.Parse(seg.GetValue("mna"), CultureInfo.InvariantCulture);
                Assert.True(lons.Add((long)Math.Round(mna * 1e6)), "two copies share a position");
            }
        }

        /// <summary>
        /// Injects ONLY <see cref="VesselBudgetPreset"/> (the <c>vessel-budget</c> preset behind
        /// <c>VB-1-ghost-vessel-budget</c>): eight committed single-recording trees, no RewindPoint
        /// sidecar. The host's FLIGHTSTATE is left as it is (the harness injects without a clean
        /// start), which is where the lane's real Debris vessels live.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("vessel-budget-fixture")]
        public void InjectVesselBudget()
        {
            InjectSingleSubjectPreset("vessel-budget-fixture",
                (writer, baseUT) =>
                {
                    foreach (RecordingBuilder b in VesselBudgetPreset(baseUT))
                        writer.AddRecordingAsTree(b);
                },
                content =>
                {
                    for (int i = 1; i <= VesselBudgetGhostCount; i++)
                    {
                        Assert.Contains("vesselName = " + VesselBudgetNamePrefix
                            + i.ToString(CultureInfo.InvariantCulture), content);
                        Assert.Contains(VesselBudgetRecordingIdPrefix
                            + i.ToString(CultureInfo.InvariantCulture), content);
                    }
                });
        }

        // ----- ghost-commnet-live (CN-2): relay, control point and occlusion around a LIVE probe -----
        //
        // The subject of lane CN-2, which proves design 15.6 on a REAL vessel's own CommNet node
        // rather than on a test-made endpoint. Host: duna-park-probe, whose ACTIVE vessel is the
        // uncrewed DD1 Duna Direct Probe (octo core + three RA-2 relays, 4.56e9 combined) on a
        // 718 km Duna orbit. Its antennas reach the KSC's DSN (2.5e11 in sandbox) out to about
        // 33.8 Gm and Kerbin is 10.7 Gm away, so the ONLY thing that cuts it off from home is
        // Duna itself: for about 900 s of every 12,108 s orbit the probe is behind Duna (stock
        // occluder radius 320 km x occlusionMultiplierAtm 0.75 = 240 km). The lane warps into
        // that window. Three committed single-recording trees ride the probe's OWN orbit (its
        // ORBIT node copied verbatim, mean anomaly offset), so the geometry relative to the probe
        // holds whenever the probe is behind Duna and does not hang on Kerbin's exact direction:
        //   cn2-limb-relay     "CN Limb Relay"     RC-L01 + RA-100, 90 deg ahead: at the limb,
        //                                           sees both the probe and Kerbin;
        //   cn2-shadow-relay   "CN Shadow Relay"   RC-L01 + RA-100, 2 deg ahead (36 km): links the
        //                                           probe but is behind Duna too, so it cannot
        //                                           carry it home (scenario 8, occlusion);
        //   cn2-control-point  "CN Control Point"  RC-L01 + Mk1 pod seating Valentina Kerman (a
        //                                           Pilot, Available, on no vessel), NO relay
        //                                           antenna, 5 deg behind (scenario 3).
        // All three open 1 s after the save's clock (so the load latches them into replay scope)
        // and run 100,000 s, so nothing ends or spawns during the lane. Where the probe is behind
        // Duna is derived from the stock ephemeris (StockEphemeris, pinned against two recorded
        // SOI crossings) and the probe's ORBIT node in GhostCommNetLaneGeometryTests, which also
        // pins GhostCommNetLiveWarpTargetUT inside the window the probe AND the shadow relay are
        // both occluded in, and every clearance and range the cells rely on.

        internal const double DunaParkProbeSaveUT = 9160396.7636916172;
        internal const string DunaParkProbeVesselName = "DD1 Duna Direct Probe";
        /// <summary>DD1's saved ORBIT node in duna-park-probe, verbatim (REF 6 = Duna).</summary>
        internal static readonly FixtureOrbitElements DunaParkProbeOrbit = new FixtureOrbitElements
        {
            Sma = 1038214.9499945882,
            Ecc = 0.0012696218422829151,
            IncDeg = 1.9668953082225138,
            LanDeg = 283.66711761433078,
            ArgPeDeg = 18.78926772112812,
            MnaRad = 1.6826751904359671,
            Epoch = 9160396.7636916172,
        };
        /// <summary>DD1's saved surface longitude, which calibrates Duna's rotation at the save UT.</summary>
        internal const double DunaParkProbeSavedLon = 15.529229975808326;
        internal const double DunaRotationPeriodSeconds = 65517.859375;
        internal const int DunaFlightGlobalsIndex = 6;
        internal const string GhostCommNetLivePilot = "Valentina Kerman";
        internal const string GhostCommNetLiveLimbName = "CN Limb Relay";
        internal const string GhostCommNetLiveShadowName = "CN Shadow Relay";
        internal const string GhostCommNetLiveControlName = "CN Control Point";
        internal const string GhostCommNetLiveRelayPart = "RelayAntenna100";
        internal const double GhostCommNetLiveStartOffsetSeconds = 1.0;
        internal const double GhostCommNetLiveWindowSeconds = 100000.0;
        internal const double GhostCommNetLiveLimbLeadDeg = 90.0;
        /// <summary>36 km: inside the near watch's 50 km, CN-2's Watch batch enters one on this ghost.</summary>
        internal const double GhostCommNetLiveShadowLeadDeg = 2.0;
        internal const double GhostCommNetLiveControlLeadDeg = -5.0;
        /// <summary>
        /// CN-2's WarpToUT target (the spec literal): 2,200 s after the save, inside the
        /// window where both the probe and the shadow relay are behind Duna (derived and pinned
        /// by GhostCommNetLaneGeometryTests).
        /// </summary>
        internal const double GhostCommNetLiveWarpTargetUT = 9162597.0;

        /// <summary>
        /// Surface longitude on Duna of a Duna-relative element-frame vector at a UT. Duna's
        /// rotation angle is read off DD1's own saved longitude at the save UT and advanced at
        /// the sidereal rate.
        /// </summary>
        internal static double DunaSurfaceLonDeg(FixtureVec3 dunaRelative, double ut)
        {
            double probeAngle = StockEphemeris.ElementAngleDeg(
                StockEphemeris.Position(DunaParkProbeOrbit, StockEphemeris.DunaGravParameter, DunaParkProbeSaveUT));
            double rotationAtSave = probeAngle - DunaParkProbeSavedLon;
            return StockEphemeris.Wrap180(StockEphemeris.ElementAngleDeg(dunaRelative) - rotationAtSave
                - 360.0 * (ut - DunaParkProbeSaveUT) / DunaRotationPeriodSeconds);
        }

        /// <summary>
        /// One committed recording on DD1's own Duna orbit, <paramref name="leadDeg"/> of mean
        /// anomaly ahead of the probe: ONE point at the start (Duna lat / lon / alt of that
        /// orbit position) plus ONE orbit segment to its end, terminal Orbiting with the same
        /// terminal orbit.
        /// </summary>
        internal static RecordingBuilder GhostCommNetDunaParkRecording(
            string recordingId, string vesselName, double startUT, double endUT, double leadDeg,
            Func<uint, VesselSnapshotBuilder> snapshot)
        {
            FixtureOrbitElements el = DunaParkProbeOrbit.WithMeanAnomalyOffset(leadDeg * Math.PI / 180.0);
            el.MnaRad = Wrap360(el.MnaRad * 180.0 / Math.PI) * Math.PI / 180.0;
            FixtureVec3 p = StockEphemeris.Position(el, StockEphemeris.DunaGravParameter, startUT);
            double lat = StockEphemeris.LatitudeDeg(p);
            double lon = DunaSurfaceLonDeg(p, startUT);
            double alt = p.Magnitude - StockEphemeris.DunaRadius;
            uint pid = ScenarioWriter.DeriveVesselPersistentId(recordingId);
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(recordingId);

            var b = new RecordingBuilder(vesselName)
                .WithRecordingId(recordingId)
                .WithRecordedVesselGuid(guid)
                .WithRecordingGroup("Synthetic");
            b.AddPoint(startUT, lat, lon, alt, body: "Duna");
            b.AddOrbitSegment(startUT, endUT,
                inc: el.IncDeg, ecc: el.Ecc, sma: el.Sma, lan: el.LanDeg, argPe: el.ArgPeDeg,
                mna: el.MnaRad, epoch: el.Epoch, body: "Duna");
            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit("Duna", el.Sma, el.Ecc, el.IncDeg, el.LanDeg, el.ArgPeDeg, el.MnaRad, el.Epoch);
            b.WithVesselSnapshot(snapshot(pid).WithLaunchGuid(guid)
                .AsOrbiting(el.Sma, el.Ecc, el.IncDeg, el.LanDeg, el.ArgPeDeg, el.MnaRad, el.Epoch,
                    refBody: DunaFlightGlobalsIndex));
            b.WithGhostVisualSnapshot(snapshot(pid).WithLaunchGuid(guid)
                .AsOrbiting(el.Sma, el.Ecc, el.IncDeg, el.LanDeg, el.ArgPeDeg, el.MnaRad, el.Epoch,
                    refBody: DunaFlightGlobalsIndex));
            return b;
        }

        /// <summary>The three CN-2 recordings, clocked off the host save's UT.</summary>
        internal static RecordingBuilder[] GhostCommNetLivePreset(double baseUT)
        {
            double start = baseUT + GhostCommNetLiveStartOffsetSeconds;
            double end = start + GhostCommNetLiveWindowSeconds;
            return new[]
            {
                GhostCommNetDunaParkRecording(
                    Parsek.InGameTests.GhostCommNetLiveInGameTests.LimbRelayRecordingId,
                    GhostCommNetLiveLimbName, start, end, GhostCommNetLiveLimbLeadDeg,
                    pid => VesselSnapshotBuilder.RelaySatellite(GhostCommNetLiveLimbName, pid,
                        relayPart: GhostCommNetLiveRelayPart)),
                GhostCommNetDunaParkRecording(
                    Parsek.InGameTests.GhostCommNetLiveInGameTests.ShadowRelayRecordingId,
                    GhostCommNetLiveShadowName, start, end, GhostCommNetLiveShadowLeadDeg,
                    pid => VesselSnapshotBuilder.RelaySatellite(GhostCommNetLiveShadowName, pid,
                        relayPart: GhostCommNetLiveRelayPart)),
                GhostCommNetDunaParkRecording(
                    Parsek.InGameTests.GhostCommNetLiveInGameTests.ControlPointRecordingId,
                    GhostCommNetLiveControlName, start, end, GhostCommNetLiveControlLeadDeg,
                    pid => VesselSnapshotBuilder.ControlPointSatellite(GhostCommNetLiveControlName, pid,
                        GhostCommNetLivePilot)),
            };
        }

        /// <summary>
        /// Injects ONLY <see cref="GhostCommNetLivePreset"/> (the <c>ghost-commnet-live</c>
        /// preset behind <c>CN-2-ghost-commnet-live-probe</c>): three committed
        /// single-recording trees, no RewindPoint sidecar. The geometry is derived against
        /// duna-park-probe's DD1 at that save's UT, so any other clock is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("ghost-commnet-live-fixture")]
        public void InjectGhostCommNetLive()
        {
            InjectSingleSubjectPreset("ghost-commnet-live-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - DunaParkProbeSaveUT) < 1e-3,
                        "ghost-commnet-live is derived against duna-park-probe's DD1 at UT "
                        + DunaParkProbeSaveUT.ToString("R", CultureInfo.InvariantCulture)
                        + "; the target save reads UT=" + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    foreach (RecordingBuilder b in GhostCommNetLivePreset(baseUT))
                        writer.AddRecordingAsTree(b);
                },
                content =>
                {
                    Assert.Contains("vesselName = " + GhostCommNetLiveLimbName, content);
                    Assert.Contains("vesselName = " + GhostCommNetLiveShadowName, content);
                    Assert.Contains("vesselName = " + GhostCommNetLiveControlName, content);
                    Assert.Contains("name = " + DunaParkProbeVesselName, content);
                });
        }

        // ----- ghost-commnet-lab (LAB-11): a ghost relay is a live science lab's only path home -----
        //
        // The subject of lane LAB-11, on lab-lko-relay (build_lab_seeded_variants.py): the LABX
        // Orbital Lab ORBITING Kerbin at about 107 x 92 km (inclination 0.09 deg), its lab holding
        // 12.5 science, and CommNetParams.enableGroundStations = False, so the KSC is the only
        // home (decompiled CommNetHome.CreateNode; AllowOtherLaunchSites is False). With the
        // save's occlusionMultiplierAtm = 1 the occluder is Kerbin's full radius and the KSC sees
        // the lab only within about 31 deg of longitude. ONE committed single-recording tree, the
        // CN-1 relay shape (GhostCommNetSynchronousRecording): an RC-L01 + RA-100 on a
        // Kerbin-synchronous equatorial orbit 50 deg WEST of the KSC, which the KSC sees (80 deg
        // horizon from synchronous height) and which sees the lab whenever the lab is within about
        // 111 deg of it. It opens 1 s after the save's clock (so the load latches it into replay
        // scope) and runs 100,000 s, so nothing ends or spawns during the lane. As the lab laps the
        // KSC eastward (relative rate 0.167 deg/s, synodic 2,152 s) it passes, from the save:
        // relay-only (until about UT 510), NO path at all (to about 1,345), relay-only (to about
        // 2,105), then direct. GhostCommNetLabLaneGeometryTests derives those windows with stock's
        // horizon-culling occluder test and pins both press UTs inside them.

        internal const double LabLkoRelaySaveUT = 355.83153320304433;
        internal const string LabLkoRelayVesselName = "LABX Orbital Lab";
        /// <summary>The lab's saved ORBIT node in lab-lko-relay, verbatim (REF 1 = Kerbin).</summary>
        internal static readonly FixtureOrbitElements LabLkoRelayOrbit = new FixtureOrbitElements
        {
            Sma = 699745.8283512796,
            Ecc = 0.01035403245671126,
            IncDeg = 0.089524385822714714,
            LanDeg = 136.74925454430991,
            ArgPeDeg = 177.84990197070871,
            MnaRad = 1.7774225278322933,
            Epoch = 355.83153320304433,
        };
        /// <summary>The lab's saved surface longitude, which the Kerbin rotation calibration must reproduce.</summary>
        internal const double LabLkoRelaySavedLon = -38.347974475418631;
        internal const string GhostCommNetLabRelayRecordingId = "lab11-relay";
        internal const string GhostCommNetLabRelayName = "LAB11 Relay";
        internal const string GhostCommNetLabRelayPart = "RelayAntenna100";
        /// <summary>The relay's synchronous station, degrees of longitude from the KSC (negative = west).</summary>
        internal const double GhostCommNetLabRelayLonOffsetDeg = -50.0;
        internal const double GhostCommNetLabStartOffsetSeconds = 1.0;
        internal const double GhostCommNetLabWindowSeconds = 100000.0;
        /// <summary>LAB-11's negative-control press: the lab has NO path home (spec literal).</summary>
        internal const double GhostCommNetLabControlPressUT = 900.0;
        /// <summary>LAB-11's window press: the relay ghost is the lab's only path home (spec literal).</summary>
        internal const double GhostCommNetLabWindowPressUT = 1700.0;
        /// <summary>How long after a press each window wait runs at 1x (spec literal: press + 15).</summary>
        internal const double GhostCommNetLabPressWaitSeconds = 15.0;

        /// <summary>The LAB-11 relay recording, clocked off the host save's UT.</summary>
        internal static RecordingBuilder[] GhostCommNetLabPreset(double baseUT)
        {
            double start = baseUT + GhostCommNetLabStartOffsetSeconds;
            double end = start + GhostCommNetLabWindowSeconds;
            return new[]
            {
                GhostCommNetSynchronousRecording(
                    GhostCommNetLabRelayRecordingId, GhostCommNetLabRelayName, start, end,
                    Wrap180(GhostCommNetKscLon + GhostCommNetLabRelayLonOffsetDeg),
                    pid => VesselSnapshotBuilder.RelaySatellite(GhostCommNetLabRelayName, pid,
                        relayPart: GhostCommNetLabRelayPart),
                    pid => VesselSnapshotBuilder.RelaySatellite(GhostCommNetLabRelayName, pid,
                        relayPart: GhostCommNetLabRelayPart),
                    TerminalState.Orbiting),
            };
        }

        /// <summary>
        /// Injects ONLY <see cref="GhostCommNetLabPreset"/> (the <c>ghost-commnet-lab</c> preset
        /// behind <c>LAB-11-lab-transmit-ghost-relay</c>): one committed single-recording tree,
        /// no RewindPoint sidecar. The windows are derived against lab-lko-relay's lab at that
        /// save's UT with ground stations off, so any other clock, or a save that still has its
        /// ground stations, is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("ghost-commnet-lab-fixture")]
        public void InjectGhostCommNetLab()
        {
            InjectSingleSubjectPreset("ghost-commnet-lab-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - LabLkoRelaySaveUT) < 1e-3,
                        "ghost-commnet-lab is derived against lab-lko-relay's lab at UT "
                        + LabLkoRelaySaveUT.ToString("R", CultureInfo.InvariantCulture)
                        + "; the target save reads UT=" + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    foreach (RecordingBuilder b in GhostCommNetLabPreset(baseUT))
                        writer.AddRecordingAsTree(b);
                },
                content =>
                {
                    Assert.Contains("vesselName = " + GhostCommNetLabRelayName, content);
                    Assert.Contains("name = " + LabLkoRelayVesselName, content);
                    Assert.Contains("enableGroundStations = False", content);
                });
        }

        // ----- ghost-commnet-timeline (CN-3): a relay's timeline through a rails warp -----
        //
        // The subject of lane CN-3, on gloops-airshow (pad vessel, sandbox, save UT 21.16).
        // Three committed single-recording trees on Kerbin-synchronous orbits east of the KSC
        // (GhostCommNetSynchronousRecording, the CN-1 orbit shape), all opening 1 s after the
        // save's clock; the lane's rails warp (WarpToUT 621, maxRate 10) crosses one recorded
        // transition of each:
        //   cn3-deploy-relay  "CN Deploy Relay"  RC-L01 + HG-5 (deployable RELAY 5e6), a
        //                                         DeployableExtended event at save + 150 s:
        //                                         registered with no relay power, relays from
        //                                         the event on (scenario 9);
        //   cn3-doomed-relay  "CN Doomed Relay"  RC-L01 + RA-2, terminal Destroyed at save +
        //                                         250 s, no end snapshot: relays to its end and
        //                                         never after (scenario 10);
        //   cn3-held-relay    "CN Held Relay"    RC-L01 + RA-2, terminal Orbiting at save +
        //                                         350 s: the warp defers its spawn, the retry
        //                                         spawns it in the same frame at EndUT (no
        //                                         node is held), and the node is handed to
        //                                         the spawned vessel's own stock node (the
        //                                         hand-off half of scenario 1).

        internal const double GhostCommNetTimelineSaveUT = 21.159999999999638;
        internal const string GhostCommNetTimelineDeployName = "CN Deploy Relay";
        internal const string GhostCommNetTimelineDoomedName = "CN Doomed Relay";
        internal const string GhostCommNetTimelineHeldName = "CN Held Relay";
        internal const double GhostCommNetTimelineStartOffsetSeconds = 1.0;
        internal const double GhostCommNetTimelineWindowSeconds = 100000.0;
        internal const double GhostCommNetTimelineDeployOffsetSeconds = 150.0;
        internal const double GhostCommNetTimelineDoomedEndOffsetSeconds = 250.0;
        internal const double GhostCommNetTimelineHeldEndOffsetSeconds = 350.0;
        internal const double GhostCommNetTimelineDeployLonOffsetDeg = 60.0;
        internal const double GhostCommNetTimelineDoomedLonOffsetDeg = 90.0;
        internal const double GhostCommNetTimelineHeldLonOffsetDeg = 120.0;
        /// <summary>The HG-5 is part index 1 of DeployableRelaySatellite (100000 + 1 * 1111).</summary>
        internal const uint GhostCommNetTimelineDeployPartPid = 101111u;
        internal const string GhostCommNetTimelineDeployPartName = "HighGainAntenna5.v2";
        /// <summary>CN-3's WarpToUT target (the spec literal): past all three transitions.</summary>
        internal const double GhostCommNetTimelineWarpTargetUT = 621.0;

        /// <summary>The three CN-3 recordings, clocked off the host save's UT.</summary>
        internal static RecordingBuilder[] GhostCommNetTimelinePreset(double baseUT)
        {
            double start = baseUT + GhostCommNetTimelineStartOffsetSeconds;
            RecordingBuilder deploy = GhostCommNetSynchronousRecording(
                Parsek.InGameTests.GhostCommNetTimelineInGameTests.DeployRelayRecordingId,
                GhostCommNetTimelineDeployName, start, start + GhostCommNetTimelineWindowSeconds,
                Wrap180(GhostCommNetKscLon + GhostCommNetTimelineDeployLonOffsetDeg),
                pid => VesselSnapshotBuilder.DeployableRelaySatellite(GhostCommNetTimelineDeployName, pid, extended: true),
                pid => VesselSnapshotBuilder.DeployableRelaySatellite(GhostCommNetTimelineDeployName, pid, extended: false),
                TerminalState.Orbiting);
            deploy.AddPartEvent(baseUT + GhostCommNetTimelineDeployOffsetSeconds,
                GhostCommNetTimelineDeployPartPid, (int)PartEventType.DeployableExtended,
                GhostCommNetTimelineDeployPartName);
            RecordingBuilder doomed = GhostCommNetSynchronousRecording(
                Parsek.InGameTests.GhostCommNetTimelineInGameTests.DoomedRelayRecordingId,
                GhostCommNetTimelineDoomedName, start, baseUT + GhostCommNetTimelineDoomedEndOffsetSeconds,
                Wrap180(GhostCommNetKscLon + GhostCommNetTimelineDoomedLonOffsetDeg),
                null,
                pid => VesselSnapshotBuilder.RelaySatellite(GhostCommNetTimelineDoomedName, pid),
                TerminalState.Destroyed);
            RecordingBuilder held = GhostCommNetSynchronousRecording(
                Parsek.InGameTests.GhostCommNetTimelineInGameTests.HeldRelayRecordingId,
                GhostCommNetTimelineHeldName, start, baseUT + GhostCommNetTimelineHeldEndOffsetSeconds,
                Wrap180(GhostCommNetKscLon + GhostCommNetTimelineHeldLonOffsetDeg),
                pid => VesselSnapshotBuilder.RelaySatellite(GhostCommNetTimelineHeldName, pid),
                pid => VesselSnapshotBuilder.RelaySatellite(GhostCommNetTimelineHeldName, pid),
                TerminalState.Orbiting);
            return new[] { deploy, doomed, held };
        }

        /// <summary>
        /// Injects ONLY <see cref="GhostCommNetTimelinePreset"/> (the
        /// <c>ghost-commnet-timeline</c> preset behind <c>CN-3-ghost-commnet-timeline-warp</c>):
        /// three committed single-recording trees, no RewindPoint sidecar. The lane's warp
        /// target is a literal against gloops-airshow's clock, so any other clock is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("ghost-commnet-timeline-fixture")]
        public void InjectGhostCommNetTimeline()
        {
            InjectSingleSubjectPreset("ghost-commnet-timeline-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - GhostCommNetTimelineSaveUT) < 1e-3,
                        "ghost-commnet-timeline is clocked against gloops-airshow at UT "
                        + GhostCommNetTimelineSaveUT.ToString("R", CultureInfo.InvariantCulture)
                        + "; the target save reads UT=" + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    foreach (RecordingBuilder b in GhostCommNetTimelinePreset(baseUT))
                        writer.AddRecordingAsTree(b);
                },
                content =>
                {
                    Assert.Contains("vesselName = " + GhostCommNetTimelineDeployName, content);
                    Assert.Contains("vesselName = " + GhostCommNetTimelineDoomedName, content);
                    Assert.Contains("vesselName = " + GhostCommNetTimelineHeldName, content);
                });
        }

        // ----- placed-part-hold (PLH-1): a placed part's ghost stands from its placement -----
        //
        // The subject of lane PLH-1 (todo PLACED-PART-GHOST-LATE-START), on gloops-airshow (pad
        // vessel, sandbox, save UT 21.16). ONE committed tree in the shape the 2026-12-11 Minmus 9
        // members have: an EVA kerbal (Bob, Available in the host's roster) whose recording places
        // a DeployedSeismicSensor, joined by a GroundPartPlaced branch point at the placement. The
        // member's recording STARTS at the placement (ExplicitStartUT) but its first sample comes
        // 120 s later, in a SurfaceStationary Absolute section, so its ghost activation start is
        // that first sample. Both rows are stamped split rule version 4 (organized, as every
        // current commit leaves them), so the load pass neither merges, cuts nor trims them, and
        // both end Landed an hour out, past the lane. The part stands about 117 m north of the
        // pad, outside the 50 m launch-site circle, so the launch-site ghost rule never hides it.
        //   plh1-kerbal  "Bob Kerman"          EVA, save + 30 s walking to the site, places the
        //                                       part at save + 60 s, stands beside it to the end;
        //   plh1-part    "PLH Seismic Sensor"  ExplicitStartUT = save + 60 s (the placement, with
        //                                       its InventoryPartPlaced event), first sample at
        //                                       save + 180 s, standing to save + 3600 s.

        internal const double PlacedPartHoldSaveUT = 21.159999999999638;
        internal const string PlacedPartHoldKerbalRecordingId = "plh1-kerbal";
        internal const string PlacedPartHoldPartRecordingId = "plh1-part";
        internal const string PlacedPartHoldBranchPointId = "plh1-placed";
        internal const string PlacedPartHoldKerbalName = "Bob Kerman";
        internal const string PlacedPartHoldPartVesselName = "PLH Seismic Sensor";
        internal const string PlacedPartHoldPartName = "DeployedSeismicSensor";
        internal const uint PlacedPartHoldKerbalPid = 71000901u;
        internal const uint PlacedPartHoldPartVesselPid = 71000902u;
        /// <summary>The placed part is part index 0 of its snapshot (100000 + 0 * 1111).</summary>
        internal const uint PlacedPartHoldPartPid = 100000u;
        internal const double PlacedPartHoldKerbalStartOffsetSeconds = 30.0;
        internal const double PlacedPartHoldPlacementOffsetSeconds = 60.0;
        internal const double PlacedPartHoldFirstSampleOffsetSeconds = 180.0;
        internal const double PlacedPartHoldEndOffsetSeconds = 3600.0;
        internal const double PlacedPartHoldSiteLat = -0.0860;
        internal const double PlacedPartHoldSiteLon = -74.557683401431589;
        internal const double PlacedPartHoldSiteAlt = 70.0;
        /// <summary>The kerbal's walk starts about 30 m south of the site, toward the pad.</summary>
        internal const double PlacedPartHoldKerbalWalkStartLat = -0.0889;
        /// <summary>PLH-1's in-gap WarpToUT target (the spec literal): past the placement, before the first sample.</summary>
        internal const double PlacedPartHoldGapWarpTargetUT = 140.0;
        /// <summary>PLH-1's second WarpToUT target (the spec literal): past the first sample.</summary>
        internal const double PlacedPartHoldAfterWarpTargetUT = 240.0;

        /// <summary>The kerbal, the placed part and their GroundPartPlaced branch point.</summary>
        internal static (RecordingBuilder[] builders, BranchPoint[] branchPoints) PlacedPartHoldPreset(double baseUT)
        {
            double kerbalStart = baseUT + PlacedPartHoldKerbalStartOffsetSeconds;
            double placed = baseUT + PlacedPartHoldPlacementOffsetSeconds;
            double firstSample = baseUT + PlacedPartHoldFirstSampleOffsetSeconds;
            double end = baseUT + PlacedPartHoldEndOffsetSeconds;
            const double besideSiteLat = PlacedPartHoldSiteLat - 0.0002;

            var kerbal = new RecordingBuilder(PlacedPartHoldKerbalName)
                .WithRecordingId(PlacedPartHoldKerbalRecordingId)
                .WithVesselPersistentId(PlacedPartHoldKerbalPid)
                .WithEvaCrewName(PlacedPartHoldKerbalName)
                .WithSplitRuleVersion(SplitRuleV4.Version)
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);
            kerbal.AddPoint(kerbalStart, PlacedPartHoldKerbalWalkStartLat, PlacedPartHoldSiteLon, PlacedPartHoldSiteAlt);
            kerbal.AddPoint(kerbalStart + 15.0, 0.5 * (PlacedPartHoldKerbalWalkStartLat + besideSiteLat),
                PlacedPartHoldSiteLon, PlacedPartHoldSiteAlt);
            kerbal.AddPoint(placed, besideSiteLat, PlacedPartHoldSiteLon, PlacedPartHoldSiteAlt);
            kerbal.AddPoint(end, besideSiteLat, PlacedPartHoldSiteLon, PlacedPartHoldSiteAlt);
            kerbal.WithTerminalState((int)TerminalState.Landed);
            kerbal.WithGhostVisualSnapshot(VesselSnapshotBuilder.EvaKerbal(PlacedPartHoldKerbalName, PlacedPartHoldKerbalPid)
                .AsLanded(PlacedPartHoldKerbalWalkStartLat, PlacedPartHoldSiteLon, PlacedPartHoldSiteAlt));
            kerbal.WithVesselSnapshot(VesselSnapshotBuilder.EvaKerbal(PlacedPartHoldKerbalName, PlacedPartHoldKerbalPid)
                .AsLanded(besideSiteLat, PlacedPartHoldSiteLon, PlacedPartHoldSiteAlt));

            var part = new RecordingBuilder(PlacedPartHoldPartVesselName)
                .WithRecordingId(PlacedPartHoldPartRecordingId)
                .WithVesselPersistentId(PlacedPartHoldPartVesselPid)
                .WithSplitRuleVersion(SplitRuleV4.Version)
                .WithExplicitStartUT(placed)
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .AsPlacedGroundPart(PlacedPartHoldPartPid, PlacedPartHoldPartName, placed);
            part.AddPoint(firstSample, PlacedPartHoldSiteLat, PlacedPartHoldSiteLon, PlacedPartHoldSiteAlt);
            part.AddPoint(end, PlacedPartHoldSiteLat, PlacedPartHoldSiteLon, PlacedPartHoldSiteAlt);
            part.AddTrackSection(
                SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute,
                TrackSectionSource.Background, firstSample, end, sampleRateHz: 1.0f);
            part.WithTerminalState((int)TerminalState.Landed);
            part.WithTerrainHeightAtEnd(PlacedPartHoldSiteAlt - 0.5);
            VesselSnapshotBuilder PartSnapshot() => new VesselSnapshotBuilder()
                .WithName(PlacedPartHoldPartVesselName)
                .WithPersistentId(PlacedPartHoldPartVesselPid)
                .AddPart(PlacedPartHoldPartName)
                .AsLanded(PlacedPartHoldSiteLat, PlacedPartHoldSiteLon, PlacedPartHoldSiteAlt);
            part.WithGhostVisualSnapshot(PartSnapshot());
            part.WithVesselSnapshot(PartSnapshot());

            BranchPoint bp = ScenarioWriter.GroundPartPlacedBranch(
                PlacedPartHoldBranchPointId, PlacedPartHoldKerbalRecordingId,
                PlacedPartHoldPartRecordingId, placed);
            return (new[] { kerbal, part }, new[] { bp });
        }

        /// <summary>
        /// Injects ONLY <see cref="PlacedPartHoldPreset"/> (the <c>placed-part-hold</c> preset
        /// behind <c>PLH-1-placed-part-hold-from-placement</c>): one committed two-recording tree,
        /// no RewindPoint sidecar. The lane's warp targets are literals against gloops-airshow's
        /// clock, so any other clock is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("placed-part-hold-fixture")]
        public void InjectPlacedPartHold()
        {
            InjectSingleSubjectPreset("placed-part-hold-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - PlacedPartHoldSaveUT) < 1e-3,
                        "placed-part-hold is clocked against gloops-airshow at UT "
                        + PlacedPartHoldSaveUT.ToString("R", CultureInfo.InvariantCulture)
                        + "; the target save reads UT=" + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    var preset = PlacedPartHoldPreset(baseUT);
                    writer.AddRecordingsAsTree(preset.builders, branchPoints: preset.branchPoints);
                },
                content =>
                {
                    Assert.Contains("vesselName = " + PlacedPartHoldPartVesselName, content);
                    Assert.Contains("vesselName = " + PlacedPartHoldKerbalName, content);
                    Assert.Contains("type = " + ((int)BranchPointType.GroundPartPlaced).ToString(CultureInfo.InvariantCulture), content);
                });
        }

        // ----- placed-part-spawn (PLH-2): a placed part spawns on the ground, not 2 m up -----
        //
        // The subject of lane PLH-2 (todo PLACED-PART-SPAWN-FLOATS), on gloops-airshow (pad
        // vessel, sandbox, save UT 21.16), PLH-1's site. ONE committed tree: an EVA kerbal (Bob)
        // places a deployed science part (snapshot vessel type DeployedSciencePart) at save +
        // 15 s, joined by a GroundPartPlaced branch point; the part's recording starts and has
        // its first sample at the placement and ENDS Landed at save + 75 s, so the lane's warp
        // crosses its end and the end spawn makes it a real vessel in flight. Its recorded
        // altitude stands 0.15 m above the PQS terrain PLH-1's flight measured at the site
        // (`TailLift ... curTerrain=63.3`): inside the old 2 m landed safety floor, which lifted
        // it to terrain + 2 m (`Clamped altitude for LANDED spawn ... below-pqs-floor`); the fix
        // seats it on the ground collider at that 0.15 m clearance (the stored
        // TerrainHeightAtEnd is the same PQS value). The kerbal ends an hour out, so he
        // never spawns during the lane; both rows are split rule version 4 (organized).
        //   plh2-kerbal  "Bob Kerman"        EVA, save + 5 s walking to the site, places the part
        //                                     at save + 15 s, stands beside it to save + 3600 s;
        //   plh2-part    "PLH Spawn Sensor"  DeployedSeismicSensor, placement to save + 75 s.

        internal const double PlacedPartSpawnSaveUT = PlacedPartHoldSaveUT;
        internal const string PlacedPartSpawnKerbalRecordingId = "plh2-kerbal";
        internal const string PlacedPartSpawnPartRecordingId = "plh2-part";
        internal const string PlacedPartSpawnBranchPointId = "plh2-placed";
        internal const string PlacedPartSpawnKerbalName = "Bob Kerman";
        internal const string PlacedPartSpawnPartVesselName = "PLH Spawn Sensor";
        internal const string PlacedPartSpawnPartName = "DeployedSeismicSensor";
        internal const string PlacedPartSpawnVesselType = "DeployedSciencePart";
        internal const uint PlacedPartSpawnKerbalPid = 71000911u;
        internal const uint PlacedPartSpawnPartVesselPid = 71000912u;
        /// <summary>The placed part is part index 0 of its snapshot (100000 + 0 * 1111).</summary>
        internal const uint PlacedPartSpawnPartPid = 100000u;
        internal const double PlacedPartSpawnKerbalStartOffsetSeconds = 5.0;
        internal const double PlacedPartSpawnPlacementOffsetSeconds = 15.0;
        internal const double PlacedPartSpawnPartEndOffsetSeconds = 75.0;
        internal const double PlacedPartSpawnKerbalEndOffsetSeconds = 3600.0;
        internal const double PlacedPartSpawnSiteLat = PlacedPartHoldSiteLat;
        internal const double PlacedPartSpawnSiteLon = PlacedPartHoldSiteLon;
        /// <summary>The site's PQS terrain altitude, as PLH-1's flight measured it (F1).</summary>
        internal const double PlacedPartSpawnSitePqsTerrain = 63.3;
        /// <summary>The part's recorded altitude: 0.15 m above the PQS terrain.</summary>
        internal const double PlacedPartSpawnSiteAlt = 63.45;
        /// <summary>The kerbal's walk starts about 30 m south of the site, toward the pad.</summary>
        internal const double PlacedPartSpawnKerbalWalkStartLat = PlacedPartHoldKerbalWalkStartLat;
        /// <summary>PLH-2's WarpToUT target (the spec literal): past the part's end.</summary>
        internal const double PlacedPartSpawnWarpTargetUT = 130.0;

        /// <summary>The kerbal, the placed part and their GroundPartPlaced branch point.</summary>
        internal static (RecordingBuilder[] builders, BranchPoint[] branchPoints) PlacedPartSpawnPreset(double baseUT)
        {
            double kerbalStart = baseUT + PlacedPartSpawnKerbalStartOffsetSeconds;
            double placed = baseUT + PlacedPartSpawnPlacementOffsetSeconds;
            double partEnd = baseUT + PlacedPartSpawnPartEndOffsetSeconds;
            double kerbalEnd = baseUT + PlacedPartSpawnKerbalEndOffsetSeconds;
            const double besideSiteLat = PlacedPartSpawnSiteLat - 0.0002;
            const double kerbalAlt = PlacedPartSpawnSiteAlt;

            var kerbal = new RecordingBuilder(PlacedPartSpawnKerbalName)
                .WithRecordingId(PlacedPartSpawnKerbalRecordingId)
                .WithVesselPersistentId(PlacedPartSpawnKerbalPid)
                .WithEvaCrewName(PlacedPartSpawnKerbalName)
                .WithSplitRuleVersion(SplitRuleV4.Version)
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);
            kerbal.AddPoint(kerbalStart, PlacedPartSpawnKerbalWalkStartLat, PlacedPartSpawnSiteLon, kerbalAlt);
            kerbal.AddPoint(placed, besideSiteLat, PlacedPartSpawnSiteLon, kerbalAlt);
            kerbal.AddPoint(kerbalEnd, besideSiteLat, PlacedPartSpawnSiteLon, kerbalAlt);
            kerbal.WithTerminalState((int)TerminalState.Landed);
            kerbal.WithTerrainHeightAtEnd(PlacedPartSpawnSitePqsTerrain);
            kerbal.WithGhostVisualSnapshot(VesselSnapshotBuilder.EvaKerbal(PlacedPartSpawnKerbalName, PlacedPartSpawnKerbalPid)
                .AsLanded(PlacedPartSpawnKerbalWalkStartLat, PlacedPartSpawnSiteLon, kerbalAlt));
            kerbal.WithVesselSnapshot(VesselSnapshotBuilder.EvaKerbal(PlacedPartSpawnKerbalName, PlacedPartSpawnKerbalPid)
                .AsLanded(besideSiteLat, PlacedPartSpawnSiteLon, kerbalAlt));

            var part = new RecordingBuilder(PlacedPartSpawnPartVesselName)
                .WithRecordingId(PlacedPartSpawnPartRecordingId)
                .WithVesselPersistentId(PlacedPartSpawnPartVesselPid)
                .WithSplitRuleVersion(SplitRuleV4.Version)
                .WithExplicitStartUT(placed)
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .AsPlacedGroundPart(PlacedPartSpawnPartPid, PlacedPartSpawnPartName, placed);
            part.AddPoint(placed, PlacedPartSpawnSiteLat, PlacedPartSpawnSiteLon, PlacedPartSpawnSiteAlt);
            part.AddPoint(partEnd, PlacedPartSpawnSiteLat, PlacedPartSpawnSiteLon, PlacedPartSpawnSiteAlt);
            part.AddTrackSection(
                SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute,
                TrackSectionSource.Background, placed, partEnd, sampleRateHz: 1.0f);
            part.WithTerminalState((int)TerminalState.Landed);
            part.WithTerrainHeightAtEnd(PlacedPartSpawnSitePqsTerrain);
            VesselSnapshotBuilder PartSnapshot() => new VesselSnapshotBuilder()
                .WithName(PlacedPartSpawnPartVesselName)
                .WithPersistentId(PlacedPartSpawnPartVesselPid)
                .WithType(PlacedPartSpawnVesselType)
                .AddPart(PlacedPartSpawnPartName)
                .AsLanded(PlacedPartSpawnSiteLat, PlacedPartSpawnSiteLon, PlacedPartSpawnSiteAlt);
            part.WithGhostVisualSnapshot(PartSnapshot());
            part.WithVesselSnapshot(PartSnapshot());

            BranchPoint bp = ScenarioWriter.GroundPartPlacedBranch(
                PlacedPartSpawnBranchPointId, PlacedPartSpawnKerbalRecordingId,
                PlacedPartSpawnPartRecordingId, placed);
            return (new[] { kerbal, part }, new[] { bp });
        }

        /// <summary>
        /// Injects ONLY <see cref="PlacedPartSpawnPreset"/> (the <c>placed-part-spawn</c> preset
        /// behind <c>PLH-2-placed-part-spawns-on-ground</c>): one committed two-recording tree,
        /// no RewindPoint sidecar. The lane's warp target is a literal against gloops-airshow's
        /// clock, so any other clock is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("placed-part-spawn-fixture")]
        public void InjectPlacedPartSpawn()
        {
            InjectSingleSubjectPreset("placed-part-spawn-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - PlacedPartSpawnSaveUT) < 1e-3,
                        "placed-part-spawn is clocked against gloops-airshow at UT "
                        + PlacedPartSpawnSaveUT.ToString("R", CultureInfo.InvariantCulture)
                        + "; the target save reads UT=" + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    var preset = PlacedPartSpawnPreset(baseUT);
                    writer.AddRecordingsAsTree(preset.builders, branchPoints: preset.branchPoints);
                },
                content =>
                {
                    Assert.Contains("vesselName = " + PlacedPartSpawnPartVesselName, content);
                    Assert.Contains("vesselName = " + PlacedPartSpawnKerbalName, content);
                    Assert.Contains("type = " + ((int)BranchPointType.GroundPartPlaced).ToString(CultureInfo.InvariantCulture), content);
                });
        }

        /// <summary>
        /// Injects ONLY <see cref="DrillHarvestRouteTree"/> (the <c>drill-harvest-route</c>
        /// preset behind <c>HV-1-harvest-route-analysis</c>): the M2 synthetic drill-run
        /// tree <c>tree-drill-harvest-m2</c>, which
        /// <c>LogisticsHarvestRuntimeTests.HarvestRoute_AnalyzesEligible_FromSyntheticRecording</c>
        /// needs and every committed host withholds. The <c>all-synthetic</c> corpus carries
        /// the same tree, but also the multi-stop and multi-origin route trees and dozens of
        /// other recordings, which would move the rest of the Logistics category's measured
        /// roster; this preset adds the one subject and nothing else.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("drill-harvest-route-fixture")]
        public void InjectDrillHarvestRoute()
        {
            InjectSingleSubjectPreset("drill-harvest-route-fixture",
                (writer, baseUT) => writer.AddTree(DrillHarvestRouteTree(baseUT)),
                content =>
                {
                    Assert.Contains("tree-drill-harvest-m2", content);
                    Assert.Contains("m2-drill-root", content);
                    Assert.Contains("m2-drill-dock", content);
                });
        }

        /// <summary>
        /// Injects ONLY <see cref="OuterPlanetsFixture"/> (the <c>outer-planets</c> preset behind
        /// <c>OPM-1-outer-planets-replays</c>, modded-planets install only): three committed
        /// single-recording trees, no RewindPoint sidecar. The lane's warp targets are literals
        /// against gloops-airshow's clock, so any other clock is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("outer-planets-fixture")]
        public void InjectOuterPlanets()
        {
            InjectSingleSubjectPreset("outer-planets-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - OuterPlanetsFixture.HostSaveUT) < 1e-3,
                        "outer-planets is clocked against gloops-airshow at UT "
                        + OuterPlanetsFixture.HostSaveUT.ToString("R", CultureInfo.InvariantCulture)
                        + "; the target save reads UT=" + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    OuterPlanetsFixture.PopulateWriter(writer, baseUT);
                },
                content =>
                {
                    foreach (var e in Parsek.InGameTests.OuterPlanetsReplayPreset.Entries)
                    {
                        Assert.Contains(e.RecordingId, content);
                        Assert.Contains("vesselName = " + e.VesselName, content);
                    }
                });
        }

        /// <summary>
        /// Injects ONLY <see cref="MohoDirectLandingFixture"/> (the <c>moho-direct-landing</c> preset behind
        /// <c>V3M-moho-landing-loop</c>): one committed recording at the UTs the real flight had, so a target
        /// save whose clock is past the flight's start is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("moho-direct-landing-fixture")]
        public void InjectMohoDirectLanding()
        {
            InjectSingleSubjectPreset("moho-direct-landing-fixture",
                (writer, baseUT) =>
                {
                    double startUT = MohoDirectLandingFixture.FlownSections()[0].startUT;
                    Assert.True(baseUT < startUT, "moho-direct-landing flies after the host's clock, from UT "
                        + startUT.ToString("R", CultureInfo.InvariantCulture) + "; the target save reads UT="
                        + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    MohoDirectLandingFixture.PopulateWriter(writer);
                },
                content =>
                {
                    Assert.Contains(MohoDirectLandingFixture.RecordingId, content);
                    Assert.Contains("vesselName = " + MohoDirectLandingFixture.VesselName, content);
                });
        }

        /// <summary>
        /// Injects ONLY <see cref="LowCaptureLandingFixture"/> (the <c>low-capture-landing</c> preset behind
        /// <c>LCO-2-dres-low-capture-landing-loop</c>): one committed flight to Dres in four rows, at the UTs it was
        /// computed for, so a target save whose clock is past the flight's start is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("low-capture-landing-fixture")]
        public void InjectLowCaptureLanding()
        {
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE") ?? "1.sfs";
            string kspRoot = ResolveKspRoot(), saveDir = Path.Combine(kspRoot, "saves",
                System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME") ?? "low-capture-landing-fixture");
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);
            string[] targets = { "persistent.sfs", targetSave };
            double saveUT = ReadUTFromSave(Path.Combine(saveDir, targetSave));
            Assert.True(saveUT < LowCaptureLandingFixture.BuildChain().LaunchUT,
                "low-capture-landing flies after the host's clock; target save UT is " + saveUT.ToString("R", CultureInfo.InvariantCulture));
            if (!new ScenarioWriter().TryPurgeRecordingSidecarsForInject(cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"), out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);
            if (cleanStart)
                foreach (string file in targets.Select(t => Path.Combine(saveDir, t)).Where(File.Exists))
                    CleanSaveStart(file);
            LowCaptureLandingFixture.Inject(saveDir, targets);
        }

        /// <summary>
        /// Injects the made-up flight that PARSEK_INJECT_PRESET names, <c>forged-NAME</c>, <c>forged-opm-NAME</c> or
        /// <c>forged-mpe-NAME</c>
        /// (<see cref="LoopRules.ForgedSave"/>): one preset family, so a new entry in the flight lists needs no code here.
        /// The host save's clock is moved past the flight's end.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("forged-fixture")]
        public void InjectForgedFlight()
        {
            string preset = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_PRESET");
            Assert.False(string.IsNullOrEmpty(preset), "PARSEK_INJECT_PRESET names the flight, as in forged-polta-priax");
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE") ?? "1.sfs";
            string kspRoot = ResolveKspRoot(), saveDir = Path.Combine(kspRoot, "saves",
                System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME") ?? "forged-fixture");
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);
            string[] targets = { "persistent.sfs", targetSave };
            if (!new ScenarioWriter().TryPurgeRecordingSidecarsForInject(cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"), out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);
            if (cleanStart)
                foreach (string file in targets.Select(t => Path.Combine(saveDir, t)).Where(File.Exists))
                    CleanSaveStart(file);
            LoopRules.ForgedSave.Inject(preset, saveDir, targets);
        }

        /// <summary>
        /// The shared body of the two single-subject presets above: the env contract, the
        /// guarded purge, an optional clean start, the save-clock read, and the inject into
        /// both <c>persistent.sfs</c> and the target save with a per-preset content probe.
        /// </summary>
        private void InjectSingleSubjectPreset(string defaultSaveName,
            Action<ScenarioWriter, double> addSubject, Action<string> probe)
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? defaultSaveName;
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            double baseUT = ReadUTFromSave(targetPath);
            var writer = new ScenarioWriter().WithV3Format();
            addSubject(writer, baseUT);

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);
                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    probe(content);
                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }
        }

        // ---------------------------------------------------------------------------------
        // background-claim preset (CI-5-background-event-claim): ONE committed two-recording
        // tree on the same eva2-lko-crewed host EX-2 and SS-1 use. Its second recording is a
        // BACKGROUND recording of that save's real, loaded, non-focused Kerbal X Probe: no
        // parent, no branch point, a ghosting-trigger part event. That is the one production
        // shape through which a tree records a vessel that is neither its root lineage nor a
        // split product of it (todo D18-PR-D-SECOND-DOCK-HARVEST-BLOCKED item 2):
        // ParsekFlightPostSwitchAutoRecord.PrepareActiveTreeForFreshPostSwitchRecording starts a parentless
        // recording when the switch happened while the tree had no active recording, and
        // StartStandaloneContinuationSegment attaches a parentless segment to a live tree. On
        // the next switch the vessel moves into BackgroundMap and BackgroundRecorder polls its
        // engines (BackgroundRecorder.PartEventPolling CheckEngineState).
        // ---------------------------------------------------------------------------------

        /// <summary>
        /// The eva2-lko-crewed <c>Kerbal X Probe</c>'s own identity, verbatim from the save:
        /// <c>persistentId</c> and the vessel-level launch guid (<c>VESSEL.pid</c>, which KSP
        /// reads into <c>Vessel.id</c>; production stamps it with <c>ToString("N")</c>).
        /// </summary>
        internal const uint BackgroundClaimProbePid = 2614652043u;
        internal const string BackgroundClaimProbeGuid = "8bd9bd8dbf48468c84cfdf2550da69d3";
        internal const string BackgroundClaimProbeName = "Kerbal X Probe";
        internal const string BackgroundClaimCarrierName = "BG Claim Carrier";
        internal const string BackgroundClaimRootRecordingId = "bg-claim-carrier-rec";
        internal const string BackgroundClaimSubjectRecordingId = "bg-claim-probe-rec";

        /// <summary>
        /// Seconds of background orbit tail after the probe recording's first point. The chain's
        /// spawn UT is the tip's EndUT, and the ghoster acts only on a chain whose spawn UT is
        /// still ahead, so the window must outlast the lane by a wide margin.
        /// </summary>
        internal const double BackgroundClaimWindowSeconds = 3600.0;

        /// <summary>
        /// Mean-anomaly lead (radians) of the recorded orbit tail over the probe's: about 700 m
        /// along track. The chain tip is Orbiting, so <c>FilterAndGhostChains</c> creates a ghost
        /// map ProtoVessel on that orbit; parked on the probe's own orbit it would sit 16 m from
        /// the focused Kerbal X, the collision EX-2's reading <c>2026-09-23_2103</c> measured
        /// (todo GHOST-MAP-PROTOVESSEL-COLLIDES-WITH-A-REAL-VESSEL-IN-PHYSICS-RANGE).
        /// </summary>
        internal const double BackgroundClaimMnaLead = 1.0e-3;

        /// <summary>Part pids inside the probe recording's snapshot (VesselSnapshotBuilder order).</summary>
        internal const uint BackgroundClaimCorePartPid = 100000u;
        internal const uint BackgroundClaimEnginePartPid = 101111u;

        /// <summary>
        /// The tree's ROOT: the craft the player was flying, destroyed 20 s before the save, so it
        /// neither plays nor spawns in the lane and adds no claim of its own (no branch point, no
        /// trigger event). It exists so the tree has a root lineage the probe is outside of.
        /// </summary>
        internal static RecordingBuilder BackgroundClaimCarrier(double baseUT)
        {
            var b = new RecordingBuilder(BackgroundClaimCarrierName)
                .WithRecordingId(BackgroundClaimRootRecordingId);
            b.AddPoint(baseUT - 40.0, SinglePointHoldProbeLat, SinglePointHoldProbeLon, SinglePointHoldProbeAlt);
            b.AddPoint(baseUT - 20.0, SinglePointHoldProbeLat, SinglePointHoldProbeLon, SinglePointHoldProbeAlt);
            b.WithTerminalState((int)TerminalState.Destroyed);
            b.WithVesselSnapshot(VesselSnapshotBuilder.ProbeShip(BackgroundClaimCarrierName, pid: 71000201));
            return b;
        }

        /// <summary>
        /// The claimed recording: the probe recorded in the BACKGROUND, parentless, with an engine
        /// ignite / shutdown pair on its Mainsail (the trigger), then an on-rails orbit tail to an
        /// Orbiting end an hour out. Its pid and launch guid are the live probe's, so the walker's
        /// chain names the real vessel and the flight scene's ghoster despawns it.
        /// </summary>
        internal static RecordingBuilder BackgroundClaimProbe(double baseUT)
        {
            double t = baseUT;
            double mna = SinglePointHoldProbeMna + BackgroundClaimMnaLead;
            var b = new RecordingBuilder(BackgroundClaimProbeName)
                .WithRecordingId(BackgroundClaimSubjectRecordingId)
                .WithVesselPersistentId(BackgroundClaimProbePid)
                .WithRecordedVesselGuid(BackgroundClaimProbeGuid);
            b.AddPoint(t, SinglePointHoldProbeLat, SinglePointHoldProbeLon, SinglePointHoldProbeAlt);
            b.AddPartEvent(t + 2.0, BackgroundClaimEnginePartPid, (int)PartEventType.EngineIgnited,
                "liquidEngineMainsail.v2", value: 1f);
            b.AddPartEvent(t + 4.0, BackgroundClaimEnginePartPid, (int)PartEventType.EngineShutdown,
                "liquidEngineMainsail.v2");
            b.AddOrbitSegment(t, t + BackgroundClaimWindowSeconds,
                inc: SinglePointHoldProbeInc, ecc: SinglePointHoldProbeEcc,
                sma: SinglePointHoldProbeSma, lan: SinglePointHoldProbeLan,
                argPe: SinglePointHoldProbeLpe, mna: mna,
                epoch: SinglePointHoldSaveUT);
            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit("Kerbin", SinglePointHoldProbeSma, SinglePointHoldProbeEcc,
                SinglePointHoldProbeInc, SinglePointHoldProbeLan, SinglePointHoldProbeLpe,
                mna, SinglePointHoldSaveUT);
            b.WithVesselSnapshot(
                VesselSnapshotBuilder.ProbeShip(BackgroundClaimProbeName, pid: BackgroundClaimProbePid)
                    .WithLaunchGuid(BackgroundClaimProbeGuid)
                    .AddPart("liquidEngineMainsail.v2", position: "0,-2.5,0")
                    .AsOrbiting(SinglePointHoldProbeSma, SinglePointHoldProbeEcc,
                        SinglePointHoldProbeInc, lan: SinglePointHoldProbeLan,
                        argPe: SinglePointHoldProbeLpe, mna: mna,
                        epoch: SinglePointHoldSaveUT));
            return b;
        }

        internal static RecordingBuilder[] BackgroundClaimTree(double baseUT)
        {
            return new[] { BackgroundClaimCarrier(baseUT), BackgroundClaimProbe(baseUT) };
        }

        private static RecordingTree MaterializeBackgroundClaimTree(RecordingBuilder[] builders)
        {
            RecordingTree tree = ScenarioWriter.MaterializeTree(builders);
            for (int i = 0; i < builders.Length; i++)
            {
                Recording rec = tree.Recordings[builders[i].GetRecordingId()];
                TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(builders[i].BuildTrajectoryNode(), rec);
            }
            return tree;
        }

        [Fact]
        public void BackgroundClaim_WalkerClaimsTheParentlessBackgroundProbe()
        {
            ParsekLog.ResetRateLimitsForTesting();
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            try
            {
                RecordingTree tree = MaterializeBackgroundClaimTree(BackgroundClaimTree(SinglePointHoldSaveUT));

                Assert.Equal(BackgroundClaimRootRecordingId, tree.RootRecordingId);
                Assert.Empty(tree.BranchPoints);
                Recording probe = tree.Recordings[BackgroundClaimSubjectRecordingId];
                Assert.Equal(BackgroundClaimProbePid, probe.VesselPersistentId);
                Assert.Null(probe.ParentBranchPointId);
                Assert.True(GhostingTriggerClassifier.HasGhostingTriggerEvents(probe));
                Assert.DoesNotContain(BackgroundClaimProbePid, GhostChainWalker.GetRootLineageVesselPids(tree));

                var chains = GhostChainWalker.ComputeAllGhostChains(
                    new List<RecordingTree> { tree }, SinglePointHoldSaveUT);

                Assert.Single(chains);
                GhostChain chain = chains[BackgroundClaimProbePid];
                Assert.Single(chain.Links);
                Assert.Equal("BACKGROUND_EVENT", chain.Links[0].interactionType);
                Assert.Equal(BackgroundClaimSubjectRecordingId, chain.Links[0].recordingId);
                Assert.Equal(BackgroundClaimSubjectRecordingId, chain.TipRecordingId);
                Assert.Equal(SinglePointHoldSaveUT + BackgroundClaimWindowSeconds, chain.SpawnUT);
                Assert.False(chain.IsTerminated);
                Assert.True(GhostChainWalker.ShouldGhostChainAtUT(chain, SinglePointHoldSaveUT));
                Assert.Contains(logLines, l => l.Contains("[ChainWalker]")
                    && l.Contains("Vessel PID=2614652043 claimed by tree=" + tree.Id + " via BACKGROUND_EVENT at UT=421.2"));
                Assert.Contains(logLines, l => l.Contains("[ChainWalker]")
                    && l.Contains("Chain built: vessel=2614652043 links=1 tip=" + BackgroundClaimSubjectRecordingId));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        [Fact]
        public void BackgroundClaim_ParentedUnderTheRoot_IsLineageAndNotClaimed()
        {
            // The mirror of the claim: the same probe recording attached under the root through
            // the Launch branch point PrepareActiveTreeForFreshPostSwitchRecording writes when the
            // tree DID have an active recording at the switch. The root lineage now reaches the
            // probe's pid, so the walker makes no claim at all. Proves the preset's claim comes
            // from the missing branch point, not from anything else in the recordings.
            RecordingTree tree = MaterializeBackgroundClaimTree(BackgroundClaimTree(SinglePointHoldSaveUT));
            var bp = new BranchPoint
            {
                Id = "bg-claim-launch-bp",
                UT = SinglePointHoldSaveUT,
                Type = BranchPointType.Launch,
                ParentRecordingIds = new List<string> { BackgroundClaimRootRecordingId },
                ChildRecordingIds = new List<string> { BackgroundClaimSubjectRecordingId },
            };
            tree.BranchPoints.Add(bp);
            tree.Recordings[BackgroundClaimRootRecordingId].ChildBranchPointId = bp.Id;
            tree.Recordings[BackgroundClaimSubjectRecordingId].ParentBranchPointId = bp.Id;

            Assert.Contains(BackgroundClaimProbePid, GhostChainWalker.GetRootLineageVesselPids(tree));
            var chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, SinglePointHoldSaveUT);
            Assert.Empty(chains);
        }

        [Fact]
        public void BackgroundClaim_TreeRecordCodecKeepsTheProbeIdentity()
        {
            // The injected save carries the tree record through the production codec; the claim
            // and the ghoster both key on the pid, and the launch gate on the guid.
            RecordingTree tree = MaterializeBackgroundClaimTree(BackgroundClaimTree(SinglePointHoldSaveUT));
            Recording probe = tree.Recordings[BackgroundClaimSubjectRecordingId];
            var recNode = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(recNode, probe);
            var reloaded = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(recNode, reloaded);
            Assert.Equal(BackgroundClaimProbePid, reloaded.VesselPersistentId);
            Assert.Equal(BackgroundClaimProbeGuid, reloaded.RecordedVesselGuid);
            Assert.Equal(TerminalState.Orbiting, reloaded.TerminalStateValue);
            Assert.Equal(TerminalState.Destroyed,
                tree.Recordings[BackgroundClaimRootRecordingId].TerminalStateValue);
            Assert.Equal(BackgroundClaimProbePid.ToString(CultureInfo.InvariantCulture),
                probe.VesselSnapshot.GetValue("persistentId"));
            Assert.Equal(BackgroundClaimProbeGuid, probe.VesselSnapshot.GetValue("pid"));
            // The derived pid is untouched for a builder that does not opt in.
            Assert.Equal(ScenarioWriter.DeriveVesselPersistentId(BackgroundClaimRootRecordingId),
                tree.Recordings[BackgroundClaimRootRecordingId].VesselPersistentId);
        }

        /// <summary>
        /// Injects ONLY <see cref="BackgroundClaimTree"/> (the <c>background-claim</c> preset behind
        /// <c>CI-5-background-event-claim</c>): one committed two-recording tree, no RewindPoint
        /// sidecar. Same env contract and guarded purge as every sibling injector. The probe
        /// recording is authored against <c>eva2-lko-crewed</c>'s probe, so a target save at any
        /// other UT is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("background-claim-fixture")]
        public void InjectBackgroundClaim()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "background-claim-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            double baseUT = ReadUTFromSave(targetPath);
            Assert.True(Math.Abs(baseUT - SinglePointHoldSaveUT) < 1e-3,
                "background-claim is authored against eva2-lko-crewed (UT="
                + SinglePointHoldSaveUT.ToString("R", CultureInfo.InvariantCulture)
                + "); target save UT is "
                + baseUT.ToString("R", CultureInfo.InvariantCulture));
            Assert.Contains("persistentId = "
                + BackgroundClaimProbePid.ToString(CultureInfo.InvariantCulture),
                File.ReadAllText(targetPath));

            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            var writer = new ScenarioWriter().WithV3Format();
            writer.AddRecordingsAsTree(BackgroundClaimTree(baseUT));

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    Assert.Contains("vesselName = " + BackgroundClaimCarrierName, content);
                    Assert.Contains(BackgroundClaimSubjectRecordingId, content);

                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }
        }

        // ---------------------------------------------------------------------------------
        // chain-tip-recovery preset (CI-6-chain-tip-recover-no-respawn): ONE committed
        // two-recording tree on gloops-airshow (RSC-1's host) whose chain tip is a Real Spawn
        // Control candidate. Same production shape as background-claim (a PARENTLESS
        // background recording carrying a ghosting-trigger part event, claimed by
        // GhostChainWalker.ScanBackgroundEventClaims), but the claimed lander is LANDED next to
        // the pad vessel (spawn-control-target's spot, ~90 m) and in progress at the save's
        // UT, so the lane can RealSpawn it, switch to it and Recover it through stock. The
        // claimed vessel is absent from the save, exactly as in the save CI-5 produces after
        // its ghoster despawned the real probe. The root ends SubOrbital (not Destroyed) so a
        // later Recovered continuation under the tip cannot make the whole tree fully
        // terminated: GhostChainWalker.IsTreeFullyTerminated would then skip the tree before
        // ResolveTermination ever reads the Recovered tip.
        // ---------------------------------------------------------------------------------

        internal const string ChainTipRecoveryCarrierName = "CTR Carrier";
        internal const string ChainTipRecoveryLanderName = "CTR Lander";
        internal const string ChainTipRecoveryRootRecordingId = "ctr-carrier-rec";
        internal const string ChainTipRecoveryTipRecordingId = "ctr-tip-rec";
        internal const double ChainTipRecoveryStartOffsetSeconds = 1.0;
        internal const double ChainTipRecoveryDurationSeconds = 600.0;

        /// <summary>Part pids inside the lander snapshot (VesselSnapshotBuilder order).</summary>
        internal const uint ChainTipRecoveryCorePartPid = 100000u;
        internal const uint ChainTipRecoveryEnginePartPid = 101111u;

        /// <summary>The lander's vessel pid and launch guid (production-shaped, derived from its id).</summary>
        internal static uint ChainTipRecoveryLanderPid =>
            ScenarioWriter.DeriveVesselPersistentId(ChainTipRecoveryTipRecordingId);
        internal static string ChainTipRecoveryLanderGuid =>
            ScenarioWriter.DeriveVesselLaunchGuid(ChainTipRecoveryTipRecordingId);

        /// <summary>
        /// The tree's ROOT: a sounding flight east of the KSC committed while still in the air
        /// (SubOrbital), 20 s before the save. It neither plays nor spawns in the lane, claims
        /// nothing, and keeps one live leaf in the tree.
        /// </summary>
        internal static RecordingBuilder ChainTipRecoveryCarrier(double baseUT)
        {
            var b = new RecordingBuilder(ChainTipRecoveryCarrierName)
                .WithRecordingId(ChainTipRecoveryRootRecordingId);
            b.AddPoint(baseUT - 40.0, -0.20, -74.00, 6000.0);
            b.AddPoint(baseUT - 20.0, -0.20, -73.98, 8000.0);
            b.WithTerminalState((int)TerminalState.SubOrbital);
            b.WithVesselSnapshot(VesselSnapshotBuilder.ProbeShip(ChainTipRecoveryCarrierName, pid: 71000301));
            return b;
        }

        /// <summary>
        /// The claimed chain tip: a stationary landed lander (OKTO core, Spark on top, so it
        /// rests flat) recorded in the background, parentless, with an engine ignite /
        /// shutdown pair (the trigger), in progress at the save's UT on
        /// spawn-control-target's spot, Landed terminal with a vessel snapshot.
        /// </summary>
        internal static RecordingBuilder ChainTipRecoveryLander(double baseUT)
        {
            double t0 = baseUT + ChainTipRecoveryStartOffsetSeconds;
            double tEnd = t0 + ChainTipRecoveryDurationSeconds;
            var b = new RecordingBuilder(ChainTipRecoveryLanderName)
                .WithRecordingId(ChainTipRecoveryTipRecordingId)
                .WithVesselPersistentId(ChainTipRecoveryLanderPid)
                .WithRecordedVesselGuid(ChainTipRecoveryLanderGuid)
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW);
            const int pointCount = 10;
            for (int i = 0; i <= pointCount; i++)
            {
                double ut = t0 + i * (ChainTipRecoveryDurationSeconds / pointCount);
                b.AddPoint(ut, SpawnControlTargetLat, SpawnControlTargetLon, SpawnControlTargetAlt);
            }
            b.AddPartEvent(t0 + 2.0, ChainTipRecoveryEnginePartPid, (int)PartEventType.EngineIgnited,
                "liquidEngineMini.v2", value: 1f);
            b.AddPartEvent(t0 + 4.0, ChainTipRecoveryEnginePartPid, (int)PartEventType.EngineShutdown,
                "liquidEngineMini.v2");
            b.AddTrackSection(
                SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute,
                TrackSectionSource.Background, t0, tEnd, sampleRateHz: 1.0f);
            b.WithTerminalState((int)TerminalState.Landed);
            b.WithTerrainHeightAtEnd(SpawnControlTargetAlt - 2.0);
            b.WithGhostVisualSnapshot(ChainTipRecoveryLanderSnapshot());
            b.WithVesselSnapshot(ChainTipRecoveryLanderSnapshot());
            return b;
        }

        private static VesselSnapshotBuilder ChainTipRecoveryLanderSnapshot()
        {
            return VesselSnapshotBuilder.FlatProbeLander(ChainTipRecoveryLanderName, ChainTipRecoveryLanderPid)
                .WithLaunchGuid(ChainTipRecoveryLanderGuid)
                .AsLanded(SpawnControlTargetLat, SpawnControlTargetLon, SpawnControlTargetAlt);
        }

        internal static RecordingBuilder[] ChainTipRecoveryTree(double baseUT)
        {
            return new[] { ChainTipRecoveryCarrier(baseUT), ChainTipRecoveryLander(baseUT) };
        }

        /// <summary>
        /// The tree as the lane's designed path would leave it: the switch-continuation
        /// segment the committed-spawned-clone route attaches under the tip
        /// (<see cref="BranchPointType.VesselSwitchContinuation"/>, same pid), ended
        /// Recovered by the in-flight Recover.
        /// </summary>
        private static RecordingTree ChainTipRecoveryTreeWithRecoveredContinuation(
            double baseUT, int carrierTerminal)
        {
            RecordingBuilder[] builders = ChainTipRecoveryTree(baseUT);
            builders[0].WithTerminalState(carrierTerminal);
            RecordingTree tree = MaterializeBackgroundClaimTree(builders);
            Recording tip = tree.Recordings[ChainTipRecoveryTipRecordingId];
            var cont = new Recording
            {
                RecordingId = "ctr-continuation-rec",
                TreeId = tree.Id,
                VesselName = ChainTipRecoveryLanderName,
                VesselPersistentId = ChainTipRecoveryLanderPid,
                RecordedVesselGuid = ChainTipRecoveryLanderGuid,
                ParentBranchPointId = "ctr-switch-bp",
                ExplicitStartUT = tip.EndUT,
                ExplicitEndUT = tip.EndUT + 10.0,
                TerminalStateValue = TerminalState.Recovered,
            };
            tree.Recordings[cont.RecordingId] = cont;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "ctr-switch-bp",
                UT = tip.EndUT,
                Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { ChainTipRecoveryTipRecordingId },
                ChildRecordingIds = new List<string> { cont.RecordingId },
            });
            tip.ChildBranchPointId = "ctr-switch-bp";
            return tree;
        }

        [Fact]
        public void ChainTipRecovery_TipSitsInsideTheWarpRadiusAndOutsideThePadExclusion()
        {
            double dist = SpawnCollisionDetector.SurfaceDistance(
                LaunchPadLat, LaunchPadLon,
                SpawnControlTargetLat, SpawnControlTargetLon, 600000.0);
            Assert.InRange(dist, SpawnCollisionDetector.DefaultKscExclusionRadiusMeters + 30.0,
                ParsekFlight.SpawnWarpRadius - 8.0);
        }

        [Fact]
        public void ChainTipRecovery_WalkerBuildsOneLiveChainTippedByTheLander()
        {
            ParsekLog.ResetRateLimitsForTesting();
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            try
            {
                const double saveUT = 21.16;
                RecordingTree tree = MaterializeBackgroundClaimTree(ChainTipRecoveryTree(saveUT));

                Assert.Equal(ChainTipRecoveryRootRecordingId, tree.RootRecordingId);
                Assert.Empty(tree.BranchPoints);
                Recording tip = tree.Recordings[ChainTipRecoveryTipRecordingId];
                Assert.Null(tip.ParentBranchPointId);
                Assert.True(GhostingTriggerClassifier.HasGhostingTriggerEvents(tip));
                Assert.False(GhostChainWalker.IsTreeFullyTerminated(tree));

                var chains = GhostChainWalker.ComputeAllGhostChains(
                    new List<RecordingTree> { tree }, saveUT);

                Assert.Single(chains);
                GhostChain chain = chains[ChainTipRecoveryLanderPid];
                Assert.Equal("BACKGROUND_EVENT", chain.Links[0].interactionType);
                Assert.Equal(ChainTipRecoveryTipRecordingId, chain.TipRecordingId);
                Assert.False(chain.IsTerminated);
                Assert.True(GhostChainWalker.ShouldGhostChainAtUT(chain, saveUT));
                // The tip is an end-of-recording spawn candidate: the shape Real Spawn Control lists.
                Assert.True(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(tip, false).needsSpawn);
                Assert.Contains(logLines, l => l.Contains("[ChainWalker]")
                    && l.Contains("Chain built: vessel="
                        + ChainTipRecoveryLanderPid.ToString(CultureInfo.InvariantCulture)
                        + " links=1 tip=" + ChainTipRecoveryTipRecordingId)
                    && l.Contains("terminated=False"));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        [Fact]
        public void ChainTipRecovery_RecoveredContinuationTerminatesTheChainAndTheTipIsNonLeaf()
        {
            ParsekLog.ResetRateLimitsForTesting();
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            try
            {
                const double saveUT = 21.16;
                RecordingTree tree = ChainTipRecoveryTreeWithRecoveredContinuation(
                    saveUT, (int)TerminalState.SubOrbital);
                Assert.False(GhostChainWalker.IsTreeFullyTerminated(tree));

                var chains = GhostChainWalker.ComputeAllGhostChains(
                    new List<RecordingTree> { tree }, saveUT);

                GhostChain chain = chains[ChainTipRecoveryLanderPid];
                Assert.Equal("ctr-continuation-rec", chain.TipRecordingId);
                Assert.True(chain.IsTerminated);
                Assert.Contains(logLines, l => l.Contains("[ChainWalker]")
                    && l.Contains("ResolveTermination: vessel="
                        + ChainTipRecoveryLanderPid.ToString(CultureInfo.InvariantCulture)
                        + " tip=ctr-continuation-rec terminalState=Recovered"));
                // The spawn side: the old tip is now a non-leaf, so even a reset spawn state
                // (the spawn-death path after the recovered vessel vanishes) cannot respawn it.
                Recording oldTip = tree.Recordings[ChainTipRecoveryTipRecordingId];
                var decision = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(oldTip, false, tree);
                Assert.False(decision.needsSpawn);
                Assert.Equal("non-leaf tree recording", decision.reason);
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        [Fact]
        public void ChainTipRecovery_DestroyedRootMirror_FullyTerminatedTreeBuildsNoChain()
        {
            // Why the root ends SubOrbital: with CI-5's Destroyed root the same Recovered
            // continuation leaves every leaf terminated, the walker skips the whole tree, and
            // no chain (so no ResolveTermination line) is ever built.
            RecordingTree tree = ChainTipRecoveryTreeWithRecoveredContinuation(
                21.16, (int)TerminalState.Destroyed);
            Assert.True(GhostChainWalker.IsTreeFullyTerminated(tree));
            Assert.Empty(GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { tree }, 21.16));
        }

        [Fact]
        public void ChainTipRecovery_TreeRecordCodecKeepsTheLanderIdentity()
        {
            RecordingTree tree = MaterializeBackgroundClaimTree(ChainTipRecoveryTree(21.16));
            Recording tip = tree.Recordings[ChainTipRecoveryTipRecordingId];
            var recNode = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(recNode, tip);
            var reloaded = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(recNode, reloaded);
            Assert.Equal(ChainTipRecoveryLanderPid, reloaded.VesselPersistentId);
            Assert.Equal(ChainTipRecoveryLanderGuid, reloaded.RecordedVesselGuid);
            Assert.Equal(TerminalState.Landed, reloaded.TerminalStateValue);
            Assert.Equal(TerminalState.SubOrbital,
                tree.Recordings[ChainTipRecoveryRootRecordingId].TerminalStateValue);
            Assert.Equal(ChainTipRecoveryLanderPid.ToString(CultureInfo.InvariantCulture),
                tip.VesselSnapshot.GetValue("persistentId"));
            Assert.Equal(ChainTipRecoveryLanderGuid, tip.VesselSnapshot.GetValue("pid"));
        }

        /// <summary>
        /// Injects ONLY <see cref="ChainTipRecoveryTree"/> (the <c>chain-tip-recovery</c> preset
        /// behind <c>CI-6-chain-tip-recover-no-respawn</c>): one committed two-recording tree,
        /// no RewindPoint sidecar. Authored against a host whose active vessel sits on the
        /// Launch Pad (<c>gloops-airshow</c>); the clock is read off the target save.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("chain-tip-recovery-fixture")]
        public void InjectChainTipRecovery()
        {
            InjectSingleSubjectPreset("chain-tip-recovery-fixture",
                (writer, baseUT) => writer.AddRecordingsAsTree(ChainTipRecoveryTree(baseUT)),
                content =>
                {
                    Assert.Contains("vesselName = " + ChainTipRecoveryCarrierName, content);
                    Assert.Contains(ChainTipRecoveryTipRecordingId, content);
                });
        }

        // ---------------------------------------------------------------------------------
        // launch-site-claim preset (LS-1-launch-site-clear-claimed-vessel): ONE committed
        // two-recording tree on pad-runway-pair whose chain claims the save's REAL vessel on
        // the LaunchPad, `Logi Cargo Rig`. Same production shape as background-claim (a
        // PARENTLESS background recording carrying a ghosting-trigger part event, claimed by
        // GhostChainWalker.ScanBackgroundEventClaims), with the recording's pid and launch guid
        // the Rig's own, so the chain key IS the live Rig and the GC-2 predicate
        // (ClaimedVesselDisposalGate) holds it outside flight until the tip's end an hour out.
        // The lane never enters flight before its probes, so nothing ghosts the Rig: the Space
        // Center and the editor keep it on the pad, which is what stock's launch-site clear
        // finds. The runway's `rover fuel 0` is NOT claimed: the negative control.
        // ---------------------------------------------------------------------------------

        internal const double LaunchSiteClaimSaveUT = 25.25999999999955;
        internal const uint LaunchSiteClaimRigPid = 2200110038u;
        internal const string LaunchSiteClaimRigGuid = "8d1ab330ba6b4a94834aa0f75bbaa76e";
        internal const string LaunchSiteClaimRigName = "Logi Cargo Rig";
        internal const double LaunchSiteClaimRigLat = -0.097207801750065659;
        internal const double LaunchSiteClaimRigLon = -74.557674910757655;
        internal const double LaunchSiteClaimRigAlt = 77.276109321392141;
        internal const uint LaunchSiteClaimRunwayRoverPid = 95298807u;
        internal const string LaunchSiteClaimCarrierName = "LSC Carrier";
        internal const string LaunchSiteClaimRootRecordingId = "lsc-carrier-rec";
        internal const string LaunchSiteClaimSubjectRecordingId = "lsc-rig-rec";
        internal const double LaunchSiteClaimStartOffsetSeconds = 1.0;

        /// <summary>
        /// Seconds the claimed recording runs. The chain's spawn UT is its end, and the hold
        /// applies only while that is ahead, so it must outlast the lane by a wide margin.
        /// </summary>
        internal const double LaunchSiteClaimDurationSeconds = 3600.0;

        /// <summary>The engine part pid inside the claimed recording's snapshot.</summary>
        internal const uint LaunchSiteClaimEnginePartPid = 101111u;

        /// <summary>
        /// The tree's ROOT: a sounding flight east of the KSC destroyed 20 s before the save,
        /// so it neither plays nor spawns in the lane and claims nothing.
        /// </summary>
        internal static RecordingBuilder LaunchSiteClaimCarrier(double baseUT)
        {
            var b = new RecordingBuilder(LaunchSiteClaimCarrierName)
                .WithRecordingId(LaunchSiteClaimRootRecordingId);
            b.AddPoint(baseUT - 40.0, -0.20, -74.00, 6000.0);
            b.AddPoint(baseUT - 20.0, -0.20, -73.98, 8000.0);
            b.WithTerminalState((int)TerminalState.Destroyed);
            b.WithVesselSnapshot(VesselSnapshotBuilder.ProbeShip(LaunchSiteClaimCarrierName, pid: 71000401));
            return b;
        }

        /// <summary>
        /// The claimed recording: the Rig recorded in the BACKGROUND where it stands, parentless,
        /// with an engine ignite / shutdown pair (the trigger), in progress at the save's UT and
        /// ending Landed an hour out. Its pid and launch guid are the live Rig's.
        /// </summary>
        internal static RecordingBuilder LaunchSiteClaimRig(double baseUT)
        {
            double t0 = baseUT + LaunchSiteClaimStartOffsetSeconds;
            double tEnd = t0 + LaunchSiteClaimDurationSeconds;
            var b = new RecordingBuilder(LaunchSiteClaimRigName)
                .WithRecordingId(LaunchSiteClaimSubjectRecordingId)
                .WithVesselPersistentId(LaunchSiteClaimRigPid)
                .WithRecordedVesselGuid(LaunchSiteClaimRigGuid)
                .WithDefaultRotation(-0.700997293f, -0.0922072232f, -0.0972563922f, 0.700458407f);
            const int pointCount = 10;
            for (int i = 0; i <= pointCount; i++)
            {
                double ut = t0 + i * (LaunchSiteClaimDurationSeconds / pointCount);
                b.AddPoint(ut, LaunchSiteClaimRigLat, LaunchSiteClaimRigLon, LaunchSiteClaimRigAlt);
            }
            b.AddPartEvent(t0 + 2.0, LaunchSiteClaimEnginePartPid, (int)PartEventType.EngineIgnited,
                "liquidEngineMini.v2", value: 1f);
            b.AddPartEvent(t0 + 4.0, LaunchSiteClaimEnginePartPid, (int)PartEventType.EngineShutdown,
                "liquidEngineMini.v2");
            b.AddTrackSection(
                SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute,
                TrackSectionSource.Background, t0, tEnd, sampleRateHz: 1.0f);
            b.WithTerminalState((int)TerminalState.Landed);
            b.WithTerrainHeightAtEnd(LaunchSiteClaimRigAlt - 2.0);
            b.WithGhostVisualSnapshot(LaunchSiteClaimRigSnapshot());
            b.WithVesselSnapshot(LaunchSiteClaimRigSnapshot());
            return b;
        }

        private static VesselSnapshotBuilder LaunchSiteClaimRigSnapshot()
        {
            return VesselSnapshotBuilder.FlatProbeLander(LaunchSiteClaimRigName, LaunchSiteClaimRigPid)
                .WithLaunchGuid(LaunchSiteClaimRigGuid)
                .AsLanded(LaunchSiteClaimRigLat, LaunchSiteClaimRigLon, LaunchSiteClaimRigAlt);
        }

        internal static RecordingBuilder[] LaunchSiteClaimTree(double baseUT)
        {
            return new[] { LaunchSiteClaimCarrier(baseUT), LaunchSiteClaimRig(baseUT) };
        }

        [Fact]
        public void LaunchSiteClaim_HostFixtureHasTheRigOnThePadAndTheRoverOnTheRunway()
        {
            string path = Path.Combine(ProjectRoot, "harness", "fixtures", "saves",
                "pad-runway-pair", "persistent.sfs");
            Assert.True(File.Exists(path), path);
            ConfigNode root = ConfigNode.Load(path);
            ConfigNode game = root.GetNode("GAME") ?? root;
            Assert.Equal(LaunchSiteClaimSaveUT,
                double.Parse(game.GetNode("FLIGHTSTATE").GetValue("UT"), CultureInfo.InvariantCulture));
            ConfigNode rig = null, rover = null;
            foreach (ConfigNode v in game.GetNode("FLIGHTSTATE").GetNodes("VESSEL"))
            {
                if (v.GetValue("persistentId") == LaunchSiteClaimRigPid.ToString(CultureInfo.InvariantCulture)) rig = v;
                if (v.GetValue("persistentId") == LaunchSiteClaimRunwayRoverPid.ToString(CultureInfo.InvariantCulture)) rover = v;
            }
            Assert.NotNull(rig);
            Assert.NotNull(rover);
            Assert.Equal(LaunchSiteClaimRigName, rig.GetValue("name"));
            Assert.Equal(LaunchSiteClaimRigGuid, rig.GetValue("pid"));
            Assert.Equal("LaunchPad", rig.GetValue("landedAt"));
            Assert.Equal("Probe", rig.GetValue("type"));
            Assert.Equal(LaunchSiteClaimRigLat, double.Parse(rig.GetValue("lat"), CultureInfo.InvariantCulture));
            Assert.Equal(LaunchSiteClaimRigLon, double.Parse(rig.GetValue("lon"), CultureInfo.InvariantCulture));
            Assert.Equal(LaunchSiteClaimRigAlt, double.Parse(rig.GetValue("alt"), CultureInfo.InvariantCulture));
            // Stock's LaunchSiteClear passes a site whose only vessels are Debris, so the
            // negative control needs a non-debris vessel on the runway.
            Assert.Equal("Runway", rover.GetValue("landedAt"));
            Assert.NotEqual("Debris", rover.GetValue("type"));
            // The editors' default sites are the ones each probe meets.
            Assert.Equal("LaunchPad", game.GetValue("defaultVABLaunchSite"));
            Assert.Equal("Runway", game.GetValue("defaultSPHLaunchSite"));
        }

        [Fact]
        public void LaunchSiteClaim_WalkerClaimsTheRigAndTheGateHoldsItButNotTheRover()
        {
            ParsekLog.ResetRateLimitsForTesting();
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            try
            {
                RecordingTree tree = MaterializeBackgroundClaimTree(LaunchSiteClaimTree(LaunchSiteClaimSaveUT));
                Assert.Equal(LaunchSiteClaimRootRecordingId, tree.RootRecordingId);
                Assert.Empty(tree.BranchPoints);
                Recording rig = tree.Recordings[LaunchSiteClaimSubjectRecordingId];
                Assert.Null(rig.ParentBranchPointId);
                Assert.True(GhostingTriggerClassifier.HasGhostingTriggerEvents(rig));
                Assert.False(GhostChainWalker.IsTreeFullyTerminated(tree));

                var chains = GhostChainWalker.ComputeAllGhostChains(
                    new List<RecordingTree> { tree }, LaunchSiteClaimSaveUT);
                Assert.Single(chains);
                GhostChain chain = chains[LaunchSiteClaimRigPid];
                Assert.Equal("BACKGROUND_EVENT", chain.Links[0].interactionType);
                Assert.Equal(LaunchSiteClaimSubjectRecordingId, chain.TipRecordingId);
                Assert.False(chain.IsTerminated);
                Assert.Equal(LaunchSiteClaimSaveUT + LaunchSiteClaimStartOffsetSeconds
                    + LaunchSiteClaimDurationSeconds, chain.SpawnUT, 6);
                Assert.Contains(logLines, l => l.Contains("[ChainWalker]")
                    && l.Contains("Chain built: vessel=2200110038 links=1 tip=lsc-rig-rec spawnUT=3626.3 terminated=False"));

                // The launch-site gate's own selection over both site vessels, with their live guids.
                var candidates = new List<ClaimedVesselDisposalGate.SiteVessel>
                {
                    new ClaimedVesselDisposalGate.SiteVessel
                        { Pid = LaunchSiteClaimRigPid, Guid = LaunchSiteClaimRigGuid, Name = LaunchSiteClaimRigName },
                    new ClaimedVesselDisposalGate.SiteVessel
                        { Pid = LaunchSiteClaimRunwayRoverPid, Guid = "590c039f9f44e5121bd80d6d7a458dd5", Name = "rover fuel 0" },
                };
                var held = ClaimedVesselDisposalGate.SelectHeld(chains, LaunchSiteClaimSaveUT + 120.0,
                    candidates, null);
                Assert.Single(held);
                Assert.Equal(LaunchSiteClaimRigPid, held[0].Pid);
                Assert.Equal(LaunchSiteClaimSubjectRecordingId, held[0].Claiming.TipRecordingId);
                // Past the tip's end the hold lifts (stock may recover it then).
                Assert.Empty(ClaimedVesselDisposalGate.SelectHeld(chains, chain.SpawnUT + 1.0,
                    candidates, null));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        [Fact]
        public void LaunchSiteClaim_TreeRecordCodecKeepsTheRigIdentity()
        {
            RecordingTree tree = MaterializeBackgroundClaimTree(LaunchSiteClaimTree(LaunchSiteClaimSaveUT));
            Recording rig = tree.Recordings[LaunchSiteClaimSubjectRecordingId];
            var recNode = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(recNode, rig);
            var reloaded = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(recNode, reloaded);
            Assert.Equal(LaunchSiteClaimRigPid, reloaded.VesselPersistentId);
            Assert.Equal(LaunchSiteClaimRigGuid, reloaded.RecordedVesselGuid);
            Assert.Equal(TerminalState.Landed, reloaded.TerminalStateValue);
            Assert.Equal(LaunchSiteClaimRigPid.ToString(CultureInfo.InvariantCulture),
                rig.VesselSnapshot.GetValue("persistentId"));
            Assert.Equal(LaunchSiteClaimRigGuid, rig.VesselSnapshot.GetValue("pid"));
        }

        /// <summary>
        /// Injects ONLY <see cref="LaunchSiteClaimTree"/> (the <c>launch-site-claim</c> preset
        /// behind <c>LS-1-launch-site-clear-claimed-vessel</c>): one committed two-recording
        /// tree, no RewindPoint sidecar. Authored against <c>pad-runway-pair</c>'s Rig, so a
        /// target save at any other UT or without the Rig is refused before anything is written.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("launch-site-claim-fixture")]
        public void InjectLaunchSiteClaim()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "launch-site-claim-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string targetPath = Path.Combine(ResolveKspRoot(), "saves", saveName, targetSave);
            Assert.True(File.Exists(targetPath), "target save vanished after discovery: " + targetPath);
            double saveUT = ReadUTFromSave(targetPath);
            Assert.True(Math.Abs(saveUT - LaunchSiteClaimSaveUT) < 1e-3,
                "launch-site-claim is authored against pad-runway-pair (UT="
                + LaunchSiteClaimSaveUT.ToString("R", CultureInfo.InvariantCulture)
                + "); target save UT is " + saveUT.ToString("R", CultureInfo.InvariantCulture));
            Assert.Contains("persistentId = "
                + LaunchSiteClaimRigPid.ToString(CultureInfo.InvariantCulture),
                File.ReadAllText(targetPath));

            InjectSingleSubjectPreset("launch-site-claim-fixture",
                (writer, baseUT) => writer.AddRecordingsAsTree(LaunchSiteClaimTree(baseUT)),
                content =>
                {
                    Assert.Contains("vesselName = " + LaunchSiteClaimCarrierName, content);
                    Assert.Contains(LaunchSiteClaimSubjectRecordingId, content);
                });
        }

        // ---------------------------------------------------------------------------------
        // rescan-substitute preset (RS-1-relay-route-endpoint-lost-rescan): ONE committed
        // single-recording tree APPENDED to rover-relay-c-recorded's own ParsekScenario (its
        // three committed trees stay; ScenarioWriter.AppendTreesIntoExistingScenario). The
        // subject is a stationary landed probe 44 m north of the relay's delivery base A (the
        // route's stop 1), with its own derived pid and launch guid, absent from the save. Its
        // recording starts after the save's clock, so the boot latches it into replay scope,
        // and it ends at UT 1200 Landed with a vessel snapshot: the Space Center spawns it
        // there. RS-1 recovers A, warps across stop 1's delivery window (~1163.7) so the loop
        // route goes EndpointLost, and the spawn is the new surface vessel within the 500 m
        // proximity radius that the endpoint Re-scan rebinds stop 1 to. Nothing claims A, so
        // nothing holds it, and nothing is ever rewound.
        // ---------------------------------------------------------------------------------

        internal const double RescanSubstituteSaveUT = 410.3999999999167;
        internal const string RescanSubstituteHostTreeId = "88c012a6eed94bf09ff73397a4a31410";
        internal const uint RescanSubstituteBaseAPid = 4280917262u;
        internal const double RescanSubstituteBaseALat = -0.087423365074258408;
        internal const double RescanSubstituteBaseALon = -74.779385325976648;
        internal const uint RescanSubstituteRoverCPid = 612987736u;
        internal const double RescanSubstituteRoverCLat = -0.064453379744608366;
        internal const double RescanSubstituteRoverCLon = -74.798514914700476;
        internal const string RescanSubstituteVesselName = "RS1 Substitute";
        internal const string RescanSubstituteRecordingId = "rs1-substitute-rec";
        internal const double RescanSubstituteLat = -0.0832;
        internal const double RescanSubstituteLon = RescanSubstituteBaseALon;
        internal const double RescanSubstituteAlt = 66.0;

        /// <summary>
        /// The recording's window. It starts after the save's clock (the boot's replay-scope
        /// latch) and after the loss at ~1163.7 plus the lane's first warp to 1180, and it ends
        /// (the Space Center spawn) before the lane's second warp target, 1230.
        /// </summary>
        internal const double RescanSubstituteStartUT = 1185.0;
        internal const double RescanSubstituteEndUT = 1200.0;

        internal static RecordingBuilder RescanSubstituteRecording()
        {
            string id = RescanSubstituteRecordingId;
            uint pid = ScenarioWriter.DeriveVesselPersistentId(id);
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(id);
            var b = new RecordingBuilder(RescanSubstituteVesselName)
                .WithRecordingId(id)
                .WithRecordedVesselGuid(guid)
                .WithDefaultRotation(KscRotX, KscRotY, KscRotZ, KscRotW)
                .WithRecordingGroup("Synthetic");
            const int pointCount = 10;
            double span = RescanSubstituteEndUT - RescanSubstituteStartUT;
            for (int i = 0; i <= pointCount; i++)
            {
                double ut = RescanSubstituteStartUT + i * (span / pointCount);
                b.AddPoint(ut, RescanSubstituteLat, RescanSubstituteLon, RescanSubstituteAlt);
            }
            b.AddTrackSection(
                SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute,
                TrackSectionSource.Active, RescanSubstituteStartUT, RescanSubstituteEndUT,
                sampleRateHz: 1.0f);
            b.WithTerminalState((int)TerminalState.Landed);
            b.WithTerrainHeightAtEnd(RescanSubstituteAlt - 2.0);
            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.ProbeShip(RescanSubstituteVesselName, pid: pid)
                    .WithLaunchGuid(guid)
                    .AsLanded(RescanSubstituteLat, RescanSubstituteLon, RescanSubstituteAlt));
            b.WithVesselSnapshot(
                VesselSnapshotBuilder.ProbeShip(RescanSubstituteVesselName, pid: pid)
                    .WithLaunchGuid(guid)
                    .AsLanded(RescanSubstituteLat, RescanSubstituteLon, RescanSubstituteAlt));
            return b;
        }

        private static string RescanSubstituteHostSavePath()
        {
            return Path.Combine(ProjectRoot, "harness", "fixtures", "saves",
                "rover-relay-c-recorded", "persistent.sfs");
        }

        [Fact]
        public void RescanSubstitute_HostFixtureHasTheRelayTreeAndALandedBaseA()
        {
            string path = RescanSubstituteHostSavePath();
            Assert.True(File.Exists(path), path);
            ConfigNode root = ConfigNode.Load(path);
            ConfigNode game = root.GetNode("GAME") ?? root;
            ConfigNode flightState = game.GetNode("FLIGHTSTATE");
            Assert.Equal(RescanSubstituteSaveUT,
                double.Parse(flightState.GetValue("UT"), CultureInfo.InvariantCulture));
            ConfigNode a = null, c = null;
            uint substitutePid = ScenarioWriter.DeriveVesselPersistentId(RescanSubstituteRecordingId);
            foreach (ConfigNode v in flightState.GetNodes("VESSEL"))
            {
                string vpid = v.GetValue("persistentId");
                if (vpid == RescanSubstituteBaseAPid.ToString(CultureInfo.InvariantCulture)) a = v;
                if (vpid == RescanSubstituteRoverCPid.ToString(CultureInfo.InvariantCulture)) c = v;
                Assert.NotEqual(substitutePid.ToString(CultureInfo.InvariantCulture), vpid);
            }
            Assert.NotNull(a);
            Assert.NotNull(c);
            Assert.Equal("A", a.GetValue("name"));
            Assert.Equal("LANDED", a.GetValue("sit"));
            Assert.Equal(RescanSubstituteBaseALat, double.Parse(a.GetValue("lat"), CultureInfo.InvariantCulture));
            Assert.Equal(RescanSubstituteBaseALon, double.Parse(a.GetValue("lon"), CultureInfo.InvariantCulture));
            Assert.Equal(RescanSubstituteRoverCLat, double.Parse(c.GetValue("lat"), CultureInfo.InvariantCulture));
            Assert.Equal(RescanSubstituteRoverCLon, double.Parse(c.GetValue("lon"), CultureInfo.InvariantCulture));

            ConfigNode scenario = null;
            foreach (ConfigNode s in game.GetNodes("SCENARIO"))
                if (s.GetValue("name") == "ParsekScenario") scenario = s;
            Assert.NotNull(scenario);
            ConfigNode[] hostTrees = scenario.GetNodes("RECORDING_TREE");
            Assert.Equal(3, hostTrees.Length);
            Assert.Contains(hostTrees, t => t.GetValue("id") == RescanSubstituteHostTreeId);
        }

        [Fact]
        public void RescanSubstitute_SitsInsideTheProximityRadiusOfBaseAAndNearerThanTheTransport()
        {
            const double kerbinRadius = 600000.0;
            double toA = SpawnCollisionDetector.SurfaceDistance(
                RescanSubstituteLat, RescanSubstituteLon,
                RescanSubstituteBaseALat, RescanSubstituteBaseALon, kerbinRadius);
            double toC = SpawnCollisionDetector.SurfaceDistance(
                RescanSubstituteLat, RescanSubstituteLon,
                RescanSubstituteRoverCLat, RescanSubstituteRoverCLon, kerbinRadius);
            Assert.InRange(toA, 30.0, 60.0);
            // The 100 m radius (owner ruling 2026-12-13) still reaches the substitute at about
            // 44 m, with at least 40 m to spare.
            Assert.True(toA < Parsek.Logistics.RouteOrchestrator.SurfaceProximityRadiusMeters - 40.0,
                "toA=" + toA.ToString("F1", CultureInfo.InvariantCulture));
            // C (the route's transport, excluded by the resolver anyway) stays far behind.
            Assert.True(toC > toA + 200.0, "toC=" + toC.ToString("F1", CultureInfo.InvariantCulture));
            // Clear of the KSC pad / runway retirement circles.
            Assert.False(SpawnCollisionDetector.IsWithinKscExclusionZone(
                RescanSubstituteLat, RescanSubstituteLon, kerbinRadius,
                SpawnCollisionDetector.DefaultKscExclusionRadiusMeters));
        }

        [Fact]
        public void RescanSubstitute_IsALandedSpawnableRecordingThatStartsAfterTheBootAndEndsAfterTheLoss()
        {
            ConfigNode node = RescanSubstituteRecording().Build();
            Assert.Equal(RescanSubstituteVesselName, node.GetValue("vesselName"));
            Assert.Equal(((int)TerminalState.Landed).ToString(CultureInfo.InvariantCulture),
                node.GetValue("terminalState"));
            Assert.Equal("False", node.GetValue("loopPlayback"));
            Assert.NotNull(node.GetNode("VESSEL_SNAPSHOT"));

            Recording rec = MaterializeSpawnSafetyRecording(
                RescanSubstituteRecording(), RescanSubstituteRecordingId);
            Assert.True(ParsekKSC.IsKscDrawEligible(rec));
            Assert.Equal(RescanSubstituteStartUT, rec.StartUT, 6);
            Assert.Equal(RescanSubstituteEndUT, rec.EndUT, 6);
            // The boot UT sits before the start (the replay-scope latch), and the window
            // falls after stop 1's delivery loss (~1163.7 with the lane's activation at 1000).
            Assert.True(RescanSubstituteSaveUT
                < RescanSubstituteStartUT - PlaybackScopeTracker.ActivationToleranceSeconds);
            Assert.InRange(RescanSubstituteStartUT, 1180.0, RescanSubstituteEndUT);
            Assert.InRange(RescanSubstituteEndUT, 1190.0, 1230.0);
            Assert.Equal(ScenarioWriter.DeriveVesselPersistentId(RescanSubstituteRecordingId),
                rec.VesselPersistentId);
            Assert.Equal(rec.RecordedVesselGuid, rec.VesselSnapshot.GetValue("pid"));
        }

        [Fact]
        public void RescanSubstitute_AppendKeepsTheHostScenarioAndAddsOneTree()
        {
            string original = File.ReadAllText(RescanSubstituteHostSavePath());
            var writer = new ScenarioWriter().WithV3Format();
            writer.AddRecordingAsTree(RescanSubstituteRecording());
            string appended = writer.AppendTreesIntoExistingScenario(original);

            // Every original line survives, in order, and nothing else moves.
            string[] before = original.Split('\n');
            string[] after = appended.Split('\n');
            int closeIdx = ScenarioWriter.FindParsekScenarioCloseLine(before);
            Assert.True(closeIdx > 0);
            int added = after.Length - before.Length;
            Assert.True(added > 10, "added=" + added.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < closeIdx; i++)
                Assert.Equal(before[i], after[i]);
            for (int i = closeIdx; i < before.Length; i++)
                Assert.Equal(before[i], after[i + added]);
            Assert.Equal("\t\tRECORDING_TREE", after[closeIdx].TrimEnd('\r'));

            string dir = Path.Combine(Path.GetTempPath(), "parsek-rs1-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "persistent.sfs");
                File.WriteAllText(path, appended);
                ConfigNode root = ConfigNode.Load(path);
                ConfigNode game = root.GetNode("GAME") ?? root;
                ConfigNode scenario = null;
                foreach (ConfigNode s in game.GetNodes("SCENARIO"))
                    if (s.GetValue("name") == "ParsekScenario") scenario = s;
                Assert.NotNull(scenario);
                ConfigNode[] trees = scenario.GetNodes("RECORDING_TREE");
                Assert.Equal(4, trees.Length);
                Assert.Contains(trees, t => t.GetValue("id") == RescanSubstituteHostTreeId);
                ConfigNode last = trees[3].GetNode("RECORDING");
                Assert.NotNull(last);
                Assert.Equal(RescanSubstituteRecordingId, last.GetValue("recordingId"));
                Assert.Equal(3, scenario.GetNodes("MILESTONE_STATE").Length);
                Assert.Equal(RescanSubstituteSaveUT,
                    double.Parse(game.GetNode("FLIGHTSTATE").GetValue("UT"), CultureInfo.InvariantCulture));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }

            // A second append of the same tree, and a save with no ParsekScenario, are refused.
            Assert.Throws<InvalidOperationException>(() => writer.AppendTreesIntoExistingScenario(appended));
            Assert.Throws<InvalidOperationException>(() => writer.AppendTreesIntoExistingScenario(
                "GAME\n{\n\tFLIGHTSTATE\n\t{\n\t\tUT = 1\n\t}\n}\n"));
        }

        /// <summary>
        /// The <c>old-ground-route</c> preset behind <c>RVR-28-old-route-drops-docked-wait</c>:
        /// adds a supply route an older build saved in the middle of a run
        /// (<see cref="Logistics.OldGroundRouteLaneTests"/>) to the host's own ParsekScenario.
        /// Never cleans the save and never purges a sidecar, so
        /// <c>PARSEK_INJECT_CLEAN_START</c> is ignored.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("old-ground-route-fixture")]
        public void InjectOldGroundRoute()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "old-ground-route-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string saveDir = Path.Combine(ResolveKspRoot(), "saves", saveName);
            Logistics.OldGroundRouteLaneTests.AddOldRouteToSave(saveDir, targetSave);
        }

        /// <summary>
        /// The <c>long-last-stay</c> preset behind <c>RVR-31-route-long-last-stay</c>: the docked
        /// pair of the host's recorded relay stands 20 s longer at its last stop
        /// (<see cref="Logistics.LongLastStayLaneTests"/>). Edits the host's own recordings, adds
        /// none, and never cleans or purges, so <c>PARSEK_INJECT_CLEAN_START</c> is ignored.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("long-last-stay-fixture")]
        public void InjectLongLastStay()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "long-last-stay-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            Logistics.LongLastStayLaneTests.LengthenLastStay(
                Path.Combine(ResolveKspRoot(), "saves", saveName), targetSave);
        }

        /// <summary>
        /// Injects <see cref="RescanSubstituteRecording"/> (the <c>rescan-substitute</c> preset
        /// behind <c>RS-1-relay-route-endpoint-lost-rescan</c>) by APPENDING one committed
        /// single-recording tree to the host's existing ParsekScenario: the relay's three
        /// trees stay. Never cleans the save and never purges a sidecar (the host's own
        /// sidecars are the route's sources), so <c>PARSEK_INJECT_CLEAN_START</c> is ignored.
        /// Authored against <c>rover-relay-c-recorded</c>: a target save at another UT, or
        /// without the relay tree and base A, is refused before anything is written.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("rescan-substitute-fixture")]
        public void InjectRescanSubstitute()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "rescan-substitute-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath), "target save vanished after discovery: " + targetPath);
            double saveUT = ReadUTFromSave(targetPath);
            Assert.True(Math.Abs(saveUT - RescanSubstituteSaveUT) < 1e-3,
                "rescan-substitute is authored against rover-relay-c-recorded (UT="
                + RescanSubstituteSaveUT.ToString("R", CultureInfo.InvariantCulture)
                + "); target save UT is " + saveUT.ToString("R", CultureInfo.InvariantCulture));
            string targetText = File.ReadAllText(targetPath);
            Assert.Contains("id = " + RescanSubstituteHostTreeId, targetText);
            Assert.Contains("persistentId = "
                + RescanSubstituteBaseAPid.ToString(CultureInfo.InvariantCulture), targetText);

            // The KSP.log lock probe only (saveDir null: nothing is purged).
            var guard = new ScenarioWriter();
            if (!guard.TryPurgeRecordingSidecarsForInject(
                    null, Path.Combine(kspRoot, "KSP.log"), out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            AppendToRecordedHost(saveDir, targetSave, w => w.AddRecordingAsTree(RescanSubstituteRecording()),
                "id = " + RescanSubstituteHostTreeId, "vesselName = " + RescanSubstituteVesselName, RescanSubstituteRecordingId);
            Assert.True(File.Exists(Path.Combine(saveDir, "Parsek", "Recordings",
                RescanSubstituteRecordingId + ".prec")));
        }

        /// <summary>
        /// Injects the <c>docked-pair-visited</c> preset behind <c>RDK-9</c>
        /// (<see cref="DockedPairVisitedFixture"/>) by APPENDING the crew ship's mission to the
        /// host's own missions: never cleans, never purges. A target save at another UT, or without
        /// the docked ship's mission, is refused before anything is written.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("docked-pair-visited-fixture")]
        public void InjectDockedPairVisited()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "docked-pair-visited-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            double saveUT = ReadUTFromSave(Path.Combine(saveDir, targetSave));
            Assert.True(Math.Abs(saveUT - DockedPairVisitedFixture.HostSaveUT) < 1e-3,
                "another host: UT " + saveUT.ToString("R", CultureInfo.InvariantCulture));
            Assert.Contains("recordingId = " + DockedPairVisitedFixture.DockedId,
                File.ReadAllText(Path.Combine(saveDir, targetSave)));
            var guard = new ScenarioWriter();
            if (!guard.TryPurgeRecordingSidecarsForInject(
                    null, Path.Combine(kspRoot, "KSP.log"), out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);
            AppendToRecordedHost(saveDir, targetSave, DockedPairVisitedFixture.PopulateWriter,
                "recordingId = " + DockedPairVisitedFixture.DockedId, DockedPairVisitedFixture.PairId);
            Assert.True(File.Exists(Path.Combine(saveDir, "Parsek", "Recordings",
                DockedPairVisitedFixture.PairId + ".prec")));
        }

        /// <summary>
        /// Injects the <c>drift-station-visited</c> preset behind <c>WSH-15</c>
        /// (<see cref="DriftStationVisitedFixture"/>), the same way: a target save at another UT, or
        /// without the station, is refused before anything is written.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("drift-station-visited-fixture")]
        public void InjectDriftStationVisited()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "drift-station-visited-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            double saveUT = ReadUTFromSave(Path.Combine(saveDir, targetSave));
            Assert.True(Math.Abs(saveUT - DriftStationVisitedFixture.HostSaveUT) < 1e-3,
                "another host: UT " + saveUT.ToString("R", CultureInfo.InvariantCulture));
            Assert.Contains("name = " + DriftStationVisitedFixture.StationName,
                File.ReadAllText(Path.Combine(saveDir, targetSave)));
            var guard = new ScenarioWriter();
            if (!guard.TryPurgeRecordingSidecarsForInject(
                    null, Path.Combine(kspRoot, "KSP.log"), out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);
            AppendToRecordedHost(saveDir, targetSave, DriftStationVisitedFixture.PopulateWriter,
                DriftStationVisitedFixture.StationId);
            Assert.True(File.Exists(Path.Combine(saveDir, "Parsek", "Recordings",
                DriftStationVisitedFixture.StationId + ".prec")));
        }

        /// <summary>
        /// Injects the <c>depot-visited</c> preset behind <c>SR-3</c>
        /// (<see cref="DepotVisitedFixture"/>), the same way: a target save at another UT, or
        /// without the depot, is refused before anything is written.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("depot-visited-fixture")]
        public void InjectDepotVisited()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "depot-visited-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            string saveDir = Path.Combine(kspRoot, "saves", saveName);
            double saveUT = ReadUTFromSave(Path.Combine(saveDir, targetSave));
            Assert.True(Math.Abs(saveUT - DepotVisitedFixture.HostSaveUT) < 1e-3,
                "another host: UT " + saveUT.ToString("R", CultureInfo.InvariantCulture));
            Assert.Contains("name = " + DepotVisitedFixture.DepotName,
                File.ReadAllText(Path.Combine(saveDir, targetSave)));
            var guard = new ScenarioWriter();
            if (!guard.TryPurgeRecordingSidecarsForInject(
                    null, Path.Combine(kspRoot, "KSP.log"), out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);
            AppendToRecordedHost(saveDir, targetSave, DepotVisitedFixture.PopulateWriter,
                DepotVisitedFixture.DepotId);
            Assert.True(File.Exists(Path.Combine(saveDir, "Parsek", "Recordings",
                DepotVisitedFixture.DepotId + ".prec")));
        }

        private static void AppendToRecordedHost(
            string saveDir, string targetSave, Action<ScenarioWriter> add, params string[] holds)
        {
            var writer = new ScenarioWriter().WithV3Format();
            add(writer);
            foreach (string file in new[] { "persistent.sfs", targetSave })
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;
                string tempPath = savePath + ".tmp";
                try
                {
                    writer.AppendIntoSaveFile(savePath, tempPath);
                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    foreach (string text in holds)
                        Assert.Contains(text, content);
                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }
        }

        // ---------------------------------------------------------------------------------
        // chain-tip-dock preset (CI-9-chain-tip-dock): ONE committed two-recording tree on
        // eva2-lko-crewed (CI-5's host) whose chain tip is a Real Spawn Control candidate IN
        // ORBIT. Same production shape as background-claim and chain-tip-recovery (a
        // PARENTLESS background recording carrying a ghosting-trigger part event, claimed by
        // GhostChainWalker.ScanBackgroundEventClaims), but the claimed vessel is a small
        // docking target absent from the save (its own derived pid and launch guid), on the
        // focused Kerbal X's OWN orbit a little ahead of it, so its ghost sits ~90 m from the
        // active vessel at zero relative speed and the lane can RealSpawn it and dock to it.
        // The root ends Destroyed 20 s before the save (CI-5's carrier): it plays nothing and
        // claims nothing.
        // ---------------------------------------------------------------------------------

        /// <summary>eva2-lko-crewed's focused Kerbal X, verbatim from the save (ORBIT node).</summary>
        internal const uint ChainTipDockKerbalXPid = 3620499050u;
        internal const double ChainTipDockKerbalXSma = 699813.76950675074;
        internal const double ChainTipDockKerbalXEcc = 0.0095322478931539317;
        internal const double ChainTipDockKerbalXInc = 0.083918306209994492;
        internal const double ChainTipDockKerbalXLpe = 178.52218042162735;
        internal const double ChainTipDockKerbalXLan = 142.03231100007571;
        internal const double ChainTipDockKerbalXMna = 1.8595253322445195;
        internal const double ChainTipDockKerbalXLat = -0.080624143260485642;
        internal const double ChainTipDockKerbalXLon = -28.895294740910213;
        internal const double ChainTipDockKerbalXAlt = 101771.71439776698;

        internal const string ChainTipDockCarrierName = "CTD Carrier";
        internal const string ChainTipDockTargetName = "CTD Target";
        internal const string ChainTipDockRootRecordingId = "ctd-carrier-rec";
        internal const string ChainTipDockTipRecordingId = "ctd-tip-rec";

        /// <summary>
        /// Mean-anomaly lead (radians) of the target's orbit over the Kerbal X's: about 90 m
        /// along track at this radius. Inside Real Spawn Control's 100 m Warp limit with a
        /// margin, and well clear of the 16 m Kerbal X Probe.
        /// </summary>
        internal const double ChainTipDockMnaLead = 1.27e-4;

        /// <summary>
        /// Seconds of orbit tail after the save UT; the chain's spawn UT is the tip's EndUT.
        /// The lane presses RealSpawn about 6 s after the save UT, so the jump is ~54 s.
        /// </summary>
        internal const double ChainTipDockWindowSeconds = 60.0;

        /// <summary>Part pids inside the target snapshot (VesselSnapshotBuilder order).</summary>
        internal const uint ChainTipDockCorePartPid = 100000u;
        internal const uint ChainTipDockEnginePartPid = 101111u;
        internal const uint ChainTipDockPortPartPid = 102222u;

        internal static uint ChainTipDockTargetPid =>
            ScenarioWriter.DeriveVesselPersistentId(ChainTipDockTipRecordingId);
        internal static string ChainTipDockTargetGuid =>
            ScenarioWriter.DeriveVesselLaunchGuid(ChainTipDockTipRecordingId);

        internal static RecordingBuilder ChainTipDockCarrier(double baseUT)
        {
            var b = new RecordingBuilder(ChainTipDockCarrierName)
                .WithRecordingId(ChainTipDockRootRecordingId);
            b.AddPoint(baseUT - 40.0, ChainTipDockKerbalXLat, ChainTipDockKerbalXLon, ChainTipDockKerbalXAlt);
            b.AddPoint(baseUT - 20.0, ChainTipDockKerbalXLat, ChainTipDockKerbalXLon, ChainTipDockKerbalXAlt);
            b.WithTerminalState((int)TerminalState.Destroyed);
            b.WithVesselSnapshot(VesselSnapshotBuilder.ProbeShip(ChainTipDockCarrierName, pid: 71000401));
            return b;
        }

        /// <summary>
        /// The claimed chain tip: a docking target (OKTO core, Spark, Clamp-O-Tron with a
        /// Ready ModuleDockingNode) recorded in the background, parentless, with an engine
        /// ignite / shutdown pair (the trigger), then an orbit tail on the Kerbal X's orbit
        /// led by <see cref="ChainTipDockMnaLead"/> to an Orbiting end.
        /// </summary>
        internal static RecordingBuilder ChainTipDockTarget(double baseUT)
        {
            double mna = ChainTipDockKerbalXMna + ChainTipDockMnaLead;
            var b = new RecordingBuilder(ChainTipDockTargetName)
                .WithRecordingId(ChainTipDockTipRecordingId)
                .WithVesselPersistentId(ChainTipDockTargetPid)
                .WithRecordedVesselGuid(ChainTipDockTargetGuid);
            b.AddPoint(baseUT, ChainTipDockKerbalXLat, ChainTipDockKerbalXLon, ChainTipDockKerbalXAlt);
            b.AddPartEvent(baseUT + 2.0, ChainTipDockEnginePartPid, (int)PartEventType.EngineIgnited,
                "liquidEngineMini.v2", value: 1f);
            b.AddPartEvent(baseUT + 4.0, ChainTipDockEnginePartPid, (int)PartEventType.EngineShutdown,
                "liquidEngineMini.v2");
            b.AddOrbitSegment(baseUT, baseUT + ChainTipDockWindowSeconds,
                inc: ChainTipDockKerbalXInc, ecc: ChainTipDockKerbalXEcc,
                sma: ChainTipDockKerbalXSma, lan: ChainTipDockKerbalXLan,
                argPe: ChainTipDockKerbalXLpe, mna: mna,
                epoch: SinglePointHoldSaveUT);
            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit("Kerbin", ChainTipDockKerbalXSma, ChainTipDockKerbalXEcc,
                ChainTipDockKerbalXInc, ChainTipDockKerbalXLan, ChainTipDockKerbalXLpe,
                mna, SinglePointHoldSaveUT);
            b.WithGhostVisualSnapshot(ChainTipDockTargetSnapshot(mna));
            b.WithVesselSnapshot(ChainTipDockTargetSnapshot(mna));
            return b;
        }

        /// <summary>
        /// The target's surface-relative attitude: vessel +Y along local EAST at the Kerbal
        /// X's longitude, so the Clamp-O-Tron (on the vessel's -Y end, facing -Y) faces
        /// WEST, back along the near-equatorial prograde orbit at the Kerbal X trailing it.
        /// A spawn beside the ghost then leaves the Kerbal X on the port axis, and MechJeb's
        /// docking autopilot flies a straight final approach. With the identity attitude the
        /// port faced south, the Kerbal X sat in the port's plane, and the autopilot's
        /// lateral move toward its starting point ran into the target (CI-9 `2026-10-03_1812`,
        /// RCS spent pressed against the hull 2.2 m from the port). Body-local axes: +Y the
        /// spin axis, surface normal (cos lat cos lon, sin lat, cos lat sin lon).
        /// </summary>
        internal static Quaternion ChainTipDockTargetSurfaceRotation() => WestwardPortAttitude(ChainTipDockKerbalXLon);

        private static Quaternion WestwardPortAttitude(double longitude)
        {
            double lonRad = longitude * Math.PI / 180.0;
            double eastX = -Math.Sin(lonRad);
            double eastZ = Math.Cos(lonRad);
            // +90 deg about (up x east) = (eastZ, 0, -eastX) takes +Y onto east.
            double s = Math.Sqrt(0.5);
            return new Quaternion((float)(eastZ * s), 0f, (float)(-eastX * s), (float)s);
        }

        private const double KerbinRotationPeriod = 21549.4251830898;

        /// <summary>The same attitude at the end of a coast near the equator: the longitude there follows from the
        /// Kerbal X's at the save, the angle flown since and Kerbin's turn.</summary>
        internal static Quaternion WestwardPortAttitude(OrbitSegment coast)
            => WestwardPortAttitude(EquatorialLongitudeAt(coast, coast.endUT));

        internal static double EquatorialLongitudeAt(OrbitSegment coast, double ut)
        {
            OrbitSegment kerbalX = LeavesDepartureCoast(SinglePointHoldSaveUT);
            kerbalX.meanAnomalyAtEpoch = ChainTipDockKerbalXMna;
            return ChainTipDockKerbalXLon + TrueLongitudeAt(coast, ut) - TrueLongitudeAt(kerbalX, SinglePointHoldSaveUT)
                - 360.0 * (ut - SinglePointHoldSaveUT) / KerbinRotationPeriod;
        }

        private static double TrueLongitudeAt(OrbitSegment o, double ut)
        {
            double m = o.meanAnomalyAtEpoch
                + Math.Sqrt(KerbinGravParameter / (o.semiMajorAxis * o.semiMajorAxis * o.semiMajorAxis)) * (ut - o.epoch);
            double e = m;
            for (int i = 0; i < 50; i++)
                e = m + o.eccentricity * Math.Sin(e);
            double nu = 2.0 * Math.Atan2(Math.Sqrt(1.0 + o.eccentricity) * Math.Sin(e / 2.0),
                Math.Sqrt(1.0 - o.eccentricity) * Math.Cos(e / 2.0));
            return o.longitudeOfAscendingNode + o.argumentOfPeriapsis + nu * 180.0 / Math.PI;
        }

        /// <summary>A Ready Clamp-O-Tron at the lower end of the three-part probe, facing vessel -Y.</summary>
        private static VesselSnapshotBuilder AddReadyPortBelow(VesselSnapshotBuilder ship) => ship
            .AddPart("dockingPort2", position: "0,-0.3,0", rotation: "1,0,0,0")
            .AddModuleToPart(2, "ModuleDockingNode",
                ("acquireForceTweak", "100"),
                ("crossfeed", "True"),
                ("nodeIsLocked", "True"),
                ("targetAngle", "0"),
                ("inverted", "False"),
                ("stagingEnabled", "False"),
                ("state", "Ready"),
                ("dockUId", "0"),
                ("dockNodeIdx", "0"));

        private static VesselSnapshotBuilder ChainTipDockTargetSnapshot(double mna)
        {
            return AddReadyPortBelow(VesselSnapshotBuilder.FlatProbeLander(ChainTipDockTargetName, ChainTipDockTargetPid)
                .WithType("Probe")
                .WithLaunchGuid(ChainTipDockTargetGuid)
                .WithSurfaceRelativeRotation(ChainTipDockTargetSurfaceRotation()))
                .AsOrbiting(ChainTipDockKerbalXSma, ChainTipDockKerbalXEcc,
                    ChainTipDockKerbalXInc, lan: ChainTipDockKerbalXLan,
                    argPe: ChainTipDockKerbalXLpe, mna: mna,
                    epoch: SinglePointHoldSaveUT);
        }

        internal static RecordingBuilder[] ChainTipDockTree(double baseUT)
        {
            return new[] { ChainTipDockCarrier(baseUT), ChainTipDockTarget(baseUT) };
        }

        [Fact]
        public void ChainTipDock_TargetPortFacesWestAlongTheOrbitAtTheTrailingKerbalX()
        {
            Quaternion q = ChainTipDockTargetSurfaceRotation();
            double lonRad = ChainTipDockKerbalXLon * Math.PI / 180.0;
            Vector3 up = q * Vector3.up;
            // Vessel +Y is local east (unit, horizontal); the port faces vessel -Y, i.e. west.
            Assert.Equal(-Math.Sin(lonRad), up.x, 5);
            Assert.Equal(0.0, up.y, 5);
            Assert.Equal(Math.Cos(lonRad), up.z, 5);
            Vector3 normal = new Vector3((float)Math.Cos(lonRad), 0f, (float)Math.Sin(lonRad));
            Assert.Equal(0.0, Vector3.Dot(up, normal), 5);

            ConfigNode snapshot = ChainTipDockTarget(SinglePointHoldSaveUT).GetVesselSnapshot();
            Assert.NotNull(snapshot);
            Assert.NotEqual("0,0,0,1", snapshot.GetValue("rot"));
        }

        [Fact]
        public void ChainTipDock_WalkerBuildsOneLiveOrbitalChainTippedByTheTarget()
        {
            ParsekLog.ResetRateLimitsForTesting();
            var logLines = new List<string>();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            try
            {
                RecordingTree tree = MaterializeBackgroundClaimTree(ChainTipDockTree(SinglePointHoldSaveUT));

                Assert.Equal(ChainTipDockRootRecordingId, tree.RootRecordingId);
                Assert.Empty(tree.BranchPoints);
                Recording tip = tree.Recordings[ChainTipDockTipRecordingId];
                Assert.Null(tip.ParentBranchPointId);
                Assert.True(GhostingTriggerClassifier.HasGhostingTriggerEvents(tip));
                Assert.DoesNotContain(ChainTipDockTargetPid, GhostChainWalker.GetRootLineageVesselPids(tree));
                Assert.NotEqual(ChainTipDockKerbalXPid, ChainTipDockTargetPid);

                var chains = GhostChainWalker.ComputeAllGhostChains(
                    new List<RecordingTree> { tree }, SinglePointHoldSaveUT);

                Assert.Single(chains);
                GhostChain chain = chains[ChainTipDockTargetPid];
                Assert.Equal("BACKGROUND_EVENT", chain.Links[0].interactionType);
                Assert.Equal(ChainTipDockTipRecordingId, chain.TipRecordingId);
                Assert.Equal(SinglePointHoldSaveUT + ChainTipDockWindowSeconds, chain.SpawnUT, 6);
                Assert.False(chain.IsTerminated);
                Assert.True(GhostChainWalker.ShouldGhostChainAtUT(chain, SinglePointHoldSaveUT));
                // An end-of-recording spawn candidate on the recorded terminal orbit: the row Real Spawn Control draws as "Ready".
                Assert.True(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(tip, false).needsSpawn);
                Assert.True(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(tip));
                Assert.False(TryFindDepartureOf(tip.OrbitSegments, tip, SinglePointHoldSaveUT + 6.0, out _));
                Assert.Contains(logLines, l => l.Contains("[ChainWalker]")
                    && l.Contains("Chain built: vessel="
                        + ChainTipDockTargetPid.ToString(CultureInfo.InvariantCulture)
                        + " links=1 tip=" + ChainTipDockTipRecordingId)
                    && l.Contains("terminated=False"));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        [Fact]
        public void ChainTipDock_TargetSnapshotCarriesAReadyDockingPortAndTheTargetIdentity()
        {
            RecordingTree tree = MaterializeBackgroundClaimTree(ChainTipDockTree(SinglePointHoldSaveUT));
            Recording tip = tree.Recordings[ChainTipDockTipRecordingId];
            var recNode = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(recNode, tip);
            var reloaded = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(recNode, reloaded);
            Assert.Equal(ChainTipDockTargetPid, reloaded.VesselPersistentId);
            Assert.Equal(ChainTipDockTargetGuid, reloaded.RecordedVesselGuid);
            Assert.Equal(TerminalState.Orbiting, reloaded.TerminalStateValue);

            ConfigNode snap = tip.VesselSnapshot;
            Assert.Equal(ChainTipDockTargetPid.ToString(CultureInfo.InvariantCulture),
                snap.GetValue("persistentId"));
            Assert.Equal(ChainTipDockTargetGuid, snap.GetValue("pid"));
            Assert.Equal("ORBITING", snap.GetValue("sit"));
            ConfigNode[] parts = snap.GetNodes("PART");
            Assert.Equal(3, parts.Length);
            Assert.Equal("dockingPort2", parts[2].GetValue("name"));
            Assert.Equal(ChainTipDockPortPartPid.ToString(CultureInfo.InvariantCulture),
                parts[2].GetValue("persistentId"));
            ConfigNode dock = parts[2].GetNode("MODULE");
            Assert.Equal("ModuleDockingNode", dock.GetValue("name"));
            Assert.Equal("Ready", dock.GetValue("state"));
            // The tip leads the focused Kerbal X on the Kerbal X's own orbit.
            ConfigNode orbit = snap.GetNode("ORBIT");
            Assert.Equal(ChainTipDockKerbalXMna + ChainTipDockMnaLead,
                double.Parse(orbit.GetValue("MNA"), CultureInfo.InvariantCulture), 9);
            Assert.Equal(ChainTipDockKerbalXSma,
                double.Parse(orbit.GetValue("SMA"), CultureInfo.InvariantCulture), 3);
        }

        [Fact]
        public void ChainTipDock_TargetGhostSitsInsideTheSpawnButtonRadius()
        {
            // Along-track distance of the lead at the save's radius: r = a(1 - e cos E) and
            // dtheta = dM (a/r)^2 sqrt(1 - e^2). Must sit inside Real Spawn Control's Warp
            // limit with a margin and clear of the 16 m neighbour.
            double a = ChainTipDockKerbalXSma, e = ChainTipDockKerbalXEcc, m = ChainTipDockKerbalXMna;
            double ecc = m;
            for (int i = 0; i < 20; i++) ecc = m + e * Math.Sin(ecc);
            double r = a * (1.0 - e * Math.Cos(ecc));
            double along = r * ChainTipDockMnaLead * (a / r) * (a / r) * Math.Sqrt(1.0 - e * e);
            Assert.InRange(along, 50.0, ParsekFlight.SpawnWarpRadius - 8.0);
        }

        /// <summary>
        /// Injects ONLY <see cref="ChainTipDockTree"/> (the <c>chain-tip-dock</c> preset behind
        /// <c>CI-9-chain-tip-dock</c>): one committed two-recording tree, no RewindPoint
        /// sidecar. The target's orbit is authored against <c>eva2-lko-crewed</c>'s focused
        /// Kerbal X, so a target save at any other UT is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("chain-tip-dock-fixture")]
        public void InjectChainTipDock()
        {
            InjectSingleSubjectPreset("chain-tip-dock-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - SinglePointHoldSaveUT) < 1e-3,
                        "chain-tip-dock is authored against eva2-lko-crewed (UT="
                        + SinglePointHoldSaveUT.ToString("R", CultureInfo.InvariantCulture)
                        + "); target save UT is "
                        + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    writer.AddRecordingsAsTree(ChainTipDockTree(baseUT));
                },
                content =>
                {
                    Assert.Contains("persistentId = "
                        + ChainTipDockKerbalXPid.ToString(CultureInfo.InvariantCulture), content);
                    Assert.Contains("vesselName = " + ChainTipDockCarrierName, content);
                    Assert.Contains(ChainTipDockTipRecordingId, content);
                });
        }

        // ---------------------------------------------------------------------------------
        // chain-station preset (RSC-5-warp-to-a-station-later-flights-use, todo
        // WARP-TO-REAL-MISSING-AT-A-CHAIN-STATION): chain-tip-dock's target on the same host, used
        // by TWO committed flights one after the other, as a station with a history is. Each tree
        // has a Destroyed root ended before the save and a parentless background recording of the
        // SAME vessel (one pid, one launch guid). The first covers the save's clock and ends 30 s
        // later, so it is the ghost drawn beside the Kerbal X; the second starts 15 s after that
        // and is the chain's tip. The drawn recording spawns nothing (an intermediate link), and
        // Real Spawn Control must offer the tip.
        // ---------------------------------------------------------------------------------

        internal const string ChainStationName = "RSC Station";
        internal const string ChainStationFirstRootRecordingId = "rsc5-carrier-a";
        internal const string ChainStationSecondRootRecordingId = "rsc5-carrier-b";
        internal const string ChainStationFirstRecordingId = "rsc5-station-first";
        internal const string ChainStationTipRecordingId = "rsc5-station-tip";
        internal const double ChainStationFirstEndSeconds = 30.0;
        internal const double ChainStationTipStartSeconds = 45.0;
        internal const double ChainStationTipEndSeconds = 90.0;

        internal static uint ChainStationPid =>
            ScenarioWriter.DeriveVesselPersistentId(ChainStationFirstRecordingId);
        internal static string ChainStationGuid =>
            ScenarioWriter.DeriveVesselLaunchGuid(ChainStationFirstRecordingId);

        internal static RecordingBuilder ChainStationCarrier(string recordingId, double baseUT)
        {
            var b = new RecordingBuilder("RSC Carrier").WithRecordingId(recordingId);
            b.AddPoint(baseUT - 40.0, ChainTipDockKerbalXLat, ChainTipDockKerbalXLon, ChainTipDockKerbalXAlt);
            b.AddPoint(baseUT - 20.0, ChainTipDockKerbalXLat, ChainTipDockKerbalXLon, ChainTipDockKerbalXAlt);
            b.WithTerminalState((int)TerminalState.Destroyed);
            b.WithVesselSnapshot(VesselSnapshotBuilder.ProbeShip("RSC Carrier", pid: 71000402));
            return b;
        }

        private static RecordingBuilder ChainStationFlight(string recordingId, double startUT, double endUT)
        {
            OrbitSegment coast = LeavesDepartureCoast(startUT);
            coast.startUT = startUT;
            coast.endUT = endUT;
            return ChainStationFlight(ChainStationName, recordingId, ChainStationPid, ChainStationGuid, coast);
        }

        /// <summary>A flight of a chain ship over these coasts, a two-second engine burn between each two.</summary>
        private static RecordingBuilder ChainStationFlight(
            string name, string recordingId, uint pid, string guid, params OrbitSegment[] coasts)
            => ChainStationFlight(name, recordingId, pid, guid, 1, coasts);

        /// <param name="portAttitude">Gives the ship a Clamp-O-Tron and this surface-relative attitude at its
        /// end (<see cref="WestwardPortAttitude"/>); null leaves it without one.</param>
        internal static RecordingBuilder ChainStationFlight(
            string name, string recordingId, uint pid, string guid, int bodyIndex, OrbitSegment[] coasts,
            Quaternion? portAttitude = null, string type = "Station")
        {
            double startUT = coasts[0].startUT;
            OrbitSegment last = coasts[coasts.Length - 1];
            var b = new RecordingBuilder(name)
                .WithRecordingId(recordingId)
                .WithVesselPersistentId(pid)
                .WithRecordedVesselGuid(guid);
            b.AddPoint(startUT, ChainTipDockKerbalXLat, ChainTipDockKerbalXLon, ChainTipDockKerbalXAlt, last.bodyName);
            b.AddPartEvent(startUT + 2.0, ChainTipDockEnginePartPid, (int)PartEventType.EngineIgnited,
                "liquidEngineMini.v2", value: 1f);
            b.AddPartEvent(startUT + 4.0, ChainTipDockEnginePartPid, (int)PartEventType.EngineShutdown,
                "liquidEngineMini.v2");
            for (int i = 0; i < coasts.Length; i++)
            {
                OrbitSegment c = coasts[i];
                b.AddOrbitSegment(c.startUT, c.endUT, inc: c.inclination, ecc: c.eccentricity,
                    sma: c.semiMajorAxis, lan: c.longitudeOfAscendingNode, argPe: c.argumentOfPeriapsis,
                    mna: c.meanAnomalyAtEpoch, epoch: c.epoch, body: c.bodyName);
                if (i == 0) continue;
                b.AddPartEvent(c.startUT, ChainTipDockEnginePartPid, (int)PartEventType.EngineIgnited,
                    "liquidEngineMini.v2", value: 1f);
                b.AddPartEvent(c.startUT + 2.0, ChainTipDockEnginePartPid, (int)PartEventType.EngineShutdown,
                    "liquidEngineMini.v2");
            }
            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit(last.bodyName, last.semiMajorAxis, last.eccentricity,
                last.inclination, last.longitudeOfAscendingNode, last.argumentOfPeriapsis,
                last.meanAnomalyAtEpoch, last.epoch);
            ConfigNode Snapshot()
            {
                VesselSnapshotBuilder ship = VesselSnapshotBuilder.FlatProbeLander(name, pid)
                    .WithType(type)
                    .WithLaunchGuid(guid)
                    .WithSurfaceRelativeRotation(portAttitude ?? ChainTipDockTargetSurfaceRotation());
                if (portAttitude.HasValue)
                    ship = AddReadyPortBelow(ship);
                return ship.AsOrbiting(last.semiMajorAxis, last.eccentricity,
                    last.inclination, lan: last.longitudeOfAscendingNode,
                    argPe: last.argumentOfPeriapsis, mna: last.meanAnomalyAtEpoch, epoch: last.epoch, refBody: bodyIndex)
                    .Build();
            }
            b.WithGhostVisualSnapshot(Snapshot());
            b.WithVesselSnapshot(Snapshot());
            return b;
        }

        internal static RecordingBuilder[] ChainStationFirstTree(double baseUT) => new[]
        {
            ChainStationCarrier(ChainStationFirstRootRecordingId, baseUT),
            ChainStationFlight(ChainStationFirstRecordingId, baseUT, baseUT + ChainStationFirstEndSeconds),
        };

        internal static RecordingBuilder[] ChainStationSecondTree(double baseUT) => new[]
        {
            ChainStationCarrier(ChainStationSecondRootRecordingId, baseUT),
            ChainStationFlight(ChainStationTipRecordingId,
                baseUT + ChainStationTipStartSeconds, baseUT + ChainStationTipEndSeconds),
        };

        [Fact]
        public void ChainStation_TheDrawnFlightSpawnsNothingAndTheRowOffersTheTip()
        {
            double now = SinglePointHoldSaveUT + 7.0;
            RecordingTree first = MaterializeBackgroundClaimTree(ChainStationFirstTree(SinglePointHoldSaveUT));
            RecordingTree second = MaterializeBackgroundClaimTree(ChainStationSecondTree(SinglePointHoldSaveUT));
            var trees = new List<RecordingTree> { first, second };
            var chains = GhostChainWalker.ComputeAllGhostChains(trees, SinglePointHoldSaveUT);

            GhostChain chain = Assert.Single(chains).Value;
            Assert.Equal(ChainStationPid, chain.OriginalVesselPid);
            Assert.Equal(2, chain.Links.Count);
            Assert.Equal(ChainStationTipRecordingId, chain.TipRecordingId);
            Assert.Equal(SinglePointHoldSaveUT + ChainStationTipEndSeconds, chain.SpawnUT, 6);
            Assert.False(chain.IsTerminated);

            Recording drawn = first.Recordings[ChainStationFirstRecordingId];
            Assert.True(GhostChainWalker.IsIntermediateChainLink(chains, drawn));
            NearbySpawnTarget target = NearbySpawnTargetResolver.Resolve(drawn,
                rec => GhostChainWalker.FindIntermediateLinkChain(chains, rec),
                id => second.Recordings.TryGetValue(id, out Recording r) ? r : null,
                rec => rec.EndUT > now && GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, false).needsSpawn,
                (rec, c) => null,
                rec => NeverRealReason.NothingLeft);
            Assert.Equal(NeverRealReason.None, target.NeverReal);
            Assert.Same(second.Recordings[ChainStationTipRecordingId], target.Recording);
            Assert.Equal(1, target.Hops);
        }

        // ---------- the Warp to Real stress lanes: ships from WarpToRealStressFixture ----------

        public static IEnumerable<object[]> StressPresets()
        {
            double baseUT = SinglePointHoldSaveUT;
            yield return new object[] { "long-life", WarpToRealStressFixture.LongLife(baseUT) };
            yield return new object[] { "in-a-row", WarpToRealStressFixture.InARow(baseUT) };
            yield return new object[] { "group", WarpToRealStressFixture.GroupAroundThePlayer(baseUT) };
            yield return new object[] { "limits", WarpToRealStressFixture.AtTheLimits(baseUT) };
            yield return new object[] { "orbits", WarpToRealStressFixture.Places(WarpToRealStressFixture.OtherOrbits, baseUT) };
            yield return new object[] { "bodies", WarpToRealStressFixture.Places(WarpToRealStressFixture.OtherBodies, baseUT) };
        }

        // Each ship is one ghost chain that becomes real once, at the end of its last flight, and only the
        // tug and the hard pushed ship leave before that.
        [Theory]
        [MemberData(nameof(StressPresets))]
        public void WarpToRealStress_EachShipIsOneChain_AndOnlyTheHardPushedLeave(string preset, object shipList)
        {
            var ships = (List<WarpToRealStressFixture.Ship>)shipList;
            double baseUT = SinglePointHoldSaveUT;
            var trees = WarpToRealStressFixture.Trees(ships, baseUT).Select(MaterializeBackgroundClaimTree).ToList();
            var chains = GhostChainWalker.ComputeAllGhostChains(trees, baseUT);
            Assert.Equal(ships.Count, chains.Count);
            Assert.Equal(ships.Count, ships.Select(x => x.Pid).Distinct().Count());
            foreach (WarpToRealStressFixture.Ship ship in ships)
            {
                GhostChain chain = chains[ship.Pid];
                Assert.Equal(ship.Flights.Count, chain.Links.Count);
                Assert.Equal(ship.Last.Id, chain.TipRecordingId);
                Assert.Equal(ship.RealUT, chain.SpawnUT, 6);
                Assert.False(chain.IsTerminated);
                Recording tip = trees.Select(x => x.Recordings.TryGetValue(ship.Last.Id, out Recording r) ? r : null)
                    .First(r => r != null);
                Assert.True(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(tip, false).needsSpawn, preset + ": " + ship.Name);
                Assert.Equal(ship.Last.Coasts[0].bodyName, tip.TerminalOrbitBody);

                bool leaves = ShipDepartureFinder.TryFind(WarpToRealStressFixture.Coasts(ship), null,
                    ship.Flights[0].Coasts[0], baseUT + 7.0, double.NaN, ship.Mu, out ShipDeparture d);
                Assert.Equal(ship.Name == "Old Tug" || ship.Name == "Hard Push", leaves);
                if (leaves)
                    Assert.Equal(baseUT + WarpToRealStressFixture.DaySeconds + (ship.Name == "Old Tug" ? 300.0 : 0.0),
                        d.DepartureUT, 6);
            }
        }

        // Where the player stands when a lane presses: under 100 m from the ship, the nearest one first, and in
        // the other orbits 80 m behind the station at under 1 m/s.
        [Fact]
        public void WarpToRealStress_ThePlayerIsNearEnough()
        {
            double baseUT = SinglePointHoldSaveUT;
            OrbitSegment kerbalX = LeavesDepartureCoast(baseUT);
            kerbalX.meanAnomalyAtEpoch = ChainTipDockKerbalXMna;
            foreach (List<WarpToRealStressFixture.Ship> ships in new[]
                { WarpToRealStressFixture.LongLife(baseUT), WarpToRealStressFixture.InARow(baseUT) })
            {
                double nearer = 40.0;
                foreach (WarpToRealStressFixture.Ship ship in ships)
                {
                    double apart = Apart(ship.Flights[0].Coasts[0], kerbalX, KerbinGravParameter, baseUT + 7.0, out double speed);
                    Assert.InRange(apart, nearer + 3.0, 97.0);
                    Assert.True(speed < 0.5);
                    nearer = apart;
                }
            }
            foreach (WarpToRealStressFixture.Place[] places in new[]
                { WarpToRealStressFixture.OtherOrbits, WarpToRealStressFixture.OtherBodies })
            {
                List<WarpToRealStressFixture.Ship> ships = WarpToRealStressFixture.Places(places, baseUT);
                double before = 0.0;
                for (int i = 0; i < places.Length; i++)
                {
                    double apart = Apart(ships[2 * i].Flights[0].Coasts[0], ships[2 * i + 1].Flights[0].Coasts[0], places[i].Mu,
                        baseUT + places[i].ArriveSeconds, out double speed);
                    Assert.InRange(apart, 135.0, 145.0);
                    Assert.True(speed < 0.9, places[i].Key + " " + speed);
                    Assert.True(places[i].ArriveSeconds >= before + 30.0);
                    before = places[i].RealSeconds;
                }
            }
        }

        // The dock of RSC-15 needs the station's port to face the Kerbal X behind it, 40 days of Kerbin's turn after
        // the save. A shift of the longitude is checked against the state vectors, which know nothing of it.
        [Fact]
        public void WarpToRealStress_TheStationsPortFacesWestWhereItBecomesReal()
        {
            double baseUT = SinglePointHoldSaveUT;
            WarpToRealStressFixture.Ship station = WarpToRealStressFixture.LongLife(baseUT)[0];
            Assert.True(station.Port);
            OrbitSegment last = station.Last.Coasts[station.Last.Coasts.Length - 1];
            Assert.True(BallisticExtrapolator.TryPropagate(last, KerbinGravParameter, last.endUT, out Vector3d r, out Vector3d v));
            OrbitSegment kerbalX = LeavesDepartureCoast(baseUT);
            kerbalX.meanAnomalyAtEpoch = ChainTipDockKerbalXMna;
            Assert.True(BallisticExtrapolator.TryPropagate(kerbalX, KerbinGravParameter, baseUT, out Vector3d r0, out _));
            // The angle between the two places in space, less the planet's turn, is the change of the longitude.
            double flown = Math.Acos(Vector3d.Dot(r.normalized, r0.normalized)) * 180.0 / Math.PI;
            if (Vector3d.Dot(Vector3d.Cross(r0, r), Vector3d.Cross(r, v)) < 0.0)
                flown = -flown;
            double expected = ChainTipDockKerbalXLon + flown - 360.0 * (last.endUT - baseUT) / KerbinRotationPeriod;
            double off = (EquatorialLongitudeAt(last, last.endUT) - expected) % 360.0;
            if (off > 180.0) off -= 360.0;
            if (off < -180.0) off += 360.0;
            Assert.InRange(off, -0.01, 0.01);
            Assert.Equal(ChainTipDockKerbalXLon, EquatorialLongitudeAt(kerbalX, baseUT), 9);
        }

        private static double Apart(OrbitSegment a, OrbitSegment b, double mu, double ut, out double speed)
        {
            Assert.True(BallisticExtrapolator.TryPropagate(a, mu, ut, out Vector3d ra, out Vector3d va));
            Assert.True(BallisticExtrapolator.TryPropagate(b, mu, ut, out Vector3d rb, out Vector3d vb));
            speed = (va - vb).magnitude;
            return (ra - rb).magnitude;
        }

        private void InjectStressShips(string preset, Func<double, List<WarpToRealStressFixture.Ship>> build)
        {
            InjectSingleSubjectPreset(preset + "-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - SinglePointHoldSaveUT) < 1e-3,
                        preset + " is authored against eva2-lko-crewed; target save UT is "
                        + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    foreach (RecordingBuilder[] tree in WarpToRealStressFixture.Trees(build(baseUT), baseUT))
                        writer.AddRecordingsAsTree(tree);
                },
                content =>
                {
                    foreach (WarpToRealStressFixture.Ship ship in build(SinglePointHoldSaveUT))
                        Assert.Contains(ship.Last.Id, content);
                });
        }

        /// <summary>The <c>station-long-life</c> preset (RSC-9 and RSC-15).</summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("station-long-life-fixture")]
        public void InjectStationLongLife()
            => InjectStressShips("station-long-life", baseUT => WarpToRealStressFixture.LongLife(baseUT));

        /// <summary>The <c>stations-in-a-row</c> preset (RSC-10).</summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("stations-in-a-row-fixture")]
        public void InjectStationsInARow()
            => InjectStressShips("stations-in-a-row", baseUT => WarpToRealStressFixture.InARow(baseUT));

        /// <summary>The <c>group-around-the-player</c> preset (RSC-13).</summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("group-around-the-player-fixture")]
        public void InjectGroupAroundThePlayer()
            => InjectStressShips("group-around-the-player", baseUT => WarpToRealStressFixture.GroupAroundThePlayer(baseUT));

        /// <summary>
        /// The <c>parked-for-years</c> preset (RSC-17), beside the career's own recordings: its ledger has rows of
        /// theirs, which a load drops when they are gone while the money stays. So it appends, and
        /// <c>PARSEK_INJECT_CLEAN_START</c> is ignored.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("parked-for-years-fixture")]
        public void InjectParkedForYears()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "parked-for-years-fixture";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            if (!new ScenarioWriter().TryPurgeRecordingSidecarsForInject(
                    null, Path.Combine(kspRoot, "KSP.log"), out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);
            AppendParkedForYears(Path.Combine(kspRoot, "saves", saveName), targetSave);
        }

        private static void AppendParkedForYears(string saveDir, string targetSave)
        {
            var writer = new ScenarioWriter().WithV3Format();
            foreach (RecordingBuilder ship in WarpToRealStressFixture.ParkedForYears(
                         ReadUTFromSave(Path.Combine(saveDir, targetSave))))
                writer.AddRecordingAsTree(ship);
            foreach (string file in new[] { "persistent.sfs", targetSave }.Distinct())
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;
                string tempPath = savePath + ".tmp";
                try
                {
                    writer.AppendIntoSaveFile(savePath, tempPath);
                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }
        }

        // catches: the two ships in place of the career's own recordings, whose money then has no rows.
        [Fact]
        public void ParkedForYears_StandBesideTheCareersOwnRecordings()
        {
            string host = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "harness", "fixtures", "saves", "career-earned-pad");
            string dir = Path.Combine(Path.GetTempPath(), "parsek-parked-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.Copy(Path.Combine(host, "persistent.sfs"), Path.Combine(dir, "persistent.sfs"));
                AppendParkedForYears(dir, "persistent.sfs");
                string save = File.ReadAllText(Path.Combine(dir, "persistent.sfs"));
                var ids = new[] { "1d611e7533a64508ae6f3b305a51615e", "5436a7e8840b4c5885afcbaedc9dc037" }
                    .Concat(WarpToRealStressFixture.ParkedShips.Select(ship => ship.Id));
                foreach (string id in ids)
                    Assert.Contains("recordingId = " + id, save);
                Assert.Equal(3, save.Split('\n').Count(line => line.Trim() == "RECORDING_TREE"));
                foreach (WarpToRealStressFixture.ParkedShip ship in WarpToRealStressFixture.ParkedShips)
                    Assert.True(File.Exists(Path.Combine(dir, "Parsek", "Recordings", ship.Id + ".prec")));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        // The player on the pad: both within the Warp's reach, the first the nearer one; neither leaves by its
        // roll, and the load's pass keeps their ends.
        [Fact]
        public void ParkedForYears_AreReadyFromThePad_AndKeepTheirEndsOverTheLoadsPass()
        {
            const double baseUT = 409.56;
            double nearer = 0.0;
            RecordingBuilder[] ships = WarpToRealStressFixture.ParkedForYears(baseUT);
            for (int i = 0; i < ships.Length; i++)
            {
                WarpToRealStressFixture.ParkedShip ship = WarpToRealStressFixture.ParkedShips[i];
                Recording rec = MaterializeSpawnSafetyRecording(ships[i], ship.Id);
                rec.SplitRuleVersion = SplitRuleV4.Version;
                double apart = SpawnCollisionDetector.SurfaceDistance(
                    LaunchPadLat, LaunchPadLon, ship.Lat, SpawnControlTargetLon, 600000.0);
                Assert.InRange(apart, nearer + 3.0, ParsekFlight.SpawnWarpRadius - 3.0);
                double standing = SpawnCollisionDetector.SurfaceDistance(
                    LaunchPadLat, LaunchPadLon, ship.Lat, rec.Points[0].longitude, 600000.0);
                Assert.InRange(standing, apart, ParsekFlight.SpawnWarpRadius - 10.0);
                nearer = apart;
                RecordingStore.SuppressLogging = true;
                RecordingStore.ResetForTesting();
                try
                {
                    OptimizerSplitShapes.CommitAlone(rec);
                    CommittedListOptimizer.RunOptimizationPass();
                    Recording loaded = Assert.Single(RecordingStore.CommittedRecordings);
                    Assert.Equal(baseUT + ship.RealSeconds, loaded.EndUT, 6);
                    Assert.True(TimeJumpManager.EvaluateSurfaceReadyGate(
                        loaded, "Kerbin", 600000.0, LaunchPadLat, LaunchPadLon).Passed);
                    Assert.False(GroundDepartureFinder.TryFind(new[] { loaded }, baseUT + 60.0, "Kerbin", 600000.0, out _));
                }
                finally
                {
                    RecordingStore.ResetForTesting();
                }
            }
        }

        /// <summary>The <c>stations-at-the-limits</c> preset (RSC-14).</summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("stations-at-the-limits-fixture")]
        public void InjectStationsAtTheLimits()
            => InjectStressShips("stations-at-the-limits", baseUT => WarpToRealStressFixture.AtTheLimits(baseUT));

        /// <summary>The <c>stations-other-orbits</c> preset (RSC-11).</summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("stations-other-orbits-fixture")]
        public void InjectStationsOtherOrbits()
            => InjectStressShips("stations-other-orbits", baseUT => WarpToRealStressFixture.Places(WarpToRealStressFixture.OtherOrbits, baseUT));

        /// <summary>The <c>stations-other-bodies</c> preset (RSC-12).</summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("stations-other-bodies-fixture")]
        public void InjectStationsOtherBodies()
            => InjectStressShips("stations-other-bodies", baseUT => WarpToRealStressFixture.Places(WarpToRealStressFixture.OtherBodies, baseUT));

        /// <summary>
        /// Injects ONLY the two chain-station trees (the <c>chain-station</c> preset behind RSC-5), no
        /// RewindPoint sidecar. The orbit is authored against <c>eva2-lko-crewed</c>'s focused Kerbal X,
        /// so a target save at any other UT is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("chain-station-fixture")]
        public void InjectChainStation()
        {
            InjectSingleSubjectPreset("chain-station-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - SinglePointHoldSaveUT) < 1e-3,
                        "chain-station is authored against eva2-lko-crewed (UT="
                        + SinglePointHoldSaveUT.ToString("R", CultureInfo.InvariantCulture)
                        + "); target save UT is "
                        + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    writer.AddRecordingsAsTree(ChainStationFirstTree(baseUT));
                    writer.AddRecordingsAsTree(ChainStationSecondTree(baseUT));
                },
                content =>
                {
                    Assert.Contains("persistentId = "
                        + ChainTipDockKerbalXPid.ToString(CultureInfo.InvariantCulture), content);
                    Assert.Contains(ChainStationFirstRecordingId, content);
                    Assert.Contains(ChainStationTipRecordingId, content);
                });
        }

        // ---------------------------------------------------------------------------------
        // station-raised preset (RSC-7-follow-a-station-to-its-new-orbit): chain-station's station,
        // whose SECOND flight, not the one that is drawn, raises it to another orbit (owner, 2026-12-31:
        // "we only allow Warp to departure in this type of case, and we see the ghost leave to its higher
        // orbit; and we have to follow it"). Its burns are 300 s and 600 s after the save, and it becomes
        // real on the new orbit 900 s after it. A buoy, a ship of its own that becomes real 5 s after the
        // save, coasts on that new orbit about 140 m behind where the station will be, so the lane can put
        // the player there (PlaceBeside takes a real ship) in place of flying the rendezvous.
        // ---------------------------------------------------------------------------------

        internal const string StationRaisedTipRecordingId = "rsc7-station-tip";
        internal const string StationRaisedBuoyRecordingId = "rsc7-buoy";
        internal const double StationRaisedFirstBurnSeconds = 300.0;
        internal const double StationRaisedSecondBurnSeconds = 600.0;
        internal const double StationRaisedEndSeconds = 900.0;
        internal const double StationRaisedFirstBurnDeltaV = 40.0;
        internal const double StationRaisedSecondBurnDeltaV = 30.0;
        internal const double StationRaisedBuoyEndSeconds = 5.0;
        internal const double StationRaisedBuoyBehindMeters = 140.0;

        internal static uint StationRaisedBuoyPid =>
            ScenarioWriter.DeriveVesselPersistentId(StationRaisedBuoyRecordingId);

        /// <summary>The second flight's three coasts: the old orbit, the climb, the new orbit.</summary>
        internal static OrbitSegment[] StationRaisedCoasts(double baseUT)
        {
            OrbitSegment old = LeavesDepartureCoast(baseUT);
            old.startUT = baseUT + ChainStationTipStartSeconds;
            old.endUT = baseUT + StationRaisedFirstBurnSeconds;
            OrbitSegment climb = AfterBurn(old, StationRaisedFirstBurnDeltaV, baseUT + StationRaisedSecondBurnSeconds);
            return new[] { old, climb, AfterBurn(climb, StationRaisedSecondBurnDeltaV, baseUT + StationRaisedEndSeconds) };
        }

        internal static OrbitSegment StationRaisedBuoyCoast(double baseUT)
        {
            OrbitSegment orbit = StationRaisedCoasts(baseUT)[2];
            Assert.True(BallisticExtrapolator.TryPropagate(orbit, KerbinGravParameter,
                baseUT + StationRaisedSecondBurnSeconds, out _, out Vector3d v));
            double meanMotion = Math.Sqrt(KerbinGravParameter / Math.Pow(orbit.semiMajorAxis, 3));
            orbit.meanAnomalyAtEpoch -= meanMotion * StationRaisedBuoyBehindMeters / v.magnitude;
            orbit.startUT = baseUT;
            orbit.endUT = baseUT + StationRaisedBuoyEndSeconds;
            return orbit;
        }

        internal static RecordingBuilder[] StationRaisedSecondTree(double baseUT) => new[]
        {
            ChainStationCarrier(ChainStationSecondRootRecordingId, baseUT),
            ChainStationFlight(ChainStationName, StationRaisedTipRecordingId, ChainStationPid, ChainStationGuid,
                StationRaisedCoasts(baseUT)),
        };

        internal static RecordingBuilder[] StationRaisedBuoyTree(double baseUT) => new[]
        {
            ChainStationCarrier("rsc7-carrier-buoy", baseUT),
            ChainStationFlight("RSC Buoy", StationRaisedBuoyRecordingId, StationRaisedBuoyPid,
                ScenarioWriter.DeriveVesselLaunchGuid(StationRaisedBuoyRecordingId), StationRaisedBuoyCoast(baseUT)),
        };

        // catches: a row that goes to the spawn, or to the end of the drawn flight, where a later flight
        // raises the station; and a preset whose buoy comes near the player before the lane moves them.
        [Fact]
        public void StationRaised_LeavesAtTheLaterFlightsBurn_AndStaysOnTheNewOrbit()
        {
            double baseUT = SinglePointHoldSaveUT;
            RecordingTree first = MaterializeBackgroundClaimTree(ChainStationFirstTree(baseUT));
            RecordingTree second = MaterializeBackgroundClaimTree(StationRaisedSecondTree(baseUT));
            var chains = GhostChainWalker.ComputeAllGhostChains(new List<RecordingTree> { first, second }, baseUT);
            Assert.Equal(StationRaisedTipRecordingId, Assert.Single(chains).Value.TipRecordingId);

            Recording tip = second.Recordings[StationRaisedTipRecordingId];
            var all = new List<OrbitSegment>(first.Recordings[ChainStationFirstRecordingId].OrbitSegments);
            all.AddRange(tip.OrbitSegments);
            Assert.Equal(4, all.Count);
            Assert.True(TryFindDepartureOf(all, tip, baseUT + 7.0, out ShipDeparture d));
            Assert.Equal(baseUT + StationRaisedFirstBurnSeconds, d.DepartureUT, 6);
            Assert.Equal(DepartureKind.NewOrbit, d.Kind);
            Assert.True(TryFindDepartureOf(all, tip, baseUT + 400.0, out d));
            Assert.Equal(baseUT + StationRaisedSecondBurnSeconds, d.DepartureUT, 6);
            Assert.False(TryFindDepartureOf(all, tip, baseUT + 610.0, out _));

            OrbitSegment buoy = StationRaisedBuoyCoast(baseUT);
            OrbitSegment raised = StationRaisedCoasts(baseUT)[2];
            OrbitSegment kerbalX = LeavesDepartureCoast(baseUT);
            kerbalX.meanAnomalyAtEpoch = ChainTipDockKerbalXMna;
            for (double t = 0.0; t <= 610.0; t += 1.0)
            {
                Assert.True(BallisticExtrapolator.TryPropagate(buoy, KerbinGravParameter, baseUT + t, out Vector3d rb, out _));
                Assert.True(BallisticExtrapolator.TryPropagate(kerbalX, KerbinGravParameter, baseUT + t, out Vector3d rk, out _));
                Assert.True((rb - rk).magnitude > 3000.0, "the buoy is " + (rb - rk).magnitude + " m away at +" + t);
            }
            foreach (double t in new[] { 610.0, 900.0 })
            {
                Assert.True(BallisticExtrapolator.TryPropagate(buoy, KerbinGravParameter, baseUT + t, out Vector3d rb, out _));
                Assert.True(BallisticExtrapolator.TryPropagate(raised, KerbinGravParameter, baseUT + t, out Vector3d rs, out Vector3d vs));
                Assert.InRange((rs - rb).magnitude, 130.0, 150.0);
                Assert.True(Vector3d.Dot(rs - rb, vs) > 0.0, "the buoy is behind the station");
                Assert.True(rs.magnitude > 600000.0 + 80000.0);
            }
        }

        /// <summary>Injects ONLY the <c>station-raised</c> preset's three trees (lane RSC-7), authored against
        /// <c>eva2-lko-crewed</c>'s focused Kerbal X.</summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("station-raised-fixture")]
        public void InjectStationRaised()
        {
            InjectSingleSubjectPreset("station-raised-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - SinglePointHoldSaveUT) < 1e-3,
                        "station-raised is authored against eva2-lko-crewed (UT="
                        + SinglePointHoldSaveUT.ToString("R", CultureInfo.InvariantCulture)
                        + "); target save UT is "
                        + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    writer.AddRecordingsAsTree(ChainStationFirstTree(baseUT));
                    writer.AddRecordingsAsTree(StationRaisedSecondTree(baseUT));
                    writer.AddRecordingsAsTree(StationRaisedBuoyTree(baseUT));
                },
                content =>
                {
                    Assert.Contains("persistentId = "
                        + ChainTipDockKerbalXPid.ToString(CultureInfo.InvariantCulture), content);
                    Assert.Contains(ChainStationFirstRecordingId, content);
                    Assert.Contains(StationRaisedTipRecordingId, content);
                    Assert.Contains(StationRaisedBuoyRecordingId, content);
                });
        }

        // ---------------------------------------------------------------------------------
        // chain-born-later preset (CSB-1-chain-stand-in-waits-for-birth, todo
        // CHAIN-MAP-GHOST-BEFORE-VESSEL-BORN): chain-tip-dock's shape on the same host, with
        // the claimed vessel BORN AFTER the save's clock, as a lander undocked mid-mission is
        // after a rewind to the launch. ONE committed two-recording tree: a Destroyed root
        // ended before the save (it plays nothing and claims nothing) and a PARENTLESS
        // background recording of a vessel absent from the save (its own derived pid and
        // launch guid) that starts 30 s after the save UT, fires an engine ignite / shutdown
        // (the trigger) and coasts 120 s on the focused Kerbal X's orbit about 700 m ahead to
        // an Orbiting end. So the walker claims it via BACKGROUND_EVENT with GhostStartUT =
        // save + 30 and SpawnUT = save + 150, and the flight load is before the vessel exists.
        // ---------------------------------------------------------------------------------

        internal const string ChainBornLaterCarrierName = "CSB Carrier";
        internal const string ChainBornLaterLanderName = "CSB Lander";
        internal const string ChainBornLaterRootRecordingId = "csb-carrier-rec";
        internal const string ChainBornLaterTipRecordingId = "csb-lander-rec";

        /// <summary>Seconds after the save UT at which the claimed vessel comes into being.</summary>
        internal const double ChainBornLaterBirthOffsetSeconds = 30.0;

        /// <summary>Seconds of orbit tail after the birth; the chain's spawn UT is its end.</summary>
        internal const double ChainBornLaterWindowSeconds = 120.0;

        /// <summary>Mean-anomaly lead (radians) over the Kerbal X: about 700 m along track.</summary>
        internal const double ChainBornLaterMnaLead = 1.0e-3;

        internal static uint ChainBornLaterLanderPid =>
            ScenarioWriter.DeriveVesselPersistentId(ChainBornLaterTipRecordingId);
        internal static string ChainBornLaterLanderGuid =>
            ScenarioWriter.DeriveVesselLaunchGuid(ChainBornLaterTipRecordingId);

        internal static RecordingBuilder[] ChainBornLaterTree(double saveUT)
        {
            var carrier = new RecordingBuilder(ChainBornLaterCarrierName)
                .WithRecordingId(ChainBornLaterRootRecordingId);
            carrier.AddPoint(saveUT - 40.0, ChainTipDockKerbalXLat, ChainTipDockKerbalXLon, ChainTipDockKerbalXAlt);
            carrier.AddPoint(saveUT - 20.0, ChainTipDockKerbalXLat, ChainTipDockKerbalXLon, ChainTipDockKerbalXAlt);
            carrier.WithTerminalState((int)TerminalState.Destroyed);
            carrier.WithVesselSnapshot(VesselSnapshotBuilder.ProbeShip(ChainBornLaterCarrierName, pid: 71000501));

            double birthUT = saveUT + ChainBornLaterBirthOffsetSeconds;
            double mna = ChainTipDockKerbalXMna + ChainBornLaterMnaLead;
            var lander = new RecordingBuilder(ChainBornLaterLanderName)
                .WithRecordingId(ChainBornLaterTipRecordingId)
                .WithVesselPersistentId(ChainBornLaterLanderPid)
                .WithRecordedVesselGuid(ChainBornLaterLanderGuid);
            lander.AddPoint(birthUT, ChainTipDockKerbalXLat, ChainTipDockKerbalXLon, ChainTipDockKerbalXAlt);
            lander.AddPartEvent(birthUT + 2.0, ChainTipDockEnginePartPid, (int)PartEventType.EngineIgnited,
                "liquidEngineMini.v2", value: 1f);
            lander.AddPartEvent(birthUT + 4.0, ChainTipDockEnginePartPid, (int)PartEventType.EngineShutdown,
                "liquidEngineMini.v2");
            lander.AddOrbitSegment(birthUT, birthUT + ChainBornLaterWindowSeconds,
                inc: ChainTipDockKerbalXInc, ecc: ChainTipDockKerbalXEcc,
                sma: ChainTipDockKerbalXSma, lan: ChainTipDockKerbalXLan,
                argPe: ChainTipDockKerbalXLpe, mna: mna,
                epoch: SinglePointHoldSaveUT);
            lander.WithTerminalState((int)TerminalState.Orbiting);
            lander.WithTerminalOrbit("Kerbin", ChainTipDockKerbalXSma, ChainTipDockKerbalXEcc,
                ChainTipDockKerbalXInc, ChainTipDockKerbalXLan, ChainTipDockKerbalXLpe,
                mna, SinglePointHoldSaveUT);
            ConfigNode snapshot = VesselSnapshotBuilder.ProbeShip(ChainBornLaterLanderName, pid: ChainBornLaterLanderPid)
                .WithLaunchGuid(ChainBornLaterLanderGuid)
                .AddPart("liquidEngineMini.v2", position: "0,-0.6,0")
                .AsOrbiting(ChainTipDockKerbalXSma, ChainTipDockKerbalXEcc,
                    ChainTipDockKerbalXInc, lan: ChainTipDockKerbalXLan,
                    argPe: ChainTipDockKerbalXLpe, mna: mna,
                    epoch: SinglePointHoldSaveUT)
                .Build();
            lander.WithGhostVisualSnapshot(snapshot);
            lander.WithVesselSnapshot(snapshot.CreateCopy());
            return new[] { carrier, lander };
        }

        /// <summary>
        /// Injects ONLY <see cref="ChainBornLaterTree"/> (the <c>chain-born-later</c> preset
        /// behind <c>CSB-1-chain-stand-in-waits-for-birth</c>): one committed two-recording
        /// tree, no RewindPoint sidecar. Authored against <c>eva2-lko-crewed</c>'s focused
        /// Kerbal X, so a target save at any other UT is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("chain-born-later-fixture")]
        public void InjectChainBornLater()
        {
            InjectSingleSubjectPreset("chain-born-later-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - SinglePointHoldSaveUT) < 1e-3,
                        "chain-born-later is authored against eva2-lko-crewed (UT="
                        + SinglePointHoldSaveUT.ToString("R", CultureInfo.InvariantCulture)
                        + "); target save UT is "
                        + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    writer.AddRecordingsAsTree(ChainBornLaterTree(baseUT));
                },
                content =>
                {
                    Assert.Contains("persistentId = "
                        + ChainTipDockKerbalXPid.ToString(CultureInfo.InvariantCulture), content);
                    Assert.Contains("vesselName = " + ChainBornLaterCarrierName, content);
                    Assert.Contains(ChainBornLaterTipRecordingId, content);
                });
        }

        // ---------------------------------------------------------------------------------
        // leaves-departure preset (RSC-2-leaves-warp): ONE committed single-recording tree on
        // eva2-lko-crewed (CI-9's host) whose ghost is a Real Spawn Control `Leaves` row IN
        // ORBIT. The recording rides the focused Kerbal X's own orbit about 90 m ahead
        // (CI-9's lead) for five minutes, then burns 118 m/s retrograde and lands ten minutes
        // after that, so its row reads Leaves and its Warp jumps to just before the burn
        // (design-realspawn-time-jump-move.md). Its vessel is absent from the
        // save (its own derived pid and launch guid), so nothing claims it and nothing
        // spawns before its end. One point only, so the load-time tail trim leaves it whole.
        // ---------------------------------------------------------------------------------

        internal const string LeavesDepartureName = "LDP Target";
        internal const string LeavesDepartureRecordingId = "ldp-target-rec";
        /// <summary>Seconds after the save UT at which the recording burns off the orbit.</summary>
        internal const double LeavesDepartureBurnOffsetSeconds = 300.0;
        /// <summary>Seconds after the save UT at which the recording ends (its spawn UT).</summary>
        internal const double LeavesDepartureEndOffsetSeconds = 900.0;
        /// <summary>Retrograde; the coast after it meets the surface at the recording's end.</summary>
        internal const double LeavesDepartureBurnDeltaV = 117.6;
        /// <summary>Where it comes down: the coast's place at the end, over the turned Kerbin.</summary>
        internal const double LeavesDepartureLandingLat = 0.05;
        internal const double LeavesDepartureLandingLon = 126.546;
        internal const double LeavesDepartureBurnSeconds = 2.0;

        internal static uint LeavesDeparturePid =>
            ScenarioWriter.DeriveVesselPersistentId(LeavesDepartureRecordingId);
        internal static string LeavesDepartureGuid =>
            ScenarioWriter.DeriveVesselLaunchGuid(LeavesDepartureRecordingId);

        /// <summary>The coast before the burn: the Kerbal X's orbit, led by CI-9's lead.</summary>
        internal static OrbitSegment LeavesDepartureCoast(double baseUT)
        {
            return new OrbitSegment
            {
                startUT = baseUT,
                endUT = baseUT + LeavesDepartureBurnOffsetSeconds,
                inclination = ChainTipDockKerbalXInc,
                eccentricity = ChainTipDockKerbalXEcc,
                semiMajorAxis = ChainTipDockKerbalXSma,
                longitudeOfAscendingNode = ChainTipDockKerbalXLan,
                argumentOfPeriapsis = ChainTipDockKerbalXLpe,
                meanAnomalyAtEpoch = ChainTipDockKerbalXMna + ChainTipDockMnaLead,
                epoch = SinglePointHoldSaveUT,
                bodyName = "Kerbin",
            };
        }

        /// <summary>The next departure of a ship over these orbit segments, as the live scan reads it.</summary>
        private static bool TryFindDepartureOf(
            IReadOnlyList<OrbitSegment> segments, Recording rec, double nowUT, out ShipDeparture departure)
        {
            var coasts = new List<ShipStretch>();
            for (int i = 0; i < segments.Count; i++)
                coasts.Add(new ShipStretch
                {
                    StartUT = segments[i].startUT, EndUT = segments[i].endUT, Orbit = segments[i], Recording = rec,
                });
            OrbitSegment now = TrajectoryMath.FindOrbitSegment(new List<OrbitSegment>(segments), nowUT).Value;
            return ShipDepartureFinder.TryFind(
                coasts, null, now, nowUT, double.NaN, KerbinGravParameter, out departure);
        }

        private static OrbitSegment LeavesDepartureDescent(double baseUT)
            => AfterBurn(LeavesDepartureCoast(baseUT), -LeavesDepartureBurnDeltaV,
                baseUT + LeavesDepartureEndOffsetSeconds);

        /// <summary>
        /// The orbit after an impulsive burn of <paramref name="prograde"/> m/s (negative: retrograde)
        /// at the end of the coast. Both conversions run through the extrapolator's element
        /// I/O with the same (headless) element-frame angle, so the result is in the coast's
        /// own element frame.
        /// </summary>
        internal static OrbitSegment AfterBurn(OrbitSegment coast, double prograde, double endUT,
            double mu = KerbinGravParameter)
        {
            double burnUT = coast.endUT;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegment(
                coast, mu, out BallisticExtrapolator.TwoBodyOrbit before));
            before.GetStateAtUT(burnUT, out Vector3d r, out Vector3d v);
            Vector3d v1 = v + v.normalized * prograde;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(
                r, v1, mu, burnUT, out BallisticExtrapolator.TwoBodyOrbit after));
            double zup = BallisticExtrapolator.GetStockElementFrameZupAngleRadians();
            double lanRad = after.LongitudeOfAscendingNode + zup;
            lanRad %= 2.0 * Math.PI;
            if (lanRad < 0.0) lanRad += 2.0 * Math.PI;
            return new OrbitSegment
            {
                startUT = burnUT,
                endUT = endUT,
                inclination = after.Inclination * 180.0 / Math.PI,
                eccentricity = after.Eccentricity,
                semiMajorAxis = after.SemiMajorAxis,
                longitudeOfAscendingNode = lanRad * 180.0 / Math.PI,
                argumentOfPeriapsis = after.ArgumentOfPeriapsis * 180.0 / Math.PI,
                meanAnomalyAtEpoch = after.MeanAnomalyAtEpoch,
                epoch = after.Epoch,
                bodyName = coast.bodyName,
            };
        }

        internal static RecordingBuilder LeavesDepartureRecording(double baseUT)
        {
            OrbitSegment coast = LeavesDepartureCoast(baseUT);
            OrbitSegment descent = LeavesDepartureDescent(baseUT);
            var b = new RecordingBuilder(LeavesDepartureName)
                .WithRecordingId(LeavesDepartureRecordingId)
                .WithVesselPersistentId(LeavesDeparturePid)
                .WithRecordedVesselGuid(LeavesDepartureGuid);
            b.AddPoint(baseUT, ChainTipDockKerbalXLat, ChainTipDockKerbalXLon, ChainTipDockKerbalXAlt);
            b.AddOrbitSegment(coast.startUT, coast.endUT,
                inc: coast.inclination, ecc: coast.eccentricity, sma: coast.semiMajorAxis,
                lan: coast.longitudeOfAscendingNode, argPe: coast.argumentOfPeriapsis,
                mna: coast.meanAnomalyAtEpoch, epoch: coast.epoch);
            // The departure burn: the FX a player sees right after the Leaves Warp.
            b.AddPartEvent(coast.endUT, ChainTipDockEnginePartPid, (int)PartEventType.EngineIgnited,
                "liquidEngineMini.v2", value: 1f);
            b.AddPartEvent(coast.endUT + LeavesDepartureBurnSeconds, ChainTipDockEnginePartPid,
                (int)PartEventType.EngineShutdown, "liquidEngineMini.v2");
            b.AddOrbitSegment(descent.startUT, descent.endUT,
                inc: descent.inclination, ecc: descent.eccentricity, sma: descent.semiMajorAxis,
                lan: descent.longitudeOfAscendingNode, argPe: descent.argumentOfPeriapsis,
                mna: descent.meanAnomalyAtEpoch, epoch: descent.epoch);
            b.WithTerminalState((int)TerminalState.Landed);
            b.WithTerminalPosition("Kerbin", LeavesDepartureLandingLat, LeavesDepartureLandingLon, 100.0);
            b.WithGhostVisualSnapshot(LeavesDepartureSnapshot());
            b.WithVesselSnapshot(LeavesDepartureSnapshot());
            return b;
        }

        private static VesselSnapshotBuilder LeavesDepartureSnapshot()
        {
            return VesselSnapshotBuilder.FlatProbeLander(LeavesDepartureName, LeavesDeparturePid)
                .WithType("Probe")
                .WithLaunchGuid(LeavesDepartureGuid)
                .AsLanded(LeavesDepartureLandingLat, LeavesDepartureLandingLon, 100.0);
        }

        // catches: a descent that does not start where the coast ends (the ghost would jump at
        // the burn), a burn that is not the authored retrograde one, or a descent that is not
        // at the surface when the recording ends landed.
        [Fact]
        public void LeavesDeparture_TheBurnTakesItDownToTheSurface()
        {
            double baseUT = SinglePointHoldSaveUT;
            OrbitSegment coast = LeavesDepartureCoast(baseUT);
            OrbitSegment descent = LeavesDepartureDescent(baseUT);
            double burnUT = coast.endUT;
            Assert.True(BallisticExtrapolator.TryPropagate(coast, KerbinGravParameter, burnUT,
                out Vector3d r0, out Vector3d v0));
            Assert.True(BallisticExtrapolator.TryPropagate(descent, KerbinGravParameter, burnUT,
                out Vector3d r1, out Vector3d v1));
            Assert.True((r1 - r0).magnitude < 0.5, "position jump at the burn " + (r1 - r0).magnitude);
            Vector3d dv = v1 - v0;
            Assert.Equal(LeavesDepartureBurnDeltaV, dv.magnitude, 2);
            Assert.True(Vector3d.Dot(dv.normalized, v0.normalized) < -0.9999);
            Assert.True(BallisticExtrapolator.TryPropagate(descent, KerbinGravParameter, descent.endUT,
                out Vector3d rEnd, out _));
            Assert.InRange(rEnd.magnitude - 600000.0, -1000.0, 1000.0);
            Assert.Equal(coast.inclination, descent.inclination, 4);
        }

        // catches: a preset whose row is not a Leaves row at the press (no departure, a
        // departure at the wrong UT, or a ghost outside the warp radius).
        [Fact]
        public void LeavesDeparture_IsALeavesRowInsideTheWarpRadius()
        {
            RecordingTree tree = MaterializeBackgroundClaimTree(
                new[] { LeavesDepartureRecording(SinglePointHoldSaveUT) });
            Recording rec = tree.Recordings[LeavesDepartureRecordingId];
            Assert.Equal(LeavesDepartureRecordingId, tree.RootRecordingId);
            Assert.Equal(2, rec.OrbitSegments.Count);
            Assert.Equal(SinglePointHoldSaveUT + LeavesDepartureEndOffsetSeconds, rec.EndUT, 6);

            double pressUT = SinglePointHoldSaveUT + 7.0;
            Assert.True(TryFindDepartureOf(rec.OrbitSegments, rec, pressUT, out ShipDeparture dep));
            Assert.Equal(DepartureKind.Landing, dep.Kind);
            Assert.Equal("Kerbin", dep.Destination);
            Assert.Equal(SinglePointHoldSaveUT + LeavesDepartureBurnOffsetSeconds, dep.DepartureUT, 6);
            // The Warp lands RewindToLaunchLeadTimeSeconds before the burn, on the coast.
            double t1 = TimeJumpManager.ResolveDepartureTarget(dep.DepartureUT, dep.CoastStartUT, pressUT);
            Assert.Equal(dep.DepartureUT - RecordingStore.RewindToLaunchLeadTimeSeconds, t1, 6);
            Assert.True(TrajectoryMath.FindOrbitSegment(rec.OrbitSegments, t1).HasValue);

            // Same along-track lead as CI-9's target: inside the Warp limit, clear of the
            // 16 m Kerbal X Probe.
            OrbitSegment coast = LeavesDepartureCoast(SinglePointHoldSaveUT);
            OrbitSegment kerbalX = coast;
            kerbalX.meanAnomalyAtEpoch = ChainTipDockKerbalXMna;
            Assert.True(BallisticExtrapolator.TryPropagate(coast, KerbinGravParameter, pressUT,
                out Vector3d rGhost, out _));
            Assert.True(BallisticExtrapolator.TryPropagate(kerbalX, KerbinGravParameter, pressUT,
                out Vector3d rKerbalX, out _));
            Assert.InRange((rGhost - rKerbalX).magnitude, 50.0, ParsekFlight.SpawnWarpRadius - 8.0);
        }

        /// <summary>
        /// Injects ONLY <see cref="LeavesDepartureRecording"/> (the <c>leaves-departure</c>
        /// preset behind <c>RSC-2-leaves-warp</c>): one committed single-recording tree, no
        /// RewindPoint sidecar. Authored against <c>eva2-lko-crewed</c>'s focused Kerbal X, so
        /// a target save at any other UT is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("leaves-departure-fixture")]
        public void InjectLeavesDeparture()
        {
            InjectSingleSubjectPreset("leaves-departure-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - SinglePointHoldSaveUT) < 1e-3,
                        "leaves-departure is authored against eva2-lko-crewed (UT="
                        + SinglePointHoldSaveUT.ToString("R", CultureInfo.InvariantCulture)
                        + "); target save UT is "
                        + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    writer.AddRecordingAsTree(LeavesDepartureRecording(baseUT));
                },
                content =>
                {
                    Assert.Contains("persistentId = "
                        + ChainTipDockKerbalXPid.ToString(CultureInfo.InvariantCulture), content);
                    Assert.Contains(LeavesDepartureRecordingId, content);
                });
        }

        // ---------------------------------------------------------------------------------
        // spawn-room preset (RSC-3-ready-spawn-room): ONE committed single-recording tree on
        // eva2-lko-crewed (CI-9's host) whose ghost is a Real Spawn Control `Ready` row IN
        // ORBIT parked about 6 m ahead of the focused Kerbal X (design-realspawn-time-jump-
        // move.md scenario d). The recording rides the Kerbal X's own orbit and ends Orbiting
        // 60 s after load (UT 481.19, CI-9's end), so its spawn spot at the end is inside the
        // Kerbal X: the Ready Warp must slide the group back along the orbit until the spawn
        // has room, and the vessel then spawns on its recorded spot with no walkback. Its
        // vessel is absent from the save (its own derived pid and launch guid). One point
        // only, so the load-time tail trim leaves it whole.
        // ---------------------------------------------------------------------------------

        internal const string SpawnRoomName = "SRM Target";
        internal const string SpawnRoomRecordingId = "srm-target-rec";
        /// <summary>Seconds after the save UT at which the recording ends (its spawn UT).</summary>
        internal const double SpawnRoomEndOffsetSeconds = 60.0;
        /// <summary>The ghost's mean-anomaly lead over the Kerbal X: about 6 m along the orbit.</summary>
        internal const double SpawnRoomMnaLead = 8.6e-6;
        internal const double SpawnRoomTakenMnaLead = 1.72e-6;

        internal static uint SpawnRoomPid =>
            ScenarioWriter.DeriveVesselPersistentId(SpawnRoomRecordingId);
        internal static string SpawnRoomGuid =>
            ScenarioWriter.DeriveVesselLaunchGuid(SpawnRoomRecordingId);

        /// <summary>The whole recording: the Kerbal X's orbit, led by about 6 m.</summary>
        internal static OrbitSegment SpawnRoomCoast(double baseUT, double mnaLead = SpawnRoomMnaLead)
        {
            return new OrbitSegment
            {
                startUT = baseUT,
                endUT = baseUT + SpawnRoomEndOffsetSeconds,
                inclination = ChainTipDockKerbalXInc,
                eccentricity = ChainTipDockKerbalXEcc,
                semiMajorAxis = ChainTipDockKerbalXSma,
                longitudeOfAscendingNode = ChainTipDockKerbalXLan,
                argumentOfPeriapsis = ChainTipDockKerbalXLpe,
                meanAnomalyAtEpoch = ChainTipDockKerbalXMna + mnaLead,
                epoch = SinglePointHoldSaveUT,
                bodyName = "Kerbin",
            };
        }

        internal static RecordingBuilder SpawnRoomRecording(double baseUT, double mnaLead = SpawnRoomMnaLead)
        {
            OrbitSegment coast = SpawnRoomCoast(baseUT, mnaLead);
            var b = new RecordingBuilder(SpawnRoomName)
                .WithRecordingId(SpawnRoomRecordingId)
                .WithVesselPersistentId(SpawnRoomPid)
                .WithRecordedVesselGuid(SpawnRoomGuid);
            b.AddPoint(baseUT, ChainTipDockKerbalXLat, ChainTipDockKerbalXLon, ChainTipDockKerbalXAlt);
            b.AddOrbitSegment(coast.startUT, coast.endUT,
                inc: coast.inclination, ecc: coast.eccentricity, sma: coast.semiMajorAxis,
                lan: coast.longitudeOfAscendingNode, argPe: coast.argumentOfPeriapsis,
                mna: coast.meanAnomalyAtEpoch, epoch: coast.epoch);
            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit("Kerbin", coast.semiMajorAxis, coast.eccentricity,
                coast.inclination, coast.longitudeOfAscendingNode, coast.argumentOfPeriapsis,
                coast.meanAnomalyAtEpoch, coast.epoch);
            b.WithGhostVisualSnapshot(SpawnRoomSnapshot(coast));
            b.WithVesselSnapshot(SpawnRoomSnapshot(coast));
            return b;
        }

        private static VesselSnapshotBuilder SpawnRoomSnapshot(OrbitSegment terminal)
        {
            return VesselSnapshotBuilder.FlatProbeLander(SpawnRoomName, SpawnRoomPid)
                .WithType("Probe")
                .WithLaunchGuid(SpawnRoomGuid)
                .AsOrbiting(terminal.semiMajorAxis, terminal.eccentricity, terminal.inclination,
                    lan: terminal.longitudeOfAscendingNode, argPe: terminal.argumentOfPeriapsis,
                    mna: terminal.meanAnomalyAtEpoch, epoch: terminal.epoch);
        }

        // catches: a preset whose row is not a Ready row at the press (a departure, an end
        // already past), or whose ghost is not parked inside the Kerbal X's spawn room.
        [Fact]
        public void SpawnRoom_IsAReadyRowParkedBesideTheKerbalX()
        {
            RecordingTree tree = MaterializeBackgroundClaimTree(
                new[] { SpawnRoomRecording(SinglePointHoldSaveUT) });
            Recording rec = tree.Recordings[SpawnRoomRecordingId];
            Assert.Equal(SpawnRoomRecordingId, tree.RootRecordingId);
            Assert.Single(rec.OrbitSegments);
            Assert.Equal(SinglePointHoldSaveUT + SpawnRoomEndOffsetSeconds, rec.EndUT, 6);
            Assert.Equal(TerminalState.Orbiting, rec.TerminalStateValue);

            double pressUT = SinglePointHoldSaveUT + 7.0;
            Assert.False(TryFindDepartureOf(rec.OrbitSegments, rec, pressUT, out _));

            // About 6 m ahead along the orbit, at the press and at the end alike (same orbit).
            OrbitSegment coast = SpawnRoomCoast(SinglePointHoldSaveUT);
            OrbitSegment kerbalX = coast;
            kerbalX.meanAnomalyAtEpoch = ChainTipDockKerbalXMna;
            foreach (double ut in new[] { pressUT, rec.EndUT })
            {
                Assert.True(BallisticExtrapolator.TryPropagate(coast, KerbinGravParameter, ut,
                    out Vector3d rGhost, out Vector3d vGhost));
                Assert.True(BallisticExtrapolator.TryPropagate(kerbalX, KerbinGravParameter, ut,
                    out Vector3d rKerbalX, out _));
                Vector3d d = rGhost - rKerbalX;
                Assert.InRange(d.magnitude, 4.0, 8.0);
                // Ahead: along the ghost's velocity.
                Assert.True(Vector3d.Dot(d.normalized, vGhost.normalized) > 0.99);
            }

            // The spawn spot is taken by any member box at the Kerbal X's offset, so the Warp
            // must slide (the slide clears it a few tens of metres back).
            double spawnHalf = TimeJumpPlacement.EnclosingHalfExtent(
                SpawnCollisionDetector.ComputeVesselBounds(SpawnRoomSnapshot(coast).Build()));
            Assert.True(spawnHalf > 0.0);
            var members = new List<SpawnRoomMember>
            {
                new SpawnRoomMember { Offset = new Vector3d(0.0, -6.0, 0.0), HalfExtent = 3.0, Name = "Kerbal X" },
            };
            Assert.True(TimeJumpPlacement.OverlapsSpawnAtShift(
                spawnHalf, members, 0.0, (float)VesselGhoster.SpawnCollisionPadding, out _));
            SlideResult slide = SpawnRoomByPartsTests.CubeSlide(
                spawnHalf, members, -6.0, (float)VesselGhoster.SpawnCollisionPadding);
            Assert.True(slide.Cleared);
            Assert.InRange(slide.ShiftMeters, -99.0, -10.0);
        }

        // catches: a preset that leaves air between the two hulls, so that the lane asks for a slide
        // that nothing needs. The Kerbal X's tank is 2.5 m wide and reaches past its middle both ways.
        [Fact]
        public void SpawnRoomTaken_StandsInsideTheKerbalXsHull()
        {
            OrbitSegment coast = SpawnRoomCoast(SinglePointHoldSaveUT, SpawnRoomTakenMnaLead);
            OrbitSegment kerbalX = coast;
            kerbalX.meanAnomalyAtEpoch = ChainTipDockKerbalXMna;
            Assert.InRange((KerbinFixed(kerbalX, coast.endUT) - KerbinFixed(coast, coast.endUT)).magnitude, 1.1, 1.25);
        }

        /// <summary>
        /// Injects ONLY <see cref="SpawnRoomRecording"/> (the <c>spawn-room</c> preset behind
        /// <c>H81-jump-alarm-orbit</c> and <c>RSC-22-alarm-during-a-docking</c>): one committed single-recording tree, no RewindPoint
        /// sidecar. Authored against <c>eva2-lko-crewed</c>'s focused Kerbal X, so a target
        /// save at any other UT is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("spawn-room-fixture")]
        public void InjectSpawnRoom() => InjectSpawnRoomAt("spawn-room-fixture", SpawnRoomMnaLead);

        /// <summary>The same recording 1.2 m ahead of the Kerbal X's middle, so its parts are inside the Kerbal X's
        /// hull whichever way that lies (<c>spawn-room-taken</c>, RSC-3-ready-spawn-room).</summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("spawn-room-taken-fixture")]
        public void InjectTakenSpawnRoom() => InjectSpawnRoomAt("spawn-room-taken-fixture", SpawnRoomTakenMnaLead);

        private void InjectSpawnRoomAt(string target, double mnaLead)
        {
            InjectSingleSubjectPreset(target,
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - SinglePointHoldSaveUT) < 1e-3,
                        "spawn-room is authored against eva2-lko-crewed (UT="
                        + SinglePointHoldSaveUT.ToString("R", CultureInfo.InvariantCulture)
                        + "); target save UT is "
                        + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    writer.AddRecordingAsTree(SpawnRoomRecording(baseUT, mnaLead));
                },
                content =>
                {
                    Assert.Contains("persistentId = "
                        + ChainTipDockKerbalXPid.ToString(CultureInfo.InvariantCulture), content);
                    Assert.Contains(SpawnRoomRecordingId, content);
                });
        }

        // ---------------------------------------------------------------------------------
        // station-panels-folded and station-panels-open presets (RSC-23, RSC-24): spawn-room's
        // recording with a station about 14 m ahead of the focused Kerbal X in the probe's place.
        // Four hull parts stand 9 m aside of the line to the Kerbal X, two of them level with it,
        // and one of its Gigantor panels points at it. Folded, no part is near
        // the Kerbal X and the Warp leaves it where it is; open, the panel reaches past it and the
        // Warp moves the group clear. The two differ in the panels' saved state alone.
        // ---------------------------------------------------------------------------------

        internal const string PanelStationName = "Panel Station";
        internal const string PanelStationRecordingId = "panel-station-rec";
        internal const double PanelStationMnaLead = 20e-6;

        internal static RecordingBuilder PanelStationRecording(double baseUT, bool open)
        {
            OrbitSegment coast = SpawnRoomCoast(baseUT, PanelStationMnaLead);
            uint pid = ScenarioWriter.DeriveVesselPersistentId(PanelStationRecordingId);
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(PanelStationRecordingId);
            var b = new RecordingBuilder(PanelStationName)
                .WithRecordingId(PanelStationRecordingId)
                .WithVesselPersistentId(pid)
                .WithRecordedVesselGuid(guid);
            b.AddPoint(baseUT, ChainTipDockKerbalXLat, ChainTipDockKerbalXLon, ChainTipDockKerbalXAlt);
            b.AddOrbitSegment(coast.startUT, coast.endUT,
                inc: coast.inclination, ecc: coast.eccentricity, sma: coast.semiMajorAxis,
                lan: coast.longitudeOfAscendingNode, argPe: coast.argumentOfPeriapsis,
                mna: coast.meanAnomalyAtEpoch, epoch: coast.epoch);
            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit("Kerbin", coast.semiMajorAxis, coast.eccentricity,
                coast.inclination, coast.longitudeOfAscendingNode, coast.argumentOfPeriapsis,
                coast.meanAnomalyAtEpoch, coast.epoch);
            b.WithGhostVisualSnapshot(PanelStationSnapshot(coast, pid, guid, open));
            b.WithVesselSnapshot(PanelStationSnapshot(coast, pid, guid, open));
            return b;
        }

        private static VesselSnapshotBuilder PanelStationSnapshot(
            OrbitSegment coast, uint pid, string guid, bool open)
        {
            var b = new VesselSnapshotBuilder().WithName(PanelStationName).WithPersistentId(pid)
                .WithType("Station").WithLaunchGuid(guid);
            b.AddPart("probeStackLarge");
            b.AddModuleToPart(0, "ModuleCommand");
            foreach (string at in new[] { "9,12,0", "-9,12,0", "9,-12,0", "-9,-12,0" })
                b.AddPart("probeStackLarge", position: at);
            // Two stacks of panels, 6 m towards the Kerbal X and 6 m away from it so that the middle of
            // the mass stays at the root, each turned all ways: whichever of its own axes a Gigantor
            // opens along, one of the near stack opens straight at the Kerbal X.
            const string half = "0.70710678", minus = "-0.70710678";
            int part = 5;
            foreach (string at in new[] { "0,6,0", "0,-6,0" })
                foreach (string turn in new[]
                         {
                             "0,0,0,1", "1,0,0,0", half + ",0,0," + half, minus + ",0,0," + half,
                             "0,0," + half + "," + half, "0,0," + minus + "," + half,
                         })
                {
                    b.AddPart("largeSolarPanel", position: at, rotation: turn);
                    b.AddModuleToPart(part++, "ModuleDeployableSolarPanel",
                        ("deployState", open ? "EXTENDED" : "RETRACTED"));
                }
            Vector3 toKerbalX = PanelStationToKerbalX(coast);
            return b.WithSurfaceRelativeRotation(TrajectoryMath.PureLookRotation(
                    Vector3.Cross(toKerbalX, new Vector3(0f, 1f, 0f)).normalized, toKerbalX))
                .AsOrbiting(coast.semiMajorAxis, coast.eccentricity, coast.inclination,
                    lan: coast.longitudeOfAscendingNode, argPe: coast.argumentOfPeriapsis,
                    mna: coast.meanAnomalyAtEpoch, epoch: coast.epoch);
        }

        /// <summary>Unit direction from the station to the Kerbal X at the recording's end, in Kerbin's own axes,
        /// those of a saved vessel's <c>rot</c>.</summary>
        private static Vector3 PanelStationToKerbalX(OrbitSegment coast)
        {
            OrbitSegment kerbalX = coast;
            kerbalX.meanAnomalyAtEpoch = ChainTipDockKerbalXMna;
            Vector3d d = KerbinFixed(kerbalX, coast.endUT) - KerbinFixed(coast, coast.endUT);
            return (Vector3)d.normalized;
        }

        private static Vector3d KerbinFixed(OrbitSegment orbit, double ut)
        {
            TrajectoryMath.BoundaryFrame.BodyRotation? Kerbin(string _) => new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = "Kerbin", Radius = 600000.0, GravParameter = KerbinGravParameter,
                RotationPeriod = 21549.425183089825, InitialRotationDeg = 90.0, Rotates = true,
            };
            Assert.True(TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(
                new List<OrbitSegment> { orbit }, ut, Kerbin, out _, out double lat, out double lon, out double alt));
            double phi = lat * Math.PI / 180.0, lambda = lon * Math.PI / 180.0;
            return new Vector3d(Math.Cos(phi) * Math.Cos(lambda), Math.Sin(phi), Math.Cos(phi) * Math.Sin(lambda))
                * (600000.0 + alt);
        }

        // catches: a station whose arms or panel do not lie where the two lanes say, so that the
        // folded one moves the player or the open one does not.
        [Theory]
        [InlineData(1f, 0f, 0f)]
        [InlineData(-1f, 0f, 0f)]
        [InlineData(0f, 1f, 0f)]
        [InlineData(0f, -1f, 0f)]
        [InlineData(0f, 0f, 1f)]
        [InlineData(0f, 0f, -1f)]
        public void PanelStation_OnlyItsOpenPanelReachesTheKerbalX(float opensX, float opensY, float opensZ)
        {
            var opens = new Vector3(opensX, opensY, opensZ);
            OrbitSegment coast = SpawnRoomCoast(SinglePointHoldSaveUT, PanelStationMnaLead);
            OrbitSegment kerbalX = coast;
            kerbalX.meanAnomalyAtEpoch = ChainTipDockKerbalXMna;
            // The frame the attitude is authored in is the save's: the Kerbal X is where its VESSEL node says.
            kerbalX.startUT -= 1.0;
            Vector3d saved = KerbinFixed(kerbalX, SinglePointHoldSaveUT);
            double lon = Math.Atan2(saved.z, saved.x) * 180.0 / Math.PI;
            Assert.Equal(ChainTipDockKerbalXLon, lon, 2);
            Assert.InRange((KerbinFixed(kerbalX, coast.endUT) - KerbinFixed(coast, coast.endUT)).magnitude, 13.0, 15.0);

            // A panel 2.5 m wide that opens 9 m along one of its own axes.
            Vector3 along = new Vector3(Math.Abs(opensX), Math.Abs(opensY), Math.Abs(opensZ));
            var wide = new Vector3(2.5f, 2.5f, 2.5f);
            List<PartCube> Cubes(string name) => name == "largeSolarPanel"
                ? new List<PartCube>
                {
                    new PartCube { Name = "RETRACTED", Center = opens * 0.5f, Size = wide - along * 1.5f },
                    new PartCube { Name = "EXTENDED_A", Center = opens * 4.5f, Size = wide + along * 6.5f },
                    new PartCube { Name = "EXTENDED_B", Center = opens * 4.5f, Size = wide + along * 6.5f },
                }
                : new List<PartCube> { new PartCube { Name = "Default", Size = new Vector3(2.5f, 1f, 2.5f) } };
            foreach (bool open in new[] { false, true })
            {
                ConfigNode snapshot = PanelStationSnapshot(coast, 1u, Guid.NewGuid().ToString("N"), open).Build();
                Assert.True(GhostVisualBuilder.TryParseQuaternion(snapshot.GetValue("rot"), out Quaternion attitude));
                var members = new List<SpawnRoomMember>
                {
                    new SpawnRoomMember
                    {
                        Name = "Kerbal X",
                        Boxes = new List<ShapeBox>
                        {
                            new ShapeBox
                            {
                                Center = PanelStationToKerbalX(coast) * 14f,
                                HalfExtents = new Vector3(3f, 3f, 3f), Rotation = Quaternion.identity,
                            },
                        },
                    },
                };
                var check = new SpawnRoomCheck(members, 20.0, 5f, SpawnRoomCheck.Place(
                    SpawnCollisionDetector.ReadOrbitShape(snapshot, Cubes), attitude, Vector3.zero),
                    PanelStationToKerbalX(coast) * -1f);
                double slide = check.Slide(-14.0).ShiftMeters;
                if (open)
                    Assert.InRange(slide, -14.0, -5.0);
                else
                    Assert.Equal(0.0, slide);
            }
        }

        /// <summary>Injects ONLY <see cref="PanelStationRecording"/> with its panels folded
        /// (RSC-23-warp-between-the-arms-of-a-station); a target save at any other UT is refused.</summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("station-panels-folded-fixture")]
        public void InjectStationPanelsFolded() => InjectPanelStation("station-panels-folded", open: false);

        /// <summary>The same station with its panels open (RSC-24-warp-beside-an-open-panel).</summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("station-panels-open-fixture")]
        public void InjectStationPanelsOpen() => InjectPanelStation("station-panels-open", open: true);

        private void InjectPanelStation(string preset, bool open)
        {
            InjectSingleSubjectPreset(preset + "-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - SinglePointHoldSaveUT) < 1e-3,
                        preset + " is authored against eva2-lko-crewed (UT="
                        + SinglePointHoldSaveUT.ToString("R", CultureInfo.InvariantCulture)
                        + "); target save UT is "
                        + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    writer.AddRecordingAsTree(PanelStationRecording(baseUT, open));
                },
                content =>
                {
                    Assert.Contains("persistentId = "
                        + ChainTipDockKerbalXPid.ToString(CultureInfo.InvariantCulture), content);
                    Assert.Contains(PanelStationRecordingId, content);
                });
        }

        // ---------------------------------------------------------------------------------
        // spawn-late-tail preset (SPW-12-late-spawns-on-the-flown-orbit): three committed
        // single-recording trees on eva2-lko-crewed whose ships burn AFTER their last stored
        // orbit and end ten seconds of coast later, so only their last recorded frames say which
        // orbit they are on (todo TAIL-SEED-ROTATION-DRIFT-AT-SPAWN). Each spawns some time after
        // its end. The lane passes all three ends at the Space Center, which leaves an orbiting
        // ship's spawn to the flight scene, and enters flight at about UT 900: the Late Burn Probe
        // is then some 360 s late and the Short Wait Probe about 15 s. The Held Low Probe waits
        // longer still, because its 71 x 90 km orbit is under the safe altitude until about
        // UT 1002.6 (SS-1's orbit). A warp in flight makes no such wait: the held ghost's first
        // spawn attempt comes in the frame after the end, warp or not. The stored orbit and the
        // terminal orbit are both the one from before the burn, as is the snapshot's: a spawn that
        // takes any of them is off the flown orbit.
        // ---------------------------------------------------------------------------------

        internal const string LateTailBurnId = "spw12-late-burn";
        internal const string LateTailHeldId = "spw12-held-low";
        internal const string LateTailShortId = "spw12-short-wait";
        internal const string LateTailBurnName = "Late Burn Probe";
        internal const string LateTailHeldName = "Held Low Probe";
        internal const string LateTailShortName = "Short Wait Probe";
        /// <summary>The last burn's change of speed, prograde before it, in m/s.</summary>
        internal const double LateTailBurnDeltaV = 20.0;
        internal const double LateTailBurnSeconds = 10.0;
        internal const double LateTailCoastSeconds = 10.0;
        /// <summary>Seconds from the save UT to each recording's end.</summary>
        internal const double LateTailEndOffsetSeconds = 120.0;
        internal const double LateTailShortEndOffsetSeconds = 464.0;
        /// <summary>SPW-12's two <c>WarpToUT</c> targets: at the Space Center, then in flight.</summary>
        internal const double LateTailFirstWarpUT = 900.0;
        internal const double LateTailSecondWarpUT = 1100.0;

        internal struct LateTailSubject
        {
            public string Id, Name;
            public double EndOffset;
            /// <summary>The orbit the ship is on after its last burn.</summary>
            public OrbitSegment Flown;
            /// <summary>Recorded velocity is relative to the turning ground (below 100 km).</summary>
            public bool RotatingFrame;
            public double RecordYawDegrees;
        }

        internal static LateTailSubject[] LateTailSubjects(double baseUT)
        {
            Func<double, double, double, double, double, double, OrbitSegment> orbit =
                (sma, ecc, inc, lan, argPe, mna) => new OrbitSegment
                {
                    bodyName = "Kerbin", semiMajorAxis = sma, eccentricity = ecc, inclination = inc,
                    longitudeOfAscendingNode = lan, argumentOfPeriapsis = argPe,
                    meanAnomalyAtEpoch = mna, epoch = SinglePointHoldSaveUT,
                };
            return new[]
            {
                new LateTailSubject
                {
                    Id = LateTailBurnId, Name = LateTailBurnName, EndOffset = LateTailEndOffsetSeconds,
                    Flown = orbit(850000.0, 0.01, 12.0, 80.0, 40.0, 1.1), RecordYawDegrees = 37.0,
                },
                new LateTailSubject
                {
                    Id = LateTailHeldId, Name = LateTailHeldName, EndOffset = LateTailEndOffsetSeconds,
                    Flown = orbit(TerminalOrbitSma, TerminalOrbitEcc, TerminalOrbitInc, TerminalOrbitLan,
                        TerminalOrbitArgPe, TerminalOrbitMnaAtSaveUT),
                    RotatingFrame = true, RecordYawDegrees = -110.0,
                },
                new LateTailSubject
                {
                    Id = LateTailShortId, Name = LateTailShortName, EndOffset = LateTailShortEndOffsetSeconds,
                    Flown = orbit(800000.0, 0.01, 5.0, 200.0, 10.0, 4.0), RecordYawDegrees = 64.0,
                },
            };
        }

        /// <summary>
        /// The orbit from before the last burn: <paramref name="flown"/> with
        /// <see cref="LateTailBurnDeltaV"/> more prograde speed at the middle of the burn (the
        /// burn slowed the ship down), so its periapsis is no lower than the flown one's.
        /// </summary>
        internal static OrbitSegment LateTailOrbitBeforeBurn(OrbitSegment flown, double startUT, double burnUT)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                flown, KerbinGravParameter, out BallisticExtrapolator.TwoBodyOrbit after));
            double burnMid = burnUT + LateTailBurnSeconds * 0.5;
            after.GetStateAtUT(burnMid, out Vector3d r, out Vector3d v);
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(
                r, v + v.normalized * LateTailBurnDeltaV, KerbinGravParameter, burnMid,
                out BallisticExtrapolator.TwoBodyOrbit before));
            return BallisticExtrapolator.CreateSegmentStoredFrame(before, flown.bodyName, startUT, burnUT);
        }

        /// <summary>A coast frame on <paramref name="flown"/> as the recorder writes it: body-fixed
        /// place, velocity in the world axes of a session at the subject's yaw.</summary>
        private static TrajectoryPoint LateTailFrame(LateTailSubject subject, double ut)
        {
            TrajectoryPoint point = ProfileSectionsMapConicPoint(subject.Flown, ut);
            TrajectoryMath.BoundaryFrame.BodyRotation body = ProfileSectionsMapKerbin;
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                subject.Flown, KerbinGravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit));
            orbit.GetStateAtUT(ut, out Vector3d pos, out Vector3d vel);
            double yaw = subject.RecordYawDegrees * Math.PI / 180.0;
            if (subject.RotatingFrame)
            {
                double omega = 2.0 * Math.PI / body.RotationPeriod;
                vel = new Vector3d(vel.x + omega * pos.y, vel.y - omega * pos.x, vel.z);
                yaw -= TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body, ut) * Math.PI / 180.0;
            }
            point.velocity = ProfileSectionsMapRecordedVelocity(new Vector3d(
                Math.Cos(yaw) * vel.x - Math.Sin(yaw) * vel.y,
                Math.Sin(yaw) * vel.x + Math.Cos(yaw) * vel.y,
                vel.z));
            return point;
        }

        internal static RecordingBuilder LateTailRecording(LateTailSubject subject, double baseUT)
        {
            double endUT = baseUT + subject.EndOffset;
            double coastUT = endUT - LateTailCoastSeconds;
            double burnUT = coastUT - LateTailBurnSeconds;
            OrbitSegment before = LateTailOrbitBeforeBurn(subject.Flown, baseUT, burnUT);

            var b = new RecordingBuilder(subject.Name)
                .WithRecordingId(subject.Id)
                .WithRecordedVesselGuid(ScenarioWriter.DeriveVesselLaunchGuid(subject.Id));
            var sections = new List<TrackSection> { ProfileSectionsMapOnRails(before) };
            AddProfileSectionsMapBurn(b, sections, before, subject.Flown, burnUT, coastUT);
            var coast = new List<TrajectoryPoint>();
            for (int i = 0; i <= (int)LateTailCoastSeconds; i++)
                coast.Add(LateTailFrame(subject, coastUT + i));
            sections.Add(ProfileSectionsMapSection(SegmentEnvironment.ExoBallistic, coast));
            AddProfileSectionsMapSorted(b, sections);

            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit("Kerbin", before.semiMajorAxis, before.eccentricity, before.inclination,
                before.longitudeOfAscendingNode, before.argumentOfPeriapsis, before.meanAnomalyAtEpoch,
                before.epoch);
            VesselSnapshotBuilder snapshot = VesselSnapshotBuilder.FlatProbeLander(
                    subject.Name, ScenarioWriter.DeriveVesselPersistentId(subject.Id))
                .WithType("Probe")
                .WithLaunchGuid(ScenarioWriter.DeriveVesselLaunchGuid(subject.Id))
                .AsOrbiting(before.semiMajorAxis, before.eccentricity, before.inclination,
                    lan: before.longitudeOfAscendingNode, argPe: before.argumentOfPeriapsis,
                    mna: before.meanAnomalyAtEpoch, epoch: before.epoch);
            b.WithGhostVisualSnapshot(snapshot);
            b.WithVesselSnapshot(snapshot);
            return b;
        }

        /// <summary>One subject's recording as a load gives it.</summary>
        private static Recording LoadedLateTail(LateTailSubject subject)
        {
            Recording rec = MaterializeSpawnSafetyRecording(
                LateTailRecording(subject, SinglePointHoldSaveUT), subject.Id);
            OrbitSegmentCheckpointBridge.EnsureCheckpointSectionsForTopLevelOrbitSegments(rec, markDirty: false);
            return rec;
        }

        // catches: a subject the load would trim, cut or give a newer stored orbit, one whose
        // stored orbit is the flown one (the lane would prove nothing), or one the spawn would not
        // take the recorded frames for.
        [Theory]
        [InlineData(0, 360.0)]
        [InlineData(1, 460.0)]
        [InlineData(2, 15.0)]
        public void LateTail_OnlyTheLastFramesKnowTheFlownOrbit(int index, double wait)
        {
            LateTailSubject subject = LateTailSubjects(SinglePointHoldSaveUT)[index];
            Recording rec = LoadedLateTail(subject);
            double endUT = SinglePointHoldSaveUT + subject.EndOffset;
            Assert.Equal(endUT, rec.EndUT, 6);
            Assert.Equal(SinglePointHoldSaveUT, rec.StartUT, 6);
            Assert.False(RecordingOptimizer.TrimBoringTail(rec, new List<Recording> { rec }));
            Assert.Empty(RecordingOptimizer.FindSplitCandidatesForOptimizer(new List<Recording> { rec }));
            Assert.Equal(TerminalState.Orbiting, rec.TerminalStateValue);
            Assert.True(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec));
            Assert.Equal(11, Parsek.InGameTests.SpawnTailPlacement.TailFrames(rec, "Kerbin").Count);

            CelestialBody kerbin = TestBodyRegistry.CreateBody("Kerbin", 600000.0, KerbinGravParameter);
            kerbin.rotates = true;
            kerbin.rotationPeriod = KerbinRotationPeriodSeconds;
            kerbin.initialRotation = 90.0;
            kerbin.inverseRotThresholdAltitude = 100000f;
            Assert.True(VesselSpawner.TryResolveTerminalOrbitSeed(
                rec, kerbin, endUT + wait, out OrbitSegment seed, out string source, out string decline), decline);
            Assert.Equal(VesselSpawner.TerminalOrbitSeedTrajectoryTail, source);

            // The spawned orbit passes the lane's own check; the stored one is far outside it.
            double seedMiss = LateTailMissMeters(seed, subject.Flown, endUT + wait);
            Assert.True(seedMiss < Parsek.InGameTests.SpawnTailPlacement.MaxMissMeters / 5.0, "miss " + seedMiss);
            double staleMiss = LateTailMissMeters(rec.TerminalOrbitAsSegment(), subject.Flown, endUT + wait);
            Assert.True(wait < 60.0 || staleMiss > 2000.0, "stale miss " + staleMiss);
            // The orbit turned by the planet over the wait (the spawn before the fix).
            OrbitSegment turned = seed;
            turned.longitudeOfAscendingNode += 360.0 * wait / KerbinRotationPeriodSeconds;
            Assert.True(LateTailMissMeters(turned, subject.Flown, endUT + wait)
                > 3.0 * Parsek.InGameTests.SpawnTailPlacement.MaxMissMeters);
        }

        private static double LateTailMissMeters(OrbitSegment a, OrbitSegment b, double ut)
        {
            TrajectoryPoint pa = ProfileSectionsMapConicPoint(a, ut), pb = ProfileSectionsMapConicPoint(b, ut);
            return Parsek.InGameTests.SpawnTailPlacement.MissMeters(
                pa.latitude, pa.longitude, pa.altitude, pb.latitude, pb.longitude, pb.altitude, 600000.0);
        }

        // catches: a warp target that leaves a subject without the wait it is there for.
        [Fact]
        public void LateTail_TheWarpsCrossTheEndsAndTheHold()
        {
            // The Space Center's clock is past all three ends when it saves.
            Assert.InRange(SinglePointHoldSaveUT + LateTailEndOffsetSeconds, 500.0, LateTailFirstWarpUT - 300.0);
            // Under the safe altitude from its end until well after flight is entered (60 s for the
            // load and the dwell), safe before the second warp ends.
            for (double ut = SinglePointHoldSaveUT + LateTailEndOffsetSeconds; ut <= LateTailFirstWarpUT + 60.0; ut += 5.0)
                Assert.True(TerminalOrbitAltitudeAt(ut) < 75000.0, "safe already at " + ut);
            Assert.True(TerminalOrbitAltitudeAt(1010.0) > 75000.0);
            Assert.True(LateTailSecondWarpUT > 1010.0);
            // The short one is late enough for the turn over the wait to show (10 s is 2 km), and
            // short enough to be under the old code's 30 s limit when flight is entered.
            double shortEnd = SinglePointHoldSaveUT + LateTailShortEndOffsetSeconds;
            Assert.InRange(LateTailFirstWarpUT - shortEnd, 12.0, 18.0);
        }

        /// <summary>
        /// Injects ONLY the three <see cref="LateTailSubjects"/> (the <c>spawn-late-tail</c>
        /// preset behind <c>SPW-12-late-spawns-on-the-flown-orbit</c>), no RewindPoint sidecar.
        /// Authored against <c>eva2-lko-crewed</c>'s clock, so a target save at any other UT is
        /// refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("spawn-late-tail-fixture")]
        public void InjectSpawnLateTail()
        {
            InjectSingleSubjectPreset("spawn-late-tail-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - SinglePointHoldSaveUT) < 1e-3,
                        "spawn-late-tail is authored against eva2-lko-crewed (UT="
                        + SinglePointHoldSaveUT.ToString("R", CultureInfo.InvariantCulture)
                        + "); target save UT is "
                        + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    foreach (LateTailSubject subject in LateTailSubjects(baseUT))
                        writer.AddRecordingAsTree(LateTailRecording(subject, baseUT));
                },
                content =>
                {
                    Assert.Contains(LateTailBurnId, content);
                    Assert.Contains(LateTailHeldId, content);
                    Assert.Contains(LateTailShortId, content);
                });
        }

        // ---------------------------------------------------------------------------------
        // open-tail preset (SGH-5-ship-flies-to-its-recordings-end): two committed single-recording
        // trees on eva2-lko-crewed whose ships fly on the focused Kerbal X's own orbit, 40 m ahead
        // of it and 40 m behind, and whose last sample was taken 2.58 s before the recording ends, as in
        // `mun-orbit-recorded` (todo GHOST-STANDS-STILL-AT-A-SECTION-END). The Coast one flew the
        // orbit on rails first, the Stretch one has samples only. Today's recorder takes a last
        // sample when it stops, and the recorded fixtures with such an end all load after it, so
        // no lane can replay one. A ghost-visual snapshot and no vessel snapshot: nothing spawns.
        // ---------------------------------------------------------------------------------

        internal const string OpenTailCoastId = "sgh5-open-tail-coast";
        internal const string OpenTailStretchId = "sgh5-open-tail-stretch";
        internal const double OpenTailEndOffsetSeconds = 60.0;
        /// <summary>Between the last sample and the end (<c>mun-orbit-recorded</c>: 21742.54 to 21745.12).</summary>
        internal const double OpenTailSeconds = 2.58;
        internal const double OpenTailSampleSeconds = 3.0;
        /// <summary>How long before its end the Coast ship leaves the rails.</summary>
        internal const double OpenTailSampledSeconds = 35.58;

        /// <summary>The Kerbal X's orbit, 40 m ahead (Coast) or behind (Stretch).</summary>
        internal static OrbitSegment OpenTailOrbit(string id, double startUT, double endUT)
        {
            OrbitSegment orbit = SpawnRoomCoast(startUT);
            orbit.endUT = endUT;
            orbit.meanAnomalyAtEpoch = ChainTipDockKerbalXMna + (id == OpenTailCoastId ? 5.7e-5 : -5.7e-5);
            return orbit;
        }

        // As the recorder writes a sample in space: a clearance of 0 is a ship that stands on the ground, and is drawn there.
        private static TrajectoryPoint OpenTailPoint(OrbitSegment orbit, double ut)
        {
            TrajectoryPoint p = ProfileSectionsMapConicPoint(orbit, ut);
            p.recordedGroundClearance = double.NaN;
            return p;
        }

        internal static RecordingBuilder OpenTailRecording(string id, double baseUT)
        {
            double endUT = baseUT + OpenTailEndOffsetSeconds;
            bool coasts = id == OpenTailCoastId;
            double sampledUT = coasts ? endUT - OpenTailSampledSeconds : baseUT;
            OrbitSegment orbit = OpenTailOrbit(id, baseUT, sampledUT);
            string name = coasts ? "Open Tail Coast" : "Open Tail Stretch";
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(id);
            var b = new RecordingBuilder(name).WithRecordingId(id).WithRecordedVesselGuid(guid);

            var sections = new List<TrackSection>();
            if (coasts)
                sections.Add(ProfileSectionsMapOnRails(orbit));
            var frames = new List<TrajectoryPoint>();
            for (double ut = sampledUT; ut < endUT - OpenTailSeconds - 1e-3; ut += OpenTailSampleSeconds)
                frames.Add(OpenTailPoint(orbit, ut));
            frames.Add(OpenTailPoint(orbit, endUT - OpenTailSeconds));
            TrackSection tail = ProfileSectionsMapSection(SegmentEnvironment.ExoBallistic, frames);
            tail.endUT = endUT;
            sections.Add(tail);
            AddProfileSectionsMapSorted(b, sections);

            // Keeps the load-time tail trim off the coast (OuterPlanetsFixture's shape).
            b.AddSegmentEvent(SegmentEventType.ControllerChange, endUT, "sgh5-keep-tail");
            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit("Kerbin", orbit.semiMajorAxis, orbit.eccentricity, orbit.inclination,
                orbit.longitudeOfAscendingNode, orbit.argumentOfPeriapsis, orbit.meanAnomalyAtEpoch, orbit.epoch);
            b.WithGhostVisualSnapshot(VesselSnapshotBuilder.ProbeShip(name, ScenarioWriter.DeriveVesselPersistentId(id))
                .WithLaunchGuid(guid));
            return b;
        }

        /// <summary>
        /// Injects ONLY the two <see cref="OpenTailRecording"/> trees (the <c>open-tail</c> preset
        /// behind <c>SGH-5-ship-flies-to-its-recordings-end</c>), no RewindPoint sidecar. Authored
        /// against <c>eva2-lko-crewed</c>'s focused Kerbal X, so a target save at any other UT is refused.
        /// </summary>
        [Trait("Category", "Manual")]
        [InjectTargetFact("open-tail-fixture")]
        public void InjectOpenTail()
        {
            InjectSingleSubjectPreset("open-tail-fixture",
                (writer, baseUT) =>
                {
                    Assert.True(Math.Abs(baseUT - SinglePointHoldSaveUT) < 1e-3,
                        "open-tail is authored against eva2-lko-crewed (UT="
                        + SinglePointHoldSaveUT.ToString("R", CultureInfo.InvariantCulture)
                        + "); target save UT is "
                        + baseUT.ToString("R", CultureInfo.InvariantCulture));
                    writer.AddRecordingAsTree(OpenTailRecording(OpenTailCoastId, baseUT));
                    writer.AddRecordingAsTree(OpenTailRecording(OpenTailStretchId, baseUT));
                },
                content =>
                {
                    Assert.Contains("persistentId = "
                        + ChainTipDockKerbalXPid.ToString(CultureInfo.InvariantCulture), content);
                    Assert.Contains(OpenTailCoastId, content);
                    Assert.Contains(OpenTailStretchId, content);
                });
        }

        [Trait("Category", "Manual")]
        [InjectTargetFact("test career")]
        public void InjectAllRecordings()
        {
            string saveName = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_SAVE_NAME")
                ?? "test career";
            string targetSave = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_TARGET_SAVE")
                ?? "1.sfs";
            string kspRoot = ResolveKspRoot();
            // Default to clean start (strip stale vessels from FLIGHTSTATE).
            // Set PARSEK_INJECT_CLEAN_START=0 to keep existing vessels.
            string cleanEnv = System.Environment.GetEnvironmentVariable("PARSEK_INJECT_CLEAN_START");
            bool cleanStart = cleanEnv == null || IsTruthy(cleanEnv);

            string saveDir = Path.Combine(kspRoot, "saves", saveName);

            // Inject into both persistent.sfs and the target save — KSP loads
            // persistent first (sets initialLoadDone), so it must have the recordings too.
            string[] targets = { "persistent.sfs", targetSave };

            string targetPath = Path.Combine(saveDir, targetSave);
            Assert.True(File.Exists(targetPath),
                "target save vanished after discovery: " + targetPath);

            // Refuse the entire inject up front when the target KSP install
            // looks live. The purge helper probes KSP.log with an exclusive
            // open; we reuse it even when cleanStart=false so save writes and
            // sidecar rewrites never race a running session.
            var purgeWriter = new ScenarioWriter();
            if (!purgeWriter.TryPurgeRecordingSidecarsForInject(
                    cleanStart ? saveDir : null,
                    Path.Combine(kspRoot, "KSP.log"),
                    out string refusalMessage))
                throw new Xunit.Sdk.SkipException(refusalMessage);

            // Clean BOTH saves first so they share the same daytime UT,
            // then read baseUT from the (now updated) target save.
            if (cleanStart)
            {
                foreach (string file in targets)
                {
                    string sp = Path.Combine(saveDir, file);
                    if (File.Exists(sp))
                        CleanSaveStart(sp);
                }
            }

            double baseUT = ReadUTFromSave(targetPath);

            var writer = new ScenarioWriter().WithV3Format();
            writer.AddRecordingAsTree(PadWalk(baseUT).WithLoopPlayback()
                .WithRecordingGroup("Synthetic"));

            // Pad-launch recordings — with rewind saves
            writer.AddRecordingAsTree(KscHopper(baseUT).WithLoopPlayback()
                .WithRewindSave("parsek_rw_hop001").WithRecordingGroup("Synthetic"));
            writer.AddRecordingAsTree(FleaFlight(baseUT).WithLoopPlayback()
                .WithRewindSave("parsek_rw_flea01").WithRecordingGroup("Synthetic"));
            writer.AddRecordingAsTree(SuborbitalArc(baseUT).WithLoopPlayback()
                .WithRewindSave("parsek_rw_subo01").WithRecordingGroup("Synthetic"));
            writer.AddRecordingAsTree(KscPadDestroyed(baseUT).WithLoopPlayback()
                .WithRewindSave("parsek_rw_dest01").WithRecordingGroup("Synthetic"));
            writer.AddRecordingAsTree(Orbit1(baseUT).WithLoopPlayback()
                .WithRewindSave("parsek_rw_orb001").WithRecordingGroup("Synthetic"));
            writer.AddRecordingAsTree(CloseSpawnConflict(baseUT).WithLoopPlayback()
                .WithRecordingGroup("Synthetic"));
            writer.AddRecordingAsTree(IslandProbe(baseUT).WithLoopPlayback()
                .WithRewindSave("parsek_rw_isle01").WithRecordingGroup("Synthetic"));
            writer.AddRecordingAsTree(PipelineOutlierKraken(baseUT).WithLoopPlayback()
                .WithRecordingGroup("Synthetic"));

            AddPartShowcaseRecordings(writer, baseUT, kspRoot, nameof(InjectAllRecordings));

            var chainSegments = EvaBoardChain(baseUT);
            chainSegments[0].WithRewindSave("parsek_rw_evab01");
            for (int i = 0; i < chainSegments.Length; i++)
                chainSegments[i].WithLoopPlayback().WithRecordingGroup("Synthetic");
            writer.AddRecordingsAsTree(chainSegments);

            var walkChainSegments = EvaWalkChain(baseUT);
            walkChainSegments[0].WithRewindSave("parsek_rw_walk01");
            for (int i = 0; i < walkChainSegments.Length; i++)
                walkChainSegments[i].WithLoopPlayback().WithRecordingGroup("Synthetic");
            writer.AddRecordingsAsTree(walkChainSegments);

            var atmoChainSegments = KerbinAscentChain(baseUT);
            atmoChainSegments[0].WithRewindSave("parsek_rw_atmo01");
            for (int i = 0; i < atmoChainSegments.Length; i++)
                atmoChainSegments[i].WithLoopPlayback().WithRecordingGroup("Synthetic");
            writer.AddRecordingsAsTree(atmoChainSegments);

            var munTransferSegments = KerbinMunTransfer(baseUT);
            munTransferSegments[0].WithRewindSave("parsek_rw_mun001");
            for (int i = 0; i < munTransferSegments.Length; i++)
                munTransferSegments[i].WithLoopPlayback().WithRecordingGroup("Synthetic");
            writer.AddRecordingsAsTree(munTransferSegments);

            // Booster Drop debris pair — exercises the v13 debris parent-anchor
            // contract end-to-end. Parent + Relative-anchored debris share a tree.
            var boosterDropSegments = BoosterDropDebrisPair(baseUT);
            for (int i = 0; i < boosterDropSegments.Length; i++)
                boosterDropSegments[i].WithLoopPlayback();
            writer.AddRecordingsAsTree(boosterDropSegments);

            writer.AddRecordingAsTree(TruncatedPlaneCruise(baseUT).WithLoopPlayback().WithRecordingGroup("Synthetic"));
            writer.AddRecordingAsTree(TruncatedSuborbitalRecording(baseUT).WithLoopPlayback().WithRecordingGroup("Synthetic"));
            writer.AddRecordingAsTree(TruncatedHyperbolicRecording(baseUT).WithLoopPlayback().WithRecordingGroup("Synthetic"));
            writer.AddRecordingAsTree(TruncatedMunFlybyRecording(baseUT).WithLoopPlayback().WithRecordingGroup("Synthetic"));
            writer.AddRecordingAsTree(TruncatedMunImpactRecording(baseUT).WithLoopPlayback().WithRecordingGroup("Synthetic"));

            writer.AddRecordingAsTree(ReentryEast(baseUT).WithLoopPlayback().WithRecordingGroup("Synthetic"));
            writer.AddRecordingAsTree(ReentryShallow(baseUT).WithLoopPlayback().WithRecordingGroup("Synthetic"));
            writer.AddRecordingAsTree(ReentrySouth(baseUT).WithLoopPlayback().WithRecordingGroup("Synthetic"));

            // Add synthetic game actions so the Actions window has visible entries
            AddSyntheticGameActions(writer, baseUT);

            // Add synthetic tree recordings (E1-E3)
            writer.AddTree(SimpleUndockTree(baseUT));
            writer.AddTree(EvaTree(baseUT));
            writer.AddTree(DestructionTree(baseUT));

            // Ghost chain test recordings (Phase 6)
            writer.AddTree(StationR0Tree(baseUT));
            writer.AddTree(StationDockingChainTree(baseUT));
            writer.AddTree(CrossTreeDockingChainTree(baseUT));
            writer.AddTree(PadRigR0Tree(baseUT));
            writer.AddTree(SpawnCollisionChainTree(baseUT));
            writer.AddTree(SurfaceBaseR0Tree(baseUT));
            writer.AddTree(SurfaceGhostChainTree(baseUT));

            // M2 synthetic drill-run tree (run manifests + two harvest windows
            // + delivery window) so the harvest analysis / near-miss / route
            // create path can be eyeballed in-game.
            writer.AddTree(DrillHarvestRouteTree(baseUT));

            // M4a synthetic multi-stop delivery tree (TWO dock-merged children,
            // one delivery window each) so the multi-window analysis / N-stop
            // route build / per-window firing path can be eyeballed in-game.
            writer.AddTree(MultiStopDeliveryRouteTree(baseUT));

            // M4b synthetic multi-ORIGIN consolidation tree (TWO pickup windows
            // at distinct depots + one station delivery window) so the
            // multi-origin all-or-nothing source gate / cargo escrow / per-window
            // source-debit firing path can be eyeballed in-game.
            writer.AddTree(MultiOriginConsolidationRouteTree(baseUT));

            foreach (string file in targets)
            {
                string savePath = Path.Combine(saveDir, file);
                if (!File.Exists(savePath))
                    continue;

                string tempPath = savePath + ".tmp";
                try
                {
                    writer.InjectIntoSaveFile(savePath, tempPath);

                    string content = File.ReadAllText(tempPath);
                    Assert.Contains("name = ParsekScenario", content);
                    Assert.Contains("vesselName = Pad Walk", content);
                    Assert.Contains("vesselName = KSC Hopper", content);
                    Assert.Contains("vesselName = Flea Flight", content);
                    Assert.Contains("vesselName = Suborbital Arc", content);
                    Assert.Contains("vesselName = KSC Pad Destroyed", content);
                    Assert.Contains("vesselName = Orbit-1", content);
                    Assert.Contains("vesselName = Close Spawn Conflict", content);
                    Assert.Contains("vesselName = Island Probe", content);
                    Assert.Contains("vesselName = Pipeline Outlier Kraken", content);
                    Assert.Contains("vesselName = Part Showcase - Lights v1", content);
                    Assert.Contains("vesselName = Part Showcase - Light - Nav v1", content);
                    Assert.Contains("vesselName = Part Showcase - Light - Strip v1", content);
                    Assert.Contains("vesselName = Part Showcase - Light - Spot v1", content);
                    Assert.Contains("vesselName = Part Showcase - Light - Ground Small v1", content);
                    Assert.Contains("vesselName = Part Showcase - Light - Ground Stand v1", content);
                    Assert.Contains("vesselName = Part Showcase - Light - Spot Mk1", content);
                    Assert.Contains("vesselName = Part Showcase - Light - Spot Mk1 v2", content);
                    Assert.Contains("vesselName = Part Showcase - Light - Spot Mk2", content);
                    Assert.Contains("vesselName = Part Showcase - Light - Spot Mk2 v2", content);
                    Assert.Contains("vesselName = Part Showcase - Solar Tracking", content);
                    Assert.Contains("vesselName = Part Showcase - Solar Large", content);
                    Assert.Contains("vesselName = Part Showcase - Solar Radial XL", content);
                    Assert.Contains("vesselName = Part Showcase - Solar OX-10C", content);
                    Assert.Contains("vesselName = Part Showcase - Solar OX-10L", content);
                    Assert.Contains("vesselName = Part Showcase - Solar 3x2 Shrouded", content);
                    Assert.Contains("vesselName = Part Showcase - Solar 1x6 Shrouded", content);
                    Assert.Contains("vesselName = Part Showcase - Solar 3x2", content);
                    Assert.Contains("vesselName = Part Showcase - Solar Flat", content);
                    Assert.Contains("vesselName = Part Showcase - Solar SP-10C", content);
                    Assert.Contains("vesselName = Part Showcase - Solar SP-10L", content);
                    Assert.Contains("vesselName = Part Showcase - Antenna Comm", content);
                    Assert.Contains("vesselName = Part Showcase - Antenna Dish", content);
                    Assert.Contains("vesselName = Part Showcase - Antenna High Gain", content);
                    Assert.Contains("vesselName = Part Showcase - Antenna HG-5", content);
                    Assert.Contains("vesselName = Part Showcase - Antenna HG-5 v2", content);
                    Assert.Contains("vesselName = Part Showcase - Antenna Medium Dish", content);
                    Assert.Contains("vesselName = Part Showcase - Radiator", content);
                    Assert.Contains("vesselName = Part Showcase - Gear Bay", content);
                    Assert.Contains("vesselName = Part Showcase - Gear Small", content);
                    Assert.Contains("vesselName = Part Showcase - Gear Medium", content);
                    Assert.Contains("vesselName = Part Showcase - Gear Large", content);
                    Assert.Contains("vesselName = Part Showcase - Landing Leg LT-1", content);
                    Assert.Contains("vesselName = Part Showcase - Landing Leg LT-2", content);
                    Assert.Contains("vesselName = Part Showcase - Landing Leg LT-05", content);
                    Assert.Contains("vesselName = Part Showcase - Service Bay", content);
                    Assert.Contains("vesselName = Part Showcase - Service Bay 2.5", content);
                    Assert.Contains("vesselName = Part Showcase - Service Module 1.8", content);
                    Assert.Contains("vesselName = Part Showcase - Service Module 2.5", content);
                    Assert.Contains("vesselName = Part Showcase - Service Module 1-0", content);
                    Assert.Contains("vesselName = Part Showcase - Cargo Mk2", content);
                    Assert.Contains("vesselName = Part Showcase - Cargo Mk2 Long", content);
                    Assert.Contains("vesselName = Part Showcase - Cargo Mk3", content);
                    Assert.Contains("vesselName = Part Showcase - Cargo Mk3 Medium", content);
                    Assert.Contains("vesselName = Part Showcase - Cargo Mk3 Long", content);
                    Assert.Contains("vesselName = Part Showcase - Cargo Mk3 Ramp", content);
                    Assert.Contains("vesselName = Part Showcase - LV-T30", content);
                    Assert.Contains("vesselName = Part Showcase - Ion", content);
                    Assert.Contains("vesselName = Part Showcase - Ladder Telescopic", content);
                    Assert.Contains("vesselName = Part Showcase - Ladder Bay", content);
                    Assert.Contains("vesselName = Part Showcase - RCS RV-105", content);
                    Assert.Contains("vesselName = Part Showcase - RCS RV-1X", content);
                    Assert.Contains("vesselName = Part Showcase - RCS Linear", content);
                    Assert.Contains("vesselName = Part Showcase - RCS Linear Port", content);
                    Assert.Contains("vesselName = Part Showcase - RCS Vernor", content);
                    Assert.Contains("vesselName = Part Showcase - Fairing Size 1", content);
                    Assert.Contains("vesselName = Part Showcase - Fairing Size 1.5", content);
                    Assert.Contains("vesselName = Part Showcase - Fairing Size 2", content);
                    Assert.Contains("vesselName = Part Showcase - Fairing Size 3", content);
                    Assert.Contains("vesselName = Part Showcase - Fairing Size 4", content);
                    Assert.Contains("vesselName = Part Showcase - Radiator Medium", content);
                    Assert.Contains("vesselName = Part Showcase - Radiator Large", content);
                    Assert.Contains("vesselName = Part Showcase - Drill Junior", content);
                    Assert.Contains("vesselName = Part Showcase - Drill-O-Matic", content);
                    Assert.Contains("vesselName = Part Showcase - Deployed Central Station", content);
                    Assert.Contains("vesselName = Part Showcase - Deployed Goo Observation", content);
                    Assert.Contains("vesselName = Part Showcase - Deployed Ion Collector", content);
                    Assert.Contains("vesselName = Part Showcase - Deployed RTG", content);
                    Assert.Contains("vesselName = Part Showcase - Deployed Sat Dish", content);
                    Assert.Contains("vesselName = Part Showcase - Deployed Seismic Sensor", content);
                    Assert.Contains("vesselName = Part Showcase - Deployed Solar Panel", content);
                    Assert.Contains("vesselName = Part Showcase - Deployed Weather Station", content);
                    Assert.Contains("vesselName = Part Showcase - Ground Anchor", content);
                    Assert.Contains("vesselName = Part Showcase - Survey Scanner", content);
                    Assert.Contains("vesselName = Part Showcase - Parachute Mk16", content);
                    Assert.Contains("vesselName = Part Showcase - Parachute Mk2-R", content);
                    Assert.Contains("vesselName = Part Showcase - Drogue Mk25", content);
                    Assert.Contains("vesselName = Part Showcase - Drogue Mk12-R", content);
                    Assert.Contains("vesselName = Part Showcase - Parachute Mk16-XL", content);
                    Assert.Contains("vesselName = Part Showcase - Rover Wheel M1-F", content);
                    Assert.Contains("vesselName = Part Showcase - Goo Experiment", content);
                    Assert.Contains("vesselName = Part Showcase - Science Jr", content);
                    Assert.Contains("vesselName = Part Showcase - Magnetometer Boom", content);
                    Assert.Contains("vesselName = Part Showcase - Inflatable Heat Shield", content);
                    Assert.Contains("vesselName = Part Showcase - Inflatable Airlock", content);
                    Assert.Contains("vesselName = Part Showcase - Docking Port Shielded", content);
                    Assert.Contains("vesselName = Part Showcase - Docking Port Inline", content);
                    Assert.Contains("vesselName = Part Showcase - Grappling Device", content);
                    Assert.Contains("vesselName = Part Showcase - Small Claw", content);
                    Assert.Contains("vesselName = Part Showcase - Mk2 Docking Port", content);
                    Assert.Contains("vesselName = Part Showcase - Mk2 Lander Cabin", content);
                    Assert.Contains("vesselName = Part Showcase - Engine Plate 1.5", content);
                    Assert.Contains("vesselName = Part Showcase - Engine Plate 2", content);
                    Assert.Contains("vesselName = Part Showcase - Engine Plate 3", content);
                    Assert.Contains("vesselName = Part Showcase - Engine Plate 4", content);
                    Assert.Contains("vesselName = Part Showcase - Engine Plate 5", content);
                    Assert.Contains("vesselName = Part Showcase - Heat Shield 1", content);
                    Assert.Contains("vesselName = Part Showcase - Heat Shield 2", content);
                    Assert.Contains("vesselName = Part Showcase - Heat Shield 3", content);
                    Assert.Contains("vesselName = Part Showcase - Heat Shield 1.5", content);
                    Assert.Contains("vesselName = Part Showcase - LV-T30", content);
                    Assert.Contains("vesselName = Part Showcase - LV-T30 v2", content);
                    Assert.Contains("vesselName = Part Showcase - LV-T45", content);
                    Assert.Contains("vesselName = Part Showcase - LV-T45 v2", content);
                    Assert.Contains("vesselName = Part Showcase - Poodle v2", content);
                    Assert.Contains("vesselName = Part Showcase - Terrier v2", content);
                    Assert.Contains("vesselName = Part Showcase - Spark v2", content);
                    Assert.Contains("vesselName = Part Showcase - NERV", content);
                    Assert.Contains("vesselName = Part Showcase - Aerospike", content);
                    Assert.Contains("vesselName = Part Showcase - Mite", content);
                    Assert.Contains("vesselName = Part Showcase - Shrimp", content);
                    Assert.Contains("vesselName = Part Showcase - Flea v2", content);
                    Assert.Contains("vesselName = Part Showcase - Hammer v2", content);
                    Assert.Contains("vesselName = Part Showcase - Vector", content);
                    Assert.Contains("vesselName = Part Showcase - Kodiak", content);
                    Assert.Contains("vesselName = Part Showcase - Cheetah", content);
                    Assert.Contains("vesselName = Part Showcase - Wolfhound", content);
                    Assert.Contains("vesselName = Part Showcase - Bobcat", content);
                    Assert.Contains("vesselName = Part Showcase - Skiff", content);
                    Assert.Contains("vesselName = Part Showcase - Mastodon", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Hinge G-11", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Hinge G-00", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Hinge M-12", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Hinge M-06", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Hinge XL", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Piston 3P6", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Piston 1P2", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Piston 1P4", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Piston 3P12", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Rotation Servo M-06", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Rotation Servo M-12", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Rotation Servo F-12", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Rotation Servo F-33", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Rotor EM-16", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Rotor EM-16S", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Rotor EM-32", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Rotor EM-32S", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Rotor EM-64", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Rotor EM-64S", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Rotor Motor R121", content);
                    Assert.Contains("vesselName = Part Showcase - Robotics Rotor Motor R7000", content);
                    Assert.Contains("vesselName = Part Showcase - Airbrake", content);
                    Assert.Contains("vesselName = Part Showcase - Robot Arm Scanner S1", content);
                    Assert.Contains("vesselName = Part Showcase - Robot Arm Scanner S2", content);
                    Assert.Contains("vesselName = Part Showcase - Robot Arm Scanner S3", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Advanced Canard", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Airliner", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Airliner Tail", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Canard", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Elevon 2", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Elevon 3", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Elevon 5", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Large Fan Blade", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Large Heli Blade", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Large Propeller", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Medium Fan Blade", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Medium Heli Blade", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Medium Propeller", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface R8 Winglet", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Small", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Small Fan Blade", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Small Heli Blade", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Small Propeller", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Standard", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Tailfin", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Winglet", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Shuttle Elevon 1", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Shuttle Elevon 2", content);
                    Assert.Contains("vesselName = Part Showcase - Control Surface Shuttle Rudder", content);
                    Assert.Contains("vesselName = Part Showcase - Wheel Dynamics Gear Fixed", content);
                    Assert.Contains("vesselName = Part Showcase - Wheel Dynamics Gear Free", content);
                    Assert.Contains("vesselName = Part Showcase - Wheel Dynamics Rover M1", content);
                    Assert.Contains("vesselName = Part Showcase - Wheel Dynamics Rover S2", content);
                    Assert.Contains("vesselName = Part Showcase - Wheel Dynamics Rover XL3", content);
                    Assert.Contains("vesselName = Part Showcase - Wheel Dynamics TR-2L", content);
                    Assert.Contains("vesselName = Part Showcase - AnimateHeat Airplane Tail", content);
                    Assert.Contains("vesselName = Part Showcase - AnimateHeat Airplane Tail B", content);
                    Assert.Contains("vesselName = Part Showcase - AnimateHeat Avionics Nose Cone", content);
                    Assert.Contains("vesselName = Part Showcase - AnimateHeat Circular Intake", content);
                    Assert.Contains("vesselName = Part Showcase - AnimateHeat Mk1 Intake Fuselage", content);
                    Assert.Contains("vesselName = Part Showcase - AnimateHeat Nacelle Body", content);
                    Assert.Contains("vesselName = Part Showcase - AnimateHeat Nose Cone Adapter", content);
                    Assert.Contains("vesselName = Part Showcase - AnimateHeat Pointy Nose Cone A", content);
                    Assert.Contains("vesselName = Part Showcase - AnimateHeat Pointy Nose Cone B", content);
                    Assert.Contains("vesselName = Part Showcase - AnimateHeat Radial Engine Body", content);
                    Assert.Contains("vesselName = Part Showcase - AnimateHeat Ram Air Intake", content);
                    Assert.Contains("vesselName = Part Showcase - AnimateHeat Shock Cone Intake", content);
                    Assert.Contains("vesselName = Part Showcase - AnimateHeat Standard Nose Cone", content);
                    Assert.Contains("vesselName = Part Showcase - Inventory Placement", content);
                    Assert.Contains("vesselName = Flea Chain", content);
                    Assert.Contains("chainId = chain-eva-board-test", content);
                    Assert.Contains("vesselName = Landing Craft", content);
                    Assert.Contains("chainId = chain-eva-walk-test", content);
                    Assert.Contains("vesselName = Kerbin Ascent", content);
                    Assert.Contains("chainId = chain-atmo-split-test", content);
                    Assert.Contains("segmentPhase = atmo", content);
                    Assert.Contains("segmentPhase = exo", content);
                    Assert.Contains("segmentBodyName = Kerbin", content);
                    Assert.Contains("vesselName = Reentry East", content);
                    Assert.Contains("vesselName = Reentry Shallow", content);
                    Assert.Contains("vesselName = Reentry South", content);
                    // Tree recording assertions (E1-E3)
                    Assert.Contains("RECORDING_TREE", content);
                    Assert.Contains("treeName = Undock Test Tree", content);
                    Assert.Contains("treeName = EVA Test Tree", content);
                    Assert.Contains("treeName = Destruction Test Tree", content);
                    Assert.Contains("vesselName = Undock Root", content);
                    Assert.Contains("vesselName = Undock Upper Stage", content);
                    Assert.Contains("vesselName = Surviving Capsule", content);
                    Assert.Contains("vesselName = Destroyed Booster", content);
                    // M2 synthetic drill-run tree (harvest provenance):
                    // run manifests + harvest windows + delivery window must
                    // serialize through the RouteProofCodec chokepoint.
                    Assert.Contains("treeName = Minmus Drill Run", content);
                    Assert.Contains("vesselName = Minmus Drill Run", content);
                    Assert.Contains("vesselName = Minmus Drill Run Docked", content);
                    Assert.Contains("ROUTE_RUN_MANIFEST", content);
                    Assert.Contains("ROUTE_HARVEST_WINDOWS", content);
                    Assert.Contains("ROUTE_CONNECTION_WINDOWS", content);

                    // M4a multi-stop delivery tree: two dock-merged children, one
                    // delivery window each (the multi-window route inject path).
                    Assert.Contains("treeName = Mun Two-Base Supply Run", content);
                    Assert.Contains("vesselName = Mun Two-Base Supply Run Docked A", content);
                    Assert.Contains("vesselName = Mun Two-Base Supply Run Docked B", content);

                    // No real-career recordings are ever injected: the DefaultCareer
                    // fixture and its live-career fallback are both gone, so the
                    // corpus is always empty. This pins the absence that has held on
                    // every run since the 2026-05-11 schema reset made that corpus
                    // unloadable.
                    Assert.DoesNotContain("vesselName = Learstar A1", content);
                    Assert.DoesNotContain("treeName = Learstar A1", content);

                    Assert.Contains("FLIGHTSTATE", content);

                    // v3: no inline trajectory POINT data in .sfs
                    // (BRANCH_POINT nodes in RECORDING_TREE are expected)
                    Assert.Contains(
                        "recordingFormatVersion = " +
                        RecordingStore.CurrentRecordingFormatVersion.ToString(CultureInfo.InvariantCulture),
                        content);
                    var scenarioSection = content.Substring(
                        content.IndexOf("name = ParsekScenario"),
                        content.IndexOf("FLIGHTSTATE") - content.IndexOf("name = ParsekScenario"));
                    Assert.DoesNotContain("\tPOINT\r\n", scenarioSection);
                    Assert.DoesNotContain("\tPOINT\n", scenarioSection);

                    // Game action milestone data in .sfs
                    Assert.Contains("milestoneEpoch", content);
                    Assert.Contains("MILESTONE_STATE", content);

                    File.Copy(tempPath, savePath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
            }

            // Verify sidecar files were written alongside first target
            string firstSavePath = Path.Combine(saveDir, targets[0]);
            if (File.Exists(firstSavePath))
            {
                string recordingsDir = Path.Combine(saveDir, "Parsek", "Recordings");
                Assert.True(Directory.Exists(recordingsDir),
                    $"Expected Parsek/Recordings directory at {recordingsDir}");

                // Expect exactly the synthetic recordings — no orphan .prec files
                // from previous inject runs.
                // Each recording has one .prec, and vessel/ghost snapshots
                // produce at least one _vessel.craft OR _ghost.craft file.
                string[] precFiles = Directory.GetFiles(recordingsDir, "*.prec");
                string[] vesselFiles = Directory.GetFiles(recordingsDir, "*_vessel.craft");
                string[] ghostFiles = Directory.GetFiles(recordingsDir, "*_ghost.craft");
                int expected = writer.V3BuilderCount;
                Assert.True(precFiles.Length == expected,
                    $"Expected exactly {expected} synthetic .prec files, found {precFiles.Length}. " +
                    "Extra files indicate orphan sidecars from a previous inject run — PurgeRecordingSidecars should have removed them.");
                Assert.True(vesselFiles.Length + ghostFiles.Length >= expected,
                    $"Expected at least {expected} synthetic vessel/ghost snapshot files, " +
                    $"found {vesselFiles.Length} _vessel.craft + {ghostFiles.Length} _ghost.craft.");

                // Verify game state sidecar files
                string gameStateDir = Path.Combine(saveDir, "Parsek", "GameState");
                Assert.True(Directory.Exists(gameStateDir),
                    $"Expected Parsek/GameState directory at {gameStateDir}");
                Assert.True(File.Exists(Path.Combine(gameStateDir, "milestones.pgsm")),
                    "Expected milestones.pgsm file");
                Assert.True(File.Exists(Path.Combine(gameStateDir, "events.pgse")),
                    "Expected events.pgse file");
            }
        }

        private static void AddSyntheticGameActions(ScenarioWriter writer, double baseUT)
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;

            // Create a milestone that looks like a typical first flight commit.
            // Events represent career-mode actions: research tech, purchase parts,
            // accept/complete contracts, hire crew, upgrade facility, resource changes.

            string milestoneId = "synthetic-milestone-001";
            double milestoneStart = 0;
            double milestoneEnd = baseUT + 25; // just before first recording

            var events = new List<GameStateEvent>();

            // Tech research
            events.Add(new GameStateEvent
            {
                ut = 100,
                eventType = GameStateEventType.TechResearched,
                key = "basicRocketry",
                detail = "cost=5;parts=solidBooster.sm.v2,solidBooster",
                valueBefore = 5, valueAfter = 0
            });

            // Part purchase
            events.Add(new GameStateEvent
            {
                ut = 110,
                eventType = GameStateEventType.PartPurchased,
                key = "solidBooster.sm.v2",
                detail = "cost=200",
                valueBefore = 24800, valueAfter = 24600
            });

            // Contract accepted
            events.Add(new GameStateEvent
            {
                ut = 200,
                eventType = GameStateEventType.ContractAccepted,
                key = "contract-guid-survey-001",
                detail = "title=Survey Kerbin Shores"
            });

            // Contract completed
            events.Add(new GameStateEvent
            {
                ut = baseUT + 10,
                eventType = GameStateEventType.ContractCompleted,
                key = "contract-guid-survey-001",
                detail = "title=Survey Kerbin Shores"
            });

            // Crew hired
            events.Add(new GameStateEvent
            {
                ut = 300,
                eventType = GameStateEventType.CrewHired,
                key = "Luzor Kerman",
                detail = "trait=Pilot"
            });

            // Facility upgraded
            events.Add(new GameStateEvent
            {
                ut = 500,
                eventType = GameStateEventType.FacilityUpgraded,
                key = "SpaceCenter/LaunchPad",
                detail = "from=0;to=1",
                valueBefore = 0, valueAfter = 1
            });

            // Contract offered (just noise — shows up as "offered")
            events.Add(new GameStateEvent
            {
                ut = 600,
                eventType = GameStateEventType.ContractOffered,
                key = "contract-guid-orbit-001",
                detail = "title=Orbit Kerbin"
            });

            // Another tech
            events.Add(new GameStateEvent
            {
                ut = baseUT + 5,
                eventType = GameStateEventType.TechResearched,
                key = "engineering101",
                detail = "cost=5;parts=structuralPylon",
                valueBefore = 10, valueAfter = 5
            });

            // Resource events (NOT included in milestone — filtered by CreateMilestone,
            // but included in the events file for budget computation)
            var fundsSpent = new GameStateEvent
            {
                ut = 110,
                eventType = GameStateEventType.FundsChanged,
                key = "",
                valueBefore = 25000, valueAfter = 24600
            };
            var fundsEarned = new GameStateEvent
            {
                ut = baseUT + 10,
                eventType = GameStateEventType.FundsChanged,
                key = "",
                valueBefore = 24600, valueAfter = 30000
            };
            var scienceSpent = new GameStateEvent
            {
                ut = 100,
                eventType = GameStateEventType.ScienceChanged,
                key = "",
                valueBefore = 10, valueAfter = 5
            };
            var repGained = new GameStateEvent
            {
                ut = baseUT + 10,
                eventType = GameStateEventType.ReputationChanged,
                key = "",
                valueBefore = 0, valueAfter = 5
            };

            // Build the milestone (only non-resource, non-noise events)
            var milestone = new Milestone
            {
                MilestoneId = milestoneId,
                StartUT = milestoneStart,
                EndUT = milestoneEnd,
                RecordingId = "",
                Events = events,
                Committed = true,
                LastReplayedEventIndex = 3 // first 4 events replayed (tech, part, accept, complete)
            };

            writer.WithMilestoneEpoch(0);
            writer.AddMilestone(milestone);

            // Add ALL events to the events file (including resource events)
            foreach (var e in events)
                writer.AddGameStateEvent(e);
            writer.AddGameStateEvent(fundsSpent);
            writer.AddGameStateEvent(fundsEarned);
            writer.AddGameStateEvent(scienceSpent);
            writer.AddGameStateEvent(repGained);
        }

        #endregion

        #region Tree Recording Builders (E1-E3)

        /// <summary>
        /// E1: Simple Undock Tree — root recording splits into two children.
        /// Root is a composite vessel (pod + SRB), active child continues in orbit,
        /// background child has orbit segment data only.
        /// Time: baseUT+270 to baseUT+390.
        /// </summary>
        internal static ConfigNode SimpleUndockTree(double baseUT = 0)
        {
            double t0 = baseUT + 270;
            double tSplit = baseUT + 330;
            double tEnd = baseUT + 390;
            string treeId = "tree-undock-e1";
            string rootId = "e1-root";
            string childActiveId = "e1-child-active";
            string childBgId = "e1-child-bg";

            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = "Undock Test Tree",
                RootRecordingId = rootId,
                ActiveRecordingId = childActiveId,
                // Phase F: PreTreeFunds / DeltaFunds / ResourcesApplied removed —
                // ledger drives funds/science/reputation; tree-level delta gone.
            };

            // Root: composite vessel on pad, runs from t0 to tSplit
            tree.Recordings[rootId] = new Recording
            {
                RecordingId = rootId,
                TreeId = treeId,
                VesselName = "Undock Root",
                VesselPersistentId = 5001,
                ChildBranchPointId = "e1-bp1",
                ExplicitStartUT = t0,
                ExplicitEndUT = tSplit,
                TerminalStateValue = null
            };

            // Active child: upper stage, continues orbiting
            tree.Recordings[childActiveId] = new Recording
            {
                RecordingId = childActiveId,
                TreeId = treeId,
                VesselName = "Undock Upper Stage",
                VesselPersistentId = 5002,
                ParentBranchPointId = "e1-bp1",
                ExplicitStartUT = tSplit,
                ExplicitEndUT = tEnd,
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000,
                TerminalOrbitEccentricity = 0.001,
                TerminalOrbitInclination = 28.5,
                TerminalOrbitEpoch = tEnd,
                VesselSnapshot = VesselSnapshotBuilder.CrewedShip("Undock Upper Stage", "Valentina Kerman", 5002)
                    .AsOrbiting(700000, 0.001, 28.5, epoch: tEnd)
                    .Build()
            };

            // Background child: lower stage (orbit segment only, no snapshot, destroyed)
            tree.Recordings[childBgId] = new Recording
            {
                RecordingId = childBgId,
                TreeId = treeId,
                VesselName = "Undock Lower Stage",
                VesselPersistentId = 5003,
                ParentBranchPointId = "e1-bp1",
                ExplicitStartUT = tSplit,
                ExplicitEndUT = tEnd,
                TerminalStateValue = TerminalState.Destroyed,
                VesselSnapshot = null
            };

            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "e1-bp1",
                UT = tSplit,
                Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { rootId },
                ChildRecordingIds = new List<string> { childActiveId, childBgId }
            });

            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            return node;
        }

        /// <summary>
        /// E2: EVA Tree — vessel on pad, EVA kerbal walks, vessel continues recording.
        /// Time: baseUT+390 to baseUT+480.
        /// </summary>
        internal static ConfigNode EvaTree(double baseUT = 0)
        {
            double t0 = baseUT + 390;
            double tEva = baseUT + 420;
            double tEnd = baseUT + 480;
            string treeId = "tree-eva-e2";
            string rootId = "e2-root";
            string vesselContinueId = "e2-vessel";
            string evaChildId = "e2-eva";

            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = "EVA Test Tree",
                RootRecordingId = rootId,
                ActiveRecordingId = evaChildId,
                // Phase F: legacy resource fields removed.
            };

            // Root: vessel on pad, runs from t0 to tEva
            tree.Recordings[rootId] = new Recording
            {
                RecordingId = rootId,
                TreeId = treeId,
                VesselName = "EVA Root Vessel",
                VesselPersistentId = 6001,
                ChildBranchPointId = "e2-bp1",
                ExplicitStartUT = t0,
                ExplicitEndUT = tEva,
                TerminalStateValue = null
            };

            // Vessel continues after EVA
            tree.Recordings[vesselContinueId] = new Recording
            {
                RecordingId = vesselContinueId,
                TreeId = treeId,
                VesselName = "EVA Root Vessel",
                VesselPersistentId = 6001,
                ParentBranchPointId = "e2-bp1",
                ExplicitStartUT = tEva,
                ExplicitEndUT = tEnd,
                TerminalStateValue = TerminalState.Landed,
                TerminalPosition = new SurfacePosition
                {
                    body = "Kerbin",
                    latitude = -0.0972,
                    longitude = -74.5575,
                    altitude = 75.0,
                    situation = SurfaceSituation.Landed
                },
                VesselSnapshot = VesselSnapshotBuilder.CrewedShip("EVA Root Vessel", "Bill Kerman", 6001)
                    .AsLanded(-0.0972, -74.5575, 75.0)
                    .Build()
            };

            // EVA kerbal walks around
            tree.Recordings[evaChildId] = new Recording
            {
                RecordingId = evaChildId,
                TreeId = treeId,
                VesselName = "Jebediah Kerman",
                VesselPersistentId = 6002,
                ParentBranchPointId = "e2-bp1",
                EvaCrewName = "Jebediah Kerman",
                ExplicitStartUT = tEva,
                ExplicitEndUT = tEnd,
                TerminalStateValue = TerminalState.Landed,
                TerminalPosition = new SurfacePosition
                {
                    body = "Kerbin",
                    latitude = -0.0975,
                    longitude = -74.5570,
                    altitude = 75.0,
                    situation = SurfaceSituation.Landed
                }
            };

            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "e2-bp1",
                UT = tEva,
                Type = BranchPointType.EVA,
                ParentRecordingIds = new List<string> { rootId },
                ChildRecordingIds = new List<string> { vesselContinueId, evaChildId }
            });

            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            return node;
        }

        /// <summary>
        /// E3: Destruction Tree — root splits into two children, one orbiting (spawnable)
        /// and one destroyed (not spawnable).
        /// Time: baseUT+480 to baseUT+570.
        /// </summary>
        internal static ConfigNode DestructionTree(double baseUT = 0)
        {
            double t0 = baseUT + 480;
            double tSplit = baseUT + 510;
            double tDestroyed = baseUT + 540;
            double tEnd = baseUT + 570;
            string treeId = "tree-dest-e3";
            string rootId = "e3-root";
            string childOrbitId = "e3-child-orbit";
            string childDestroyedId = "e3-child-destroyed";

            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = "Destruction Test Tree",
                RootRecordingId = rootId,
                ActiveRecordingId = childOrbitId,
                // Phase F: legacy resource fields removed.
            };

            // Root: vessel flies, splits at tSplit
            tree.Recordings[rootId] = new Recording
            {
                RecordingId = rootId,
                TreeId = treeId,
                VesselName = "Destruction Root",
                VesselPersistentId = 7001,
                ChildBranchPointId = "e3-bp1",
                ExplicitStartUT = t0,
                ExplicitEndUT = tSplit,
                TerminalStateValue = null
            };

            // Child A: continues orbiting (spawnable)
            tree.Recordings[childOrbitId] = new Recording
            {
                RecordingId = childOrbitId,
                TreeId = treeId,
                VesselName = "Surviving Capsule",
                VesselPersistentId = 7002,
                ParentBranchPointId = "e3-bp1",
                ExplicitStartUT = tSplit,
                ExplicitEndUT = tEnd,
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000,
                TerminalOrbitEccentricity = 0.005,
                TerminalOrbitInclination = 15.0,
                TerminalOrbitEpoch = tEnd,
                VesselSnapshot = VesselSnapshotBuilder.CrewedShip("Surviving Capsule", "Bob Kerman", 7002)
                    .AsOrbiting(700000, 0.005, 15.0, epoch: tEnd)
                    .Build()
            };

            // Child B: destroyed at tDestroyed (not spawnable)
            tree.Recordings[childDestroyedId] = new Recording
            {
                RecordingId = childDestroyedId,
                TreeId = treeId,
                VesselName = "Destroyed Booster",
                VesselPersistentId = 7003,
                ParentBranchPointId = "e3-bp1",
                ExplicitStartUT = tSplit,
                ExplicitEndUT = tDestroyed,
                TerminalStateValue = TerminalState.Destroyed,
                VesselSnapshot = null,
                VesselDestroyed = true
            };

            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "e3-bp1",
                UT = tSplit,
                Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { rootId },
                ChildRecordingIds = new List<string> { childOrbitId, childDestroyedId }
            });

            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            return node;
        }

        #endregion

        #region Ghost Chain Tree Builders (Phase 6)

        /// <summary>
        /// Scenario A (R0): Station Alpha — pre-existing orbiting station (PID=8001).
        /// Provides the target vessel for docking chain tests.
        /// Time: baseUT+2 to baseUT+4 (early, so station exists before docking recordings start).
        /// </summary>
        internal static ConfigNode StationR0Tree(double baseUT = 0)
        {
            double t0 = baseUT + 2;
            double tEnd = baseUT + 4;
            string treeId = "tree-station-r0";
            string rootId = "gc-station-r0";

            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = "Station Alpha",
                RootRecordingId = rootId
            };

            tree.Recordings[rootId] = new Recording
            {
                RecordingId = rootId,
                TreeId = treeId,
                VesselName = "Station Alpha",
                VesselPersistentId = 8001,
                ExplicitStartUT = t0,
                ExplicitEndUT = tEnd,
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000,
                TerminalOrbitEccentricity = 0.001,
                TerminalOrbitInclination = 0,
                TerminalOrbitLAN = 0,
                TerminalOrbitArgumentOfPeriapsis = 0,
                TerminalOrbitMeanAnomalyAtEpoch = 0,
                TerminalOrbitEpoch = tEnd,
                RecordingGroups = new List<string> { "Ghost Chain Tests" },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Station Alpha", pid: 8001)
                    .AsOrbiting(700000, 0.001, 0, epoch: tEnd)
                    .Build()
            };

            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            return node;
        }

        /// <summary>
        /// Scenario A (R1): Docking Vessel A (PID=8002) launches and docks to Station Alpha (PID=8001).
        /// The Dock branch point with TargetVesselPersistentId=8001 triggers the ghost chain walker.
        /// Time: baseUT+5 to baseUT+15 (starts shortly after save load).
        /// </summary>
        internal static ConfigNode StationDockingChainTree(double baseUT = 0)
        {
            double t0 = baseUT + 5;
            double tDock = baseUT + 10;
            double tEnd = baseUT + 15;
            string treeId = "tree-dock-r1";
            string rootId = "dock-r1-root";
            string mergedId = "dock-r1-merged";

            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = "Station Docking Chain",
                RootRecordingId = rootId
            };

            // Root: docking vessel approaches station
            tree.Recordings[rootId] = new Recording
            {
                RecordingId = rootId,
                TreeId = treeId,
                VesselName = "Docking Vessel A",
                VesselPersistentId = 8002,
                ChildBranchPointId = "dock-r1-bp1",
                ExplicitStartUT = t0,
                ExplicitEndUT = tDock,
                RecordingGroups = new List<string> { "Ghost Chain Tests" }
            };

            // Merged: combined vessel continues orbiting as Station Alpha (PID=8001)
            tree.Recordings[mergedId] = new Recording
            {
                RecordingId = mergedId,
                TreeId = treeId,
                VesselName = "Station Alpha",
                VesselPersistentId = 8001,
                ParentBranchPointId = "dock-r1-bp1",
                ExplicitStartUT = tDock,
                ExplicitEndUT = tEnd,
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000,
                TerminalOrbitEccentricity = 0.001,
                TerminalOrbitInclination = 0,
                TerminalOrbitLAN = 0,
                TerminalOrbitArgumentOfPeriapsis = 0,
                TerminalOrbitMeanAnomalyAtEpoch = 0,
                TerminalOrbitEpoch = tEnd,
                RecordingGroups = new List<string> { "Ghost Chain Tests" },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Station Alpha", pid: 8001)
                    .AsOrbiting(700000, 0.001, 0, epoch: tEnd)
                    .Build()
            };

            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "dock-r1-bp1",
                UT = tDock,
                Type = BranchPointType.Dock,
                TargetVesselPersistentId = 8001,
                MergeCause = "DOCK",
                ParentRecordingIds = new List<string> { rootId },
                ChildRecordingIds = new List<string> { mergedId }
            });

            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            return node;
        }

        /// <summary>
        /// Scenario B: Docking Vessel B (PID=8003) docks to the R1 merged product (PID=8001).
        /// Cross-tree chain: both R1's merged and R2's target share PID=8001.
        /// Time: baseUT+16 to baseUT+25 (follows Scenario A).
        /// </summary>
        internal static ConfigNode CrossTreeDockingChainTree(double baseUT = 0)
        {
            double t0 = baseUT + 16;
            double tDock = baseUT + 20;
            double tEnd = baseUT + 25;
            string treeId = "tree-dock-r2";
            string rootId = "dock-r2-root";
            string mergedId = "dock-r2-merged";

            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = "Cross-Tree Docking Chain",
                RootRecordingId = rootId
            };

            tree.Recordings[rootId] = new Recording
            {
                RecordingId = rootId,
                TreeId = treeId,
                VesselName = "Docking Vessel B",
                VesselPersistentId = 8003,
                ChildBranchPointId = "dock-r2-bp1",
                ExplicitStartUT = t0,
                ExplicitEndUT = tDock,
                RecordingGroups = new List<string> { "Ghost Chain Tests" }
            };

            tree.Recordings[mergedId] = new Recording
            {
                RecordingId = mergedId,
                TreeId = treeId,
                VesselName = "Station Alpha",
                VesselPersistentId = 8001,
                ParentBranchPointId = "dock-r2-bp1",
                ExplicitStartUT = tDock,
                ExplicitEndUT = tEnd,
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Kerbin",
                TerminalOrbitSemiMajorAxis = 700000,
                TerminalOrbitEccentricity = 0.001,
                TerminalOrbitInclination = 0,
                TerminalOrbitLAN = 0,
                TerminalOrbitArgumentOfPeriapsis = 0,
                TerminalOrbitMeanAnomalyAtEpoch = 0,
                TerminalOrbitEpoch = tEnd,
                RecordingGroups = new List<string> { "Ghost Chain Tests" },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Station Alpha", pid: 8001)
                    .AsOrbiting(700000, 0.001, 0, epoch: tEnd)
                    .Build()
            };

            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "dock-r2-bp1",
                UT = tDock,
                Type = BranchPointType.Dock,
                TargetVesselPersistentId = 8001,
                MergeCause = "DOCK",
                ParentRecordingIds = new List<string> { rootId },
                ChildRecordingIds = new List<string> { mergedId }
            });

            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            return node;
        }

        /// <summary>
        /// Scenario C (R0): Pad Service Rig — pre-existing vessel landed at KSC pad area (PID=8005).
        /// Time: baseUT+2 to baseUT+4 (early, so pad rig exists before collision recording).
        /// </summary>
        internal static ConfigNode PadRigR0Tree(double baseUT = 0)
        {
            double t0 = baseUT + 2;
            double tEnd = baseUT + 4;
            string treeId = "tree-pad-rig-r0";
            string rootId = "gc-pad-rig-r0";

            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = "Pad Service Rig",
                RootRecordingId = rootId
            };

            tree.Recordings[rootId] = new Recording
            {
                RecordingId = rootId,
                TreeId = treeId,
                VesselName = "Pad Service Rig",
                VesselPersistentId = 8005,
                ExplicitStartUT = t0,
                ExplicitEndUT = tEnd,
                TerminalStateValue = TerminalState.Landed,
                TerminalPosition = new SurfacePosition
                {
                    body = "Kerbin",
                    latitude = -0.0972,
                    longitude = -74.5576,
                    altitude = 70.0,
                    situation = SurfaceSituation.Landed
                },
                TerrainHeightAtEnd = 65.0,
                RecordingGroups = new List<string> { "Ghost Chain Tests" },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Pad Service Rig", pid: 8005)
                    .AsLanded(-0.0972, -74.5576, 70.0)
                    .Build()
            };

            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            return node;
        }

        /// <summary>
        /// Scenario C (R1): Collision Probe (PID=8004) docks to Pad Service Rig (PID=8005).
        /// Tests ghost chain spawn near the KSC pad with potential collision.
        /// Time: baseUT+26 to baseUT+35 (follows Scenario B).
        /// </summary>
        internal static ConfigNode SpawnCollisionChainTree(double baseUT = 0)
        {
            double t0 = baseUT + 26;
            double tDock = baseUT + 30;
            double tEnd = baseUT + 35;
            string treeId = "tree-collision-r1";
            string rootId = "collision-r1-root";
            string mergedId = "collision-r1-merged";

            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = "Collision Dock Chain",
                RootRecordingId = rootId
            };

            tree.Recordings[rootId] = new Recording
            {
                RecordingId = rootId,
                TreeId = treeId,
                VesselName = "Collision Probe",
                VesselPersistentId = 8004,
                ChildBranchPointId = "collision-r1-bp1",
                ExplicitStartUT = t0,
                ExplicitEndUT = tDock,
                RecordingGroups = new List<string> { "Ghost Chain Tests" }
            };

            tree.Recordings[mergedId] = new Recording
            {
                RecordingId = mergedId,
                TreeId = treeId,
                VesselName = "Pad Service Rig",
                VesselPersistentId = 8005,
                ParentBranchPointId = "collision-r1-bp1",
                ExplicitStartUT = tDock,
                ExplicitEndUT = tEnd,
                TerminalStateValue = TerminalState.Landed,
                TerminalPosition = new SurfacePosition
                {
                    body = "Kerbin",
                    latitude = -0.0972,
                    longitude = -74.5576,
                    altitude = 70.0,
                    situation = SurfaceSituation.Landed
                },
                TerrainHeightAtEnd = 65.0,
                RecordingGroups = new List<string> { "Ghost Chain Tests" },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Pad Service Rig", pid: 8005)
                    .AsLanded(-0.0972, -74.5576, 70.0)
                    .Build()
            };

            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "collision-r1-bp1",
                UT = tDock,
                Type = BranchPointType.Dock,
                TargetVesselPersistentId = 8005,
                MergeCause = "DOCK",
                ParentRecordingIds = new List<string> { rootId },
                ChildRecordingIds = new List<string> { mergedId }
            });

            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            return node;
        }

        /// <summary>
        /// Scenario D (R0): KSC Surface Base — pre-existing vessel landed at flat area near VAB (PID=8006).
        /// Time: baseUT+2 to baseUT+4 (early, so base exists before rover recording).
        /// </summary>
        internal static ConfigNode SurfaceBaseR0Tree(double baseUT = 0)
        {
            double t0 = baseUT + 2;
            double tEnd = baseUT + 4;
            string treeId = "tree-surface-base-r0";
            string rootId = "gc-surface-base-r0";

            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = "KSC Surface Base",
                RootRecordingId = rootId
            };

            tree.Recordings[rootId] = new Recording
            {
                RecordingId = rootId,
                TreeId = treeId,
                VesselName = "KSC Surface Base",
                VesselPersistentId = 8006,
                ExplicitStartUT = t0,
                ExplicitEndUT = tEnd,
                TerminalStateValue = TerminalState.Landed,
                TerminalPosition = new SurfacePosition
                {
                    body = "Kerbin",
                    latitude = -0.0465,
                    longitude = -74.6100,
                    altitude = 69.0,
                    situation = SurfaceSituation.Landed
                },
                TerrainHeightAtEnd = 65.0,
                RecordingGroups = new List<string> { "Ghost Chain Tests" },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("KSC Surface Base", pid: 8006)
                    .AsLanded(-0.0465, -74.6100, 69.0)
                    .Build()
            };

            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            return node;
        }

        /// <summary>
        /// Scenario D (R1): Service Rover (PID=8007) docks to KSC Surface Base (PID=8006).
        /// Tests surface ghost chain with terrain height correction.
        /// Time: baseUT+36 to baseUT+45 (follows Scenario C).
        /// </summary>
        internal static ConfigNode SurfaceGhostChainTree(double baseUT = 0)
        {
            double t0 = baseUT + 36;
            double tDock = baseUT + 40;
            double tEnd = baseUT + 45;
            string treeId = "tree-surface-dock-r1";
            string rootId = "surface-dock-r1-root";
            string mergedId = "surface-dock-r1-merged";

            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = "Surface Ghost Chain",
                RootRecordingId = rootId
            };

            tree.Recordings[rootId] = new Recording
            {
                RecordingId = rootId,
                TreeId = treeId,
                VesselName = "Service Rover",
                VesselPersistentId = 8007,
                ChildBranchPointId = "surface-dock-r1-bp1",
                ExplicitStartUT = t0,
                ExplicitEndUT = tDock,
                RecordingGroups = new List<string> { "Ghost Chain Tests" }
            };

            tree.Recordings[mergedId] = new Recording
            {
                RecordingId = mergedId,
                TreeId = treeId,
                VesselName = "KSC Surface Base",
                VesselPersistentId = 8006,
                ParentBranchPointId = "surface-dock-r1-bp1",
                ExplicitStartUT = tDock,
                ExplicitEndUT = tEnd,
                TerminalStateValue = TerminalState.Landed,
                TerminalPosition = new SurfacePosition
                {
                    body = "Kerbin",
                    latitude = -0.0465,
                    longitude = -74.6100,
                    altitude = 69.0,
                    situation = SurfaceSituation.Landed
                },
                TerrainHeightAtEnd = 65.0,
                RecordingGroups = new List<string> { "Ghost Chain Tests" },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("KSC Surface Base", pid: 8006)
                    .AsLanded(-0.0465, -74.6100, 69.0)
                    .Build()
            };

            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "surface-dock-r1-bp1",
                UT = tDock,
                Type = BranchPointType.Dock,
                TargetVesselPersistentId = 8006,
                MergeCause = "DOCK",
                ParentRecordingIds = new List<string> { rootId },
                ChildRecordingIds = new List<string> { mergedId }
            });

            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            return node;
        }

        /// <summary>
        /// M2 synthetic drill-run tree (plan Phase 6 step 3): an undocked-start
        /// Minmus mining run whose 120 harvested Ore is fully witnessed by TWO
        /// harvest windows on the root leg, delivering 100 Ore through one
        /// completed dock window. Both legs carry COMPLETE run cargo manifests,
        /// so the M2 gain check engages and the tree analyzes Eligible as a
        /// harvest-origin route - the analysis / near-miss / route-create path
        /// can be eyeballed in the Logistics window, and
        /// <c>LogisticsHarvestRuntimeTests.HarvestRoute_AnalyzesEligible_FromSyntheticRecording</c>
        /// pins the verdict in-game with no live converters. Values mirror the
        /// xUnit fixture (`RouteAnalysisEngineTests.BuildDrillRunTree`); the
        /// tree id is hard-coded in the in-game test (assemblies cannot share
        /// the constant) - keep them in sync.
        /// </summary>
        internal static ConfigNode DrillHarvestRouteTree(double baseUT = 0)
        {
            double t0 = baseUT + 500;
            double tDock = t0 + 500;
            double tEnd = tDock + 100;
            string treeId = "tree-drill-harvest-m2";
            string rootId = "m2-drill-root";
            string mergedId = "m2-drill-dock";
            const uint transportPartPid = 93001;
            const uint colonyPartPid = 93002;
            const uint colonyVesselPid = 9400;
            const double minmusLat = 0.7;
            const double minmusLon = 30.0;
            const double minmusAlt = 5.0;

            Dictionary<string, ResourceAmount> Ore(double amount) =>
                new Dictionary<string, ResourceAmount>
                {
                    ["Ore"] = new ResourceAmount { amount = amount, maxAmount = 1000.0 }
                };

            RouteHarvestWindow HarvestWindow(double startUT, double endUT, double startOre, double endOre) =>
                new RouteHarvestWindow
                {
                    WindowId = "m2-drill-hw-" + startUT.ToString("R", CultureInfo.InvariantCulture),
                    StartUT = startUT,
                    EndUT = endUT,
                    StartTransportResources = Ore(startOre),
                    EndTransportResources = Ore(endOre),
                    ActiveConverters = new List<string>
                    {
                        transportPartPid.ToString(CultureInfo.InvariantCulture)
                            + ":ModuleResourceHarvester:Surface Harvester"
                    },
                    BodyName = "Minmus",
                    Latitude = minmusLat,
                    Longitude = minmusLon,
                    Altitude = minmusAlt,
                    SituationAtOpen = 1 // Vessel.Situations.LANDED
                };

            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = "Minmus Drill Run",
                RootRecordingId = rootId
            };

            // Root: the transport drills 120 Ore across two witnessed windows
            // (0 -> 80, 80 -> 120) before docking at the colony. Undocked
            // start (no KSC launch-site fields, no start-docked proof) - the
            // full harvest coverage is what admits it as a harvest origin.
            tree.Recordings[rootId] = new Recording
            {
                RecordingId = rootId,
                TreeId = treeId,
                VesselName = "Minmus Drill Run",
                VesselPersistentId = 9301,
                ChildBranchPointId = "m2-drill-bp",
                ExplicitStartUT = t0,
                ExplicitEndUT = tDock,
                RecordingGroups = new List<string> { "Synthetic" },
                RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint> { transportPartPid },
                    StartTransportResources = Ore(0.0),
                    EndTransportResources = Ore(120.0),
                    EndCaptured = true
                },
                RouteHarvestWindows = new List<RouteHarvestWindow>
                {
                    HarvestWindow(t0 + 50, t0 + 200, 0.0, 80.0),
                    HarvestWindow(t0 + 250, t0 + 400, 80.0, 120.0)
                },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Minmus Drill Run", pid: 9301)
                    .AsLanded(minmusLat, minmusLon, minmusAlt)
                    .Build()
            };

            // Dock-merged child: carries the completed delivery window (dock
            // with 120 Ore aboard, undock with 20 -> 100 delivered to the
            // colony). The merged-stack run manifest spans both pid scopes;
            // deliveries are internal to the stack so start == end.
            tree.Recordings[mergedId] = new Recording
            {
                RecordingId = mergedId,
                TreeId = treeId,
                VesselName = "Minmus Drill Run Docked",
                VesselPersistentId = 9302,
                ParentBranchPointId = "m2-drill-bp",
                ExplicitStartUT = tDock,
                ExplicitEndUT = tEnd,
                RecordingGroups = new List<string> { "Synthetic" },
                RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint> { transportPartPid, colonyPartPid },
                    StartTransportResources = Ore(120.0),
                    EndTransportResources = Ore(120.0),
                    EndCaptured = true
                },
                RouteConnectionWindows = new List<RouteConnectionWindow>
                {
                    new RouteConnectionWindow
                    {
                        WindowId = "m2-drill-delivery",
                        DockUT = tDock,
                        UndockUT = tEnd,
                        TransferTargetVesselPid = colonyVesselPid,
                        TransferKind = RouteConnectionKind.DockingPort,
                        TransportPartPersistentIds = new List<uint> { transportPartPid },
                        EndpointPartPersistentIds = new List<uint> { colonyPartPid },
                        DockTransportResources = Ore(120.0),
                        UndockTransportResources = Ore(20.0),
                        DockEndpointResources = Ore(0.0),
                        UndockEndpointResources = Ore(100.0),
                        EndpointAtDock = new RouteEndpoint
                        {
                            VesselPersistentId = colonyVesselPid,
                            BodyName = "Minmus",
                            Latitude = minmusLat,
                            Longitude = minmusLon + 0.05,
                            Altitude = minmusAlt,
                            IsSurface = true
                        },
                        TransferEndpointSituation = 1 // Vessel.Situations.LANDED
                    }
                },
                TerminalStateValue = TerminalState.Landed,
                TerminalPosition = new SurfacePosition
                {
                    body = "Minmus",
                    latitude = minmusLat,
                    longitude = minmusLon + 0.05,
                    altitude = minmusAlt,
                    situation = SurfaceSituation.Landed
                },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Minmus Drill Run Docked", pid: 9302)
                    .AsLanded(minmusLat, minmusLon + 0.05, minmusAlt)
                    .Build()
            };

            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "m2-drill-bp",
                UT = tDock,
                Type = BranchPointType.Dock,
                TargetVesselPersistentId = colonyVesselPid,
                MergeCause = "DOCK",
                ParentRecordingIds = new List<string> { rootId },
                ChildRecordingIds = new List<string> { mergedId }
            });

            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            return node;
        }

        /// <summary>
        /// M4a (Phase A5) synthetic MULTI-STOP DELIVERY route tree so the
        /// end-to-end inject path exercises a TWO-WINDOW delivery route (plan
        /// `docs/dev/plan-logistics-m4-shape-generality.md` Phase A5, gameplay
        /// grounding 5.1: KSC launch -> Base A deliver -> continue -> Base B
        /// deliver -> tail home). A multi-window route is several dock-merged child
        /// recordings across one tree, ONE <see cref="RouteConnectionWindow"/> each
        /// (plan §2 finding), so this mirrors the single-window
        /// <see cref="DrillHarvestRouteTree"/> shape but with TWO dock-merge
        /// branch points, each child carrying its own delivery window.
        ///
        /// <para>The transport launches from KSC with both deliveries aboard (LF
        /// for Base A, Monopropellant for Base B), docks at Base A and delivers
        /// 150 LF, undocks and continues, docks at Base B and delivers 200 MP,
        /// then undocks and flies the tail home. The analysis path now accepts +
        /// orders both windows (A1), RouteBuilder builds two stops (A2), and the
        /// orchestrator fires delivery at each recorded dock phase (A3); the render
        /// end-trims at the last dock and never spawns a real vessel (A4). This row
        /// makes the whole multi-stop pipeline eyeballable from a fresh inject.</para>
        /// </summary>
        internal static ConfigNode MultiStopDeliveryRouteTree(double baseUT = 0)
        {
            double tLaunch = baseUT + 500;
            double tDockA = tLaunch + 500;   // dock at Base A
            double tUndockA = tDockA + 100;  // undock from Base A, continue to B
            double tDockB = tUndockA + 400;  // dock at Base B (the LAST dock)
            double tUndockB = tDockB + 100;  // undock from Base B, fly home
            double tEnd = tUndockB + 200;
            const string treeId = "tree-multistop-delivery-m4";
            const string rootId = "m4-ms-launch";
            const string dockedAId = "m4-ms-dockedA";
            const string midId = "m4-ms-midA2B";
            const string dockedBId = "m4-ms-dockedB";
            const string tailId = "m4-ms-tail";
            const uint transportPartPid = 94001;
            const uint baseAVesselPid = 9500;
            const uint baseAPartPid = 95001;
            const uint baseBVesselPid = 9600;
            const uint baseBPartPid = 96001;
            const double munLat = 0.3;
            const double munLonA = 60.0;
            const double munLonB = 61.0;
            const double munAlt = 8.0;

            Dictionary<string, ResourceAmount> Lf(double amount) =>
                new Dictionary<string, ResourceAmount>
                {
                    ["LiquidFuel"] = new ResourceAmount { amount = amount, maxAmount = 600.0 }
                };

            // Transport carries 150 LF (for Base A) + 200 MP (for Base B) at launch.
            Dictionary<string, ResourceAmount> TransportAtLaunch() =>
                new Dictionary<string, ResourceAmount>
                {
                    ["LiquidFuel"] = new ResourceAmount { amount = 150.0, maxAmount = 600.0 },
                    ["MonoPropellant"] = new ResourceAmount { amount = 200.0, maxAmount = 400.0 }
                };

            // Aboard the transport between A and B: LF delivered, MP still aboard.
            Dictionary<string, ResourceAmount> TransportAfterA() =>
                new Dictionary<string, ResourceAmount>
                {
                    ["LiquidFuel"] = new ResourceAmount { amount = 0.0, maxAmount = 600.0 },
                    ["MonoPropellant"] = new ResourceAmount { amount = 200.0, maxAmount = 400.0 }
                };

            // Aboard the transport after B: both delivered.
            Dictionary<string, ResourceAmount> TransportEmpty() =>
                new Dictionary<string, ResourceAmount>
                {
                    ["LiquidFuel"] = new ResourceAmount { amount = 0.0, maxAmount = 600.0 },
                    ["MonoPropellant"] = new ResourceAmount { amount = 0.0, maxAmount = 400.0 }
                };

            Dictionary<string, ResourceAmount> Mp(double amount) =>
                new Dictionary<string, ResourceAmount>
                {
                    ["MonoPropellant"] = new ResourceAmount { amount = amount, maxAmount = 400.0 }
                };

            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = "Mun Two-Base Supply Run",
                RootRecordingId = rootId
            };

            // Root: KSC launch -> approach Base A. Carries the full launch manifest.
            tree.Recordings[rootId] = new Recording
            {
                RecordingId = rootId,
                TreeId = treeId,
                VesselName = "Mun Two-Base Supply Run",
                VesselPersistentId = 9401,
                ChildBranchPointId = "m4-ms-dockA-bp",
                ExplicitStartUT = tLaunch,
                ExplicitEndUT = tDockA,
                RecordingGroups = new List<string> { "Synthetic" },
                RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint> { transportPartPid },
                    StartTransportResources = TransportAtLaunch(),
                    EndTransportResources = TransportAtLaunch(),
                    EndCaptured = true
                },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Mun Two-Base Supply Run", pid: 9401)
                    .AsLanded(munLat, munLonA - 0.05, munAlt)
                    .Build()
            };

            // Dock-A merged child: deliver 150 LF to Base A (DOCK with 150 LF aboard,
            // UNDOCK with 0). Carries delivery window A.
            tree.Recordings[dockedAId] = new Recording
            {
                RecordingId = dockedAId,
                TreeId = treeId,
                VesselName = "Mun Two-Base Supply Run Docked A",
                VesselPersistentId = 9402,
                ParentBranchPointId = "m4-ms-dockA-bp",
                ChildBranchPointId = "m4-ms-undockA-bp",
                ExplicitStartUT = tDockA,
                ExplicitEndUT = tUndockA,
                RecordingGroups = new List<string> { "Synthetic" },
                RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint> { transportPartPid, baseAPartPid },
                    StartTransportResources = TransportAtLaunch(),
                    EndTransportResources = TransportAtLaunch(),
                    EndCaptured = true
                },
                RouteConnectionWindows = new List<RouteConnectionWindow>
                {
                    new RouteConnectionWindow
                    {
                        WindowId = "m4-ms-delivery-A",
                        DockUT = tDockA,
                        UndockUT = tUndockA,
                        TransferTargetVesselPid = baseAVesselPid,
                        TransferKind = RouteConnectionKind.DockingPort,
                        TransportPartPersistentIds = new List<uint> { transportPartPid },
                        EndpointPartPersistentIds = new List<uint> { baseAPartPid },
                        DockTransportResources = Lf(150.0),
                        UndockTransportResources = Lf(0.0),
                        DockEndpointResources = Lf(0.0),
                        UndockEndpointResources = Lf(150.0),
                        EndpointAtDock = new RouteEndpoint
                        {
                            VesselPersistentId = baseAVesselPid,
                            BodyName = "Mun",
                            Latitude = munLat,
                            Longitude = munLonA,
                            Altitude = munAlt,
                            IsSurface = true
                        },
                        TransferEndpointSituation = 1 // Vessel.Situations.LANDED
                    }
                },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Mun Two-Base Supply Run Docked A", pid: 9402)
                    .AsLanded(munLat, munLonA, munAlt)
                    .Build()
            };

            // Mid leg: undock from Base A and continue to Base B. The transport keeps
            // the 200 MP destined for Base B.
            tree.Recordings[midId] = new Recording
            {
                RecordingId = midId,
                TreeId = treeId,
                VesselName = "Mun Two-Base Supply Run",
                VesselPersistentId = 9403,
                ParentBranchPointId = "m4-ms-undockA-bp",
                ChildBranchPointId = "m4-ms-dockB-bp",
                ExplicitStartUT = tUndockA,
                ExplicitEndUT = tDockB,
                RecordingGroups = new List<string> { "Synthetic" },
                RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint> { transportPartPid },
                    StartTransportResources = TransportAfterA(),
                    EndTransportResources = TransportAfterA(),
                    EndCaptured = true
                },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Mun Two-Base Supply Run", pid: 9403)
                    .AsLanded(munLat, munLonB - 0.05, munAlt)
                    .Build()
            };

            // Dock-B merged child (the LAST dock): deliver 200 MP to Base B (DOCK with
            // 200 MP aboard, UNDOCK with 0). Carries delivery window B.
            tree.Recordings[dockedBId] = new Recording
            {
                RecordingId = dockedBId,
                TreeId = treeId,
                VesselName = "Mun Two-Base Supply Run Docked B",
                VesselPersistentId = 9404,
                ParentBranchPointId = "m4-ms-dockB-bp",
                ChildBranchPointId = "m4-ms-undockB-bp",
                ExplicitStartUT = tDockB,
                ExplicitEndUT = tUndockB,
                RecordingGroups = new List<string> { "Synthetic" },
                RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint> { transportPartPid, baseBPartPid },
                    StartTransportResources = TransportAfterA(),
                    EndTransportResources = TransportAfterA(),
                    EndCaptured = true
                },
                RouteConnectionWindows = new List<RouteConnectionWindow>
                {
                    new RouteConnectionWindow
                    {
                        WindowId = "m4-ms-delivery-B",
                        DockUT = tDockB,
                        UndockUT = tUndockB,
                        TransferTargetVesselPid = baseBVesselPid,
                        TransferKind = RouteConnectionKind.DockingPort,
                        TransportPartPersistentIds = new List<uint> { transportPartPid },
                        EndpointPartPersistentIds = new List<uint> { baseBPartPid },
                        DockTransportResources = Mp(200.0),
                        UndockTransportResources = Mp(0.0),
                        DockEndpointResources = Mp(0.0),
                        UndockEndpointResources = Mp(200.0),
                        EndpointAtDock = new RouteEndpoint
                        {
                            VesselPersistentId = baseBVesselPid,
                            BodyName = "Mun",
                            Latitude = munLat,
                            Longitude = munLonB,
                            Altitude = munAlt,
                            IsSurface = true
                        },
                        TransferEndpointSituation = 1 // Vessel.Situations.LANDED
                    }
                },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Mun Two-Base Supply Run Docked B", pid: 9404)
                    .AsLanded(munLat, munLonB, munAlt)
                    .Build()
            };

            // Tail: undock from Base B and fly home (the post-last-dock tail the
            // route render end-trims away; it never spawns a real vessel).
            tree.Recordings[tailId] = new Recording
            {
                RecordingId = tailId,
                TreeId = treeId,
                VesselName = "Mun Two-Base Supply Run",
                VesselPersistentId = 9405,
                ParentBranchPointId = "m4-ms-undockB-bp",
                ExplicitStartUT = tUndockB,
                ExplicitEndUT = tEnd,
                RecordingGroups = new List<string> { "Synthetic" },
                RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint> { transportPartPid },
                    StartTransportResources = TransportEmpty(),
                    EndTransportResources = TransportEmpty(),
                    EndCaptured = true
                },
                TerminalStateValue = TerminalState.Landed,
                TerminalPosition = new SurfacePosition
                {
                    body = "Mun",
                    latitude = munLat,
                    longitude = munLonB - 0.1,
                    altitude = munAlt,
                    situation = SurfaceSituation.Landed
                },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Mun Two-Base Supply Run", pid: 9405)
                    .AsLanded(munLat, munLonB - 0.1, munAlt)
                    .Build()
            };

            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "m4-ms-dockA-bp",
                UT = tDockA,
                Type = BranchPointType.Dock,
                TargetVesselPersistentId = baseAVesselPid,
                MergeCause = "DOCK",
                ParentRecordingIds = new List<string> { rootId },
                ChildRecordingIds = new List<string> { dockedAId }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "m4-ms-undockA-bp",
                UT = tUndockA,
                Type = BranchPointType.Undock,
                SplitCause = "UNDOCK",
                ParentRecordingIds = new List<string> { dockedAId },
                ChildRecordingIds = new List<string> { midId }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "m4-ms-dockB-bp",
                UT = tDockB,
                Type = BranchPointType.Dock,
                TargetVesselPersistentId = baseBVesselPid,
                MergeCause = "DOCK",
                ParentRecordingIds = new List<string> { midId },
                ChildRecordingIds = new List<string> { dockedBId }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "m4-ms-undockB-bp",
                UT = tUndockB,
                Type = BranchPointType.Undock,
                SplitCause = "UNDOCK",
                ParentRecordingIds = new List<string> { dockedBId },
                ChildRecordingIds = new List<string> { tailId }
            });

            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            return node;
        }

        /// <summary>
        /// M4b synthetic MULTI-ORIGIN consolidation tree (gameplay grounding 5.3):
        /// a transport launches, docks at Depot A and LOADS 100 ore (a pickup
        /// window), undocks, docks at Depot B and LOADS 200 ore, undocks, docks at
        /// the orbital station and DELIVERS the consolidated 300 ore (the LAST
        /// dock), undocks. Two PICKUP windows (sign-flip of delivery: the endpoint
        /// LOSES cargo, the transport GAINS it - <c>endpointLoss = DockEndpoint -
        /// UndockEndpoint</c>, <c>transportGain = UndockTransport - DockTransport</c>)
        /// + one DELIVERY window, so the inject path exercises a multi-origin route
        /// end-to-end (N loaded windows + the all-or-nothing source gate + the
        /// per-window source debit firing become eyeballable in-game). Flow closes:
        /// launched 0 + loaded (100 + 200) + harvested 0 - delivered 300 - residual 0
        /// = 0. Uses Ore so the consolidation reads naturally; Ore is a stock-defined
        /// routable resource. Mirrors how <see cref="MultiStopDeliveryRouteTree"/>
        /// was built (run manifests on every active-stop leg; a tail the route render
        /// end-trims away).
        /// </summary>
        internal static ConfigNode MultiOriginConsolidationRouteTree(double baseUT = 0)
        {
            double tLaunch = baseUT + 500;
            double tDockA = tLaunch + 400;    // load at Depot A
            double tUndockA = tDockA + 100;   // undock from Depot A, continue to B
            double tDockB = tUndockA + 400;   // load at Depot B
            double tUndockB = tDockB + 100;   // undock from Depot B, continue to station
            double tDockS = tUndockB + 400;   // deliver at the station (the LAST dock)
            double tUndockS = tDockS + 100;   // undock from the station, fly home
            double tEnd = tUndockS + 200;
            const string treeId = "tree-multiorigin-consolidation-m4";
            const string rootId = "m4-mo-launch";
            const string dockedAId = "m4-mo-dockedA";
            const string midA2BId = "m4-mo-midA2B";
            const string dockedBId = "m4-mo-dockedB";
            const string midB2SId = "m4-mo-midB2S";
            const string dockedSId = "m4-mo-dockedStation";
            const string tailId = "m4-mo-tail";
            const uint transportPartPid = 97001;
            const uint depotAVesselPid = 9700;
            const uint depotAPartPid = 97011;
            const uint depotBVesselPid = 9710;
            const uint depotBPartPid = 97021;
            const uint stationVesselPid = 9720;
            const uint stationPartPid = 97031;
            const double munLat = 0.2;
            const double munLonA = 70.0;
            const double munLonB = 71.0;
            const double stationAlt = 90000.0;
            const double munRadius = 200000.0;          // Mun radius (m)
            const double stationSma = munRadius + stationAlt; // circular Mun parking orbit SMA

            Dictionary<string, ResourceAmount> Ore(double amount) =>
                new Dictionary<string, ResourceAmount>
                {
                    ["Ore"] = new ResourceAmount { amount = amount, maxAmount = 600.0 }
                };

            // Transport Ore aboard at each leg: empty at launch, +100 after A,
            // +300 after B, 0 after the station delivery.
            Dictionary<string, ResourceAmount> TransportEmpty() => Ore(0.0);
            Dictionary<string, ResourceAmount> TransportAfterA() => Ore(100.0);
            Dictionary<string, ResourceAmount> TransportAfterB() => Ore(300.0);

            var tree = new RecordingTree
            {
                Id = treeId,
                TreeName = "Mun Two-Depot Consolidation Run",
                RootRecordingId = rootId
            };

            // Root: launch -> approach Depot A. Transport empty (loads en route).
            tree.Recordings[rootId] = new Recording
            {
                RecordingId = rootId,
                TreeId = treeId,
                VesselName = "Mun Two-Depot Consolidation Run",
                VesselPersistentId = 9701,
                ChildBranchPointId = "m4-mo-dockA-bp",
                ExplicitStartUT = tLaunch,
                ExplicitEndUT = tDockA,
                RecordingGroups = new List<string> { "Synthetic" },
                RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint> { transportPartPid },
                    StartTransportResources = TransportEmpty(),
                    EndTransportResources = TransportEmpty(),
                    EndCaptured = true
                },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Mun Two-Depot Consolidation Run", pid: 9701)
                    .AsLanded(munLat, munLonA - 0.05, 8.0)
                    .Build()
            };

            // Dock-A merged child: LOAD 100 Ore from Depot A (DOCK with 0 aboard,
            // UNDOCK with 100; the endpoint loses 100). Carries pickup window A.
            tree.Recordings[dockedAId] = new Recording
            {
                RecordingId = dockedAId,
                TreeId = treeId,
                VesselName = "Mun Two-Depot Consolidation Run Docked A",
                VesselPersistentId = 9702,
                ParentBranchPointId = "m4-mo-dockA-bp",
                ChildBranchPointId = "m4-mo-undockA-bp",
                ExplicitStartUT = tDockA,
                ExplicitEndUT = tUndockA,
                RecordingGroups = new List<string> { "Synthetic" },
                RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint> { transportPartPid, depotAPartPid },
                    StartTransportResources = TransportEmpty(),
                    EndTransportResources = TransportEmpty(),
                    EndCaptured = true
                },
                RouteConnectionWindows = new List<RouteConnectionWindow>
                {
                    new RouteConnectionWindow
                    {
                        WindowId = "m4-mo-pickup-A",
                        DockUT = tDockA,
                        UndockUT = tUndockA,
                        TransferTargetVesselPid = depotAVesselPid,
                        TransferKind = RouteConnectionKind.DockingPort,
                        TransportPartPersistentIds = new List<uint> { transportPartPid },
                        EndpointPartPersistentIds = new List<uint> { depotAPartPid },
                        // Pickup: transport gains 100 (Dock 0 -> Undock 100); endpoint
                        // loses 100 (Dock 100 -> Undock 0).
                        DockTransportResources = Ore(0.0),
                        UndockTransportResources = Ore(100.0),
                        DockEndpointResources = Ore(100.0),
                        UndockEndpointResources = Ore(0.0),
                        EndpointAtDock = new RouteEndpoint
                        {
                            VesselPersistentId = depotAVesselPid,
                            BodyName = "Mun",
                            Latitude = munLat,
                            Longitude = munLonA,
                            Altitude = 8.0,
                            IsSurface = true
                        },
                        TransferEndpointSituation = 1 // Vessel.Situations.LANDED
                    }
                },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Mun Two-Depot Consolidation Run Docked A", pid: 9702)
                    .AsLanded(munLat, munLonA, 8.0)
                    .Build()
            };

            // Mid leg A->B: undock from Depot A with 100 Ore aboard, continue to B.
            tree.Recordings[midA2BId] = new Recording
            {
                RecordingId = midA2BId,
                TreeId = treeId,
                VesselName = "Mun Two-Depot Consolidation Run",
                VesselPersistentId = 9703,
                ParentBranchPointId = "m4-mo-undockA-bp",
                ChildBranchPointId = "m4-mo-dockB-bp",
                ExplicitStartUT = tUndockA,
                ExplicitEndUT = tDockB,
                RecordingGroups = new List<string> { "Synthetic" },
                RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint> { transportPartPid },
                    StartTransportResources = TransportAfterA(),
                    EndTransportResources = TransportAfterA(),
                    EndCaptured = true
                },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Mun Two-Depot Consolidation Run", pid: 9703)
                    .AsLanded(munLat, munLonB - 0.05, 8.0)
                    .Build()
            };

            // Dock-B merged child: LOAD 200 Ore from Depot B (transport 100 -> 300;
            // endpoint loses 200). Carries pickup window B.
            tree.Recordings[dockedBId] = new Recording
            {
                RecordingId = dockedBId,
                TreeId = treeId,
                VesselName = "Mun Two-Depot Consolidation Run Docked B",
                VesselPersistentId = 9704,
                ParentBranchPointId = "m4-mo-dockB-bp",
                ChildBranchPointId = "m4-mo-undockB-bp",
                ExplicitStartUT = tDockB,
                ExplicitEndUT = tUndockB,
                RecordingGroups = new List<string> { "Synthetic" },
                RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint> { transportPartPid, depotBPartPid },
                    StartTransportResources = TransportAfterA(),
                    EndTransportResources = TransportAfterA(),
                    EndCaptured = true
                },
                RouteConnectionWindows = new List<RouteConnectionWindow>
                {
                    new RouteConnectionWindow
                    {
                        WindowId = "m4-mo-pickup-B",
                        DockUT = tDockB,
                        UndockUT = tUndockB,
                        TransferTargetVesselPid = depotBVesselPid,
                        TransferKind = RouteConnectionKind.DockingPort,
                        TransportPartPersistentIds = new List<uint> { transportPartPid },
                        EndpointPartPersistentIds = new List<uint> { depotBPartPid },
                        // Pickup: transport gains 200 (Dock 100 -> Undock 300); endpoint
                        // loses 200 (Dock 200 -> Undock 0).
                        DockTransportResources = Ore(100.0),
                        UndockTransportResources = Ore(300.0),
                        DockEndpointResources = Ore(200.0),
                        UndockEndpointResources = Ore(0.0),
                        EndpointAtDock = new RouteEndpoint
                        {
                            VesselPersistentId = depotBVesselPid,
                            BodyName = "Mun",
                            Latitude = munLat,
                            Longitude = munLonB,
                            Altitude = 8.0,
                            IsSurface = true
                        },
                        TransferEndpointSituation = 1 // Vessel.Situations.LANDED
                    }
                },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Mun Two-Depot Consolidation Run Docked B", pid: 9704)
                    .AsLanded(munLat, munLonB, 8.0)
                    .Build()
            };

            // Mid leg B->station: undock from Depot B with 300 Ore aboard, fly to the
            // orbital station.
            tree.Recordings[midB2SId] = new Recording
            {
                RecordingId = midB2SId,
                TreeId = treeId,
                VesselName = "Mun Two-Depot Consolidation Run",
                VesselPersistentId = 9705,
                ParentBranchPointId = "m4-mo-undockB-bp",
                ChildBranchPointId = "m4-mo-dockS-bp",
                ExplicitStartUT = tUndockB,
                ExplicitEndUT = tDockS,
                RecordingGroups = new List<string> { "Synthetic" },
                RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint> { transportPartPid },
                    StartTransportResources = TransportAfterB(),
                    EndTransportResources = TransportAfterB(),
                    EndCaptured = true
                },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Mun Two-Depot Consolidation Run", pid: 9705)
                    .AsOrbiting(stationSma, 0.0, 0.0, refBody: 1)
                    .Build()
            };

            // Dock-station merged child (the LAST dock): DELIVER the consolidated 300
            // Ore (DOCK 300 aboard -> UNDOCK 0; the station gains 300). Carries the
            // delivery window.
            tree.Recordings[dockedSId] = new Recording
            {
                RecordingId = dockedSId,
                TreeId = treeId,
                VesselName = "Mun Two-Depot Consolidation Run Docked Station",
                VesselPersistentId = 9706,
                ParentBranchPointId = "m4-mo-dockS-bp",
                ChildBranchPointId = "m4-mo-undockS-bp",
                ExplicitStartUT = tDockS,
                ExplicitEndUT = tUndockS,
                RecordingGroups = new List<string> { "Synthetic" },
                RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint> { transportPartPid, stationPartPid },
                    StartTransportResources = TransportAfterB(),
                    EndTransportResources = TransportAfterB(),
                    EndCaptured = true
                },
                RouteConnectionWindows = new List<RouteConnectionWindow>
                {
                    new RouteConnectionWindow
                    {
                        WindowId = "m4-mo-delivery-station",
                        DockUT = tDockS,
                        UndockUT = tUndockS,
                        TransferTargetVesselPid = stationVesselPid,
                        TransferKind = RouteConnectionKind.DockingPort,
                        TransportPartPersistentIds = new List<uint> { transportPartPid },
                        EndpointPartPersistentIds = new List<uint> { stationPartPid },
                        // Delivery: transport loses 300 (Dock 300 -> Undock 0); endpoint
                        // gains 300 (Dock 0 -> Undock 300).
                        DockTransportResources = Ore(300.0),
                        UndockTransportResources = Ore(0.0),
                        DockEndpointResources = Ore(0.0),
                        UndockEndpointResources = Ore(300.0),
                        EndpointAtDock = new RouteEndpoint
                        {
                            VesselPersistentId = stationVesselPid,
                            BodyName = "Mun",
                            Altitude = stationAlt,
                            IsSurface = false
                        },
                        TransferEndpointSituation = 3 // Vessel.Situations.ORBITING
                    }
                },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Mun Two-Depot Consolidation Run Docked Station", pid: 9706)
                    .AsOrbiting(stationSma, 0.0, 0.0, refBody: 1)
                    .Build()
            };

            // Tail: undock from the station empty and fly home (the post-last-dock
            // tail the route render end-trims away; never spawns a real vessel).
            tree.Recordings[tailId] = new Recording
            {
                RecordingId = tailId,
                TreeId = treeId,
                VesselName = "Mun Two-Depot Consolidation Run",
                VesselPersistentId = 9707,
                ParentBranchPointId = "m4-mo-undockS-bp",
                ExplicitStartUT = tUndockS,
                ExplicitEndUT = tEnd,
                RecordingGroups = new List<string> { "Synthetic" },
                RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint> { transportPartPid },
                    StartTransportResources = TransportEmpty(),
                    EndTransportResources = TransportEmpty(),
                    EndCaptured = true
                },
                VesselSnapshot = VesselSnapshotBuilder.ProbeShip("Mun Two-Depot Consolidation Run", pid: 9707)
                    .AsOrbiting(stationSma, 0.0, 0.0, refBody: 1)
                    .Build()
            };

            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "m4-mo-dockA-bp",
                UT = tDockA,
                Type = BranchPointType.Dock,
                TargetVesselPersistentId = depotAVesselPid,
                MergeCause = "DOCK",
                ParentRecordingIds = new List<string> { rootId },
                ChildRecordingIds = new List<string> { dockedAId }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "m4-mo-undockA-bp",
                UT = tUndockA,
                Type = BranchPointType.Undock,
                SplitCause = "UNDOCK",
                ParentRecordingIds = new List<string> { dockedAId },
                ChildRecordingIds = new List<string> { midA2BId }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "m4-mo-dockB-bp",
                UT = tDockB,
                Type = BranchPointType.Dock,
                TargetVesselPersistentId = depotBVesselPid,
                MergeCause = "DOCK",
                ParentRecordingIds = new List<string> { midA2BId },
                ChildRecordingIds = new List<string> { dockedBId }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "m4-mo-undockB-bp",
                UT = tUndockB,
                Type = BranchPointType.Undock,
                SplitCause = "UNDOCK",
                ParentRecordingIds = new List<string> { dockedBId },
                ChildRecordingIds = new List<string> { midB2SId }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "m4-mo-dockS-bp",
                UT = tDockS,
                Type = BranchPointType.Dock,
                TargetVesselPersistentId = stationVesselPid,
                MergeCause = "DOCK",
                ParentRecordingIds = new List<string> { midB2SId },
                ChildRecordingIds = new List<string> { dockedSId }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "m4-mo-undockS-bp",
                UT = tUndockS,
                Type = BranchPointType.Undock,
                SplitCause = "UNDOCK",
                ParentRecordingIds = new List<string> { dockedSId },
                ChildRecordingIds = new List<string> { tailId }
            });

            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            return node;
        }

        #endregion
    }
}
