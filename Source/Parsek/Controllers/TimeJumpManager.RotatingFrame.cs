using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>What the epoch-shift jump does with one loaded vessel.</summary>
    internal enum EpochShiftFrameVerdict
    {
        /// <summary>No rotating reference frame: the world is inertial, so the vessel's world
        /// state after the jump still is its epoch-shifted orbit.</summary>
        NoRotatingFrame,
        /// <summary>On the surface: it stays where it is on the ground, as before. A loaded
        /// surface vessel also holds the whole bubble on the ground.</summary>
        OnSurface,
        /// <summary>Not coasting on an orbit that clears the body (periapsis inside the
        /// atmosphere, or under the surface of an airless body: flying, hovering, landing, an
        /// EVA kerbal on its jetpack): it keeps its place over the ground, as before, and holds
        /// the whole bubble on the ground.</summary>
        NotOnAnOrbit,
        /// <summary>On an orbit that clears the body, but the bubble also holds a vessel tied to
        /// the ground: it keeps its place beside that vessel, so its orbit turns with the body,
        /// as before. If it is already on rails (a jump made during rails warp), stock decides
        /// as before: its own unpack in this frame (inside unpack range) keeps it at its world
        /// position, and beyond that range stock places it from its orbit.</summary>
        KeptWithTheGround,
        /// <summary>The whole bubble is on orbits and this vessel is already on rails: the
        /// unpack hold makes stock place it from its epoch-shifted orbit under the frame of the
        /// new clock, the same as a vessel the jump packs.</summary>
        AlreadyPacked,
        /// <summary>The whole bubble is on orbits and this vessel is in physics: put on rails
        /// before the shift so the shifted orbit, not the ground-fixed world state, carries it
        /// across the jump.</summary>
        PackForRotatingFrame,
    }

    /// <summary>The facts the epoch-shift frame rule reads for one loaded vessel.</summary>
    internal struct EpochShiftVesselFacts
    {
        internal bool Packed;
        /// <summary>LANDED, SPLASHED or PRELAUNCH.</summary>
        internal bool OnSurface;
        internal double PeriapsisAltitude;
        internal bool BodyHasAtmosphere;
        internal double AtmosphereDepth;
    }

    /// <summary>What <c>CaptureOrbitalStates</c> decided and did for the frame of one jump.</summary>
    internal struct EpochShiftFrameOutcome
    {
        /// <summary>A rotating frame is active and every loaded vessel coasts on an orbit that
        /// clears its body: the bubble keeps its orbits and the body turns under it.</summary>
        internal bool BubbleKeepsOrbits;
        /// <summary>Loaded vessels that hold the bubble on the ground (surface, or not on an
        /// orbit that clears the body).</summary>
        internal int GroundTied;
        /// <summary>Vessels the jump put on rails for the frame.</summary>
        internal int PackedForFrame;
        /// <summary>Captured (epoch-shifted) vessels that are on rails after the capture, the
        /// ones packed for the frame included.</summary>
        internal int PackedCaptured;
    }

    /// <summary>Which recorder re-captures one vessel's orbit after the epoch shift.</summary>
    internal enum EpochShiftRecaptureTarget
    {
        None,
        /// <summary>The active recorder records it: <c>FlightRecorder.OnCheatTeleport</c> with
        /// the time-jump cause, the placement path's seam.</summary>
        ActiveRecorder,
        /// <summary>Any other vessel: <c>BackgroundRecorder.RecaptureOnRailsOrbit</c>, which
        /// answers NotTracked for a vessel it does not record on rails.</summary>
        BackgroundRecorder,
    }

    internal static partial class TimeJumpManager
    {
        /// <summary>
        /// Fixed updates stock's unpack is held after an epoch-shift jump whose bubble keeps its
        /// orbits in a rotating frame (stock's own hold after an orbit set, <c>PostOrbitSet</c>).
        /// The first fixed update rebuilds <c>Planetarium.Zup</c> for the new clock and places
        /// every packed vessel from its orbit; the hold keeps <c>OrbitPhysicsManager.LateUpdate</c>
        /// from unpacking one at its pre-jump world position before that.
        /// </summary>
        internal const int EpochShiftRotatingFrameUnpackHoldFixedUpdates = 10;

        /// <summary>
        /// Pure. Whether a vessel coasts on an orbit that clears its body: not on the surface,
        /// periapsis above the atmosphere (airless: above the surface). The same floor as stock's
        /// ORBITING situation (<c>Vessel.updateSituation</c>: SUB_ORBITAL while
        /// <c>PeA</c> is under it) and the forward jump's <c>IntoAirOrGround</c> rule. An escape
        /// trajectory whose periapsis clears the body counts. Fails closed (false) on a
        /// non-finite periapsis or atmosphere depth.
        /// </summary>
        internal static bool IsOnAnOrbitClearOfBody(EpochShiftVesselFacts f)
        {
            if (f.OnSurface)
                return false;
            if (!IsFiniteValue(f.PeriapsisAltitude))
                return false;
            double floor = 0.0;
            if (f.BodyHasAtmosphere)
            {
                if (!IsFiniteValue(f.AtmosphereDepth) || f.AtmosphereDepth < 0.0)
                    return false;
                floor = f.AtmosphereDepth;
            }
            return f.PeriapsisAltitude > floor;
        }

        /// <summary>
        /// Pure. Whether the epoch-shift jump keeps the bubble on its orbits (true) or on the
        /// ground (false), and how many loaded vessels tie it to the ground.
        /// <para>The jump keeps the shape of the bubble: every vessel in it moves by the same
        /// rule. With no rotating frame the world is inertial and both rules agree. In a rotating
        /// frame (some body has <c>inverseRotation</c> set, the world co-rotates with it) they
        /// differ by the body's turn over the jump: a vessel in physics keeps its world state,
        /// which is fixed to the ground, so stock rebuilds its orbit turned about the body's axis
        /// (<see cref="ComputeRotatingFrameTurnDegrees"/>; 66.8 deg for 4000 s at Kerbin), while a
        /// packed vessel is placed from its epoch-shifted orbit, which is inertial. So:</para>
        /// <list type="bullet">
        /// <item>Every loaded vessel coasts on an orbit that clears its body
        /// (<see cref="IsOnAnOrbitClearOfBody"/>): the bubble keeps its orbits and the body
        /// turns under it. Every one is packed, so a station beside an orbiting tug keeps its
        /// orbit (lane LSD-5).</item>
        /// <item>Anything else in the bubble (a vessel on the surface, flying, hovering or
        /// landing, an EVA kerbal on its jetpack): the bubble keeps its place over the ground,
        /// as before. Packing only the orbiting vessels would move them R x omega x jump away
        /// from the rest (about 9 m/s of jump at the Mun's equator).</item>
        /// </list>
        /// <para>The rotating frame is on while the active vessel is under its body's
        /// rotating-frame threshold, so the players' epoch-shift jump (Real Spawn Control's Warp
        /// with a landed, splashed or prelaunch active vessel; an orbital one takes the
        /// placement path) always reads ground here.</para>
        /// </summary>
        internal static bool DecideBubbleKeepsOrbits(
            bool rotatingFrameActive, IList<EpochShiftVesselFacts> loaded, out int groundTied)
        {
            groundTied = 0;
            if (loaded != null)
            {
                for (int i = 0; i < loaded.Count; i++)
                    if (!IsOnAnOrbitClearOfBody(loaded[i]))
                        groundTied++;
            }
            return rotatingFrameActive && loaded != null && loaded.Count > 0 && groundTied == 0;
        }

        /// <summary>
        /// Pure. What the epoch-shift jump does with one loaded vessel, given the bubble decision
        /// (<see cref="DecideBubbleKeepsOrbits"/>).
        /// </summary>
        internal static EpochShiftFrameVerdict DecideEpochShiftFrame(
            bool rotatingFrameActive, bool bubbleKeepsOrbits, EpochShiftVesselFacts f)
        {
            if (!rotatingFrameActive)
                return EpochShiftFrameVerdict.NoRotatingFrame;
            if (f.OnSurface)
                return EpochShiftFrameVerdict.OnSurface;
            if (!IsOnAnOrbitClearOfBody(f))
                return EpochShiftFrameVerdict.NotOnAnOrbit;
            if (!bubbleKeepsOrbits)
                return EpochShiftFrameVerdict.KeptWithTheGround;
            if (f.Packed)
                return EpochShiftFrameVerdict.AlreadyPacked;
            return EpochShiftFrameVerdict.PackForRotatingFrame;
        }

        /// <summary>
        /// Pure. Whether the jump holds stock's unpack: when the bubble keeps its orbits and any
        /// captured vessel is on rails, whether the jump packed it or it was packed already (a
        /// jump during rails warp: <c>TimeWarp.SetRate(0, true)</c> leaves every vessel packed,
        /// and without the hold <c>OrbitPhysicsManager.LateUpdate</c> unpacks it in this frame
        /// at its pre-jump world position, before a fixed update places it under the new frame).
        /// A bubble kept on the ground gets no hold, as before.
        /// </summary>
        internal static bool ShouldHoldUnpackAfterEpochShift(bool bubbleKeepsOrbits, int packedCaptured)
        {
            return bubbleKeepsOrbits && packedCaptured > 0;
        }

        /// <summary>
        /// Pure. Which recorder re-captures a captured vessel's orbit after the epoch shift.
        /// Only under the unpack hold, and only for a vessel on rails: its recorded orbit segment
        /// was opened from the pre-shift orbit (at its go-on-rails, inside this jump or before
        /// it), and stock now places it from the shifted one. A vessel in physics keeps recording
        /// points; a bubble kept on the ground re-captures nothing, as before.
        /// </summary>
        internal static EpochShiftRecaptureTarget DecideEpochShiftRecapture(
            bool unpackHeld, bool packed, bool activeRecorderLive, uint vesselPid, uint recordingVesselPid)
        {
            if (!unpackHeld || !packed)
                return EpochShiftRecaptureTarget.None;
            if (activeRecorderLive && vesselPid == recordingVesselPid)
                return EpochShiftRecaptureTarget.ActiveRecorder;
            return EpochShiftRecaptureTarget.BackgroundRecorder;
        }

        /// <summary>
        /// Pure. How far (degrees, in [0, 360)) a body turns about its axis over
        /// <paramref name="jumpSeconds"/>: the angle by which an orbit is turned when a vessel
        /// in physics keeps its world state across an epoch-shift jump in that body's rotating
        /// frame. NaN on a non-finite or negative jump or a non-positive period.
        /// </summary>
        internal static double ComputeRotatingFrameTurnDegrees(double jumpSeconds, double rotationPeriodSeconds)
        {
            if (!IsFiniteValue(jumpSeconds) || jumpSeconds < 0.0
                || !IsFiniteValue(rotationPeriodSeconds) || rotationPeriodSeconds <= 0.0)
                return double.NaN;
            double turns = jumpSeconds / rotationPeriodSeconds;
            return (turns - Math.Floor(turns)) * 360.0;
        }

        /// <summary>The frame rule's facts for one loaded vessel.</summary>
        private static EpochShiftVesselFacts ReadEpochShiftFacts(Vessel v)
        {
            CelestialBody body = v.mainBody;
            return new EpochShiftVesselFacts
            {
                Packed = v.packed,
                OnSurface = v.situation == Vessel.Situations.LANDED
                    || v.situation == Vessel.Situations.SPLASHED
                    || v.situation == Vessel.Situations.PRELAUNCH,
                PeriapsisAltitude = v.orbit != null ? v.orbit.PeA : double.NaN,
                BodyHasAtmosphere = body != null && body.atmosphere,
                AtmosphereDepth = body != null ? body.atmosphereDepth : 0.0,
            };
        }

        /// <summary>
        /// After the epoch shift under the unpack hold: re-captures the recorded orbit of every
        /// captured vessel on rails through the placement path's seams
        /// (<see cref="DecideEpochShiftRecapture"/>), so a recording does not carry the pre-shift
        /// orbit past the jump.
        /// </summary>
        private static void RecaptureRecordersAfterEpochShift(
            List<(Vessel v, Vector3d pos, Vector3d vel, CelestialBody body, double oldMeanAnomaly)> capturedStates,
            bool unpackHeld, FlightRecorder recorder, BackgroundRecorder background, double targetUT)
        {
            if (!unpackHeld || capturedStates == null)
                return;
            bool activeLive = recorder != null && recorder.IsRecording;
            uint recordingPid = recorder != null ? recorder.RecordingVesselId : 0u;
            string activeOutcome = "none";
            int bgRecaptured = 0;
            int bgOther = 0;
            for (int i = 0; i < capturedStates.Count; i++)
            {
                Vessel v = capturedStates[i].v;
                if (v == null)
                    continue;
                EpochShiftRecaptureTarget target = DecideEpochShiftRecapture(
                    unpackHeld, v.packed, activeLive, v.persistentId, recordingPid);
                try
                {
                    if (target == EpochShiftRecaptureTarget.ActiveRecorder)
                    {
                        activeOutcome = recorder.OnCheatTeleport(
                            v, capturedStates[i].body, TeleportCause.TimeJump).ToString();
                    }
                    else if (target == EpochShiftRecaptureTarget.BackgroundRecorder && background != null)
                    {
                        BackgroundRecaptureOutcome o = background.RecaptureOnRailsOrbit(v.persistentId, targetUT);
                        if (o == BackgroundRecaptureOutcome.Recaptured || o == BackgroundRecaptureOutcome.ReplacedSameUT)
                            bgRecaptured++;
                        else
                            bgOther++;
                    }
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag,
                        string.Format(ic,
                            "Epoch shift: recorder re-capture failed pid={0} target={1} error={2}",
                            v.persistentId, target, ex.Message));
                }
            }
            ParsekLog.Info(Tag,
                string.Format(ic,
                    "Epoch shift: recorded orbits re-captured after the shift at UT={0:F2}: active={1} background={2} (not re-captured {3})",
                    targetUT, activeOutcome, bgRecaptured, bgOther));
        }

        /// <summary>The body whose rotating frame is active now, or null (the world is inertial).</summary>
        private static CelestialBody ReadRotatingFrameBody()
        {
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            if (bodies == null)
                return null;
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i] != null && bodies[i].inverseRotation)
                    return bodies[i];
            return null;
        }

        /// <summary>The "frame=" fields of the epoch-shift jump's start line.</summary>
        private static string FormatRotatingFrameFields(CelestialBody rotatingBody, double jumpSeconds)
        {
            if (rotatingBody == null)
                return "frame=inertial";
            double turn = ComputeRotatingFrameTurnDegrees(jumpSeconds, rotatingBody.rotationPeriod);
            return string.Format(ic, "frame=rotating body={0} turn={1:F2}deg",
                rotatingBody.bodyName, turn);
        }

        /// <summary>The frame decision line of one jump (Info, once per jump in a rotating frame).</summary>
        internal static string FormatEpochShiftFrameDecision(
            string bodyName, int loadedCount, int groundTied, bool bubbleKeepsOrbits)
        {
            return string.Format(ic,
                "Epoch shift frame: rotating body={0} loaded={1} groundTied={2} bubble={3}",
                bodyName ?? "(null)", loadedCount, groundTied,
                bubbleKeepsOrbits
                    ? "keeps its orbits (every loaded vessel is on rails across the jump; the body turns under them)"
                    : "keeps its place over the ground (as before; orbits in the bubble turn with the body)");
        }
    }
}
