using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// The Placed writer of the map icons plan, step 6: puts a ghost map vessel at the pose the
    /// placement pass resolved (the published polyline head, the flight ghost model, or the
    /// recorded samples) and keeps its orbit finite.
    ///
    /// <para>One write sets the driver's body-relative position and velocity and its update UT, the
    /// vessel's transform and its cached CoMD / CoM (the map icon reads CoMD), and reseeds the orbit
    /// with <c>Orbit.UpdateFromStateVectors</c> from that pose and a finite-difference velocity. A
    /// seed velocity that is near zero or purely radial gets a 0.5 m/s eastward nudge, so the
    /// elements never divide by a zero angular momentum. A reseed with any non-finite element is
    /// rolled back to the last good orbit and logged. The same pose is re-applied on every physics
    /// tick by the icon drive Prefix (<see cref="TryReapplyPlaced"/>), which therefore never hands a
    /// ghost to stock's propagation.</para>
    ///
    /// <para>The conic the rest of Parsek seeded into the ghost (a segment, a terminal orbit) is
    /// kept aside on the first Placed frame and put back on the first frame that is not Placed, so
    /// the seg-drive's skip-unchanged test (which compares the elements it last applied, not the
    /// live orbit) never leaves the line drawing the reseeded orbit. An orbit someone else wrote
    /// while the ghost was Placed replaces the one kept aside.</para>
    /// </summary>
    internal static class GhostIconPlacedWriter
    {
        internal const string Tag = "GhostIconPlace";

        /// <summary>The eastward nudge, m/s, added to a degenerate seed velocity.</summary>
        internal const double SeedNudgeSpeed = GhostIconPlacement.CarrierSeedNudgeSpeed;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>The Keplerian elements of one orbit, compared and restored by value.</summary>
        internal struct Elements
        {
            public double Inclination;
            public double Eccentricity;
            public double SemiMajorAxis;
            public double Lan;
            public double ArgumentOfPeriapsis;
            public double MeanAnomalyAtEpoch;
            public double Epoch;
            public CelestialBody Body;

            internal static Elements Of(Orbit o)
            {
                return new Elements
                {
                    Inclination = o.inclination,
                    Eccentricity = o.eccentricity,
                    SemiMajorAxis = o.semiMajorAxis,
                    Lan = o.LAN,
                    ArgumentOfPeriapsis = o.argumentOfPeriapsis,
                    MeanAnomalyAtEpoch = o.meanAnomalyAtEpoch,
                    Epoch = o.epoch,
                    Body = o.referenceBody,
                };
            }

            internal bool SameAs(Elements other)
            {
                return Inclination == other.Inclination
                    && Eccentricity == other.Eccentricity
                    && SemiMajorAxis == other.SemiMajorAxis
                    && Lan == other.Lan
                    && ArgumentOfPeriapsis == other.ArgumentOfPeriapsis
                    && MeanAnomalyAtEpoch == other.MeanAnomalyAtEpoch
                    && Epoch == other.Epoch
                    && ReferenceEquals(Body, other.Body);
            }
        }

        private sealed class PidState
        {
            /// <summary>The nudge log's rate-limit key, composed once per Placed run.</summary>
            public string NudgeKey;
            public bool HasPose;
            public CelestialBody Body;
            public Vector3d BodyRelative;
            public Vector3d Velocity;
            public double UT;
            public bool HasHeldConic;
            public Elements HeldConic;
            public bool HasWritten;
            public Elements Written;
        }

        private static readonly Dictionary<uint, PidState> states = new Dictionary<uint, PidState>();

        /// <summary>
        /// The pid the placement pass is classifying right now (0 when none): the reveal drive it
        /// may run must propagate the conic, not re-apply the last Placed pose.
        /// </summary>
        private static uint classifyingPid;

        /// <summary>The placement pass starts classifying <paramref name="pid"/>.</summary>
        internal static void BeginClassify(uint pid)
        {
            classifyingPid = pid;
        }

        /// <summary>The placement pass is done classifying.</summary>
        internal static void EndClassify()
        {
            classifyingPid = 0;
        }

        internal static void ResetForTesting()
        {
            states.Clear();
            classifyingPid = 0;
        }

        /// <summary>Drops every ghost's writer state (a scene change).</summary>
        internal static void Clear()
        {
            states.Clear();
            classifyingPid = 0;
        }

        /// <summary>Drops one ghost's writer state (its map vessel is gone).</summary>
        internal static void Forget(uint pid)
        {
            states.Remove(pid);
        }

        /// <summary>The semi-major axis of the conic kept aside for <paramref name="pid"/> while its
        /// vessel rides the carrier orbit; false when none is kept.</summary>
        internal static bool TryGetHeldSemiMajorAxis(uint pid, out double semiMajorAxis)
        {
            semiMajorAxis = double.NaN;
            if (!states.TryGetValue(pid, out PidState state) || !state.HasHeldConic)
                return false;
            semiMajorAxis = state.HeldConic.SemiMajorAxis;
            return true;
        }

        // ---- pure ----

        /// <summary>
        /// PURE: are all seven elements finite? The epoch included: a NaN epoch propagates to NaN.
        /// </summary>
        internal static bool AreElementsFinite(Elements e)
        {
            return IsFinite(e.Inclination) && IsFinite(e.Eccentricity) && IsFinite(e.SemiMajorAxis)
                && IsFinite(e.Lan) && IsFinite(e.ArgumentOfPeriapsis)
                && IsFinite(e.MeanAnomalyAtEpoch) && IsFinite(e.Epoch);
        }

        private static bool IsFinite(double d)
        {
            return !double.IsNaN(d) && !double.IsInfinity(d);
        }

        private static bool IsFinite(Vector3d v)
        {
            return IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);
        }

        /// <summary>
        /// PURE: the velocity between two body-relative poses of one ghost on one body, or zero when
        /// there is no earlier pose, the body changed, or the clock did not advance. The world axes
        /// co-rotate with a body in its inverse-rotation regime; the caller adds the frame velocity.
        /// </summary>
        internal static Vector3d FiniteDifferenceVelocity(
            bool hasPrevious, bool sameBody, Vector3d previous, double previousUT,
            Vector3d current, double currentUT)
        {
            double dt = currentUT - previousUT;
            if (!hasPrevious || !sameBody || !(dt > 1e-6) || !IsFinite(dt))
                return Vector3d.zero;
            Vector3d v = (current - previous) / dt;
            return IsFinite(v) ? v : Vector3d.zero;
        }

        /// <summary>
        /// PURE: the seed velocity a reseed uses. A velocity under <see cref="SeedNudgeSpeed"/> or a
        /// purely radial one (<see cref="OrbitReseed.ClassifyDegenerateStateVectorSeed"/>) gets a
        /// <see cref="SeedNudgeSpeed"/> eastward nudge: east is the body's spin axis crossed with the
        /// position, or any direction perpendicular to the position on the spin axis itself. Any
        /// other velocity goes in unchanged. Both vectors are body-relative in one frame.
        /// </summary>
        internal static Vector3d ComputeSeedVelocity(
            Vector3d bodyRelative, Vector3d velocity, Vector3d spinAxis, out bool nudged)
        {
            return GhostIconPlacement.ComputeCarrierSeedVelocity(bodyRelative, velocity, spinAxis, out nudged);
        }

        /// <summary>
        /// PURE: after a reseed, keep the new elements or roll back to the last good ones?
        /// Rolled back when any new element is non-finite and a finite earlier orbit exists; the
        /// non-finite reseed is otherwise kept only when there is nothing better (never happens for a
        /// ghost built from a finite seed).
        /// </summary>
        internal static bool ShouldRollBackReseed(Elements reseeded, bool hasLastGood, Elements lastGood)
        {
            return !AreElementsFinite(reseeded) && hasLastGood && AreElementsFinite(lastGood);
        }

        // ---- live ----

        /// <summary>
        /// Writes the Placed pose of <paramref name="v"/>. False (nothing written) when the pose or
        /// the driver is unusable; the caller then shows the plain marker (Fallback).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryWrite(Vessel v, uint pid, CelestialBody body, Vector3d bodyRelative, double ut)
        {
            OrbitDriver driver = v != null ? v.orbitDriver : null;
            if (driver == null || driver.orbit == null || ReferenceEquals(body, null)
                || !IsFinite(bodyRelative) || driver.driverTransform == null)
                return false;

            if (!states.TryGetValue(pid, out PidState state))
            {
                state = new PidState
                {
                    NudgeKey = ParsekLog.ComposeKey(Tag, "reseed-nudge-" + pid.ToString(ic)),
                };
                states[pid] = state;
            }

            Vector3d velocity = FiniteDifferenceVelocity(
                state.HasPose, ReferenceEquals(state.Body, body), state.BodyRelative, state.UT,
                bodyRelative, ut);
            Vector3d worldPos = body.position + bodyRelative;
            if (body.inverseRotation)
                velocity += body.getRFrmVel(worldPos);

            HoldConicIfFirstOrReplaced(driver.orbit, state, pid);
            Reseed(driver.orbit, body, bodyRelative, velocity, ut, state, pid);

            state.HasPose = true;
            state.Body = body;
            state.BodyRelative = bodyRelative;
            state.Velocity = velocity;
            state.UT = ut;
            ApplyPose(driver, body, bodyRelative, velocity, ut);
            return true;
        }

        /// <summary>
        /// The icon drive Prefix's entry: when the ghost's latest placement is a fresh Placed one,
        /// re-apply its pose and return true (the Prefix then skips stock). False for every other
        /// ghost, and for the ghost the pass is classifying right now.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool TryReapplyPlaced(OrbitDriver driver, uint pid, bool setPosition, ref double updateUT)
        {
            if (pid == classifyingPid)
                return false;
            if (!GhostIconPlacement.TryGetLatest(pid, out GhostIconPlacement placement)
                || placement.Mode != GhostIconMode.Placed
                || !GhostIconPlacement.IsFreshForDrive(placement.Frame, UnityEngine.Time.frameCount))
                return false;
            if (!states.TryGetValue(pid, out PidState state) || !state.HasPose
                || ReferenceEquals(state.Body, null))
                return false;
            updateUT = state.UT;
            driver.pos = state.BodyRelative;
            driver.vel = state.Velocity;
            if (setPosition)
                PlaceVessel(driver, state.Body, state.BodyRelative);
            return true;
        }

        /// <summary>
        /// Before the placement pass classifies a ghost that was Placed: put the conic kept aside
        /// back on the vessel, so the line classifier (the atmosphere floor, the arc test) and a
        /// reveal drive read the conic the rest of Parsek seeded, never the reseeded carrier orbit.
        /// An orbit someone else wrote since the last reseed (the seg-drive applying a new segment)
        /// is kept and becomes the held conic. The pose history stays, so a Placed frame that follows
        /// keeps its finite-difference velocity; the Placed writer then reseeds from this conic.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RestoreHeldConic(Vessel v, uint pid)
        {
            if (!states.TryGetValue(pid, out PidState state) || !state.HasHeldConic || !state.HasWritten)
                return;
            Orbit orbit = v != null && v.orbitDriver != null ? v.orbitDriver.orbit : null;
            if (orbit == null)
                return;
            Elements current = Elements.Of(orbit);
            state.HasWritten = false;
            if (!current.SameAs(state.Written))
            {
                // Replaced since the reseed: that orbit is the conic now. Its writer's own
                // propagation (updateFromParameters) ran while this ghost was still Placed, so the
                // drive Prefix re-applied the pose instead and the conic's cached state (altitude,
                // position) is still the carrier's: refresh it, or the classifier's atmosphere floor
                // reads the carrier's altitude (S1.7 `2026-12-08_0738`, a pad ghost switched to its
                // orbit read below-atmosphere at 100 km).
                if (AreElementsFinite(current) && !ReferenceEquals(current.Body, null))
                {
                    state.HeldConic = current;
                    RefreshCachedState(orbit, state);
                }
                return;
            }
            Elements e = state.HeldConic;
            if (!AreElementsFinite(e) || ReferenceEquals(e.Body, null))
                return;
            orbit.SetOrbit(e.Inclination, e.Eccentricity, e.SemiMajorAxis, e.Lan,
                e.ArgumentOfPeriapsis, e.MeanAnomalyAtEpoch, e.Epoch, e.Body);
            RefreshCachedState(orbit, state);
        }

        // The restored conic's cached state (altitude, position, velocity) is the carrier's until
        // something propagates it: evaluate it at the last placed pose's UT (the recorded clock the
        // conic's epoch is in), the instant the classifier's checks stand for.
        private static void RefreshCachedState(Orbit orbit, PidState state)
        {
            if (!state.HasPose || double.IsNaN(state.UT) || double.IsInfinity(state.UT))
                return;
            orbit.UpdateFromUT(state.UT);
        }

        /// <summary>
        /// A frame that is not Placed: put back the conic kept aside on the first Placed frame, when
        /// nobody wrote the orbit since (a no-op after <see cref="RestoreHeldConic"/>). Clears the
        /// ghost's pose so the next Placed run starts fresh.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ReleaseIfHeld(Vessel v, uint pid)
        {
            if (!states.TryGetValue(pid, out PidState state))
                return;
            states.Remove(pid);
            Orbit orbit = v != null && v.orbitDriver != null ? v.orbitDriver.orbit : null;
            if (orbit == null || !state.HasHeldConic)
                return;
            bool untouched = state.HasWritten && Elements.Of(orbit).SameAs(state.Written);
            if (!untouched || !AreElementsFinite(state.HeldConic) || ReferenceEquals(state.HeldConic.Body, null))
                return;
            Elements e = state.HeldConic;
            orbit.SetOrbit(e.Inclination, e.Eccentricity, e.SemiMajorAxis, e.Lan,
                e.ArgumentOfPeriapsis, e.MeanAnomalyAtEpoch, e.Epoch, e.Body);
            ParsekLog.VerboseRateLimited(Tag, "restore-" + pid.ToString(ic),
                string.Format(ic,
                    "Placed release pid={0}: restored the held conic body={1} sma={2:F0} ecc={3:F4}",
                    pid, e.Body.name, e.SemiMajorAxis, e.Eccentricity),
                1.0);
        }

        private static void HoldConicIfFirstOrReplaced(Orbit orbit, PidState state, uint pid)
        {
            Elements current = Elements.Of(orbit);
            bool replacedSinceWrite = state.HasWritten && !current.SameAs(state.Written);
            if (state.HasHeldConic && !replacedSinceWrite)
                return;
            if (!AreElementsFinite(current))
                return;
            state.HasHeldConic = true;
            state.HeldConic = current;
            ParsekLog.VerboseRateLimited(Tag, "hold-" + pid.ToString(ic),
                string.Format(ic,
                    "Placed hold pid={0}: kept the conic aside body={1} sma={2:F0} ecc={3:F4} replaced={4}",
                    pid, current.Body != null ? current.Body.name : "-", current.SemiMajorAxis,
                    current.Eccentricity, replacedSinceWrite),
                1.0);
        }

        private static void Reseed(
            Orbit orbit, CelestialBody body, Vector3d bodyRelative, Vector3d velocity, double ut,
            PidState state, uint pid)
        {
            Elements before = Elements.Of(orbit);
            Vector3d spinAxis = body.angularVelocity;
            Vector3d seed = ComputeSeedVelocity(bodyRelative, velocity, spinAxis, out bool nudged);
            orbit.UpdateFromStateVectors(bodyRelative.xzy, seed.xzy, body, ut);
            Elements after = Elements.Of(orbit);
            Elements lastGood = state.HasWritten ? state.Written : before;
            bool hasLastGood = state.HasWritten || AreElementsFinite(before);
            if (ShouldRollBackReseed(after, hasLastGood, lastGood))
            {
                orbit.SetOrbit(lastGood.Inclination, lastGood.Eccentricity, lastGood.SemiMajorAxis,
                    lastGood.Lan, lastGood.ArgumentOfPeriapsis, lastGood.MeanAnomalyAtEpoch,
                    lastGood.Epoch, lastGood.Body);
                ParsekLog.InfoRateLimited(Tag, "reseed-nonfinite-" + pid.ToString(ic),
                    string.Format(ic,
                        "Placed reseed not finite: pid={0} body={1} |r|={2:F0} |v|={3:F2} nudged={4} - kept the last good orbit",
                        pid, body.name, bodyRelative.magnitude, seed.magnitude, nudged),
                    30.0);
                after = Elements.Of(orbit);
            }
            else if (nudged)
            {
                ParsekLog.VerboseRateLimitedComposed(Tag, state.NudgeKey,
                    new NudgeLog { Pid = pid, Body = body, Speed = velocity.magnitude },
                    NudgeFormatter, 5.0);
            }
            state.HasWritten = true;
            state.Written = after;
        }

        private struct NudgeLog
        {
            public uint Pid;
            public CelestialBody Body;
            public double Speed;
        }

        // Captures nothing: a rate-limited frame builds no string.
        private static readonly System.Func<NudgeLog, string> NudgeFormatter = n => string.Format(ic,
            "Placed reseed nudged: pid={0} body={1} |v|={2:F3} -> eastward {3:F1} m/s added",
            n.Pid, n.Body != null ? n.Body.name : "-", n.Speed, SeedNudgeSpeed);

        private static void ApplyPose(
            OrbitDriver driver, CelestialBody body, Vector3d bodyRelative, Vector3d velocity, double ut)
        {
            AccessTools.FieldRef<OrbitDriver, double> updateUT = UpdateUTField.Ref;
            if (updateUT != null)
                updateUT(driver) = ut;
            driver.pos = bodyRelative;
            driver.vel = velocity;
            PlaceVessel(driver, body, bodyRelative);
        }

        private static void PlaceVessel(OrbitDriver driver, CelestialBody body, Vector3d bodyRelative)
        {
            Vessel v = driver.vessel;
            if (v == null || driver.driverTransform == null)
                return;
            Vector3d world = body.position + bodyRelative;
            Vector3d off = (UnityEngine.QuaternionD)driver.driverTransform.rotation * (Vector3d)v.localCoM;
            v.SetPosition(world - off);
            v.CoMD = world;
            v.CoM = world;
        }

        /// <summary>
        /// The private <c>OrbitDriver.updateUT</c>, resolved on first use only (a nested holder, so
        /// a headless caller of the pure members never builds it).
        /// </summary>
        private static class UpdateUTField
        {
            internal static readonly AccessTools.FieldRef<OrbitDriver, double> Ref = Resolve();

            private static AccessTools.FieldRef<OrbitDriver, double> Resolve()
            {
                try
                {
                    return AccessTools.FieldRefAccess<OrbitDriver, double>("updateUT");
                }
                catch (System.Exception ex)
                {
                    ParsekLog.Warn(Tag, "OrbitDriver.updateUT not found: " + ex.Message);
                    return null;
                }
            }
        }
    }
}
