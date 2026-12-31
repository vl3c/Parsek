using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin Unity applier for the automation-only <c>SetVesselOrbit</c> verb; the contract is
    /// on <see cref="TestCommandSetVesselOrbit"/>. SINGLE-PHASE: the target's orbit is set inside
    /// the call, on rails, the way stock's Set Orbit cheat sets the active vessel's (op=phase sets
    /// the same orbit with the mean anomaly moved, through the same calls; op=lift also clears what
    /// holds the vessel to the ground, as PrepForOrbitSet does for the active one).
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        // The orbits op=shift moved vessels off, for op=restore. The addon lives for the
        // process (DontDestroyOnLoad), so the memory survives scene changes and loads.
        private readonly SetVesselOrbitMemory setVesselOrbitMemory = new SetVesselOrbitMemory();

        private void SetVesselOrbitImpl(ParsedCommand cmd)
        {
            string rawPid = ArgOrNull(cmd, TestCommandSetVesselOrbit.PidKey);
            string rawOp = ArgOrNull(cmd, TestCommandSetVesselOrbit.OpKey);
            string rawDSma = ArgOrNull(cmd, TestCommandSetVesselOrbit.DSmaKey);
            string rawDInc = ArgOrNull(cmd, TestCommandSetVesselOrbit.DIncKey);
            string rawDDeg = ArgOrNull(cmd, TestCommandSetVesselOrbit.DDegKey);
            string rawAlt = ArgOrNull(cmd, TestCommandSetVesselOrbit.AltKey);
            string reason = TestCommandSetVesselOrbit.ParseArgs(rawPid, rawOp, rawDSma, rawDInc, rawDDeg, rawAlt,
                out uint pid, out string op, out double dSma, out double dInc, out double dDeg, out double alt);
            if (reason != null)
            {
                RejectSetVesselOrbit(reason, $"pid={rawPid ?? string.Empty} op={rawOp ?? string.Empty} " +
                    $"dSma={rawDSma ?? string.Empty} dInc={rawDInc ?? string.Empty} dDeg={rawDDeg ?? string.Empty} " +
                    $"alt={rawAlt ?? string.Empty}");
                return;
            }

            bool lift = string.Equals(op, TestCommandSetVesselOrbit.LiftOp, StringComparison.Ordinal);
            Vessel active = FlightGlobals.ActiveVessel;
            uint activePid = active != null ? active.persistentId : 0u;

            // Every live vessel that is not a Parsek ghost map vessel is a candidate.
            var vessels = new List<Vessel>();
            var candidates = new List<TestCommandSetVesselOrbit.Candidate>();
            List<Vessel> all = FlightGlobals.Vessels;
            for (int i = 0; all != null && i < all.Count; i++)
            {
                Vessel v = all[i];
                if (v == null || GhostMapPresence.IsGhostMapVessel(v.persistentId)) continue;
                vessels.Add(v);
                candidates.Add(new TestCommandSetVesselOrbit.Candidate
                {
                    Pid = v.persistentId,
                    Situation = ClassifySetVesselOrbitSituation(v.situation),
                });
            }
            reason = TestCommandSetVesselOrbit.PickTarget(candidates, pid, activePid, out int index,
                wantGrounded: lift);
            if (reason != null)
            {
                RejectSetVesselOrbit(reason, $"pid={pid.ToString(CultureInfo.InvariantCulture)} op={op} " +
                    $"candidates={Int(candidates.Count)} active={activePid.ToString(CultureInfo.InvariantCulture)}" +
                    (index >= 0 ? " situation=" + vessels[index].situation : string.Empty));
                return;
            }

            Vessel target = vessels[index];
            Orbit orbit = target.orbit;
            CelestialBody body = orbit != null ? orbit.referenceBody : null;
            if (orbit == null || body == null || target.orbitDriver == null)
            {
                RejectSetVesselOrbit(TestCommandSetVesselOrbit.VesselNotOrbitingReason,
                    $"pid={pid.ToString(CultureInfo.InvariantCulture)} op={op} orbit-missing");
                return;
            }

            double ut = Planetarium.GetUniversalTime();
            TestCommandSetVesselOrbit.OrbitElements before = ReadSetVesselOrbitElements(orbit);
            var limits = new TestCommandSetVesselOrbit.BodyLimits
            {
                Radius = body.Radius,
                AtmosphereDepth = body.atmosphere ? body.atmosphereDepth : 0.0,
                SphereOfInfluence = body.sphereOfInfluence,
            };

            TestCommandSetVesselOrbit.OrbitElements after;
            string memory;
            bool phase = string.Equals(op, TestCommandSetVesselOrbit.PhaseOp, StringComparison.Ordinal);
            if (lift)
            {
                reason = TestCommandSetVesselOrbit.ComputeLift(body.bodyName, ut, alt, limits, out after);
                memory = "none";
            }
            else if (string.Equals(op, TestCommandSetVesselOrbit.ShiftOp, StringComparison.Ordinal))
            {
                reason = TestCommandSetVesselOrbit.ComputeShift(before, orbit.getMeanAnomalyAtUT(ut), ut,
                    dSma, dInc, limits, out after);
                memory = null;
            }
            else if (phase)
            {
                reason = TestCommandSetVesselOrbit.ComputePhase(before, orbit.getMeanAnomalyAtUT(ut), ut,
                    dDeg, limits, out after);
                memory = null;
            }
            else
            {
                bool haveSaved = setVesselOrbitMemory.TryPeek(pid, out after);
                reason = TestCommandSetVesselOrbit.CheckRestore(haveSaved, after, body.bodyName);
                memory = "restored";
            }
            if (reason != null)
            {
                RejectSetVesselOrbit(reason, $"pid={pid.ToString(CultureInfo.InvariantCulture)} op={op} " +
                    $"body={body.bodyName} sma={before.SemiMajorAxis.ToString("F1", CultureInfo.InvariantCulture)} " +
                    $"inc={before.Inclination.ToString("F3", CultureInfo.InvariantCulture)} " +
                    $"dSma={dSma.ToString("F1", CultureInfo.InvariantCulture)} " +
                    $"dInc={dInc.ToString("F3", CultureInfo.InvariantCulture)} " +
                    $"dDeg={dDeg.ToString("F3", CultureInfo.InvariantCulture)} " +
                    $"alt={alt.ToString("F0", CultureInfo.InvariantCulture)}");
                return;
            }

            // Stock's PrepForOrbitSet packs every vessel in physics; only the target moves here,
            // so only the target is packed (a loaded station beside the player).
            bool loaded = target.loaded;
            bool packedBefore = target.packed;
            if (!target.packed)
            {
                target.GoOnRails();
                if (!target.packed)
                {
                    RejectSetVesselOrbit(TestCommandSetVesselOrbit.PackFailedReason,
                        $"pid={pid.ToString(CultureInfo.InvariantCulture)} op={op} loaded={loaded}");
                    return;
                }
            }

            // A vessel in physics carries its orbit from its rigidbody until it is packed, so the
            // shift is computed again from the orbit the pack left (the check above ran on the
            // orbit before it; a pack changes it by the last physics step only).
            if (!packedBefore && memory == null)
            {
                before = ReadSetVesselOrbitElements(orbit);
                reason = phase
                    ? TestCommandSetVesselOrbit.ComputePhase(before, orbit.getMeanAnomalyAtUT(ut), ut,
                        dDeg, limits, out after)
                    : TestCommandSetVesselOrbit.ComputeShift(before, orbit.getMeanAnomalyAtUT(ut), ut,
                        dSma, dInc, limits, out after);
                if (reason != null)
                {
                    RejectSetVesselOrbit(reason, $"pid={pid.ToString(CultureInfo.InvariantCulture)} op={op} after-pack");
                    return;
                }
            }

            // Stock's PrepForOrbitSet for the active vessel (decompiled), after the pack: a mod that
            // moves a standing ship finds it on rails. A packed ship on the ground idles its orbit
            // driver (Vessel.GoOnRails), so it is set going again.
            if (lift)
            {
                target.Landed = false;
                target.Splashed = false;
                target.SetLandedAt(string.Empty, null, string.Empty);
                if (loaded)
                {
                    target.KillPermanentGroundContact();
                    target.ResetGroundContact();
                }
                target.orbitDriver.SetOrbitMode(OrbitDriver.UpdateMode.UPDATE);
            }

            Vector3d posBefore = orbit.getRelativePositionAtUT(ut);
            if (memory == null)
                memory = setVesselOrbitMemory.RememberFirst(pid, before);
            orbit.SetOrbit(after.Inclination, after.Eccentricity, after.SemiMajorAxis, after.Lan,
                after.ArgumentOfPeriapsis, after.MeanAnomalyAtEpoch, after.Epoch, body);
            target.orbitDriver.updateFromParameters();
            OrbitPhysicsManager.HoldVesselUnpack(TestCommandSetVesselOrbit.UnpackHoldFixedUpdates);
            if (string.Equals(op, TestCommandSetVesselOrbit.RestoreOp, StringComparison.Ordinal))
                setVesselOrbitMemory.Forget(pid);
            double posDelta = (orbit.getRelativePositionAtUT(ut) - posBefore).magnitude;
            TestCommandSetVesselOrbit.OrbitElements applied = ReadSetVesselOrbitElements(orbit);
            double ahead = phase ? TestCommandSetVesselOrbit.PhaseAheadSeconds(dDeg, orbit.period) : 0.0;

            ParsekLog.Info(Tag, TestCommandSetVesselOrbit.FormatAppliedLine(op, pid, target.vesselName,
                body.bodyName, ut, loaded, packedBefore, dSma, dInc, before, applied, body.Radius,
                posDelta, memory, dDeg, ahead));
            SetExecResult("OK", TestCommandSetVesselOrbit.BuildOkPayload(op, pid, target.vesselName,
                body.bodyName, ut, applied, body.Radius, posDelta), null);
        }

        private static TestCommandSetVesselOrbit.TargetSituation ClassifySetVesselOrbitSituation(
            Vessel.Situations situation)
        {
            switch (situation)
            {
                case Vessel.Situations.ORBITING:
                    return TestCommandSetVesselOrbit.TargetSituation.Orbiting;
                case Vessel.Situations.LANDED:
                case Vessel.Situations.SPLASHED:
                case Vessel.Situations.PRELAUNCH:
                    return TestCommandSetVesselOrbit.TargetSituation.Grounded;
                default:
                    return TestCommandSetVesselOrbit.TargetSituation.Other;
            }
        }

        private static TestCommandSetVesselOrbit.OrbitElements ReadSetVesselOrbitElements(Orbit orbit)
        {
            return new TestCommandSetVesselOrbit.OrbitElements
            {
                Inclination = orbit.inclination,
                Eccentricity = orbit.eccentricity,
                SemiMajorAxis = orbit.semiMajorAxis,
                Lan = orbit.LAN,
                ArgumentOfPeriapsis = orbit.argumentOfPeriapsis,
                MeanAnomalyAtEpoch = orbit.meanAnomalyAtEpoch,
                Epoch = orbit.epoch,
                BodyName = orbit.referenceBody != null ? orbit.referenceBody.bodyName : null,
            };
        }

        private void RejectSetVesselOrbit(string reason, string detail)
        {
            ParsekLog.Warn(Tag, $"setvesselorbit rejected reason={reason} {detail}");
            SetExecResult("REJECTED", null, reason);
        }
    }
}
