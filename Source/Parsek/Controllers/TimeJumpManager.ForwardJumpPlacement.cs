using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>Why a forward jump does or does not place an on-rails vessel on its orbit.</summary>
    internal enum ForwardJumpPlacementVerdict
    {
        Place,
        /// <summary>Not in OrbitDriver UPDATE mode (landed / splashed: IDLE).</summary>
        NotOrbiting,
        NonFinite,
        /// <summary>Hyperbolic or parabolic: the conic leaves the sphere of influence.</summary>
        NotElliptic,
        /// <summary>Apoapsis at or beyond the reference body's sphere of influence.</summary>
        LeavesSoi,
        /// <summary>Periapsis inside the atmosphere, or under the surface of an airless body.</summary>
        IntoAirOrGround,
        /// <summary>A rotating reference frame is (or would be) active across the placement.</summary>
        RotatingFrame,
        /// <summary>The vessel's own patched conic ends in an encounter, escape or impact
        /// before the target UT.</summary>
        PatchEndsBeforeTarget,
        /// <summary>The orbit's radius range reaches a moon's sphere of influence and no
        /// computed patch covers the jump.</summary>
        MayMeetChildBody,
    }

    /// <summary>The radius band a child body's sphere of influence sweeps about its parent.</summary>
    internal struct ForwardJumpChildBand
    {
        internal string Name;
        internal double MinRadius;
        internal double MaxRadius;
    }

    /// <summary>The facts the forward jump's placement gate reads for one on-rails vessel.</summary>
    internal struct ForwardJumpOrbitFacts
    {
        internal OrbitDriver.UpdateMode Mode;
        internal bool IsActiveVessel;
        internal double Eccentricity;
        internal double PeriapsisRadius;
        internal double ApoapsisRadius;
        internal double BodyRadius;
        internal bool BodyHasAtmosphere;
        internal double AtmosphereDepth;
        internal bool BodyRotates;
        internal double RotatingFrameThresholdAltitude;
        /// <summary>Some body has <c>inverseRotation</c> set now (the world co-rotates).</summary>
        internal bool RotatingFrameActive;
        internal double SphereOfInfluence;
        /// <summary>The vessel has a patched conic solver (the active vessel, when patched
        /// conics are unlocked); otherwise the patch fields below are not computed.</summary>
        internal bool HasPatchSolver;
        internal Orbit.PatchTransitionType PatchEndTransition;
        internal double PatchEndUT;
        internal double TargetUT;
        internal IList<ForwardJumpChildBand> ChildBands;
    }

    /// <summary>The steps after the placement, in the order <c>ExecuteForwardJump</c> runs them.</summary>
    internal enum ForwardJumpStep
    {
        /// <summary>The vessels the gate kept go off rails at once, as before the placement.</summary>
        TakeKeptVesselsOffRails,
        /// <summary><c>CollisionEnhancer.bypass</c>, then <c>FloatingOrigin.SetOffset</c> on the
        /// active vessel while the placed vessels are packed.</summary>
        OriginOnActiveVessel,
        /// <summary><c>OrbitPhysicsManager.CheckReferenceFrame</c>.</summary>
        CheckReferenceFrame,
        /// <summary><c>OrbitPhysicsManager.HoldVesselUnpack(10)</c>: the placed vessels stay
        /// packed until stock's own unpack (OrbitPhysicsManager.LateUpdate, in range).</summary>
        HoldVesselUnpack,
        /// <summary><c>IgnoreGForces(20)</c> / <c>IgnoreSpeed(20)</c> on each placed vessel.</summary>
        IgnoreGForcesOnPlaced,
    }

    /// <summary>The placement's result: the vessels placed on their orbits and the kept ones.</summary>
    internal sealed class ForwardJumpPlacement
    {
        internal readonly List<Vessel> Placed = new List<Vessel>();
        internal readonly List<Vessel> Kept = new List<Vessel>();
    }

    internal static partial class TimeJumpManager
    {
        /// <summary>Stock's unpack hold after an orbit set (<c>FlightGlobals.PostOrbitSet</c>).</summary>
        internal const int ForwardJumpUnpackHoldFixedUpdates = 10;
        /// <summary>Stock's g-force and speed ignore after an orbit set (<c>PostOrbitSet</c>).</summary>
        internal const int ForwardJumpIgnoreGForceFrames = 20;

        /// <summary>
        /// Pure. Whether a vessel put on rails for a forward jump is placed on its orbit at the
        /// target UT: only when its current conic provably holds through the target UT, so a
        /// single Kepler propagation puts it where on-rails warp would have.
        /// <list type="bullet">
        /// <item>UPDATE mode (GoOnRails sets IDLE for a landed or splashed vessel).</item>
        /// <item>Elliptic, with the apoapsis inside the reference body's sphere of influence
        /// (no escape).</item>
        /// <item>Periapsis above the atmosphere (airless: the surface), so the orbit does not
        /// decay or hit the ground across the jump.</item>
        /// <item>No rotating reference frame: none is active now, and the active vessel's
        /// periapsis is above its body's rotating-frame threshold, so the reference-frame check
        /// after the placement cannot switch into one. <c>Planetarium.Zup</c> follows the clock
        /// only at the next <c>CelestialBody.CBUpdate</c> while a frame rotates (decompiled
        /// <c>CBUpdate</c>: <c>InverseRotAngle = (rotationAngle - directRotAngle) % 360</c>),
        /// so a placement in the jump frame would read a stale frame; stock's own orbit set
        /// clears the rotating frame first (<c>PrepForOrbitSet</c>), which the jump cannot do
        /// without moving every kept vessel's frame.</item>
        /// <item>No encounter: a computed patch (the active vessel's solver) that ends in an
        /// encounter, escape or impact before the target refuses; otherwise the orbit's radius
        /// range must miss every moon's sphere-of-influence band (a moon on its fixed conic can
        /// never come within its sphere of influence of the vessel then), or the computed patch
        /// must reach the target UT. A FINAL patch proves only one period
        /// (<c>EndUT = StartUT + period</c>), and a vessel without a solver has no patch.</item>
        /// </list>
        /// Fails closed on any non-finite input.
        /// </summary>
        internal static ForwardJumpPlacementVerdict DecideForwardJumpPlacement(
            ForwardJumpOrbitFacts f, out string detail)
        {
            detail = "";
            if (f.Mode != OrbitDriver.UpdateMode.UPDATE)
                return ForwardJumpPlacementVerdict.NotOrbiting;
            if (!IsFiniteValue(f.Eccentricity) || !IsFiniteValue(f.PeriapsisRadius)
                || !IsFiniteValue(f.BodyRadius) || double.IsNaN(f.SphereOfInfluence)
                || !IsFiniteValue(f.TargetUT))
                return ForwardJumpPlacementVerdict.NonFinite;
            if (f.Eccentricity < 0.0 || f.Eccentricity >= 1.0)
                return ForwardJumpPlacementVerdict.NotElliptic;
            if (!IsFiniteValue(f.ApoapsisRadius))
                return ForwardJumpPlacementVerdict.NonFinite;
            if (f.ApoapsisRadius >= f.SphereOfInfluence)
                return ForwardJumpPlacementVerdict.LeavesSoi;

            double periapsisAltitude = f.PeriapsisRadius - f.BodyRadius;
            double floor = 0.0;
            if (f.BodyHasAtmosphere)
            {
                if (!IsFiniteValue(f.AtmosphereDepth) || f.AtmosphereDepth < 0.0)
                    return ForwardJumpPlacementVerdict.NonFinite;
                floor = f.AtmosphereDepth;
            }
            if (!(periapsisAltitude > floor))
                return ForwardJumpPlacementVerdict.IntoAirOrGround;

            if (f.RotatingFrameActive)
            {
                detail = "a rotating frame is active";
                return ForwardJumpPlacementVerdict.RotatingFrame;
            }
            if (f.IsActiveVessel && f.BodyRotates)
            {
                if (!IsFiniteValue(f.RotatingFrameThresholdAltitude))
                    return ForwardJumpPlacementVerdict.NonFinite;
                if (!(periapsisAltitude > f.RotatingFrameThresholdAltitude))
                {
                    detail = "active vessel periapsis under the rotating-frame threshold";
                    return ForwardJumpPlacementVerdict.RotatingFrame;
                }
            }

            bool patchKnown = f.HasPatchSolver
                && f.PatchEndTransition != Orbit.PatchTransitionType.INITIAL;
            bool patchReachesTarget = patchKnown && !double.IsNaN(f.PatchEndUT)
                && f.PatchEndUT >= f.TargetUT;
            if (patchKnown && !patchReachesTarget
                && (f.PatchEndTransition == Orbit.PatchTransitionType.ENCOUNTER
                    || f.PatchEndTransition == Orbit.PatchTransitionType.ESCAPE
                    || f.PatchEndTransition == Orbit.PatchTransitionType.IMPACT))
            {
                detail = f.PatchEndTransition.ToString();
                return ForwardJumpPlacementVerdict.PatchEndsBeforeTarget;
            }

            if (f.ChildBands != null)
            {
                for (int i = 0; i < f.ChildBands.Count; i++)
                {
                    ForwardJumpChildBand band = f.ChildBands[i];
                    bool clear = IsFiniteValue(band.MinRadius) && IsFiniteValue(band.MaxRadius)
                        && (f.ApoapsisRadius < band.MinRadius || f.PeriapsisRadius > band.MaxRadius);
                    if (clear)
                        continue;
                    if (patchReachesTarget)
                    {
                        detail = "solver patch covers " + (band.Name ?? "(unnamed)");
                        continue;
                    }
                    detail = band.Name ?? "(unnamed)";
                    return ForwardJumpPlacementVerdict.MayMeetChildBody;
                }
            }
            return ForwardJumpPlacementVerdict.Place;
        }

        /// <summary>
        /// Pure: the radius band about its parent that a child body's sphere of influence
        /// sweeps on the child's own conic (its periapsis less its SOI to its apoapsis plus it).
        /// </summary>
        internal static ForwardJumpChildBand BuildForwardJumpChildBand(
            string name, double childPeriapsisRadius, double childApoapsisRadius,
            double childSphereOfInfluence)
        {
            return new ForwardJumpChildBand
            {
                Name = name,
                MinRadius = childPeriapsisRadius - childSphereOfInfluence,
                MaxRadius = childApoapsisRadius + childSphereOfInfluence,
            };
        }

        /// <summary>
        /// Pure. The steps after the placement. With nothing placed, only today's immediate
        /// off-rails for every vessel the jump put on rails. With a vessel placed, the kept
        /// ones still go off rails at once, then stock's <c>FlightGlobals.PostOrbitSet</c> tail
        /// in its own order (decompiled, KSP 1.12.5):
        /// <code>
        /// ActiveVessel.orbitDriver.updateFromParameters();   // the placement itself
        /// CollisionEnhancer.bypass = true;
        /// FloatingOrigin.SetOffset(ActiveVessel.transform.position);
        /// OrbitPhysicsManager.CheckReferenceFrame();
        /// OrbitPhysicsManager.HoldVesselUnpack(10);
        /// // onVesselSOIChanged when the body changed: never here, the gate keeps the body
        /// activeVessel.IgnoreGForces(20);
        /// activeVessel.IgnoreSpeed(20);
        /// </code>
        /// The placed vessels are not taken off rails: stock unpacks them itself
        /// (<c>OrbitPhysicsManager.LateUpdate</c>) once the hold expires and they are in range
        /// of the active vessel, after the origin has moved to it, so no part is unpacked far
        /// from the origin.
        /// </summary>
        internal static ForwardJumpStep[] ForwardJumpStepsAfterPlacement(int placedCount)
        {
            if (placedCount <= 0)
                return new[] { ForwardJumpStep.TakeKeptVesselsOffRails };
            return new[]
            {
                ForwardJumpStep.TakeKeptVesselsOffRails,
                ForwardJumpStep.OriginOnActiveVessel,
                ForwardJumpStep.CheckReferenceFrame,
                ForwardJumpStep.HoldVesselUnpack,
                ForwardJumpStep.IgnoreGForcesOnPlaced,
            };
        }

        /// <summary>
        /// Places every vessel of <paramref name="onRailsVessels"/> the gate admits on its orbit
        /// at the current (target) UT with <c>OrbitDriver.updateFromParameters</c>, the call
        /// stock's <c>PostOrbitSet</c> makes. Not <c>UpdateOrbit</c>: its dominant-body check
        /// reads body positions this frame has not moved yet, and the gate already proves the
        /// body holds; stock's own on-rails ticks run that check after the bodies move.
        /// </summary>
        private static ForwardJumpPlacement PlaceOnRailsVesselsFromOrbit(
            List<Vessel> onRailsVessels, double targetUT)
        {
            var result = new ForwardJumpPlacement();
            bool rotatingFrameActive = ReadAnyBodyInRotatingFrame();
            Vessel active = FlightGlobals.ActiveVessel;
            foreach (Vessel v in onRailsVessels)
            {
                if (v == null)
                    continue;
                if (v.orbitDriver == null || v.orbit == null || v.orbit.referenceBody == null)
                {
                    result.Kept.Add(v);
                    ParsekLog.Verbose(Tag,
                        string.Format(ic,
                            "Forward jump: kept pid={0} name={1} in place (no orbit)",
                            v.persistentId, Recording.ResolveLocalizedName(v.vesselName)));
                    continue;
                }
                ForwardJumpOrbitFacts facts = ReadForwardJumpOrbitFacts(
                    v, ReferenceEquals(v, active), rotatingFrameActive, targetUT);
                ForwardJumpPlacementVerdict verdict = DecideForwardJumpPlacement(facts, out string detail);
                if (verdict != ForwardJumpPlacementVerdict.Place)
                {
                    result.Kept.Add(v);
                    ParsekLog.Verbose(Tag,
                        string.Format(ic,
                            "Forward jump: kept pid={0} name={1} in place reason={2}{3} (mode {4}, " +
                            "ecc={5:F4} PeA={6:F0}m ApR={7:F0}m soi={8:F0}m patch={9} end={10:F1})",
                            v.persistentId, Recording.ResolveLocalizedName(v.vesselName), verdict,
                            string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")",
                            facts.Mode, facts.Eccentricity, facts.PeriapsisRadius - facts.BodyRadius,
                            facts.ApoapsisRadius, facts.SphereOfInfluence,
                            facts.HasPatchSolver ? facts.PatchEndTransition.ToString() : "none",
                            facts.PatchEndUT));
                    continue;
                }
                try
                {
                    v.orbitDriver.updateFromParameters();
                    result.Placed.Add(v);
                    ParsekLog.Verbose(Tag,
                        string.Format(ic,
                            "Forward jump: placed pid={0} name={1} on its orbit at the new UT{2}",
                            v.persistentId, Recording.ResolveLocalizedName(v.vesselName),
                            string.IsNullOrEmpty(detail) ? "" : " (" + detail + ")"));
                }
                catch (Exception ex)
                {
                    result.Kept.Add(v);
                    ParsekLog.Warn(Tag,
                        string.Format(ic,
                            "Forward jump: failed to place pid={0} name={1} on its orbit: {2}",
                            v.persistentId, Recording.ResolveLocalizedName(v.vesselName), ex.Message));
                }
            }
            ParsekLog.Verbose(Tag,
                string.Format(ic,
                    "Forward jump: placed {0} on-rails vessel(s) on their orbits at the new UT, kept {1} in place",
                    result.Placed.Count, result.Kept.Count));
            return result;
        }

        /// <summary>Runs <paramref name="steps"/> in order (see <see cref="ForwardJumpStepsAfterPlacement"/>).</summary>
        private static void RunForwardJumpStepsAfterPlacement(
            ForwardJumpStep[] steps, ForwardJumpPlacement placement)
        {
            Vessel active = FlightGlobals.ActiveVessel;
            for (int i = 0; i < steps.Length; i++)
            {
                switch (steps[i])
                {
                    case ForwardJumpStep.TakeKeptVesselsOffRails:
                        TakeVesselsOffRails(placement.Kept);
                        break;
                    case ForwardJumpStep.OriginOnActiveVessel:
                        if (active == null)
                        {
                            ParsekLog.Warn(Tag, "Forward jump: no active vessel, floating origin not moved");
                            break;
                        }
                        CollisionEnhancer.bypass = true;
                        FloatingOrigin.SetOffset(active.transform.position);
                        ParsekLog.Verbose(Tag,
                            string.Format(ic,
                                "Forward jump: floating origin moved to the active vessel pid={0} while packed",
                                active.persistentId));
                        break;
                    case ForwardJumpStep.CheckReferenceFrame:
                        if (active != null)
                            OrbitPhysicsManager.CheckReferenceFrame();
                        break;
                    case ForwardJumpStep.HoldVesselUnpack:
                        OrbitPhysicsManager.HoldVesselUnpack(ForwardJumpUnpackHoldFixedUpdates);
                        ParsekLog.Verbose(Tag,
                            string.Format(ic,
                                "Forward jump: unpack held {0} fixed updates; {1} placed vessel(s) left to stock's unpack",
                                ForwardJumpUnpackHoldFixedUpdates, placement.Placed.Count));
                        break;
                    case ForwardJumpStep.IgnoreGForcesOnPlaced:
                        foreach (Vessel v in placement.Placed)
                        {
                            if (v == null)
                                continue;
                            v.IgnoreGForces(ForwardJumpIgnoreGForceFrames);
                            v.IgnoreSpeed(ForwardJumpIgnoreGForceFrames);
                        }
                        break;
                }
            }
        }

        private static ForwardJumpOrbitFacts ReadForwardJumpOrbitFacts(
            Vessel v, bool isActive, bool rotatingFrameActive, double targetUT)
        {
            Orbit o = v.orbit;
            CelestialBody body = o.referenceBody;
            var bands = new List<ForwardJumpChildBand>();
            if (body.orbitingBodies != null)
            {
                for (int i = 0; i < body.orbitingBodies.Count; i++)
                {
                    CelestialBody child = body.orbitingBodies[i];
                    if (child == null)
                        continue;
                    Orbit co = child.orbit;
                    bands.Add(co == null
                        ? new ForwardJumpChildBand
                        {
                            Name = child.bodyName, MinRadius = double.NaN, MaxRadius = double.NaN,
                        }
                        : BuildForwardJumpChildBand(child.bodyName, co.PeR, co.ApR, child.sphereOfInfluence));
                }
            }
            return new ForwardJumpOrbitFacts
            {
                Mode = v.orbitDriver.updateMode,
                IsActiveVessel = isActive,
                Eccentricity = o.eccentricity,
                PeriapsisRadius = o.PeR,
                ApoapsisRadius = o.ApR,
                BodyRadius = body.Radius,
                BodyHasAtmosphere = body.atmosphere,
                AtmosphereDepth = body.atmosphereDepth,
                BodyRotates = body.rotates,
                RotatingFrameThresholdAltitude = body.inverseRotThresholdAltitude,
                RotatingFrameActive = rotatingFrameActive,
                SphereOfInfluence = body.sphereOfInfluence,
                HasPatchSolver = v.patchedConicSolver != null,
                PatchEndTransition = o.patchEndTransition,
                PatchEndUT = o.EndUT,
                TargetUT = targetUT,
                ChildBands = bands,
            };
        }

        private static bool ReadAnyBodyInRotatingFrame()
        {
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            if (bodies == null)
                return false;
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i] != null && bodies[i].inverseRotation)
                    return true;
            return false;
        }

        private static bool IsFiniteValue(double x)
        {
            return !double.IsNaN(x) && !double.IsInfinity(x);
        }
    }
}
