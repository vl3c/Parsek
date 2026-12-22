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
        /// <summary>The orbit holds to the target UT, but a rotating reference frame is active
        /// (or the active vessel's periapsis is under its body's rotating-frame threshold), so the
        /// frame of the new clock is built only at the next <c>CelestialBody.CBUpdate</c>: the
        /// vessel stays on rails under the unpack hold and stock's first fixed update places it
        /// from its orbit (<c>OrbitDriver.UpdateOrbit</c>, UPDATE mode), as on-rails warp does.</summary>
        PlaceAtFirstFixedUpdate,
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
        /// <summary><c>Krakensbane.ResetVelocityFrame(false)</c>: zero the Krakensbane frame
        /// velocity while every loaded vessel is still packed, so a kept vessel taken off rails
        /// next resumes its full velocity (decompiled <c>Part.ResumeVelocity</c>: <c>vel =
        /// orbit.GetVel() - rotFrameVel - Krakensbane.GetFrameVelocity()</c>). Only when the
        /// active vessel stays packed through the jump: <c>Krakensbane.FixedUpdate</c> then takes
        /// its packed-active branch (<c>FrameVel.Zero(); excessV.Zero();</c>) at the next tick
        /// with no <c>ChangeWorldVelocity</c> on the unpacked vessels, which would drop the
        /// pre-jump frame velocity from a kept vessel's world velocity.</summary>
        ZeroKrakensbaneFrame,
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

    /// <summary>The placement's result: the vessels placed on their orbits in the jump frame,
    /// the ones left on rails for stock's first fixed update to place, and the kept ones.</summary>
    internal sealed class ForwardJumpPlacement
    {
        internal readonly List<Vessel> Placed = new List<Vessel>();
        /// <summary>On rails across the jump on an orbit that holds, placed by stock at its first
        /// fixed update: the jump's own <see cref="ForwardJumpPlacementVerdict.PlaceAtFirstFixedUpdate"/>
        /// vessels and the vessels already on rails before the jump (rails warp) whose orbit holds.</summary>
        internal readonly List<Vessel> LeftOnRails = new List<Vessel>();
        internal readonly List<Vessel> Kept = new List<Vessel>();
        /// <summary>The active vessel is packed and not kept, so it stays on rails through the
        /// step plan (placed, left on rails, or on rails before the jump).</summary>
        internal bool ActiveVesselStaysPacked;
        /// <summary>Vessels already on rails before the jump whose orbit does not hold: left to
        /// stock as before (its unpack in this frame, or the hold when one is armed).</summary>
        internal int AlreadyPackedNotOnOrbit;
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
        /// <item>No encounter: a computed patch (the active vessel's solver) that ends in an
        /// encounter, escape or impact before the target refuses; otherwise the orbit's radius
        /// range must miss every moon's sphere-of-influence band (a moon on its fixed conic can
        /// never come within its sphere of influence of the vessel then), or the computed patch
        /// must reach the target UT. A FINAL patch proves only one period
        /// (<c>EndUT = StartUT + period</c>), and a vessel without a solver has no patch.</item>
        /// </list>
        /// An orbit that holds is <see cref="ForwardJumpPlacementVerdict.Place"/>d in the jump
        /// frame only with no rotating reference frame: none is active now, and the active
        /// vessel's periapsis is above its body's rotating-frame threshold, so the
        /// reference-frame check after the placement cannot switch into one.
        /// <c>Planetarium.Zup</c> follows the clock only at the next <c>CelestialBody.CBUpdate</c>
        /// while a frame rotates (decompiled <c>CBUpdate</c>: <c>InverseRotAngle =
        /// (rotationAngle - directRotAngle) % 360</c>), so a placement in the jump frame would
        /// read a stale frame. Otherwise it is
        /// <see cref="ForwardJumpPlacementVerdict.PlaceAtFirstFixedUpdate"/>: left on rails
        /// under the unpack hold, placed by stock from its orbit under the new frame. Taking it
        /// off rails in the jump frame instead keeps its world state, which a rotating frame
        /// fixes to the ground, and stock's <c>OrbitDriver.TrackRigidbody</c> then rebuilds its
        /// orbit turned about the body's axis by the body's rotation over the jump (todo
        /// FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS).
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
            if (f.IsActiveVessel && f.BodyRotates && !IsFiniteValue(f.RotatingFrameThresholdAltitude))
                return ForwardJumpPlacementVerdict.NonFinite;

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

            if (f.RotatingFrameActive)
            {
                detail = "a rotating frame is active";
                return ForwardJumpPlacementVerdict.PlaceAtFirstFixedUpdate;
            }
            if (f.IsActiveVessel && f.BodyRotates
                && !(periapsisAltitude > f.RotatingFrameThresholdAltitude))
            {
                detail = "active vessel periapsis under the rotating-frame threshold";
                return ForwardJumpPlacementVerdict.PlaceAtFirstFixedUpdate;
            }
            return ForwardJumpPlacementVerdict.Place;
        }

        /// <summary>
        /// Pure: whether a vessel's orbit holds to the target UT, in the jump frame or at stock's
        /// first fixed update.
        /// </summary>
        internal static bool IsPlacedOnItsOrbit(ForwardJumpPlacementVerdict verdict)
        {
            return verdict == ForwardJumpPlacementVerdict.Place
                || verdict == ForwardJumpPlacementVerdict.PlaceAtFirstFixedUpdate;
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
        /// Pure. The steps after the placement. With nothing placed and nothing left on rails,
        /// only the immediate off-rails for every vessel the jump put on rails. With only vessels
        /// left on rails (<see cref="ForwardJumpPlacement.LeftOnRails"/>: a rotating frame, or a
        /// jump made during rails warp), the kept ones go off rails at once, then the unpack hold
        /// and the g-force ignore: no origin move and no reference-frame check, because no vessel
        /// has moved yet; stock's first fixed update places them (<c>OrbitDriver.UpdateOrbit</c>)
        /// and checks the frame itself (<c>OrbitPhysicsManager.FixedUpdate</c> runs
        /// <c>checkReferenceFrame</c>), and <c>FloatingOrigin</c> follows the active vessel once it
        /// is 500 m from the origin. Without the hold, <c>OrbitPhysicsManager.LateUpdate</c> would
        /// unpack them in this frame at their pre-jump world state (decompiled). With a vessel
        /// placed, the kept ones still go off rails at once, then stock's
        /// <c>FlightGlobals.PostOrbitSet</c> tail in its own order (decompiled, KSP 1.12.5):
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
        /// <para>When the active vessel stays packed through the jump
        /// (<paramref name="activeVesselStaysPacked"/>), every plan starts with
        /// <see cref="ForwardJumpStep.ZeroKrakensbaneFrame"/>, before the kept vessels go off
        /// rails. Stock's teleport never unpacks a vessel next to a packed active one
        /// (<c>FlightGlobals.PrepForOrbitSet</c> puts every unpacked vessel on rails), but the
        /// jump must: a kept vessel's orbit does not hold, so leaving it packed would let stock's
        /// first fixed update propagate it along that conic over the jumped span (into the
        /// ground, past a moon), the very placement the gate refused. Unpacked next to a packed
        /// active vessel, it resumes <c>orbit.GetVel() - Krakensbane.GetFrameVelocity()</c>
        /// (<c>Part.ResumeVelocity</c>), and the next <c>Krakensbane.FixedUpdate</c> zeroes the
        /// frame without moving it (packed-active branch), so the pre-jump frame velocity (about
        /// 2.1 km/s in low Kerbin orbit) would be lost from its world velocity. Zeroing the frame
        /// first is that same tick's zeroing done before the unpack: every loaded vessel is packed
        /// here, so <c>ResetVelocityFrame(false)</c> (no <c>ChangeWorldVelocity</c>) changes no
        /// unpacked rigidbody.</para>
        /// </summary>
        internal static ForwardJumpStep[] ForwardJumpStepsAfterPlacement(
            int placedCount, int leftOnRailsCount, bool activeVesselStaysPacked)
        {
            var steps = new List<ForwardJumpStep>(6);
            if (activeVesselStaysPacked)
                steps.Add(ForwardJumpStep.ZeroKrakensbaneFrame);
            steps.Add(ForwardJumpStep.TakeKeptVesselsOffRails);
            if (placedCount > 0)
            {
                steps.Add(ForwardJumpStep.OriginOnActiveVessel);
                steps.Add(ForwardJumpStep.CheckReferenceFrame);
            }
            if (placedCount > 0 || leftOnRailsCount > 0)
            {
                steps.Add(ForwardJumpStep.HoldVesselUnpack);
                steps.Add(ForwardJumpStep.IgnoreGForcesOnPlaced);
            }
            return steps.ToArray();
        }

        /// <summary>
        /// Pure: whether the active vessel stays on rails through the step plan. It is packed
        /// after the placement unless the gate kept it, in which case the plan takes it off rails
        /// with the other kept vessels and its own <c>Vessel.GoOffRails</c> re-engages the
        /// Krakensbane frame (decompiled: <c>Krakensbane.AddFrameVelocity(vel - rotFrameVel -
        /// Krakensbane.GetFrameVelocity())</c> for the active vessel).
        /// </summary>
        internal static bool ActiveVesselStaysPackedThroughJump(
            bool hasActiveVessel, bool activeVesselPacked, bool activeVesselKept)
        {
            return hasActiveVessel && activeVesselPacked && !activeVesselKept;
        }

        /// <summary>
        /// Places every vessel of <paramref name="onRailsVessels"/> the gate admits in the jump
        /// frame on its orbit at the current (target) UT with <c>OrbitDriver.updateFromParameters</c>,
        /// the call stock's <c>PostOrbitSet</c> makes. Not <c>UpdateOrbit</c>: its dominant-body
        /// check reads body positions this frame has not moved yet, and the gate already proves
        /// the body holds; stock's own on-rails ticks run that check after the bodies move. A
        /// vessel whose orbit holds but whose frame is not built yet, and a vessel of
        /// <paramref name="alreadyPacked"/> (on rails before the jump) whose orbit holds, is left
        /// on rails for stock's first fixed update; the rest of <paramref name="onRailsVessels"/>
        /// is kept, and the rest of <paramref name="alreadyPacked"/> is left to stock as before.
        /// </summary>
        private static ForwardJumpPlacement PlaceOnRailsVesselsFromOrbit(
            List<Vessel> onRailsVessels, List<Vessel> alreadyPacked, double targetUT)
        {
            var result = new ForwardJumpPlacement();
            bool rotatingFrameActive = ReadAnyBodyInRotatingFrame();
            Vessel active = FlightGlobals.ActiveVessel;
            foreach (Vessel v in onRailsVessels)
            {
                if (v == null)
                    continue;
                ForwardJumpPlacementVerdict verdict = DecidePlacementFor(
                    v, active, rotatingFrameActive, targetUT, out string detail);
                if (verdict == ForwardJumpPlacementVerdict.PlaceAtFirstFixedUpdate)
                {
                    result.LeftOnRails.Add(v);
                    ParsekLog.Verbose(Tag,
                        string.Format(ic,
                            "Forward jump: left pid={0} name={1} on rails for stock to place from its orbit at the first fixed update ({2})",
                            v.persistentId, Recording.ResolveLocalizedName(v.vesselName), detail));
                    continue;
                }
                if (verdict != ForwardJumpPlacementVerdict.Place)
                {
                    result.Kept.Add(v);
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
            SortAlreadyPackedVessels(alreadyPacked, active, rotatingFrameActive, targetUT, result);
            bool hasActive = active != null;
            result.ActiveVesselStaysPacked = ActiveVesselStaysPackedThroughJump(
                hasActive, hasActive && active.packed, hasActive && result.Kept.Contains(active));
            ParsekLog.Verbose(Tag,
                string.Format(ic,
                    "Forward jump: placed {0} on-rails vessel(s) on their orbits at the new UT, left {1} on rails for stock's first fixed update, kept {2} in place, {3} already on rails not on an orbit that holds, activeStaysPacked={4}",
                    result.Placed.Count, result.LeftOnRails.Count, result.Kept.Count, result.AlreadyPackedNotOnOrbit,
                    result.ActiveVesselStaysPacked));
            return result;
        }

        /// <summary>
        /// The vessels already on rails before the jump: one whose orbit holds joins
        /// <see cref="ForwardJumpPlacement.LeftOnRails"/>, so the hold keeps stock from unpacking
        /// it in this frame at its pre-jump world state; any other one is left to stock as before.
        /// </summary>
        private static void SortAlreadyPackedVessels(
            List<Vessel> alreadyPacked, Vessel active, bool rotatingFrameActive, double targetUT,
            ForwardJumpPlacement result)
        {
            if (alreadyPacked == null)
                return;
            foreach (Vessel v in alreadyPacked)
            {
                if (v == null || !v.packed)
                    continue;
                ForwardJumpPlacementVerdict verdict = DecidePlacementFor(
                    v, active, rotatingFrameActive, targetUT, out string detail);
                if (IsPlacedOnItsOrbit(verdict))
                {
                    result.LeftOnRails.Add(v);
                    ParsekLog.Verbose(Tag,
                        string.Format(ic,
                            "Forward jump: pid={0} name={1} was on rails before the jump; left on rails for stock to place from its orbit at the first fixed update",
                            v.persistentId, Recording.ResolveLocalizedName(v.vesselName)));
                }
                else
                {
                    result.AlreadyPackedNotOnOrbit++;
                }
            }
        }

        /// <summary>
        /// Reads one vessel's facts and runs the gate (<see cref="DecideForwardJumpPlacement"/>);
        /// a vessel with no orbit is <see cref="ForwardJumpPlacementVerdict.NotOrbiting"/>. Logs
        /// every verdict other than a placement.
        /// </summary>
        private static ForwardJumpPlacementVerdict DecidePlacementFor(
            Vessel v, Vessel active, bool rotatingFrameActive, double targetUT, out string detail)
        {
            if (v.orbitDriver == null || v.orbit == null || v.orbit.referenceBody == null)
            {
                detail = "no orbit";
                ParsekLog.Verbose(Tag,
                    string.Format(ic,
                        "Forward jump: kept pid={0} name={1} in place (no orbit) packedBefore={2}",
                        v.persistentId, Recording.ResolveLocalizedName(v.vesselName), v.packed));
                return ForwardJumpPlacementVerdict.NotOrbiting;
            }
            ForwardJumpOrbitFacts facts = ReadForwardJumpOrbitFacts(
                v, ReferenceEquals(v, active), rotatingFrameActive, targetUT);
            ForwardJumpPlacementVerdict verdict = DecideForwardJumpPlacement(facts, out detail);
            if (!IsPlacedOnItsOrbit(verdict))
            {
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
            }
            return verdict;
        }

        /// <summary>
        /// The loaded vessels already on rails before the jump (rails warp, or packed by range),
        /// ghost map vessels and the camera drone left out.
        /// </summary>
        private static List<Vessel> CollectAlreadyPackedLoadedVessels()
        {
            var packed = new List<Vessel>();
            if (FlightGlobals.VesselsLoaded == null)
                return packed;
            foreach (Vessel v in FlightGlobals.VesselsLoaded)
            {
                if (v == null || !v.packed)
                    continue;
                if (GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                    continue;
                packed.Add(v);
            }
            return packed;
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
                    case ForwardJumpStep.ZeroKrakensbaneFrame:
                        ZeroKrakensbaneFrameWhileAllPacked(placement.Kept.Count);
                        break;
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
                                "Forward jump: unpack held {0} fixed updates; {1} placed vessel(s) and {2} left on rails left to stock's unpack",
                                ForwardJumpUnpackHoldFixedUpdates, placement.Placed.Count, placement.LeftOnRails.Count));
                        break;
                    case ForwardJumpStep.IgnoreGForcesOnPlaced:
                        foreach (Vessel v in placement.Placed)
                        {
                            if (v == null)
                                continue;
                            v.IgnoreGForces(ForwardJumpIgnoreGForceFrames);
                            v.IgnoreSpeed(ForwardJumpIgnoreGForceFrames);
                        }
                        foreach (Vessel v in placement.LeftOnRails)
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

        /// <summary>
        /// <c>Krakensbane.ResetVelocityFrame(false)</c> (decompiled: <c>fetch.FrameVel.Zero()</c>,
        /// no <c>ChangeWorldVelocity</c>), the zeroing <c>Krakensbane.FixedUpdate</c> does at its
        /// next tick while the active vessel is packed, done before the kept vessels go off rails
        /// (see <see cref="ForwardJumpStep.ZeroKrakensbaneFrame"/>).
        /// </summary>
        private static void ZeroKrakensbaneFrameWhileAllPacked(int keptCount)
        {
            try
            {
                Vector3d frameVel = Krakensbane.GetFrameVelocity();
                Krakensbane.ResetVelocityFrame(false);
                ParsekLog.Verbose(Tag,
                    string.Format(ic,
                        "Forward jump: Krakensbane frame velocity {0:F1} m/s zeroed while the active vessel stays packed, before {1} kept vessel(s) go off rails",
                        frameVel.magnitude, keptCount));
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    string.Format(ic,
                        "Forward jump: failed to zero the Krakensbane frame velocity: {0}", ex.Message));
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
