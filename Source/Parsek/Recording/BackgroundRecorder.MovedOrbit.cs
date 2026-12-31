using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    internal partial class BackgroundRecorder
    {
        private int movedOrbitCheckFrame;
        private List<uint> movedOrbitPids;

        /// <summary>Cuts the open orbit segment of every on-rails ship whose live orbit is no
        /// longer the recorded one, and goes on with the new orbit (<see cref="MovedOrbit"/>). A
        /// ship that stood on the ground and is in orbit now gets a segment from here, and one
        /// that coasted and stands on the ground now ends its segment here.</summary>
        private void RecaptureMovedOnRailsOrbits(double currentUT)
        {
            if (++movedOrbitCheckFrame < MovedOrbit.CheckFrames)
                return;
            movedOrbitCheckFrame = 0;

            movedOrbitPids?.Clear();
            foreach (KeyValuePair<uint, BackgroundOnRailsState> kvp in onRailsStates)
            {
                BackgroundOnRailsState state = kvp.Value;
                if (IsBackgroundRecordingDestroyed(state.recordingId))
                    continue;
                Vessel v = vesselFinderOverride != null
                    ? vesselFinderOverride(kvp.Key)
                    : FlightRecorder.FindVesselByPid(kvp.Key);
                if (v == null || v.orbitDriver == null || v.orbit == null || v.mainBody == null)
                    continue;
                if (!state.hasOpenOrbitSegment || v.LandedOrSplashed)
                {
                    FollowBetweenGroundAndOrbit(state, v, currentUT);
                    continue;
                }
                OrbitSegment live = CreateOrbitSegmentFromVessel(v, currentUT, "Unknown");
                if (!MovedOrbit.WasMoved(state.currentOrbitSegment, live, v.mainBody.gravParameter,
                        currentUT, out double missMeters))
                    continue;
                (movedOrbitPids ?? (movedOrbitPids = new List<uint>())).Add(kvp.Key);
                ParsekLog.Info("BgRecorder",
                    "Orbit changed on rails, not by stock: pid="
                    + kvp.Key.ToString(CultureInfo.InvariantCulture)
                    + " rec=" + state.recordingId
                    + " body=" + state.currentOrbitSegment.bodyName + "->" + live.bodyName
                    + " sma=" + state.currentOrbitSegment.semiMajorAxis.ToString("F1", CultureInfo.InvariantCulture)
                    + "->" + live.semiMajorAxis.ToString("F1", CultureInfo.InvariantCulture)
                    + " missM=" + missMeters.ToString("F0", CultureInfo.InvariantCulture)
                    + " UT=" + currentUT.ToString("F2", CultureInfo.InvariantCulture));
            }

            for (int i = 0; movedOrbitPids != null && i < movedOrbitPids.Count; i++)
            {
                RecaptureOnRailsOrbit(movedOrbitPids[i], currentUT, vesselFinderOverride, "Moved ship");
                RefreshOnRailsFinalizationCache(
                    onRailsStates[movedOrbitPids[i]], currentUT, "background_orbit_moved", force: true);
            }
        }

        /// <summary>
        /// The half of the look for a ship that stands on the ground, or that did when its on-rails
        /// span opened. Stock never moves an unloaded or packed ship between ground and orbit, so
        /// a ship seen on the other side was put there by a mod.
        /// </summary>
        private void FollowBetweenGroundAndOrbit(BackgroundOnRailsState state, Vessel v, double currentUT)
        {
            // In physics the loaded sampler records it; the on-rails state is only the minimal
            // one a restored tree starts with.
            if (v.loaded && !v.packed)
                return;

            if (!v.LandedOrSplashed)
            {
                if (!state.groundPlace.HasValue)
                    return;
                OrbitSegment live = CreateOrbitSegmentFromVessel(v, currentUT, "Unknown");
                if (!MovedOrbit.IsOffTheGround(live, v.mainBody.gravParameter, v.mainBody.Radius,
                        state.groundPlace.Value, currentUT, out double height))
                    return;
                bool insideAtmosphere = FlightRecorder.ShouldSkipOrbitSegmentForAtmosphere(
                    v.mainBody.atmosphere, height, v.mainBody.atmosphereDepth);
                GoFromGroundToOrbit(state, live, insideAtmosphere, height);
                RefreshFinalizationCacheForVessel(v, state.recordingId,
                    FinalizationCacheOwner.BackgroundOnRails, "background_ground_to_orbit", force: true);
                return;
            }

            if (!state.hasOpenOrbitSegment)
            {
                // A ship restored from a save, or first seen after it was backgrounded, has no
                // place yet.
                if (!state.groundPlace.HasValue)
                    state.groundPlace = ReadGroundPlace(v);
                // The look after a move to the ground: the stay has a length now.
                if (state.groundStayStartUT.HasValue && currentUT > state.groundStayStartUT.Value)
                    WriteGroundStaySoFar(state, currentUT);
                return;
            }

            SurfacePosition place = ReadGroundPlace(v);
            if (!MovedOrbit.IsOffTheGround(state.currentOrbitSegment, v.mainBody.gravParameter,
                    v.mainBody.Radius, place, currentUT, out double coastHeight))
                return;
            GoFromOrbitToGround(state, place, currentUT, coastHeight);
            RefreshFinalizationCacheForVessel(v, state.recordingId,
                FinalizationCacheOwner.BackgroundOnRails, "background_orbit_to_ground", force: true);
        }

        /// <summary>
        /// Vessel-free half: ends the stay on the ground at <paramref name="live"/>'s start and
        /// opens it as the ship's orbit segment.
        /// </summary>
        private void GoFromGroundToOrbit(
            BackgroundOnRailsState state, OrbitSegment live, bool insideAtmosphere, double heightMeters)
        {
            string from = state.groundPlace.HasValue ? state.groundPlace.Value.ToString() : "(none)";
            int points = EndGroundStay(state, live.startUT);
            state.currentOrbitSegment = live;
            state.hasOpenOrbitSegment = true;
            state.packedInsideAtmosphere = insideAtmosphere;
            ParsekLog.Info("BgRecorder",
                "Ship on the ground put into orbit on rails, not by stock: pid="
                + state.vesselPid.ToString(CultureInfo.InvariantCulture)
                + " rec=" + state.recordingId
                + " from=[" + from + "]"
                + " body=" + (live.bodyName ?? "(null)")
                + " sma=" + live.semiMajorAxis.ToString("F1", CultureInfo.InvariantCulture)
                + " ecc=" + live.eccentricity.ToString("F4", CultureInfo.InvariantCulture)
                + " height=" + heightMeters.ToString("F0", CultureInfo.InvariantCulture)
                + " groundPoints=" + points.ToString(CultureInfo.InvariantCulture)
                + " UT=" + live.startUT.ToString("F2", CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Holds the recording on the ground up to <paramref name="ut"/> and forgets the place. The
        /// place alone (<c>SurfacePos</c>) has no time and would keep a ship without samples on the
        /// ground for its whole recording, so the stay is written as a section and it is dropped.
        /// Returns the number of samples the section has.
        /// </summary>
        private int EndGroundStay(BackgroundOnRailsState state, double ut)
        {
            SurfacePosition? place = state.groundPlace;
            state.groundPlace = null;
            state.groundStayStartUT = null;
            state.isLanded = false;
            if (!place.HasValue || !tree.Recordings.TryGetValue(state.recordingId, out Recording rec)
                || rec == null)
                return 0;

            double from = TryResolveLastRecordedUT(rec, out double lastUT, out string _) ? lastUT : rec.StartUT;
            int written = WriteGroundStay(rec, place.Value, from, ut);
            rec.SurfacePos = null;
            rec.ExplicitEndUT = ut;
            return written;
        }

        private void WriteGroundStaySoFar(BackgroundOnRailsState state, double ut)
        {
            double from = state.groundStayStartUT.Value;
            state.groundStayStartUT = null;
            if (!state.groundPlace.HasValue
                || !tree.Recordings.TryGetValue(state.recordingId, out Recording rec) || rec == null)
                return;
            int written = WriteGroundStay(rec, state.groundPlace.Value, from, ut);
            ParsekLog.Verbose("BgRecorder",
                "Stay on the ground after the move written: pid="
                + state.vesselPid.ToString(CultureInfo.InvariantCulture)
                + " rec=" + state.recordingId
                + " UT=" + from.ToString("F2", CultureInfo.InvariantCulture)
                + "-" + ut.ToString("F2", CultureInfo.InvariantCulture)
                + " groundPoints=" + written.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Writes a ship at rest at <paramref name="place"/> between two times as one closed
        /// surface section of two samples. Flat samples alone are not enough: the commit rebuilds
        /// them from the sections, and the orbit beside the stay is a section. Returns the number
        /// of samples, 0 when the times leave no stay.
        /// </summary>
        private static int WriteGroundStay(Recording rec, SurfacePosition place, double fromUT, double toUT)
        {
            if (!IsFiniteUT(fromUT) || !IsFiniteUT(toUT) || !(toUT > fromUT))
                return 0;
            var frames = new List<TrajectoryPoint>
            {
                CreateGroundPoint(place, fromUT),
                CreateGroundPoint(place, toUT)
            };
            if (rec.TrackSections == null)
                rec.TrackSections = new List<TrackSection>();
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = fromUT,
                endUT = toUT,
                source = TrackSectionSource.Background,
                frames = frames,
                checkpoints = new List<OrbitSegment>(),
                minAltitude = (float)place.altitude,
                maxAltitude = (float)place.altitude
            });
            foreach (TrajectoryPoint point in frames)
                if (rec.Points.Count == 0 || rec.Points[rec.Points.Count - 1].ut < point.ut)
                    ApplyTrajectoryPointToRecording(rec, point);
            rec.MarkFilesDirty();
            return frames.Count;
        }

        /// <summary>Vessel-free half: ends the open orbit segment and leaves the ship standing at
        /// <paramref name="place"/> from <paramref name="ut"/> on. The place gets no
        /// <c>SurfacePos</c> (<see cref="EndGroundStay"/>); the next look writes the stay.</summary>
        private void GoFromOrbitToGround(
            BackgroundOnRailsState state, SurfacePosition place, double ut, double coastHeightMeters)
        {
            CloseOrbitSegment(state, ut);
            state.packedInsideAtmosphere = false;
            state.isLanded = true;
            state.groundPlace = place;
            state.groundStayStartUT = ut;
            if (tree.Recordings.TryGetValue(state.recordingId, out Recording rec) && rec != null)
                rec.ExplicitEndUT = ut;
            ParsekLog.Info("BgRecorder",
                "Coasting ship put on the ground on rails, not by stock: pid="
                + state.vesselPid.ToString(CultureInfo.InvariantCulture)
                + " rec=" + state.recordingId
                + " to=[" + place + "]"
                + " orbitHeight=" + coastHeightMeters.ToString("F0", CultureInfo.InvariantCulture)
                + " UT=" + ut.ToString("F2", CultureInfo.InvariantCulture));
        }

        /// <summary>Where a landed, splashed or prelaunch ship stands.</summary>
        private static SurfacePosition ReadGroundPlace(Vessel v)
        {
            return new SurfacePosition
            {
                body = v.mainBody?.name ?? "Kerbin",
                latitude = v.latitude,
                longitude = v.longitude,
                altitude = v.altitude,
                rotation = v.srfRelRotation,
                rotationRecorded = true,
                situation = v.situation == Vessel.Situations.SPLASHED
                    ? SurfaceSituation.Splashed
                    : SurfaceSituation.Landed
            };
        }

        /// <summary>A sample of a ship at rest at <paramref name="place"/>.</summary>
        private static TrajectoryPoint CreateGroundPoint(SurfacePosition place, double ut)
        {
            return new TrajectoryPoint
            {
                ut = ut,
                latitude = place.latitude,
                longitude = place.longitude,
                altitude = place.altitude,
                rotation = place.rotation,
                velocity = Vector3.zero,
                bodyName = place.body,
                funds = Funding.Instance != null ? Funding.Instance.Funds : 0,
                science = ResearchAndDevelopment.Instance != null ? ResearchAndDevelopment.Instance.Science : 0,
                reputation = Reputation.Instance != null ? Reputation.CurrentRep : 0,
                recordedGroundClearance = double.NaN
            };
        }
    }
}
