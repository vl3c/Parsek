using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Parsek
{
    // Terminal-orbit spawn: the recorded orbit seed (stored segment or trajectory tail), mean anomaly at spawn, and the terminal-orbit spawn safety scan.
    public static partial class VesselSpawner
    {
        internal static bool HasRecordedTerminalOrbit(Recording rec)
        {
            return rec != null
                && !string.IsNullOrEmpty(rec.TerminalOrbitBody)
                && (rec.TerminalOrbitSemiMajorAxis > 0.0
                    || Recording.IsEscapeTrajectoryTerminal(rec));
        }

        /// <summary>Seed source name of an escape-trajectory spawn (the recorded terminal orbit).</summary>
        internal const string TerminalOrbitSeedEscapeTerminal = "escape-terminal-orbit";

        /// <summary>
        /// Pure: the periapsis altitude the terminal-orbit safety check judges for an escape
        /// trajectory. A vessel that leaves the sphere of influence and is already past
        /// periapsis never comes back down in this body, so the lowest point of its remaining
        /// path is where it is now; one still approaching periapsis passes through it first.
        /// A conic that stays inside the sphere of influence keeps its own periapsis.
        /// </summary>
        internal static double ResolveEscapeEffectivePeriapsisAltitude(
            double periapsisAltitude,
            double currentAltitude,
            bool leavesSphereOfInfluence,
            bool approachingPeriapsis)
        {
            if (!leavesSphereOfInfluence || approachingPeriapsis)
                return periapsisAltitude;
            return currentAltitude;
        }

        /// <summary>
        /// Pure: does a conic with these elements leave a sphere of influence of radius
        /// <paramref name="sphereOfInfluence"/>? Open conics always do; a closed one does when
        /// its apoapsis radius is beyond the sphere (KSP's own ESCAPING rule).
        /// </summary>
        internal static bool ConicLeavesSphereOfInfluence(
            double semiMajorAxis,
            double eccentricity,
            double sphereOfInfluence)
        {
            if (double.IsNaN(eccentricity) || double.IsNaN(semiMajorAxis))
                return false;
            if (eccentricity >= 1.0)
                return true;
            if (double.IsNaN(sphereOfInfluence) || sphereOfInfluence <= 0.0
                || double.IsInfinity(sphereOfInfluence))
                return false;
            return semiMajorAxis * (1.0 + eccentricity) > sphereOfInfluence;
        }

        /// <summary>
        /// The body an escape-trajectory spawn at <paramref name="ut"/> belongs to: the
        /// sphere of influence its recorded terminal orbit has reached by then through patched
        /// conics. An Orbiting recording whose closed orbit can reach a child body's sphere
        /// before <paramref name="ut"/> is carried the same way
        /// (<see cref="ResolveClosedOrbitCarrySpawnBody"/>). Any other recording, or a path that
        /// cannot be followed, keeps <paramref name="defaultBody"/> (the orbit build then
        /// refuses on its own).
        /// </summary>
        internal static CelestialBody ResolveEscapeSpawnBody(
            Recording rec,
            CelestialBody defaultBody,
            double ut)
        {
            if (!Recording.IsEscapeTrajectoryTerminal(rec))
                return ResolveClosedOrbitCarrySpawnBody(rec, defaultBody, ut);

            if (!TryResolveEscapeSpawnConic(rec, ut, out EscapeSpawnConicResolution resolution)
                || !resolution.Resolved
                || string.IsNullOrEmpty(resolution.BodyName))
            {
                return defaultBody;
            }

            if (defaultBody != null
                && string.Equals(defaultBody.name, resolution.BodyName, StringComparison.Ordinal))
            {
                return defaultBody;
            }

            CelestialBody resolved = FlightGlobals.GetBodyByName(resolution.BodyName);
            ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                "Escape spawn body resolved through patched conics: rec={0} vessel=\"{1}\" " +
                "terminalBody={2} spawnBody={3} defaultBody={4} ut={5:F2} soiTransitions={6}",
                rec.RecordingId ?? "(null)",
                rec.VesselName ?? "(null)",
                rec.TerminalOrbitBody ?? "(null)",
                resolution.BodyName,
                defaultBody?.name ?? "(null)",
                ut,
                resolution.SoiTransitions));
            return resolved ?? defaultBody;
        }

        /// <summary>
        /// The body an Orbiting spawn at <paramref name="ut"/> belongs to when its closed
        /// terminal orbit is carried through patched conics (todo
        /// TERMINAL-ORBIT-SPAWN-IGNORES-MOON): the sphere its path is in then. A recording that
        /// is not Orbiting with orbit data, a seed that cannot be found, a conic with no child
        /// sphere in reach or a refused carry keeps <paramref name="defaultBody"/>.
        /// </summary>
        private static CelestialBody ResolveClosedOrbitCarrySpawnBody(
            Recording rec,
            CelestialBody defaultBody,
            double ut)
        {
            if (rec == null
                || defaultBody == null
                || rec.TerminalStateValue != TerminalState.Orbiting
                || !ShouldUseRecordedTerminalOrbitSpawnState(rec))
            {
                return defaultBody;
            }

            if (!TryResolveTerminalOrbitSeed(rec, defaultBody, ut, out OrbitSegment seed, out _, out _)
                || !TryCarryClosedTerminalOrbit(rec, seed, ut, out ClosedTerminalOrbitCarryDecision carry)
                || !carry.Resolution.Resolved
                || string.IsNullOrEmpty(carry.Resolution.BodyName)
                || string.Equals(defaultBody.name, carry.Resolution.BodyName, StringComparison.Ordinal))
            {
                return defaultBody;
            }

            CelestialBody resolved = FlightGlobals.GetBodyByName(carry.Resolution.BodyName);
            ParsekLog.InfoRateLimited("Spawner", ClosedCarryOutcomeKey("body", rec, carry.Resolution),
                string.Format(CultureInfo.InvariantCulture,
                "Closed orbit spawn body resolved through patched conics: rec={0} vessel=\"{1}\" " +
                "terminalBody={2} spawnBody={3} defaultBody={4} ut={5:F2} soiTransitions={6}",
                rec.RecordingId ?? "(null)",
                rec.VesselName ?? "(null)",
                seed.bodyName ?? "(null)",
                carry.Resolution.BodyName,
                defaultBody.name,
                ut,
                carry.Resolution.SoiTransitions), ClosedCarryLogIntervalSeconds);
            return resolved ?? defaultBody;
        }

        /// <summary>
        /// Carries an escape recording's terminal orbit to <paramref name="ut"/> through the
        /// live bodies (<see cref="EscapeTrajectoryTerminal.ResolveAtUT"/>). False when the
        /// live body table cannot be built.
        /// </summary>
        private static bool TryResolveEscapeSpawnConic(
            Recording rec,
            double ut,
            out EscapeSpawnConicResolution resolution)
        {
            resolution = default(EscapeSpawnConicResolution);
            if (!IncompleteBallisticSceneExitFinalizer.TryBuildExtrapolationBodies(
                    rec?.RecordingId, ut, out Dictionary<string, ExtrapolationBody> bodies))
            {
                return false;
            }

            resolution = EscapeTrajectoryTerminal.ResolveAtUT(
                rec.TerminalOrbitAsSegment(),
                bodies,
                ut,
                rec.EndUT);
            return true;
        }

        /// <summary>
        /// Builds the spawn orbit of an escape-trajectory recording at <paramref name="ut"/>:
        /// the recorded terminal orbit carried through patched conics, in the body whose
        /// sphere of influence holds the vessel then. Refused (logged) when the path enters an
        /// atmosphere or reaches a surface before <paramref name="ut"/>, cannot be followed,
        /// or ends in a body other than <paramref name="body"/>.
        /// </summary>
        private static bool TryBuildEscapeTerminalOrbitForSpawn(
            Recording rec, CelestialBody body, double ut, out Orbit orbit)
        {
            orbit = null;
            if (!TryResolveEscapeSpawnConic(rec, ut, out EscapeSpawnConicResolution resolution))
            {
                ParsekLog.Warn("Spawner",
                    $"TryBuildRecordedTerminalOrbitForSpawn: escape terminal for rec={rec?.RecordingId ?? "(null)"} " +
                    "could not build the live body table");
                return false;
            }

            if (!resolution.Resolved)
            {
                ParsekLog.Warn("Spawner", string.Format(CultureInfo.InvariantCulture,
                    "TryBuildRecordedTerminalOrbitForSpawn: escape path refused for rec={0} vessel=\"{1}\" " +
                    "terminalBody={2} {3}",
                    rec?.RecordingId ?? "(null)",
                    rec?.VesselName ?? "(null)",
                    rec?.TerminalOrbitBody ?? "(null)",
                    EscapeTrajectoryTerminal.Describe(resolution, ut)));
                return false;
            }

            if (!string.Equals(body.name, resolution.BodyName, StringComparison.Ordinal))
            {
                ParsekLog.Warn("Spawner",
                    $"TryBuildRecordedTerminalOrbitForSpawn: body mismatch " +
                    $"(body={body.name}, escapeSpawnBody={resolution.BodyName}, source={TerminalOrbitSeedEscapeTerminal})");
                return false;
            }

            OrbitSegment seg = resolution.Segment;
            try
            {
                double meanAnomalyAtSpawnUT = ComputeSpawnMeanAnomaly(
                    seg.meanAnomalyAtEpoch,
                    seg.epoch,
                    seg.semiMajorAxis,
                    body.gravParameter,
                    ut);
                orbit = new Orbit(
                    seg.inclination,
                    seg.eccentricity,
                    seg.semiMajorAxis,
                    seg.longitudeOfAscendingNode,
                    seg.argumentOfPeriapsis,
                    meanAnomalyAtSpawnUT,
                    ut,
                    body);
                ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                    "TryBuildRecordedTerminalOrbitForSpawn: escape terminal orbit for rec={0} " +
                    "source={1} {2}",
                    rec?.RecordingId ?? "(null)",
                    TerminalOrbitSeedEscapeTerminal,
                    EscapeTrajectoryTerminal.Describe(resolution, ut)));
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Spawner",
                    $"TryBuildRecordedTerminalOrbitForSpawn escape build failed: {ex.Message}");
                orbit = null;
                return false;
            }
        }

        /// <summary>
        /// Atmosphere depth the terminal-orbit spawn-safety deferral margin is built on. An
        /// airless body (or a body that could not be resolved) contributes no depth, so
        /// <see cref="TerminalOrbitSpawnSafety.ComputeSafeAltitude"/> also drops the margin
        /// and no deferral applies. The periapsis line on an airless body is its highest
        /// terrain (<see cref="OrbitClearance"/>), passed separately.
        /// </summary>
        internal static double ResolveSpawnSafetyAtmosphereDepth(
            bool bodyHasAtmosphere,
            double bodyAtmosphereDepth)
        {
            return bodyHasAtmosphere ? bodyAtmosphereDepth : 0.0;
        }

        /// <summary>
        /// Pure geometry half of <see cref="TryPassTerminalOrbitSpawnSafety"/>: normalize the
        /// body's atmosphere depth and run the shared safety predicate. Split out from the
        /// KSP-coupled wrapper so the decision can be driven headlessly with no
        /// <c>CelestialBody</c> / <c>Orbit</c> instance.
        /// </summary>
        internal static TerminalOrbitSpawnSafetyDecision EvaluateTerminalOrbitSpawnSafetyGeometry(
            bool bodyHasAtmosphere,
            double bodyAtmosphereDepth,
            double currentAltitude,
            double periapsisAltitude,
            double apoapsisAltitude,
            double maxTerrainAltitude,
            double deletionAltitude,
            bool groundScanEndOrbit = false)
        {
            return TerminalOrbitSpawnSafety.Evaluate(
                currentAltitude,
                ResolveSpawnSafetyAtmosphereDepth(bodyHasAtmosphere, bodyAtmosphereDepth),
                TerminalOrbitSpawnSafety.DefaultSafetyMarginMeters,
                periapsisAltitude,
                apoapsisAltitude,
                maxTerrainAltitude,
                deletionAltitude,
                groundScanEndOrbit);
        }

        /// <summary>
        /// Pure resolution applied when a <c>DeferUntilSafe</c> decision finds no future safe UT
        /// (the scan over one period missed the climb above the margin). A deferral is only
        /// reached once the periapsis already clears the periapsis floor, so the vessel is above
        /// the deletion altitude all the way round: it spawns now, carrying
        /// <see cref="TerminalOrbitSpawnSafety.ReasonNoFutureSafeUT"/>, rather than being refused.
        /// </summary>
        internal static void ResolveTerminalOrbitDeferralWithNoFutureSafeUT(
            ref TerminalOrbitSpawnSafetyDecision decision,
            double currentAltitude)
        {
            decision.Action = TerminalOrbitSpawnSafetyAction.SpawnNow;
            decision.ReasonCode = TerminalOrbitSpawnSafety.ReasonNoFutureSafeUT;
            decision.Reason = string.Format(CultureInfo.InvariantCulture,
                "propagated altitude {0:F1}m is below safe altitude {1:F1}m and no future safe UT was found; " +
                "periapsis {2:F1}m clears the periapsis floor {3:F1}m, so the orbit spawns now",
                currentAltitude,
                decision.SafeAltitude,
                decision.PeriapsisAltitude,
                decision.PeriapsisFloorAltitude);
        }

        internal static bool TryPassTerminalOrbitSpawnSafety(
            Recording rec,
            int index,
            CelestialBody body,
            Orbit orbit,
            double currentUT,
            double currentAltitude,
            out TerminalOrbitSpawnSafetyDecision decision)
        {
            double periapsisAltitude = ComputeOrbitPeriapsisAltitude(orbit, body);
            double apoapsisAltitude = ComputeOrbitApoapsisAltitude(orbit, body);
            double pressure = TryGetAtmosphericPressure(body, currentAltitude);
            if (Recording.IsEscapeTrajectoryTerminal(rec))
                periapsisAltitude = ResolveEscapeSafetyPeriapsisAltitude(
                    rec, index, body, orbit, currentUT, currentAltitude, periapsisAltitude);

            decision = EvaluateTerminalOrbitSpawnSafetyGeometry(
                body != null && body.atmosphere,
                body != null ? body.atmosphereDepth : 0.0,
                currentAltitude,
                periapsisAltitude,
                apoapsisAltitude,
                OrbitClearance.ResolveMaxTerrainAltitude(body),
                OrbitClearance.ResolveDeletionAltitude(body),
                rec != null && rec.GroundScanEndOrbit);

            if (decision.Action == TerminalOrbitSpawnSafetyAction.DeferUntilSafe)
            {
                if (TryFindNextSafeTerminalOrbitSpawnUT(
                    orbit,
                    body,
                    currentUT,
                    decision.SafeAltitude,
                    out double nextSafeUT,
                    out double nextSafeAltitude))
                {
                    decision.NextSafeUT = nextSafeUT;
                    decision.NextSafeAltitude = nextSafeAltitude;
                    LogTerminalSpawnSafetyDecision(rec, index, body, currentUT, decision, pressure);
                    TerminalOrbitSpawnSafety.MarkDeferred(
                        rec,
                        decision,
                        currentUT,
                        nextSafeUT,
                        pressure);
                    ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                        "Terminal orbit spawn deferred: rec={0} idx={1} vessel=\"{2}\" " +
                        "reason={3} currentUT={4:F2} nextSafeUT={5:F2} propagatedAlt={6:F1} " +
                        "safeAlt={7:F1} atmosphereDepth={8:F1} periapsis={9:F1} pressure={10}",
                        rec?.RecordingId ?? "(null)",
                        index,
                        rec?.VesselName ?? "(null)",
                        decision.ReasonCode,
                        currentUT,
                        nextSafeUT,
                        decision.CurrentAltitude,
                        decision.SafeAltitude,
                        decision.AtmosphereDepth,
                        decision.PeriapsisAltitude,
                        FormatOptionalDouble(pressure)));
                    return false;
                }

                ResolveTerminalOrbitDeferralWithNoFutureSafeUT(ref decision, currentAltitude);
            }

            LogTerminalSpawnSafetyDecision(rec, index, body, currentUT, decision, pressure);

            if (decision.Action == TerminalOrbitSpawnSafetyAction.CannotSpawnSafely)
            {
                TerminalOrbitSpawnSafety.MarkCannotSpawnSafely(rec, decision, currentUT, pressure);
                ParsekLog.Warn("Spawner", string.Format(CultureInfo.InvariantCulture,
                    "Cannot spawn terminal orbit safely: rec={0} idx={1} vessel=\"{2}\" " +
                    "currentUT={3:F2} propagatedAlt={4:F1} safeAlt={5:F1} atmosphereDepth={6:F1} " +
                    "periapsis={7:F1} apoapsis={8:F1} decision={9} reason={10} pressure={11} " +
                    "periapsisFloor={12}",
                    rec?.RecordingId ?? "(null)",
                    index,
                    rec?.VesselName ?? "(null)",
                    currentUT,
                    decision.CurrentAltitude,
                    decision.SafeAltitude,
                    decision.AtmosphereDepth,
                    decision.PeriapsisAltitude,
                    decision.ApoapsisAltitude,
                    decision.Action,
                    decision.ReasonCode,
                    FormatOptionalDouble(pressure),
                    FormatOptionalDouble(decision.PeriapsisFloorAltitude)));
                return false;
            }

            TerminalOrbitSpawnSafety.Clear(rec);
            return true;
        }

        /// <summary>
        /// The periapsis the safety check reads for an escape trajectory
        /// (<see cref="ResolveEscapeEffectivePeriapsisAltitude"/>), from the live orbit at the
        /// spawn UT: whether it leaves the body's sphere of influence, and whether it is still
        /// approaching periapsis (radial velocity negative).
        /// </summary>
        private static double ResolveEscapeSafetyPeriapsisAltitude(
            Recording rec,
            int index,
            CelestialBody body,
            Orbit orbit,
            double currentUT,
            double currentAltitude,
            double periapsisAltitude)
        {
            bool leavesSoi;
            bool approaching;
            try
            {
                leavesSoi = orbit != null && body != null
                    && ConicLeavesSphereOfInfluence(
                        orbit.semiMajorAxis, orbit.eccentricity, body.sphereOfInfluence);
                approaching = true;
                if (orbit != null)
                {
                    Vector3d r = orbit.getRelativePositionAtUT(currentUT);
                    Vector3d v = orbit.getOrbitalVelocityAtUT(currentUT);
                    approaching = Vector3d.Dot(r, v) < 0.0;
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Spawner",
                    $"Escape spawn safety: orbit read failed for rec={rec?.RecordingId ?? "(null)"}: {ex.Message}");
                return periapsisAltitude;
            }

            double effective = ResolveEscapeEffectivePeriapsisAltitude(
                periapsisAltitude, currentAltitude, leavesSoi, approaching);
            ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                "Escape spawn safety: rec={0} idx={1} vessel=\"{2}\" body={3} leavesSoi={4} " +
                "approachingPeriapsis={5} periapsis={6:F1} currentAlt={7:F1} judgedPeriapsis={8:F1}",
                rec?.RecordingId ?? "(null)",
                index,
                rec?.VesselName ?? "(null)",
                body?.name ?? "(null)",
                leavesSoi,
                approaching,
                periapsisAltitude,
                currentAltitude,
                effective));
            return effective;
        }

        internal static void RejectUnresolvedTerminalOrbitSpawn(
            Recording rec,
            int index,
            CelestialBody body,
            double currentUT,
            double fallbackAltitude)
        {
            double atmosphereDepth = ResolveSpawnSafetyAtmosphereDepth(
                body != null && body.atmosphere,
                body != null ? body.atmosphereDepth : 0.0);
            double pressure = TryGetAtmosphericPressure(body, fallbackAltitude);
            var decision = new TerminalOrbitSpawnSafetyDecision
            {
                Action = TerminalOrbitSpawnSafetyAction.CannotSpawnSafely,
                ReasonCode = TerminalOrbitSpawnSafety.ReasonTerminalOrbitResolutionFailed,
                Reason = "recorded terminal orbit could not be resolved for current spawn UT",
                CurrentAltitude = fallbackAltitude,
                AtmosphereDepth = atmosphereDepth,
                SafetyMargin = TerminalOrbitSpawnSafety.DefaultSafetyMarginMeters,
                SafeAltitude = TerminalOrbitSpawnSafety.ComputeSafeAltitude(
                    atmosphereDepth,
                    TerminalOrbitSpawnSafety.DefaultSafetyMarginMeters),
                PeriapsisFloorAltitude = OrbitClearance.ResolvePeriapsisFloorAltitude(body),
                PeriapsisAltitude = double.NaN,
                ApoapsisAltitude = double.NaN,
                NextSafeUT = double.NaN,
                NextSafeAltitude = double.NaN,
            };

            LogTerminalSpawnSafetyDecision(rec, index, body, currentUT, decision, pressure);
            TerminalOrbitSpawnSafety.MarkCannotSpawnSafely(rec, decision, currentUT, pressure);
            // A standing, designed refusal (the carried path ends on a surface or in an
            // atmosphere before the spawn UT, or the orbit cannot be built): every flight load
            // re-derives it, so it prints at Info once per recording and reason per session.
            ParsekLog.InfoRateLimited("Spawner",
                UnresolvedTerminalOrbitRefusalLogKey(rec?.RecordingId, decision.ReasonCode),
                string.Format(CultureInfo.InvariantCulture,
                    "Cannot spawn terminal orbit safely: rec={0} idx={1} vessel=\"{2}\" " +
                    "currentUT={3:F2} fallbackAlt={4:F1} safeAlt={5:F1} atmosphereDepth={6:F1} " +
                    "decision={7} reason={8} pressure={9}",
                    rec?.RecordingId ?? "(null)",
                    index,
                    rec?.VesselName ?? "(null)",
                    currentUT,
                    fallbackAltitude,
                    decision.SafeAltitude,
                    decision.AtmosphereDepth,
                    decision.Action,
                    decision.ReasonCode,
                    FormatOptionalDouble(pressure)),
                UnresolvedTerminalOrbitRefusalLogIntervalSeconds);
        }

        /// <summary>
        /// The unresolved terminal orbit refusal line's interval: never repeated in one session
        /// for the same recording and reason (the refusal itself is stamped on every attempt).
        /// </summary>
        internal const double UnresolvedTerminalOrbitRefusalLogIntervalSeconds = double.MaxValue;

        /// <summary>The rate key of the unresolved terminal orbit refusal line: the recording
        /// and the reason, so a changed reason prints at once. Pure.</summary>
        internal static string UnresolvedTerminalOrbitRefusalLogKey(string recordingId, string reasonCode)
            => "terminal-orbit-unresolved." + (recordingId ?? "(null)") + "." + (reasonCode ?? "(null)");

        private static void LogTerminalSpawnSafetyDecision(
            Recording rec,
            int index,
            CelestialBody body,
            double currentUT,
            TerminalOrbitSpawnSafetyDecision decision,
            double pressure)
        {
            ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                "Terminal spawn safety decision: rec={0} idx={1} vessel=\"{2}\" body={3} " +
                "decision={4} reason={5} currentUT={6:F2} propagatedAlt={7:F1} safeAlt={8:F1} " +
                "atmosphereDepth={9:F1} margin={10:F1} periapsis={11:F1} apoapsis={12:F1} " +
                "nextSafeUT={13} nextSafeAlt={14} pressure={15} periapsisFloor={16}",
                rec?.RecordingId ?? "(null)",
                index,
                rec?.VesselName ?? "(null)",
                body?.name ?? "(null)",
                decision.Action,
                decision.ReasonCode,
                currentUT,
                decision.CurrentAltitude,
                decision.SafeAltitude,
                decision.AtmosphereDepth,
                decision.SafetyMargin,
                decision.PeriapsisAltitude,
                decision.ApoapsisAltitude,
                FormatOptionalDouble(decision.NextSafeUT),
                FormatOptionalDouble(decision.NextSafeAltitude),
                FormatOptionalDouble(pressure),
                FormatOptionalDouble(decision.PeriapsisFloorAltitude)));
        }

        private static bool TryFindNextSafeTerminalOrbitSpawnUT(
            Orbit orbit,
            CelestialBody body,
            double currentUT,
            double safeAltitude,
            out double nextSafeUT,
            out double nextSafeAltitude)
        {
            nextSafeUT = double.NaN;
            nextSafeAltitude = double.NaN;

            if (orbit == null
                || body == null
                || !TerminalOrbitSpawnSafety.IsFinite(currentUT)
                || !TerminalOrbitSpawnSafety.IsFinite(safeAltitude))
            {
                return false;
            }

            double period = TryGetOrbitPeriod(orbit, body);
            if (!TerminalOrbitSpawnSafety.IsFinite(period) || period <= 0.0)
                return false;

            double step = Math.Max(period / TerminalOrbitSpawnSafetyScanSteps, 1.0);
            double previousUT = currentUT;

            for (int i = 1; i <= TerminalOrbitSpawnSafetyScanSteps; i++)
            {
                double candidateUT = currentUT + step * i;
                if (!TryGetOrbitAltitudeAtUT(orbit, body, candidateUT, out double candidateAltitude))
                    continue;

                if (candidateAltitude >= safeAltitude)
                {
                    double lowUT = previousUT;
                    double highUT = candidateUT;
                    double highAlt = candidateAltitude;
                    for (int b = 0; b < 18; b++)
                    {
                        double midUT = (lowUT + highUT) * 0.5;
                        if (!TryGetOrbitAltitudeAtUT(orbit, body, midUT, out double midAlt))
                            break;

                        if (midAlt >= safeAltitude)
                        {
                            highUT = midUT;
                            highAlt = midAlt;
                        }
                        else
                        {
                            lowUT = midUT;
                        }
                    }

                    nextSafeUT = highUT;
                    nextSafeAltitude = highAlt;
                    return true;
                }

                previousUT = candidateUT;
            }

            return false;
        }

        private static bool TryGetOrbitAltitudeAtUT(
            Orbit orbit,
            CelestialBody body,
            double ut,
            out double altitude)
        {
            altitude = double.NaN;
            try
            {
                Vector3d worldPos = orbit.getPositionAtUT(ut);
                if (!VesselSnapshotOps.IsFinite(worldPos))
                    return false;
                altitude = body.GetAltitude(worldPos);
                return TerminalOrbitSpawnSafety.IsFinite(altitude);
            }
            catch
            {
                return false;
            }
        }

        internal static double TryGetOrbitPeriod(Orbit orbit, CelestialBody body)
        {
            try
            {
                double period = orbit.period;
                if (TerminalOrbitSpawnSafety.IsFinite(period) && period > 0.0)
                    return period;
            }
            catch
            {
                // Fall through to Kepler period from elements.
            }

            try
            {
                double semiMajorAxis = orbit.semiMajorAxis;
                double grav = body?.gravParameter ?? 0.0;
                if (TerminalOrbitSpawnSafety.IsFinite(semiMajorAxis)
                    && semiMajorAxis > 0.0
                    && TerminalOrbitSpawnSafety.IsFinite(grav)
                    && grav > 0.0)
                {
                    return 2.0 * Math.PI * Math.Sqrt(
                        semiMajorAxis * semiMajorAxis * semiMajorAxis / grav);
                }
            }
            catch
            {
                return double.NaN;
            }

            return double.NaN;
        }

        private static double ComputeOrbitPeriapsisAltitude(Orbit orbit, CelestialBody body)
        {
            if (orbit == null || body == null)
                return double.NaN;

            try
            {
                return orbit.semiMajorAxis * (1.0 - orbit.eccentricity) - body.Radius;
            }
            catch
            {
                return double.NaN;
            }
        }

        private static double ComputeOrbitApoapsisAltitude(Orbit orbit, CelestialBody body)
        {
            if (orbit == null || body == null)
                return double.NaN;

            try
            {
                if (orbit.eccentricity >= 1.0)
                    return double.PositiveInfinity;

                return orbit.semiMajorAxis * (1.0 + orbit.eccentricity) - body.Radius;
            }
            catch
            {
                return double.NaN;
            }
        }

        private static double TryGetAtmosphericPressure(CelestialBody body, double altitude)
        {
            if (body == null || !body.atmosphere)
                return double.NaN;

            try
            {
                return body.GetPressure(altitude);
            }
            catch
            {
                return double.NaN;
            }
        }

        internal static string FormatOptionalDouble(double value)
        {
            return TerminalOrbitSpawnSafety.IsFinite(value)
                ? value.ToString("R", CultureInfo.InvariantCulture)
                : "n/a";
        }

        internal static bool TryGetEndpointAlignedRecordedOrbitSeedForSpawn(
            Recording rec,
            out double inclination,
            out double eccentricity,
            out double semiMajorAxis,
            out double lan,
            out double argumentOfPeriapsis,
            out double meanAnomalyAtEpoch,
            out double epoch,
            out string bodyName)
        {
            inclination = 0.0;
            eccentricity = 0.0;
            semiMajorAxis = 0.0;
            lan = 0.0;
            argumentOfPeriapsis = 0.0;
            meanAnomalyAtEpoch = 0.0;
            epoch = 0.0;
            bodyName = null;

            if (RecordingEndpointResolver.TryGetEndpointAlignedOrbitSeed(
                rec,
                out inclination,
                out eccentricity,
                out semiMajorAxis,
                out lan,
                out argumentOfPeriapsis,
                out meanAnomalyAtEpoch,
                out epoch,
                out bodyName))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// True when the spawn must come from the recorded terminal orbit propagated to the
        /// spawn UT rather than from the last trajectory point. Applies to an EVA kerbal like
        /// any vessel: the last point is body-fixed lat/lon/alt, so re-seeding an orbit from it
        /// at a later UT rotates the orbit with the planet and leaves the kerbal's phase where
        /// it was at the end UT. A recording that ended Orbiting with no terminal orbit takes the
        /// orbit its last coast frames give (<see cref="LastCoastGivesSpawnOrbit"/>). Without
        /// either the caller keeps the endpoint path.
        /// </summary>
        internal static bool ShouldUseRecordedTerminalOrbitSpawnState(Recording rec)
        {
            return rec != null
                && ((rec.TerminalStateValue == TerminalState.Orbiting
                        && (HasRecordedTerminalOrbit(rec) || LastCoastGivesSpawnOrbit(rec)))
                    || Recording.IsEscapeTrajectoryTerminal(rec));
        }

        private const double LastCoastSpawnLogIntervalSeconds = 30.0;

        /// <summary>
        /// Does the last coast of an Orbiting recording with no terminal orbit give the orbit its
        /// vessel is on (todo SPAWN-WITHOUT-ANY-STORED-ORBIT-DRIFTS)? The seed passes every check
        /// of <see cref="OrbitSeedResolver.TryDeriveTailOrbitSeed"/>, describes a closed orbit, and
        /// nothing was flown after it (<see cref="ResolveFlownAfterCoast"/>): with a terminal orbit
        /// a later burn shows in its epoch, here only the recording itself tells. True only when
        /// the orbit builds, so a caller that then resolves it is not refused for want of a seed.
        /// </summary>
        internal static bool LastCoastGivesSpawnOrbit(Recording rec)
        {
            if (rec == null || rec.TrackSections == null || rec.TrackSections.Count == 0
                || !RecordingEndpointResolver.TryGetPreferredEndpointBodyName(rec, out string bodyName)
                || string.IsNullOrEmpty(bodyName))
            {
                return RefuseLastCoast(rec, "no-coast-recorded", double.NaN);
            }
            if (!OrbitSeedResolver.TryFindLatestCoastTrajectoryFrame(rec, bodyName, out TrajectoryPoint tail, out _))
                return RefuseLastCoast(rec, "no-absolute-coast-tail", double.NaN);

            string flownAfter = ResolveFlownAfterCoast(rec, tail.ut);
            if (flownAfter != null)
                return RefuseLastCoast(rec, flownAfter, tail.ut);
            if (!LiveVesselSnapshot.TryResolveBodyByName(bodyName, out CelestialBody body))
                return RefuseLastCoast(rec, "body-unavailable", tail.ut);
            if (!OrbitSeedResolver.TryDeriveTailOrbitSeed(
                    rec, body, tail.ut, TailSeedUse.Spawn, out TailDerivedOrbitSeed seed))
                return RefuseLastCoast(rec, seed.DeclineReason ?? "(unknown)", tail.ut);
            if (!(seed.Segment.semiMajorAxis > 0.0) || !(seed.Segment.eccentricity < 1.0))
                return RefuseLastCoast(rec, "open-orbit", tail.ut);

            ParsekLog.InfoRateLimited("Spawner", "last-coast-spawn-" + (rec.RecordingId ?? "(null)"),
                string.Format(CultureInfo.InvariantCulture,
                    "Orbiting recording without a terminal orbit spawns on its last coast's orbit: rec={0} " +
                    "vessel=\"{1}\" body={2} tailUT={3:F2} sma={4:F1} ecc={5:F5}",
                    rec.RecordingId ?? "(null)", rec.VesselName ?? "(null)", bodyName, tail.ut,
                    seed.Segment.semiMajorAxis, seed.Segment.eccentricity),
                LastCoastSpawnLogIntervalSeconds);
            return true;
        }

        private static bool RefuseLastCoast(Recording rec, string reason, double tailUT)
        {
            string id = rec?.RecordingId ?? "(null)";
            ParsekLog.InfoRateLimited("Spawner", "last-coast-spawn-refused-" + id + "-" + reason,
                string.Format(CultureInfo.InvariantCulture,
                    "Orbiting recording without a terminal orbit spawns at its last point: rec={0} " +
                    "vessel=\"{1}\" reason={2} tailUT={3:F2}",
                    id, rec?.VesselName ?? "(null)", reason, tailUT),
                LastCoastSpawnLogIntervalSeconds);
            return false;
        }

        /// <summary>
        /// Why the coast that ends at <paramref name="tailUT"/> is not the end of what was flown:
        /// a section of any other kind reaches past it (a burn, the air, the ground), or a point
        /// was recorded more than <see cref="SpawnInsideRecordingToleranceSeconds"/> after it. Null
        /// when it is the end. Pure.
        /// </summary>
        internal static string ResolveFlownAfterCoast(Recording rec, double tailUT)
        {
            for (int i = 0; rec?.TrackSections != null && i < rec.TrackSections.Count; i++)
            {
                TrackSection section = rec.TrackSections[i];
                if (section.environment != SegmentEnvironment.ExoBallistic
                    && section.endUT > tailUT + OrbitSeedResolver.TailDerivedOrbitFreshnessEpsilon)
                    return "flown-after-the-coast";
            }
            if (rec?.Points != null && rec.Points.Count > 0
                && !(rec.Points[rec.Points.Count - 1].ut <= tailUT + SpawnInsideRecordingToleranceSeconds))
                return "points-after-the-coast";
            return null;
        }

        internal static bool ShouldRouteThroughSpawnAtPosition(Recording rec)
        {
            if (rec == null)
                return false;

            bool isEva = !string.IsNullOrEmpty(rec.EvaCrewName);
            bool isBreakupContinuous = rec.ChildBranchPointId != null && rec.TerminalStateValue.HasValue;

            return rec.TerminalStateValue == TerminalState.Orbiting
                || rec.TerminalStateValue == TerminalState.Docked
                || Recording.IsEscapeTrajectoryTerminal(rec)
                || isEva
                || isBreakupContinuous;
        }

        /// <summary>Seconds before a recording's end inside which a spawn UT counts as its end.</summary>
        internal const double SpawnInsideRecordingToleranceSeconds = 1.0;

        /// <summary>
        /// Pure: the body of the recording's own orbit segment (recorded or predicted) that covers
        /// <paramref name="ut"/>, when <paramref name="ut"/> lies inside the recording (more than
        /// <see cref="SpawnInsideRecordingToleranceSeconds"/> before its end) and that body is not
        /// <paramref name="spawnBodyName"/>; null otherwise. A terminal-orbit spawn at such a UT would
        /// run the final conic back over a stretch the recording flew around another body, so the
        /// spawn is refused. An end spawn (at or past the end) and a UT no segment covers are not
        /// judged here.
        /// </summary>
        internal static string ResolveRecordedBodyContradictingTerminal(
            Recording rec, string spawnBodyName, double ut)
        {
            if (rec?.OrbitSegments == null || rec.OrbitSegments.Count == 0
                || string.IsNullOrEmpty(spawnBodyName)
                || double.IsNaN(ut) || double.IsInfinity(ut))
                return null;
            if (!(ut < rec.EndUT - SpawnInsideRecordingToleranceSeconds))
                return null;
            for (int i = 0; i < rec.OrbitSegments.Count; i++)
            {
                OrbitSegment seg = rec.OrbitSegments[i];
                if (!(seg.startUT <= ut && ut < seg.endUT))
                    continue;
                if (string.IsNullOrEmpty(seg.bodyName)
                    || string.Equals(seg.bodyName, spawnBodyName, StringComparison.Ordinal))
                    return null;
                return seg.bodyName;
            }
            return null;
        }

        internal static bool TryBuildRecordedTerminalOrbitForSpawn(
            Recording rec, CelestialBody body, double ut, out Orbit orbit)
        {
            return TryBuildRecordedTerminalOrbitForSpawn(rec, body, ut, out orbit, out _);
        }

        /// <summary>
        /// Pure: the mean anomaly a terminal-orbit spawn at <paramref name="spawnUT"/>
        /// writes with <paramref name="spawnUT"/> as its epoch: the recorded orbit's phase
        /// propagated from its own epoch to the spawn UT.
        /// </summary>
        internal static double ComputeSpawnMeanAnomaly(
            double meanAnomalyAtEpoch, double epoch,
            double semiMajorAxis, double gravParameter,
            double spawnUT)
        {
            if (gravParameter <= 0.0
                || double.IsNaN(semiMajorAxis)
                || double.IsInfinity(semiMajorAxis)
                || semiMajorAxis == 0.0
                || double.IsNaN(spawnUT)
                || double.IsInfinity(spawnUT)
                || Math.Abs(spawnUT - epoch) < 1e-9)
            {
                return meanAnomalyAtEpoch;
            }

            if (semiMajorAxis < 0.0)
            {
                // Open conic: the hyperbolic mean anomaly grows without wrapping.
                double a = -semiMajorAxis;
                return meanAnomalyAtEpoch
                    + Math.Sqrt(gravParameter / (a * a * a)) * (spawnUT - epoch);
            }

            return TimeJumpManager.ComputeEpochShiftedMeanAnomaly(
                meanAnomalyAtEpoch,
                epoch,
                semiMajorAxis,
                gravParameter,
                spawnUT);
        }

        /// <summary>
        /// <see cref="TryBuildRecordedTerminalOrbitForSpawn(Recording, CelestialBody, double, out Orbit)"/>
        /// that also names the seed it used (<see cref="TerminalOrbitSeedTrajectoryTail"/> or
        /// <see cref="TerminalOrbitSeedStoredSegment"/>; null when no seed was found).
        /// </summary>
        internal static bool TryBuildRecordedTerminalOrbitForSpawn(
            Recording rec, CelestialBody body, double ut, out Orbit orbit,
            out string seedSource)
        {
            orbit = null;
            seedSource = null;

            if (body == null)
                return false;

            // A spawn inside the recording's own span, where the recording itself places the
            // vessel on another body's conic, is not described by the terminal orbit (todo
            // TREE-CLAIMS-OWN-PROBE-RESPAWN-WRONG-ORBIT: a Sun conic run back into Jool's sphere).
            string recordedBodyAtUT = ResolveRecordedBodyContradictingTerminal(rec, body.name, ut);
            if (recordedBodyAtUT != null)
            {
                ParsekLog.Warn("Spawner", string.Format(CultureInfo.InvariantCulture,
                    "TryBuildRecordedTerminalOrbitForSpawn: refused rec={0} vessel=\"{1}\" spawnUT={2:F1} " +
                    "endUT={3:F1} spawnBody={4} recordedBodyAtUT={5} - the recording places the vessel " +
                    "around another body at the spawn UT, so its terminal orbit does not describe it",
                    rec?.RecordingId ?? "(null)", rec?.VesselName ?? "(null)", ut,
                    rec != null ? rec.EndUT : double.NaN, body.name, recordedBodyAtUT));
                return false;
            }

            if (Recording.IsEscapeTrajectoryTerminal(rec))
            {
                bool built = TryBuildEscapeTerminalOrbitForSpawn(rec, body, ut, out orbit);
                seedSource = built ? TerminalOrbitSeedEscapeTerminal : null;
                return built;
            }

            if (!TryResolveTerminalOrbitSeed(
                    rec, body, ut, out OrbitSegment seed, out seedSource, out string tailDeclineReason))
            {
                string resolvedEndpointBody;
                string endpointBody = RecordingEndpointResolver.TryGetPreferredEndpointBodyName(rec, out resolvedEndpointBody)
                    ? resolvedEndpointBody
                    : "(none)";
                ParsekLog.Warn("Spawner",
                    $"TryBuildRecordedTerminalOrbitForSpawn: no endpoint-aligned orbit seed " +
                    $"(endpointBody={endpointBody}, terminalBody={rec?.TerminalOrbitBody ?? "(null)"}, " +
                    $"orbitSegments={rec?.OrbitSegments?.Count ?? 0}, " +
                    $"tailDeclineReason={tailDeclineReason ?? "(unknown)"})");
                return false;
            }

            string orbitBodyName = seed.bodyName;

            // A closed orbit that can meet a child body's sphere before the spawn UT goes
            // through patched conics, not two-body (todo TERMINAL-ORBIT-SPAWN-IGNORES-MOON).
            if (TryCarryClosedTerminalOrbit(rec, seed, ut, out ClosedTerminalOrbitCarryDecision carry))
            {
                bool carried = TryBuildCarriedClosedTerminalOrbit(
                    rec, body, ut, seed, seedSource, carry.Resolution, out orbit, out string carriedSource);
                seedSource = carried ? carriedSource : null;
                return carried;
            }

            if (!string.Equals(body.name, orbitBodyName, StringComparison.Ordinal))
            {
                ParsekLog.Warn("Spawner",
                    $"TryBuildRecordedTerminalOrbitForSpawn: body mismatch " +
                    $"(body={body.name}, terminalBody={orbitBodyName}, source={seedSource})");
                return false;
            }

            try
            {
                orbit = BuildSpawnOrbitFromSegment(seed, body, ut);
                ParsekLog.Verbose("Spawner",
                    string.Format(CultureInfo.InvariantCulture,
                        "TryBuildRecordedTerminalOrbitForSpawn: rec={0} source={1} body={2} epoch={3:F2} sma={4:F1} ecc={5:F4}",
                        rec?.RecordingId ?? "(null)",
                        seedSource,
                        orbitBodyName,
                        seed.epoch,
                        seed.semiMajorAxis,
                        seed.eccentricity));
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Spawner",
                    $"TryBuildRecordedTerminalOrbitForSpawn failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>Seed source name of a closed terminal orbit carried into another body's sphere.</summary>
        internal const string TerminalOrbitSeedPatchedConicCarry = "patched-conic-carry";

        /// <summary>
        /// How far a stored orbit may pass from the last recorded frame, and how much its speed may
        /// differ there, for a spawn to take it instead of the orbit built from that frame. Far tighter
        /// than <see cref="RecordedEndOrbit.SameOrbitMaxMeters"/>: a real vessel is placed on it, so a
        /// small last burn has to count.
        /// </summary>
        internal const double SpawnSameOrbitMaxMeters = 50.0;
        internal const double SpawnSameOrbitMaxMetersPerSecond = 0.25;

        /// <summary>
        /// The recorded orbit seed an Orbiting spawn at <paramref name="ut"/> starts from, as a
        /// segment: the trajectory tail when it post-dates every stored orbit, else the
        /// endpoint-aligned stored segment / terminal orbit. A stored orbit the tail still flies
        /// (<see cref="PreferStoredOrbitOverTail"/>) wins over the tail. False when neither is
        /// available. Neither seed depends on <paramref name="ut"/> or on <paramref name="body"/>,
        /// which can be a moon the carried orbit has reached by then: a spawn resolves the seed twice,
        /// first for the body it belongs to and then, with that body, for the orbit.
        /// </summary>
        internal static bool TryResolveTerminalOrbitSeed(
            Recording rec,
            CelestialBody body,
            double ut,
            out OrbitSegment seed,
            out string seedSource,
            out string tailDeclineReason)
        {
            seed = default(OrbitSegment);
            seedSource = null;

            // Trajectory tail takes precedence when its UT is later than every stored
            // OrbitSegment for the same body: the stored segment's elements have been
            // superseded by physics frames (typically a circ burn followed by a coast)
            // that the recorder did not promote to a fresh OrbitSegment.
            CelestialBody tailBody = ResolveTailSeedBody(rec, body);
            bool hasTail = TryDeriveTerminalOrbitSeedFromTrajectoryTail(
                rec,
                tailBody,
                ut,
                out double tailInclination,
                out double tailEccentricity,
                out double tailSemiMajorAxis,
                out double tailLan,
                out double tailArgumentOfPeriapsis,
                out double tailMeanAnomalyAtEpoch,
                out double tailEpoch,
                out string tailBodyName,
                out tailDeclineReason);
            OrbitSegment tail = hasTail
                ? SpawnSeedSegment(tailInclination, tailEccentricity, tailSemiMajorAxis, tailLan,
                    tailArgumentOfPeriapsis, tailMeanAnomalyAtEpoch, tailEpoch, tailBodyName)
                : default(OrbitSegment);

            bool hasStored = TryGetEndpointAlignedRecordedOrbitSeedForSpawn(
                rec,
                out double inclination,
                out double eccentricity,
                out double semiMajorAxis,
                out double lan,
                out double argumentOfPeriapsis,
                out double meanAnomalyAtEpoch,
                out double epoch,
                out string storedBodyName);
            OrbitSegment stored = hasStored
                ? SpawnSeedSegment(inclination, eccentricity, semiMajorAxis, lan,
                    argumentOfPeriapsis, meanAnomalyAtEpoch, epoch, storedBodyName)
                : default(OrbitSegment);

            if (!hasTail && !hasStored)
                return false;

            bool useStored = !hasTail;
            if (hasTail && hasStored)
            {
                useStored = PreferStoredOrbitOverTail(stored, tail, tailBody.gravParameter);
                ParsekLog.VerboseRateLimited("Spawner",
                    "spawn-seed-choice-" + (rec.RecordingId ?? "(null)") + (useStored ? "-stored" : "-tail"),
                    string.Format(CultureInfo.InvariantCulture,
                        "Spawn orbit seed choice: rec={0} use={1} tailUT={2:F2} storedEpoch={3:F2} spawnUT={4:F2} " +
                        "tailSma={5:F1} storedSma={6:F1}",
                        rec.RecordingId ?? "(null)",
                        useStored ? TerminalOrbitSeedStoredSegment : TerminalOrbitSeedTrajectoryTail,
                        tail.epoch, stored.epoch, ut, tail.semiMajorAxis, stored.semiMajorAxis));
            }

            seed = useStored ? stored : tail;
            seedSource = useStored ? TerminalOrbitSeedStoredSegment : TerminalOrbitSeedTrajectoryTail;
            return true;
        }

        /// <summary>
        /// The body whose last coast frames can seed <paramref name="rec"/>'s spawn: the one the
        /// recording ends at (the body every orbit spawn starts from,
        /// <see cref="ResolveSpawnBodyName"/>), whatever body the ship is in when it spawns. An
        /// orbit carried into a moon's sphere is still the one flown round the planet, and coast
        /// frames of an earlier pass of that moon never seed it. <paramref name="spawnBody"/> when
        /// the recording names no end body; null when that body is not in the game.
        /// </summary>
        private static CelestialBody ResolveTailSeedBody(Recording rec, CelestialBody spawnBody)
        {
            if (!RecordingEndpointResolver.TryGetPreferredEndpointBodyName(rec, out string endBodyName)
                || string.IsNullOrEmpty(endBodyName)
                || string.Equals(endBodyName, OrbitSeedResolver.ResolveBodyName(spawnBody), StringComparison.Ordinal))
                return spawnBody;

            bool found = LiveVesselSnapshot.TryResolveBodyByName(endBodyName, out CelestialBody endBody);
            ParsekLog.VerboseRateLimited("Spawner", "spawn-tail-body-" + (rec.RecordingId ?? "(null)"),
                string.Format(CultureInfo.InvariantCulture,
                    "Spawn tail body: rec={0} endBody={1} spawnBody={2} found={3}",
                    rec.RecordingId ?? "(null)",
                    endBodyName,
                    OrbitSeedResolver.ResolveBodyName(spawnBody) ?? "(null)",
                    found));
            return found ? endBody : null;
        }

        /// <summary>
        /// Pure: does the last recorded frame still fly the stored orbit? Then the stored one is
        /// used: it is stock's own, while the one built from two frames carries their rounding,
        /// which grows with every orbit a held spawn waits.
        /// </summary>
        internal static bool PreferStoredOrbitOverTail(OrbitSegment stored, OrbitSegment tail, double gravParameter)
        {
            return string.Equals(stored.bodyName, tail.bodyName, StringComparison.Ordinal)
                && RecordedEndOrbit.IsSameOrbitAt(stored, tail, gravParameter, tail.epoch,
                    SpawnSameOrbitMaxMeters, SpawnSameOrbitMaxMetersPerSecond);
        }

        private static OrbitSegment SpawnSeedSegment(
            double inclination, double eccentricity, double semiMajorAxis, double lan,
            double argumentOfPeriapsis, double meanAnomalyAtEpoch, double epoch, string bodyName)
        {
            return new OrbitSegment
            {
                startUT = epoch,
                endUT = epoch,
                inclination = inclination,
                eccentricity = eccentricity,
                semiMajorAxis = semiMajorAxis,
                longitudeOfAscendingNode = lan,
                argumentOfPeriapsis = argumentOfPeriapsis,
                meanAnomalyAtEpoch = meanAnomalyAtEpoch,
                epoch = epoch,
                bodyName = bodyName,
            };
        }

        /// <summary>A stock orbit of <paramref name="seg"/>'s elements with <paramref name="ut"/> as its epoch.</summary>
        private static Orbit BuildSpawnOrbitFromSegment(OrbitSegment seg, CelestialBody body, double ut)
        {
            double meanAnomalyAtSpawnUT = ComputeSpawnMeanAnomaly(
                seg.meanAnomalyAtEpoch,
                seg.epoch,
                seg.semiMajorAxis,
                body.gravParameter,
                ut);
            return new Orbit(
                seg.inclination,
                seg.eccentricity,
                seg.semiMajorAxis,
                seg.longitudeOfAscendingNode,
                seg.argumentOfPeriapsis,
                meanAnomalyAtSpawnUT,
                ut,
                body);
        }

        /// <summary>
        /// Judges a closed Orbiting seed for the patched-conic carry
        /// (<see cref="ClosedTerminalOrbitCarry.Decide"/>). A conic with no child of its body in
        /// reach (the cheap live check on the body's own children) never builds the body table
        /// and returns false, so the two-body path runs unchanged. True when the carry ran;
        /// <paramref name="decision"/> then holds its resolution.
        /// </summary>
        private static bool TryCarryClosedTerminalOrbit(
            Recording rec,
            OrbitSegment seed,
            double ut,
            out ClosedTerminalOrbitCarryDecision decision)
        {
            decision = default(ClosedTerminalOrbitCarryDecision);
            if (rec == null
                || !ClosedTerminalOrbitCarry.IsClosedPropagatableConic(seed)
                || !ClosedTerminalOrbitCarry.HasTimeToCarry(seed, ut, rec.EndUT)
                || !LiveBodyHasChildSphereInReach(seed))
            {
                return false;
            }

            if (!IncompleteBallisticSceneExitFinalizer.TryBuildExtrapolationBodies(
                    rec.RecordingId, ut, out Dictionary<string, ExtrapolationBody> bodies))
            {
                ParsekLog.Warn("Spawner", string.Format(CultureInfo.InvariantCulture,
                    "Closed terminal orbit carry: rec={0} could not build the live body table; " +
                    "keeping the two-body orbit", rec.RecordingId ?? "(null)"));
                return false;
            }

            // A blocked chain tip retries every second for the whole scene and each retry runs
            // the carry twice (body, then orbit): the extrapolator's own Info lines print at most
            // once per recording per ClosedCarryLogIntervalSeconds, the outcome lines below on a
            // changed outcome at once (design "Chain tips": the retry path stays quiet).
            bool verboseCarry = ParsekLog.TryClaimRateLimitSlot(
                "carry|Spawner|closed-carry-" + (rec.RecordingId ?? "(null)"),
                ClosedCarryLogIntervalSeconds, out _);
            using (verboseCarry ? null : ParsekLog.SuppressScope())
                decision = ClosedTerminalOrbitCarry.Decide(seed, bodies, ut, rec.EndUT);
            if (!decision.Carry)
            {
                ParsekLog.Verbose("Spawner", string.Format(CultureInfo.InvariantCulture,
                    "Closed terminal orbit carry skipped: rec={0} body={1} {2}",
                    rec.RecordingId ?? "(null)",
                    seed.bodyName ?? "(null)",
                    ClosedTerminalOrbitCarry.Describe(decision, ut)));
                return false;
            }

            ParsekLog.InfoRateLimited("Spawner", ClosedCarryOutcomeKey("carried", rec, decision.Resolution),
                string.Format(CultureInfo.InvariantCulture,
                "Closed terminal orbit carried through patched conics: rec={0} vessel=\"{1}\" " +
                "terminalBody={2} epoch={3:F2} sma={4:F1} ecc={5:F5} {6}",
                rec.RecordingId ?? "(null)",
                rec.VesselName ?? "(null)",
                seed.bodyName ?? "(null)",
                seed.epoch,
                seed.semiMajorAxis,
                seed.eccentricity,
                ClosedTerminalOrbitCarry.Describe(decision, ut)), ClosedCarryLogIntervalSeconds);
            return true;
        }

        private const double ClosedCarryLogIntervalSeconds = 30.0;

        private static string ClosedCarryOutcomeKey(string what, Recording rec, EscapeSpawnConicResolution resolution)
        {
            return "closed-carry-" + what + "-" + (rec?.RecordingId ?? "(null)") + "-"
                + (resolution.Resolved ? "ok" : "refused") + "-" + (resolution.BodyName ?? "")
                + "-" + (resolution.RefusalReason ?? "");
        }

        /// <summary>
        /// Live: does any child of the seed's body have a sphere the seed's radius range can
        /// reach (<see cref="ClosedTerminalOrbitCarry.RadiusRangeReachesChildBand"/> over the
        /// child's own orbit)? False when the body is unknown or has no children.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool LiveBodyHasChildSphereInReach(OrbitSegment seed)
        {
            CelestialBody seedBody = string.IsNullOrEmpty(seed.bodyName)
                ? null
                : FlightGlobals.GetBodyByName(seed.bodyName);
            if (seedBody == null || seedBody.orbitingBodies == null)
                return false;

            double periapsisRadius = seed.semiMajorAxis * (1.0 - seed.eccentricity);
            double apoapsisRadius = seed.semiMajorAxis * (1.0 + seed.eccentricity);
            for (int i = 0; i < seedBody.orbitingBodies.Count; i++)
            {
                CelestialBody child = seedBody.orbitingBodies[i];
                Orbit childOrbit = child != null && child.orbitDriver != null ? child.orbitDriver.orbit : null;
                if (childOrbit == null)
                    continue;
                if (ClosedTerminalOrbitCarry.RadiusRangeReachesChildBand(
                        periapsisRadius,
                        apoapsisRadius,
                        childOrbit.PeR,
                        childOrbit.ApR,
                        child.sphereOfInfluence))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Builds the spawn orbit of a carried closed terminal orbit: refused (logged) when the
        /// path ends at a surface or in an atmosphere before <paramref name="ut"/>, cannot be
        /// followed, or ends in a body other than <paramref name="body"/>. A carry that stays on
        /// the seed's own conic builds the same orbit the two-body path builds.
        /// </summary>
        private static bool TryBuildCarriedClosedTerminalOrbit(
            Recording rec,
            CelestialBody body,
            double ut,
            OrbitSegment seed,
            string seedSource,
            EscapeSpawnConicResolution resolution,
            out Orbit orbit,
            out string carriedSource)
        {
            orbit = null;
            carriedSource = null;
            if (!resolution.Resolved)
            {
                ParsekLog.InfoRateLimited("Spawner", ClosedCarryOutcomeKey("refused", rec, resolution),
                    string.Format(CultureInfo.InvariantCulture,
                    "TryBuildRecordedTerminalOrbitForSpawn: closed terminal orbit refused for rec={0} " +
                    "vessel=\"{1}\" terminalBody={2} {3}",
                    rec?.RecordingId ?? "(null)",
                    rec?.VesselName ?? "(null)",
                    seed.bodyName ?? "(null)",
                    EscapeTrajectoryTerminal.Describe(resolution, ut)), ClosedCarryLogIntervalSeconds);
                return false;
            }

            if (!string.Equals(body.name, resolution.BodyName, StringComparison.Ordinal))
            {
                ParsekLog.WarnRateLimited("Spawner", ClosedCarryOutcomeKey("mismatch-" + body.name, rec, resolution),
                    $"TryBuildRecordedTerminalOrbitForSpawn: body mismatch " +
                    $"(body={body.name}, carriedSpawnBody={resolution.BodyName}, source={TerminalOrbitSeedPatchedConicCarry})",
                    ClosedCarryLogIntervalSeconds);
                return false;
            }

            bool stayedOnSeed = resolution.SoiTransitions == 0
                && string.Equals(resolution.BodyName, seed.bodyName, StringComparison.Ordinal);
            OrbitSegment seg = stayedOnSeed ? seed : resolution.Segment;
            try
            {
                orbit = BuildSpawnOrbitFromSegment(seg, body, ut);
                carriedSource = stayedOnSeed ? seedSource : TerminalOrbitSeedPatchedConicCarry;
                ParsekLog.InfoRateLimited("Spawner", ClosedCarryOutcomeKey("orbit", rec, resolution),
                    string.Format(CultureInfo.InvariantCulture,
                    "TryBuildRecordedTerminalOrbitForSpawn: carried closed terminal orbit for rec={0} " +
                    "source={1} {2}",
                    rec?.RecordingId ?? "(null)",
                    carriedSource,
                    EscapeTrajectoryTerminal.Describe(resolution, ut)), ClosedCarryLogIntervalSeconds);
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Spawner",
                    $"TryBuildRecordedTerminalOrbitForSpawn carried build failed: {ex.Message}");
                orbit = null;
                carriedSource = null;
                return false;
            }
        }

        /// <summary>
        /// Derive osculating orbital elements from the recording's most recent valid
        /// trajectory frame when that frame post-dates every stored
        /// <see cref="OrbitSegment"/>. Used to recover from recordings whose only
        /// stored segment is a pre-burn on-rails coast — physics frames captured
        /// after the segment (post-circ-burn coast) carry the correct final state
        /// in (lat, lon, alt, velocity), and the recorder never had a chance to
        /// promote them to a fresh segment before scene exit.
        ///
        /// Walks <see cref="Recording.TrackSections"/> in reverse, picking the
        /// latest <see cref="ReferenceFrame.Absolute"/> /
        /// <see cref="SegmentEnvironment.ExoBallistic"/> frame on the spawn body.
        /// Honors v7+ <see cref="TrackSection.bodyFixedFrames"/> shadow on Relative
        /// sections. Skips Surface / Atmospheric / ExoPropulsive / Approach
        /// environments — those produce sub-orbital or transitional osculating
        /// orbits that are not meaningful as the recording's "terminal" orbit.
        /// The tail's velocity is not trusted as recorded: its frame (surface-relative
        /// below the inverse-rotation altitude) and its world yaw are resolved from the
        /// tail and the coast frame before it; a tail that cannot be resolved is declined
        /// so the stored segment / terminal orbit seeds answer. The orbit is built with the
        /// body's rotation at the tail's own UT, so <paramref name="spawnUT"/>, which may be
        /// hours later, never changes it.
        /// </summary>
        internal static bool TryDeriveTerminalOrbitSeedFromTrajectoryTail(
            Recording rec,
            CelestialBody body,
            double spawnUT,
            out double inclination,
            out double eccentricity,
            out double semiMajorAxis,
            out double lan,
            out double argumentOfPeriapsis,
            out double meanAnomalyAtEpoch,
            out double epoch,
            out string bodyName,
            out string declineReason)
        {
            inclination = 0.0;
            eccentricity = 0.0;
            semiMajorAxis = 0.0;
            lan = 0.0;
            argumentOfPeriapsis = 0.0;
            meanAnomalyAtEpoch = 0.0;
            epoch = 0.0;
            bodyName = null;
            declineReason = null;

            string spawnBodyName = OrbitSeedResolver.ResolveBodyName(body);
            string recId = rec?.RecordingId ?? "(null)";
            bool ok = OrbitSeedResolver.TryDeriveTailOrbitSeed(
                rec,
                body,
                spawnUT,
                TailSeedUse.Spawn,
                out TailDerivedOrbitSeed seed);
            declineReason = seed.DeclineReason;
            if (!ok)
            {
                if (declineReason == "no-absolute-coast-tail")
                {
                    ParsekLog.Verbose("Spawner",
                        string.Format(CultureInfo.InvariantCulture,
                            "Tail-derived terminal orbit skipped: rec={0} reason=no-absolute-coast-tail body={1}",
                            recId,
                            spawnBodyName ?? "(null)"));
                }
                else if (declineReason == "segment-newer-than-tail")
                {
                    ParsekLog.Verbose("Spawner",
                        string.Format(CultureInfo.InvariantCulture,
                            "Tail-derived terminal orbit skipped: rec={0} reason=segment-newer-than-tail tailUT={1:F2} segmentEndUT={2:F2}",
                            recId,
                            seed.TailUT,
                            seed.LatestStoredSegmentEndUT));
                }
                else if (declineReason == "terminal-orbit-newer-than-tail")
                {
                    ParsekLog.Verbose("Spawner",
                        string.Format(CultureInfo.InvariantCulture,
                            "Tail-derived terminal orbit skipped: rec={0} reason=terminal-orbit-newer-than-tail tailUT={1:F2} terminalOrbitEpoch={2:F2}",
                            recId,
                            seed.TailUT,
                            seed.TerminalOrbitEpoch));
                }
                else if (declineReason == "non-finite-elements")
                {
                    ParsekLog.Warn("Spawner",
                        string.Format(CultureInfo.InvariantCulture,
                            "Tail-derived terminal orbit rejected: rec={0} reason=non-finite-elements sma={1} ecc={2}",
                            recId,
                            seed.Segment.semiMajorAxis,
                            seed.Segment.eccentricity));
                }
                else if (declineReason == "tail-velocity-single-frame"
                    || declineReason == RecordedTailVelocityResolver.DeclineNonFinite
                    || declineReason == RecordedTailVelocityResolver.DeclinePairGap
                    || declineReason == RecordedTailVelocityResolver.DeclineAzimuthUndefined
                    || declineReason == RecordedTailVelocityResolver.DeclineNoFit)
                {
                    ParsekLog.Verbose("Spawner",
                        string.Format(CultureInfo.InvariantCulture,
                            "Tail-derived terminal orbit skipped: rec={0} reason={1} tailUT={2:F2} " +
                            "velFrame={3} yaw={4:F3}deg residual={5:F3} recordedSpeed={6:F2}",
                            recId,
                            declineReason,
                            seed.TailUT,
                            seed.VelocityWasRotatingFrame ? "rotating" : "inertial",
                            seed.VelocityFrameYawDegrees,
                            seed.VelocityFrameResidual,
                            seed.RecordedSpeed));
                }
                else if (declineReason == "exception")
                {
                    ParsekLog.Warn("Spawner",
                        string.Format(CultureInfo.InvariantCulture,
                            "TryDeriveTerminalOrbitSeedFromTrajectoryTail failed: rec={0} reason=exception",
                            recId));
                }
                else
                {
                    ParsekLog.Verbose("Spawner",
                        string.Format(CultureInfo.InvariantCulture,
                            "Tail-derived terminal orbit skipped: rec={0} reason={1} tailUT={2:F2} body={3}",
                            recId,
                            declineReason ?? "(unknown)",
                            seed.TailUT,
                            spawnBodyName ?? "(null)"));
                }
                return false;
            }

            inclination = seed.Segment.inclination;
            eccentricity = seed.Segment.eccentricity;
            semiMajorAxis = seed.Segment.semiMajorAxis;
            lan = seed.Segment.longitudeOfAscendingNode;
            argumentOfPeriapsis = seed.Segment.argumentOfPeriapsis;
            meanAnomalyAtEpoch = seed.Segment.meanAnomalyAtEpoch;
            epoch = seed.Segment.epoch;
            bodyName = seed.BodyName;

            double periAlt = semiMajorAxis * (1.0 - eccentricity) - body.Radius;
            double apoAlt = semiMajorAxis * (1.0 + eccentricity) - body.Radius;
            ParsekLog.Verbose("Spawner",
                string.Format(CultureInfo.InvariantCulture,
                    "Tail-derived terminal orbit: rec={0} body={1} tailUT={2:F2} sma={3:F1} ecc={4:F4} periAlt={5:F1} apoAlt={6:F1} " +
                    "tailVelFrame={7} yaw={8:F3}deg residual={9:F3} recordedSpeed={10:F2} inertialSpeed={11:F2} " +
                    "lan={12:F4} spawnUT={13:F2} waited={14:F2}s",
                    recId,
                    seed.BodyName,
                    seed.TailUT,
                    semiMajorAxis,
                    eccentricity,
                    periAlt,
                    apoAlt,
                    seed.VelocityWasRotatingFrame ? "rotating" : "inertial",
                    seed.VelocityFrameYawDegrees,
                    seed.VelocityFrameResidual,
                    seed.RecordedSpeed,
                    seed.InertialSpeed,
                    lan,
                    spawnUT,
                    seed.RotationDriftSeconds));
            return true;
        }

        internal static bool TryFindLatestCoastTrajectoryFrame(
            Recording rec, string bodyName, out TrajectoryPoint frame)
        {
            return OrbitSeedResolver.TryFindLatestCoastTrajectoryFrame(rec, bodyName, out frame);
        }

        internal static double ResolveLatestStoredOrbitSegmentEndUT(Recording rec, string bodyName)
        {
            return OrbitSeedResolver.ResolveLatestStoredOrbitSegmentEndUT(rec, bodyName);
        }

        internal static bool TryResolveRecordedTerminalOrbitSpawnState(
            Recording rec, CelestialBody body, double ut,
            out double lat, out double lon, out double alt, out Vector3d velocity, out Orbit orbit)
        {
            lat = 0.0;
            lon = 0.0;
            alt = 0.0;
            velocity = Vector3d.zero;
            orbit = null;

            if (!TryBuildRecordedTerminalOrbitForSpawn(rec, body, ut, out orbit))
                return false;

            try
            {
                Vector3d worldPos = orbit.getPositionAtUT(ut);
                velocity = orbit.getOrbitalVelocityAtUT(ut);
                if (!VesselSnapshotOps.IsFinite(worldPos) || !VesselSnapshotOps.IsFinite(velocity))
                {
                    ParsekLog.Warn("Spawner",
                        "TryResolveRecordedTerminalOrbitSpawnState: propagated orbital state was non-finite");
                    return false;
                }

                lat = body.GetLatitude(worldPos);
                lon = body.GetLongitude(worldPos);
                alt = body.GetAltitude(worldPos);
                if (double.IsNaN(lat) || double.IsNaN(lon) || double.IsNaN(alt)
                    || double.IsInfinity(lat) || double.IsInfinity(lon) || double.IsInfinity(alt))
                {
                    ParsekLog.Warn("Spawner",
                        "TryResolveRecordedTerminalOrbitSpawnState: propagated orbital position was non-finite");
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Spawner",
                    $"TryResolveRecordedTerminalOrbitSpawnState failed: {ex.Message}");
                return false;
            }
        }
    }
}
