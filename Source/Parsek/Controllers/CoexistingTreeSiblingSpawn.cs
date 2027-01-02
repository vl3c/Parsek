using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>Outcome of <see cref="CoexistingTreeSiblingSpawn.Classify"/>.</summary>
    internal enum TreeSiblingOverlapVerdict
    {
        /// <summary>The blocker is not the spawn of another recording in the spawning recording's committed tree.</summary>
        NotTreeSibling = 0,
        /// <summary>Same-tree sibling spawn that co-existed with the spawning recording at its recorded spot: not a collision.</summary>
        Exempt = 1,
        /// <summary>Same-tree sibling spawn whose recorded interval never overlapped the spawning recording's.</summary>
        NotCoexisting = 2,
        /// <summary>Same-tree sibling spawn that no longer sits where its recording left it (moved, nudged, or walked back).</summary>
        Displaced = 3,
        /// <summary>
        /// Walkback candidate: at the candidate's recorded UT the sibling was not yet standing at
        /// its spot (not placed yet, still driving there) or no longer existed.
        /// </summary>
        NotAtSpotAtCandidateUT = 4,
        /// <summary>
        /// Other-tree blocker whose committed tree was not committed before the spawning
        /// recording's tree: it was not there when the spawning recording was made.
        /// </summary>
        NotCommittedBefore = 5,
        /// <summary>
        /// Other-tree blocker whose recorded history had not ended standing at its spot by the
        /// spawning member's reference UT (its end, or the walkback candidate's UT): it arrived
        /// later, or it was still a replay (a ghost) then, or its history does not end standing.
        /// </summary>
        NotStandingByThen = 6,
        /// <summary>
        /// Other-tree blocker, but the spawning member is neither an EVA kerbal nor a placed
        /// ground part: the other-tree exemption does not apply, the de-overlap still pushes.
        /// </summary>
        SpawningNotKerbalOrPlacedPart = 7,
    }

    /// <summary>How a live blocker was identified as the vessel of a committed recording.</summary>
    internal enum OverlapBlockerKind
    {
        None = 0,
        /// <summary>
        /// The vessel the recording's spawn stamp names: a Parsek spawn, or the recorded vessel
        /// itself adopted as the spawn.
        /// </summary>
        Spawn = 1,
        /// <summary>The recording's own recorded vessel, still live, with no spawn stamp.</summary>
        Original = 2,
    }

    /// <summary>What the spawning member is, for the other-tree exemption's scope and reference UT.</summary>
    internal enum SpawningMemberKind
    {
        /// <summary>Any other vessel (a vehicle): out of the other-tree exemption's scope.</summary>
        Other = 0,
        /// <summary>An EVA kerbal.</summary>
        EvaKerbal = 1,
        /// <summary>A placed ground part (a GroundPartPlaced member).</summary>
        PlacedPart = 2,
    }

    /// <summary>Which rule exempted a blocker, if any.</summary>
    internal enum OverlapExemptionScope
    {
        None = 0,
        SameTree = 1,
        OtherTree = 2,
        /// <summary>The spawning ship stood on another ship at its end, and that one is still there.</summary>
        StoodOnShip = 3,
    }

    /// <summary>Outcome of <see cref="CoexistingTreeSiblingSpawn.ClassifyStoodOnShip"/>.</summary>
    internal enum StoodOnShipVerdict
    {
        /// <summary>Out of the rule's reach: no note (an older recording, or a ship that stood on no
        /// ship), a kerbal or a placed part, no surface end, or a walkback candidate.</summary>
        NotApplicable = 0,
        /// <summary>The blocker is a noted ship that has not moved, and so is a ship touched at the end.</summary>
        Exempt = 1,
        /// <summary>The recording now ends elsewhere than where the note was taken.</summary>
        EndedElsewhere = 2,
        /// <summary>The blocker did not stand there when the recording ended.</summary>
        BlockerNotNoted = 3,
        /// <summary>The blocker stood there, but has moved, turned or changed its pose since.</summary>
        BlockerMoved = 4,
        /// <summary>None of the ships touched at the end is in the world now.</summary>
        TouchedShipGone = 5,
        /// <summary>A ship touched at the end is there, but moved, turned or changed its pose since.</summary>
        TouchedShipMoved = 6,
        /// <summary>A ship touched at the end is of the same flight, ended no later, and is about to
        /// be put back: its turn just comes after this one's.</summary>
        TouchedShipDue = 7,
    }

    /// <summary>
    /// Spawn-collision exemption for vessels one committed tree put side by side.
    ///
    /// <para>A tree records vessels that stood a few metres apart at the same time: the parts of
    /// a Breaking Ground cluster an EVA kerbal placed (each its own GroundPartPlaced member), the
    /// rover and the kerbal that end among them. Stock physics already resolved those positions
    /// when the tree was recorded, so when Parsek materializes the members one after another, an
    /// overlap between a member's spawn and a live vessel Parsek itself spawned from ANOTHER member
    /// of the SAME committed tree is not a collision. The spawn-collision box (default 2.5 m part
    /// cube plus 5 m padding per side, a 12.6 m cube) otherwise refuses every member after the
    /// first, and the trajectory walkback exhausts because a stationary member's whole trajectory
    /// sits inside the box.</para>
    ///
    /// <para>The exemption is narrow: the blocker must be positively identified as a sibling's
    /// vessel - its SPAWN through <see cref="VesselLaunchIdentity.LiveVesselIsRecordedSpawn"/>
    /// (launch Guid gated, so a relaunch of the same craft that reuses the baked pid never
    /// matches), or the sibling's own recorded vessel still live (a positive pid + launch Guid
    /// match) - never a segment of the spawning member's own launch, and it must still stand within
    /// <see cref="PlacementToleranceMeters"/> (horizontal) of the spot that vessel's latest
    /// recorded segment ends at. The player's own unrecorded craft and a sibling the player has
    /// since driven elsewhere keep blocking.</para>
    ///
    /// <para>A vessel of ANOTHER committed tree (the capsule an EVA kerbal left, recorded in an
    /// earlier flight) is exempted only for an EVA kerbal or a placed ground part and only on
    /// evidence from its own committed history that it was already standing there when the
    /// spawning member was recorded and has not moved since (<see cref="ClassifyOtherTree"/>;
    /// operator ruling 2026-09-29). A vessel that arrived later still pushes.</para>
    ///
    /// <para>A ship that stood ON another ship when its recording ended comes back on it while that
    /// one is still there and has not moved (<see cref="ClassifyStoodOnShip"/>; owner ruling
    /// 2026-12-28). The proof is the note taken at the end of the recording, never a guess from the
    /// blocker's history: that is the same for a deck and for two deliveries to one spot.</para>
    ///
    /// <para>The time gate differs by site. At an end-of-recording spawn (no candidate UT) it asks
    /// whether the two recordings' existence overlapped; spawnable leaves persist past their end,
    /// so for two spawnable leaves that always holds and the gate is defensive only. At a walkback
    /// candidate (a point earlier on the spawning vessel's own trajectory, with its recorded UT) it
    /// asks whether the sibling was already standing at its spot AT THAT UT: a rover that drove
    /// through a spot where a part was placed later must not be walked back into that part.</para>
    /// </summary>
    internal static class CoexistingTreeSiblingSpawn
    {
        private const string Tag = "SpawnCollision";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>
        /// Horizontal distance a sibling spawn may stand from its recorded spawn spot and still
        /// count as "where the tree put it". Horizontal only: the landed spawn path lifts a vessel
        /// recorded below the PQS floor by a few metres (observed +2.4 m on a placed RTG), which is
        /// not a move.
        /// </summary>
        internal const double PlacementToleranceMeters = 3.0;

        /// <summary>Grep-stable literal of the Info line logged when an overlap is exempted.</summary>
        internal const string ExemptLogLiteral = "Overlap exempt: co-existing tree sibling";

        /// <summary>Grep-stable literal of the Info line logged when a same-tree sibling still blocks.</summary>
        internal const string NotExemptLogLiteral = "Overlap not exempt: tree sibling";

        /// <summary>
        /// Grep-stable literal of the Info line logged when a vessel of an EARLIER committed tree,
        /// already standing there when the spawning member was recorded, is exempted.
        /// </summary>
        internal const string OtherTreeExemptLogLiteral = "Overlap exempt: other-tree vessel standing there first";

        /// <summary>Grep-stable literal of the Info line logged when an other-tree vessel still blocks.</summary>
        internal const string OtherTreeNotExemptLogLiteral = "Overlap not exempt: other-tree vessel";

        /// <summary>
        /// Grep-stable literal of the Info line logged when a blocker is exempted because the
        /// spawning ship stood on a ship that is still there.
        /// </summary>
        internal const string StoodOnShipExemptLogLiteral = "Overlap exempt: stood on a ship that is still there";

        /// <summary>Grep-stable literal of the Info line logged when a ship with such a note is moved
        /// aside after all; the verdict and the reason follow.</summary>
        internal const string StoodOnShipNotExemptLogLiteral = "Overlap not exempt: stood on a ship";

        /// <summary>
        /// How far a noted ship may have moved where the spawning ship stands, and still count as
        /// unmoved: the size of a contact, since the spawning ship goes back to its old absolute
        /// place and a larger move puts it inside the other one or in the air. Nothing but a real
        /// move comes near it: a landed ship's saved place is its root part's (stock
        /// <c>Vessel.UpdatePosVel</c> reads <c>vesselTransform.position</c>, not the centre of mass,
        /// so burnt or pumped fuel does not shift it), it is held while the ship is packed or
        /// unloaded, and <c>ProtoVessel</c> copies the same numbers. What is left is the settling
        /// when it comes off rails, which stock itself corrects from 0.1 m on
        /// (<c>Vessel.CheckGroundCollision</c>).
        /// <para>The same limits hold afloat. Stock has no waves: <c>PartBuoyancy.FixedUpdate</c> takes
        /// the depth from the altitude alone (nothing writes its <c>waterLevel</c> or
        /// <c>Vessel.waterOffset</c>), and a packed Splashed ship is held like a landed one. What can
        /// raise a deck is the weight of the ship that is not on it now: its tonnes over twice the
        /// deck's square metres at the waterline (<c>PhysicsGlobals.BuoyancyScalar</c> 2), 0.13 m for
        /// 15 t on 60 m2. A deck that comes up further would have the ship put inside it.</para>
        /// </summary>
        internal const double StoodOnShipSidewaysToleranceMeters = 0.3;
        internal const double StoodOnShipHeightToleranceMeters = 0.2;

        /// <summary>How much later the ship below may end and still count as put back with the one on
        /// it: the ships of one flight end at the scene change, each at its own last sample.</summary>
        internal const double StoodOnShipDueToleranceSeconds = 1.0;

        /// <summary>How far a noted ship may have turned, whatever that moves where the spawning ship's
        /// root part stands: 0.2 m at 10 m from it, so its hull stays clear of the deck's too.</summary>
        internal const double StoodOnShipTurnToleranceDegrees = 1.0;

        /// <summary>
        /// True when a recording's vessel stays in the world after its recorded end: a leaf whose
        /// terminal state leaves the vessel intact (landed, splashed, orbiting, suborbital). Tail
        /// trimming shortens such a recording without ending the vessel.
        /// </summary>
        internal static bool PersistsPastEnd(Recording rec)
        {
            if (rec == null || !string.IsNullOrEmpty(rec.ChildBranchPointId)
                || !rec.TerminalStateValue.HasValue)
                return false;
            switch (rec.TerminalStateValue.Value)
            {
                case TerminalState.Landed:
                case TerminalState.Splashed:
                case TerminalState.Orbiting:
                case TerminalState.SubOrbital:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// True when the two recordings' vessels existed at the same time in the recording:
        /// [start, end] intervals overlap, with a persisting terminal extending its end to infinity.
        /// </summary>
        internal static bool RecordedIntervalsCoexist(Recording a, Recording b)
        {
            if (a == null || b == null) return false;
            double aEnd = PersistsPastEnd(a) ? double.PositiveInfinity : a.EndUT;
            double bEnd = PersistsPastEnd(b) ? double.PositiveInfinity : b.EndUT;
            return Math.Max(a.StartUT, b.StartUT) <= Math.Min(aEnd, bEnd);
        }

        /// <summary>
        /// True when <paramref name="sibling"/> stood at its spawn spot at <paramref name="ut"/>:
        /// it had arrived there (<paramref name="siblingArrivalUT"/>, see
        /// <see cref="SiblingArrivalAtSpotUT"/>) and had not yet ended, unless its terminal
        /// persists past its recorded end.
        /// </summary>
        internal static bool SiblingAtSpotAtUT(Recording sibling, double ut, double siblingArrivalUT)
        {
            if (sibling == null || double.IsNaN(ut) || double.IsNaN(siblingArrivalUT)) return false;
            if (ut < siblingArrivalUT) return false;
            return PersistsPastEnd(sibling) || ut <= sibling.EndUT;
        }

        /// <summary>
        /// Earliest recorded UT from which <paramref name="sibling"/> stayed within
        /// <paramref name="toleranceMeters"/> (horizontal) of (<paramref name="spotLat"/>,
        /// <paramref name="spotLon"/>) on <paramref name="spotBody"/> to the end of its trajectory:
        /// the placement UT for a placed part, the parking UT for a vehicle. Walks the flat points
        /// back from the last one and stops at the first point that is elsewhere, on another body,
        /// or inside a non-Absolute track section (Relative points carry anchor-local metres, not
        /// lat/lon). PositiveInfinity when even the last point is not at the spot.
        /// </summary>
        internal static double SiblingArrivalAtSpotUT(
            Recording sibling, string spotBody, double spotLat, double spotLon,
            double bodyRadius, double toleranceMeters)
        {
            if (sibling == null || sibling.Points == null || sibling.Points.Count == 0
                || string.IsNullOrEmpty(spotBody))
                return double.PositiveInfinity;
            double arrival = double.PositiveInfinity;
            for (int i = sibling.Points.Count - 1; i >= 0; i--)
            {
                TrajectoryPoint pt = sibling.Points[i];
                if (!string.Equals(pt.bodyName, spotBody, StringComparison.Ordinal)) break;
                int sectionIdx = TrajectoryMath.FindTrackSectionForUT(sibling.TrackSections, pt.ut);
                if (sectionIdx >= 0
                    && sibling.TrackSections[sectionIdx].referenceFrame != ReferenceFrame.Absolute)
                    break;
                double d = SpawnCollisionDetector.SurfaceDistance(
                    pt.latitude, pt.longitude, spotLat, spotLon, bodyRadius);
                if (d > toleranceMeters) break;
                arrival = pt.ut;
            }
            return arrival;
        }

        /// <summary>
        /// Pure verdict for an overlap between <paramref name="spawning"/>'s spawn and the live
        /// spawn of <paramref name="sibling"/>, which stands
        /// <paramref name="siblingDisplacementMeters"/> (horizontal) from its recorded spawn spot.
        /// <paramref name="candidateUT"/> is NaN at the end-of-recording spawn position (the time
        /// gate is recorded-interval overlap) and the recorded UT of the candidate during a
        /// walkback (the time gate is "the sibling stood at its spot at that UT", from
        /// <paramref name="siblingArrivalUT"/>).
        /// </summary>
        internal static TreeSiblingOverlapVerdict Classify(
            Recording spawning, Recording sibling, double siblingDisplacementMeters, double toleranceMeters,
            double candidateUT = double.NaN, double siblingArrivalUT = double.NaN)
        {
            if (spawning == null || sibling == null) return TreeSiblingOverlapVerdict.NotTreeSibling;
            if (string.IsNullOrEmpty(spawning.TreeId)
                || !string.Equals(spawning.TreeId, sibling.TreeId, StringComparison.Ordinal))
                return TreeSiblingOverlapVerdict.NotTreeSibling;
            if (ReferenceEquals(spawning, sibling)
                || string.Equals(spawning.RecordingId, sibling.RecordingId, StringComparison.Ordinal))
                return TreeSiblingOverlapVerdict.NotTreeSibling;
            if (double.IsNaN(candidateUT))
            {
                if (!RecordedIntervalsCoexist(spawning, sibling))
                    return TreeSiblingOverlapVerdict.NotCoexisting;
            }
            else if (!SiblingAtSpotAtUT(sibling, candidateUT, siblingArrivalUT))
            {
                return TreeSiblingOverlapVerdict.NotAtSpotAtCandidateUT;
            }
            if (double.IsNaN(siblingDisplacementMeters) || siblingDisplacementMeters > toleranceMeters)
                return TreeSiblingOverlapVerdict.Displaced;
            return TreeSiblingOverlapVerdict.Exempt;
        }

        /// <summary>
        /// Horizontal distance from a candidate's live (lat, lon) to the spot
        /// <paramref name="sibling"/>'s spawn uses (<see cref="VesselSpawner.SelectSpawnCoordinates(Recording, TrajectoryPoint?, out string, out double, out double, out double)"/>).
        /// PositiveInfinity when the sibling has no spawn coordinates or they are on another body.
        /// </summary>
        internal static double SiblingDisplacementMeters(
            Recording sibling, string candidateBodyName, double candidateLat, double candidateLon, double bodyRadius)
        {
            if (!TryGetSiblingSpawnSpot(sibling, out string bodyName, out double lat, out double lon, out _))
                return double.PositiveInfinity;
            if (string.IsNullOrEmpty(candidateBodyName)
                || !string.Equals(bodyName, candidateBodyName, StringComparison.Ordinal))
                return double.PositiveInfinity;
            return SpawnCollisionDetector.SurfaceDistance(lat, lon, candidateLat, candidateLon, bodyRadius);
        }

        private static bool TryGetSiblingSpawnSpot(
            Recording sibling, out string bodyName, out double lat, out double lon, out double alt)
        {
            bodyName = null; lat = 0; lon = 0; alt = 0;
            if (sibling == null) return false;
            TrajectoryPoint? lastPt = sibling.Points != null && sibling.Points.Count > 0
                ? (TrajectoryPoint?)sibling.Points[sibling.Points.Count - 1]
                : null;
            VesselSpawner.SpawnCoordinateSource source = VesselSpawner.SelectSpawnCoordinates(
                sibling, lastPt, out bodyName, out lat, out lon, out alt);
            return source != VesselSpawner.SpawnCoordinateSource.None;
        }

        /// <summary>
        /// Pure core of the same-tree exemption (kept for its callers and tests): the blocker is
        /// looked up among <paramref name="treeRecordings"/> only. See <see cref="EvaluateBlocker"/>.
        /// </summary>
        internal static TreeSiblingOverlapVerdict Evaluate(
            IEnumerable<Recording> treeRecordings, Recording spawning,
            uint candidatePid, string candidateGuid,
            string candidateBodyName, double candidateLat, double candidateLon, double bodyRadius,
            out Recording sibling, out double displacementMeters, double candidateUT = double.NaN)
        {
            return EvaluateBlocker(
                treeRecordings, null, null, spawning, SpawningMemberKind.Other,
                candidatePid, candidateGuid, candidateBodyName, candidateLat, candidateLon, bodyRadius,
                out sibling, out _, out displacementMeters, candidateUT);
        }

        /// <summary>
        /// True only when both recordings carry the same vessel pid AND both launch Guids are
        /// known and equal: the chain segments of one physical launch. Never degrades to a bare
        /// pid match (the pid is craft-baked, so two launches of one craft share it).
        /// </summary>
        internal static bool PositivelySameLaunch(Recording a, Recording b)
        {
            if (a == null || b == null) return false;
            if (a.VesselPersistentId == 0 || a.VesselPersistentId != b.VesselPersistentId) return false;
            string ga = VesselLaunchIdentity.NormalizeGuid(a.RecordedVesselGuid);
            string gb = VesselLaunchIdentity.NormalizeGuid(b.RecordedVesselGuid);
            return ga != null && gb != null && string.Equals(ga, gb, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// True when the live candidate is the vessel <paramref name="rec"/>'s spawn stamp names
        /// (<see cref="VesselLaunchIdentity.LiveVesselIsRecordedSpawn"/>: a Parsek spawn, or the
        /// recorded vessel itself adopted as the spawn). <paramref name="strict"/> (other trees)
        /// accepts an adoption stamp only on a POSITIVE launch match (pid and both Guids known and
        /// equal); the same tree keeps the predicate's behaviour (a Guid unknown on one side is not
        /// conclusive).
        /// </summary>
        internal static bool MatchesSpawnStamp(
            Recording rec, uint candidatePid, string candidateGuid, bool strict)
        {
            if (rec == null || candidatePid == 0) return false;
            if (!VesselLaunchIdentity.LiveVesselIsRecordedSpawn(rec, candidatePid, candidateGuid)) return false;
            bool adoptionStamp = rec.VesselPersistentId != 0
                && rec.SpawnedVesselPersistentId == rec.VesselPersistentId;
            return !strict || !adoptionStamp
                || VesselLaunchIdentity.LiveVesselIsPositivelyRecordedLaunch(rec, candidatePid, candidateGuid);
        }

        /// <summary>
        /// Is the vessel one the committed flight of <paramref name="spawning"/> left behind: a piece, a
        /// kerbal or a ship of its tree, as recorded or as Parsek put it back?
        /// </summary>
        internal static bool IsOfOwnFlight(Recording spawning, uint pid, string launchGuid)
        {
            RecordingTree tree = FindCommittedTree(RecordingStore.CommittedTrees, spawning?.TreeId, out _);
            if (tree?.Recordings == null || pid == 0) return false;
            foreach (Recording r in tree.Recordings.Values)
                if (r != null && (MatchesSpawnStamp(r, pid, launchGuid, strict: true)
                    || VesselLaunchIdentity.LiveVesselIsPositivelyRecordedLaunch(r, pid, launchGuid)))
                    return true;
            return false;
        }

        private static bool IsSpawningOwnLaunch(Recording spawning, Recording r)
        {
            if (ReferenceEquals(r, spawning)) return true;
            if (string.Equals(r.RecordingId, spawning.RecordingId, StringComparison.Ordinal)) return true;
            return PositivelySameLaunch(r, spawning);
        }

        private static bool IsLaterSegment(Recording candidate, Recording current)
        {
            if (candidate.EndUT > current.EndUT) return true;
            return candidate.EndUT == current.EndUT && PersistsPastEnd(candidate) && !PersistsPastEnd(current);
        }

        /// <summary>
        /// The UT from which the spawning member stood at the spot it spawns at: a placed part's
        /// recording start (the placement), an EVA kerbal's arrival at the start of its trailing
        /// run within <see cref="PlacementToleranceMeters"/> of its spawn spot
        /// (<see cref="SiblingArrivalAtSpotUT"/>). PositiveInfinity when that cannot be derived
        /// (no spawn spot, or the trajectory does not end there), which never exempts.
        /// </summary>
        internal static double SpawningArrivalUT(Recording spawning, SpawningMemberKind kind, double bodyRadius)
        {
            if (spawning == null) return double.PositiveInfinity;
            if (kind == SpawningMemberKind.PlacedPart) return spawning.StartUT;
            if (!TryGetSiblingSpawnSpot(spawning, out string body, out double lat, out double lon, out _))
                return double.PositiveInfinity;
            return SiblingArrivalAtSpotUT(spawning, body, lat, lon, bodyRadius, PlacementToleranceMeters);
        }

        /// <summary>
        /// The UT by which an other-tree blocker must already have been standing: the walkback
        /// candidate's recorded UT, else the spawning member's arrival at its spot
        /// (<see cref="SpawningArrivalUT"/>). Not its recording end: a kerbal standing on a spot
        /// since UT 600 whose recording runs to 1200 was there first when a vessel lands beside
        /// him at 1100.
        /// </summary>
        internal static double OtherTreeReferenceUT(double spawningArrivalUT, double candidateUT)
        {
            return double.IsNaN(candidateUT) ? spawningArrivalUT : candidateUT;
        }

        /// <summary>
        /// Pure verdict for an overlap between <paramref name="spawning"/>'s spawn and the live
        /// vessel of <paramref name="blockerLatest"/> (that vessel's LATEST recorded segment),
        /// which belongs to a different committed tree. Operator ruling 2026-09-29: an EVA kerbal
        /// or a placed ground part is not pushed off its recorded spot by a vessel that was
        /// already standing there when its recording was made and has not moved since; a vessel
        /// that arrived later still pushes it. Parsek records no foreign vessel's position during
        /// a recording, so "already standing there" is proven from the blocker's OWN committed
        /// history, all of which is required:
        /// <list type="bullet">
        /// <item>the spawning member is an EVA kerbal or a placed ground part (the ruling's scope;
        /// a vehicle keeps the #duplicate-stack de-overlap);</item>
        /// <item>the blocker's tree was committed BEFORE the spawning member's tree, so it existed
        /// when this recording was made rather than in a timeline recorded afterwards;</item>
        /// <item>its latest segment is a leaf that persists standing (<see cref="PersistsPastEnd"/>)
        /// and ended at or before the reference UT (<see cref="OtherTreeReferenceUT"/>: the
        /// spawning member's ARRIVAL at its spot, or the walkback candidate's UT): a history still
        /// running then was a replay (a ghost, not a vessel), a later end is a later arrival;</item>
        /// <item>it still stands within <paramref name="toleranceMeters"/> (horizontal) of that
        /// leaf's spawn spot: it has not moved since.</item>
        /// </list>
        /// Tree commit indices are positions in the committed-tree list (-1 unknown).
        /// </summary>
        internal static TreeSiblingOverlapVerdict ClassifyOtherTree(
            Recording spawning, SpawningMemberKind spawningKind,
            Recording blockerLatest, int spawningTreeIndex, int blockerTreeIndex,
            double displacementMeters, double toleranceMeters, double spawningArrivalUT,
            double candidateUT = double.NaN)
        {
            if (spawning == null || blockerLatest == null) return TreeSiblingOverlapVerdict.NotTreeSibling;
            if (spawningKind == SpawningMemberKind.Other) return TreeSiblingOverlapVerdict.SpawningNotKerbalOrPlacedPart;
            if (spawningTreeIndex < 0 || blockerTreeIndex < 0 || blockerTreeIndex >= spawningTreeIndex)
                return TreeSiblingOverlapVerdict.NotCommittedBefore;
            double referenceUT = OtherTreeReferenceUT(spawningArrivalUT, candidateUT);
            if (double.IsNaN(referenceUT) || double.IsInfinity(referenceUT)
                || !PersistsPastEnd(blockerLatest) || blockerLatest.EndUT > referenceUT)
                return TreeSiblingOverlapVerdict.NotStandingByThen;
            if (double.IsNaN(displacementMeters) || displacementMeters > toleranceMeters)
                return TreeSiblingOverlapVerdict.Displaced;
            return TreeSiblingOverlapVerdict.Exempt;
        }

        /// <summary>
        /// Pure verdict of the ship-on-ship rule (owner ruling 2026-12-28): a ship that stood on
        /// another ship comes back exactly where it stood if the other is still there and has not
        /// moved, "just like stock does when it loads a saved game". The note of the recording's end
        /// (<see cref="SurfacePosition.standingShips"/>) must name the blocker and at least one
        /// touched ship, and both (they may be the same) must stand in <paramref name="world"/>
        /// unmoved (<see cref="WhyNotUnmoved"/>). Only at the recorded end: no walkback candidate
        /// (<paramref name="candidateUT"/> NaN), and <paramref name="spawnPlace"/>, where the ship is
        /// about to be put (null: where its recording says), within the same limits of the noted
        /// end, so a spawn moved aside or lifted loses the exemption. Only for a vehicle: kerbals and
        /// placed parts have their own rule. <paramref name="reason"/> says what failed, for the log.
        /// </summary>
        internal static StoodOnShipVerdict ClassifyStoodOnShip(
            Recording spawning, SpawningMemberKind spawningKind, uint blockerPid, string blockerGuid,
            IList<StandingShipView> world, IEnumerable<Recording> recordings, double bodyRadius,
            double candidateUT, out string reason, SurfacePosition? spawnPlace = null)
        {
            reason = null;
            if (!HasUsableNote(spawning, spawningKind) || world == null || !double.IsNaN(candidateUT))
                return StoodOnShipVerdict.NotApplicable;

            SurfacePosition end = spawning.TerminalPosition.Value;
            List<StandingShipNote> notes = end.standingShips;
            if (!spawnPlace.HasValue && TryGetSiblingSpawnSpot(
                    spawning, out string spotBody, out double spotLat, out double spotLon, out double spotAlt))
                spawnPlace = new SurfacePosition
                    { body = spotBody, latitude = spotLat, longitude = spotLon, altitude = spotAlt };
            reason = WhyEndedElsewhere(end, spawnPlace, bodyRadius);
            if (reason != null) return StoodOnShipVerdict.EndedElsewhere;

            StandingShipView blocker = null;
            foreach (StandingShipView v in world)
                if (v.persistentId == blockerPid && VesselLaunchIdentity.GuidsPositivelySameIdentity(v.guid, blockerGuid))
                    blocker = v;
            StandingShipNote blockerNote = blocker == null ? null
                : notes.Find(n => IsNotedShip(n, blocker, recordings));
            if (blockerNote == null)
            {
                reason = "the blocker did not stand there at the recording's end";
                return StoodOnShipVerdict.BlockerNotNoted;
            }
            reason = WhyNotUnmoved(blockerNote, blocker, end, bodyRadius);
            if (reason != null) return StoodOnShipVerdict.BlockerMoved;
            return blockerNote.touching ? StoodOnShipVerdict.Exempt
                : ClassifyTouchedShips(end, world, recordings, bodyRadius, out reason);
        }

        /// <summary>
        /// Pure: whether a ship put at <paramref name="place"/> stands again on the ship it stood on
        /// when its recording ended: <see cref="ClassifyStoodOnShip"/> with no blocker to judge. Exempt
        /// means yes: the place is the recorded end and a touched ship is there unmoved.
        /// <see cref="StoodOnShipVerdict.TouchedShipDue"/> means it will: both ships end at the same
        /// moment, and the one below is only put back after this one.
        /// </summary>
        internal static StoodOnShipVerdict ClassifyPlaceOnShip(
            Recording spawning, SpawningMemberKind spawningKind, SurfacePosition place,
            IList<StandingShipView> world, IEnumerable<Recording> recordings, double bodyRadius, out string reason)
        {
            reason = null;
            if (!HasUsableNote(spawning, spawningKind) || world == null)
                return StoodOnShipVerdict.NotApplicable;
            SurfacePosition end = spawning.TerminalPosition.Value;
            reason = WhyEndedElsewhere(end, place, bodyRadius);
            if (reason != null) return StoodOnShipVerdict.EndedElsewhere;
            StoodOnShipVerdict verdict = ClassifyTouchedShips(end, world, recordings, bodyRadius, out reason);
            Recording due = verdict == StoodOnShipVerdict.TouchedShipGone
                ? FindTouchedShipDue(spawning, recordings) : null;
            if (due == null) return verdict;
            reason = "the ship below is put back after this one, rec=" + due.RecordingId;
            return StoodOnShipVerdict.TouchedShipDue;
        }

        // The recording of a touched ship that Parsek still has to put back: same flight, same launch
        // Guid, stays on the surface past its end, and that end is not after the spawning ship's.
        private static Recording FindTouchedShipDue(Recording spawning, IEnumerable<Recording> recordings)
        {
            if (recordings == null || string.IsNullOrEmpty(spawning.TreeId)) return null;
            foreach (Recording r in recordings)
            {
                if (r == null || ReferenceEquals(r, spawning) || r.VesselSpawned || r.SpawnAbandoned
                    || r.SpawnedVesselPersistentId != 0
                    || !string.Equals(r.TreeId, spawning.TreeId, StringComparison.Ordinal)
                    || (r.TerminalStateValue != TerminalState.Landed && r.TerminalStateValue != TerminalState.Splashed)
                    || !PersistsPastEnd(r)
                    || !(r.EndUT <= spawning.EndUT + StoodOnShipDueToleranceSeconds))
                    continue;
                foreach (StandingShipNote note in spawning.TerminalPosition.Value.standingShips)
                    if (note.touching && VesselLaunchIdentity.GuidsPositivelySameIdentity(note.guid, r.RecordedVesselGuid))
                        return r;
            }
            return null;
        }

        /// <summary>
        /// Live wrapper of <see cref="ClassifyPlaceOnShip"/>, the one decision that lets a Splashed ship
        /// keep a height above the sea (<see cref="VesselSpawner.ResolveSplashedEndAltitude"/>). False,
        /// silently and without reading the world, for a recording with no note.
        /// </summary>
        internal static bool StandsOnShipStillThere(Recording spawning, SurfacePosition place, string site)
        {
            List<StandingShipNote> notes = spawning?.TerminalPosition?.standingShips;
            if (notes == null || notes.Count == 0) return false;
            SpawningMemberKind kind = ClassifySpawningMember(
                FindCommittedTree(RecordingStore.CommittedTrees, spawning.TreeId, out _), spawning);
            double radius = LiveVesselSnapshot.TryResolveBodyByName(place.body, out CelestialBody body)
                ? body.Radius : double.NaN;
            StoodOnShipVerdict verdict = ClassifyPlaceOnShip(spawning, kind, place,
                StandingShipCapture.ReadWorld(), EffectiveState.ComputeERS(), radius, out string reason);
            bool stands = verdict == StoodOnShipVerdict.Exempt || verdict == StoodOnShipVerdict.TouchedShipDue;
            ParsekLog.InfoRateLimited(Tag,
                "splashed-on-ship-" + verdict + "-" + spawning.RecordingId + "-" + (site ?? "?"),
                string.Format(IC,
                    "Splashed end on a ship: site={0} spawning='{1}' rec={2} alt={3:F2} keepsHeight={4} verdict={5} reason={6}",
                    site ?? "?", Recording.ResolveLocalizedName(spawning.VesselName), spawning.RecordingId,
                    place.altitude, stands, verdict, reason ?? "none"));
            return stands;
        }

        private static bool HasUsableNote(Recording spawning, SpawningMemberKind spawningKind)
            => spawning?.TerminalPosition?.standingShips?.Count > 0
                && spawningKind == SpawningMemberKind.Other
                && (spawning.TerminalStateValue == TerminalState.Landed
                    || spawning.TerminalStateValue == TerminalState.Splashed);

        private static string WhyEndedElsewhere(SurfacePosition end, SurfacePosition? place, double bodyRadius)
        {
            string why = !place.HasValue || place.Value.body != end.body ? "no place on the same body"
                : WhyShifted(BodyPoint(end.latitude, end.longitude, end.altitude, bodyRadius),
                    BodyPoint(place.Value.latitude, place.Value.longitude, place.Value.altitude, bodyRadius));
            return why == null ? null : "the ship is not put where its recording ended: " + why;
        }

        // Exempt when any ship touched at the end is there unmoved, else what became of them.
        private static StoodOnShipVerdict ClassifyTouchedShips(
            SurfacePosition end, IList<StandingShipView> world, IEnumerable<Recording> recordings,
            double bodyRadius, out string reason)
        {
            var verdict = StoodOnShipVerdict.TouchedShipGone;
            reason = "no ship touched at the recording's end is there";
            foreach (StandingShipNote note in end.standingShips)
            {
                if (!note.touching) continue;
                foreach (StandingShipView v in world)
                {
                    if (!IsNotedShip(note, v, recordings)) continue;
                    string why = WhyNotUnmoved(note, v, end, bodyRadius);
                    if (why == null)
                    {
                        reason = null;
                        return StoodOnShipVerdict.Exempt;
                    }
                    verdict = StoodOnShipVerdict.TouchedShipMoved;
                    reason = why;
                }
            }
            return verdict;
        }

        /// <summary>
        /// True when the real ship is the noted one: the same launch Guid, or, after a rewind, the
        /// ship Parsek put back from its recording under a new Guid. That one is joined to the
        /// recorded Guid by the link row of the spawn (both sides may be such spawns, so the
        /// noted Guid's joined ones are asked too) and by the recording's own spawn stamp. Never a
        /// bare persistentId: every launch of one craft shares it.
        /// </summary>
        internal static bool IsNotedShip(StandingShipNote note, StandingShipView ship, IEnumerable<Recording> recordings)
        {
            if (VesselLaunchIdentity.GuidsPositivelySameIdentity(ship.guid, note.guid)) return true;
            List<string> joined = VesselLaunchIdentity.GuidsJoinedThroughLinks(note.guid);
            for (int i = 0; joined != null && i < joined.Count; i++)
                if (VesselLaunchIdentity.GuidsPositivelySameIdentity(ship.guid, joined[i])) return true;
            if (recordings == null) return false;
            foreach (Recording r in recordings)
                if (r != null && VesselLaunchIdentity.GuidsPositivelySameIdentity(note.guid, r.RecordedVesselGuid)
                    && MatchesSpawnStamp(r, ship.persistentId, ship.guid, strict: true))
                    return true;
            return false;
        }

        /// <summary>
        /// Null when the ship stands as noted, else what differs: another body, its attitude, how far
        /// its deck has moved at <paramref name="stoodAt"/> (the spawning ship's end place), or a module
        /// between the touched parts and the root that moves colliders (a tower's arms, a hinge, a
        /// ramp) and now reads another state or none. The move is taken there and not at the noted
        /// ship's own root: a small turn or tilt moves the far end of a long deck by metres.
        /// </summary>
        internal static string WhyNotUnmoved(
            StandingShipNote note, StandingShipView ship, SurfacePosition stoodAt, double bodyRadius)
        {
            if (!string.Equals(note.body, ship.body, StringComparison.Ordinal))
                return "on another body (" + (ship.body ?? "?") + ")";
            double turned = TurnDegrees(note.rotation, ship.rotation);
            if (!(turned <= StoodOnShipTurnToleranceDegrees))
                return string.Format(IC, "turned {0:F1}deg", turned);
            Vector3d there = BodyPoint(stoodAt.latitude, stoodAt.longitude, stoodAt.altitude, bodyRadius);
            Vector3d fromDeck = there - BodyPoint(note.latitude, note.longitude, note.altitude, bodyRadius);
            Vector3 onDeck = TrajectoryMath.PureRotateVector(TrajectoryMath.PureInverse(note.rotation), (Vector3)fromDeck);
            string shifted = WhyShifted(there, BodyPoint(ship.latitude, ship.longitude, ship.altitude, bodyRadius)
                + (Vector3d)TrajectoryMath.PureRotateVector(ship.rotation, onDeck));
            if (shifted != null) return shifted;
            foreach (StandingPartPose pose in note.pose)
                if (!StandingShipPose.Matches(pose, ship.readModule?.Invoke(pose)))
                    return string.Format(IC, "part {0} '{1}' {2} differs or is unreadable",
                        pose.partIndex, pose.partName ?? "?", pose.moduleName ?? "?");
            return null;
        }

        // A place in the body's own axes, the ones a surface-relative rotation is in (stock
        // CelestialBody.GetRelSurfacePosition).
        private static Vector3d BodyPoint(double lat, double lon, double alt, double bodyRadius)
        {
            double phi = lat * Math.PI / 180.0, lambda = lon * Math.PI / 180.0;
            return (bodyRadius + alt) * new Vector3d(
                Math.Cos(phi) * Math.Cos(lambda), Math.Sin(phi), Math.Cos(phi) * Math.Sin(lambda));
        }

        // Null when the two places are the same within the limits of a contact.
        private static string WhyShifted(Vector3d from, Vector3d to)
        {
            Vector3d up = from.normalized, shift = to - from;
            double height = Vector3d.Dot(shift, up);
            double sideways = (shift - height * up).magnitude;
            if (!(sideways <= StoodOnShipSidewaysToleranceMeters))
                return string.Format(IC, "moved {0:F2}m", sideways);
            return Math.Abs(height) <= StoodOnShipHeightToleranceMeters
                ? null : string.Format(IC, "height changed {0:F2}m", height);
        }

        // By hand: UnityEngine.Quaternion.Angle would do, but gives 0 for a zero quaternion.
        private static double TurnDegrees(Quaternion a, Quaternion b)
        {
            double lengths = Math.Sqrt(
                ((double)a.x * a.x + (double)a.y * a.y + (double)a.z * a.z + (double)a.w * a.w)
                * ((double)b.x * b.x + (double)b.y * b.y + (double)b.z * b.z + (double)b.w * b.w));
            double dot = Math.Abs((double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z + (double)a.w * b.w);
            return lengths > 0.0 ? 2.0 * Math.Acos(Math.Min(1.0, dot / lengths)) * 180.0 / Math.PI : double.NaN;
        }

        /// <summary>
        /// Pure core of both exemptions. Identifies the live candidate as the vessel of a
        /// committed recording (the spawning member's own tree first, then
        /// <paramref name="otherTreeRecordings"/>; never a segment of the spawning member's own
        /// launch, which would be a duplicate of itself), moves to that vessel's LATEST
        /// positively-same-launch segment (a chain's adoption stamp can sit on its head segment,
        /// whose end is mid-flight), measures the candidate's displacement from that segment's
        /// spawn spot, and classifies with <see cref="Classify"/> (same tree) or
        /// <see cref="ClassifyOtherTree"/> (other tree, ordered by <paramref name="treeCommitIndex"/>).
        /// <paramref name="blocker"/> is null when the candidate is no committed recording's vessel.
        /// </summary>
        internal static TreeSiblingOverlapVerdict EvaluateBlocker(
            IEnumerable<Recording> sameTreeRecordings, IEnumerable<Recording> otherTreeRecordings,
            Func<string, int> treeCommitIndex, Recording spawning, SpawningMemberKind spawningKind,
            uint candidatePid, string candidateGuid,
            string candidateBodyName, double candidateLat, double candidateLon, double bodyRadius,
            out Recording blocker, out OverlapBlockerKind kind, out double displacementMeters,
            double candidateUT = double.NaN)
        {
            blocker = null;
            kind = OverlapBlockerKind.None;
            displacementMeters = double.PositiveInfinity;
            if (spawning == null || candidatePid == 0) return TreeSiblingOverlapVerdict.NotTreeSibling;

            var pool = new List<Recording>();
            if (sameTreeRecordings != null)
            {
                foreach (Recording r in sameTreeRecordings)
                {
                    if (r == null || IsSpawningOwnLaunch(spawning, r)) continue;
                    if (string.IsNullOrEmpty(spawning.TreeId)
                        || !string.Equals(r.TreeId, spawning.TreeId, StringComparison.Ordinal))
                        continue;
                    pool.Add(r);
                }
            }
            int sameTreeCount = pool.Count;
            if (otherTreeRecordings != null)
            {
                foreach (Recording r in otherTreeRecordings)
                {
                    if (r == null || IsSpawningOwnLaunch(spawning, r)) continue;
                    if (string.IsNullOrEmpty(r.TreeId)
                        || string.Equals(r.TreeId, spawning.TreeId, StringComparison.Ordinal))
                        continue;
                    pool.Add(r);
                }
            }

            // Spawn stamps first (the recording's own record of which live vessel is its vessel),
            // then the recorded vessel itself still live with no stamp (positive pid + Guid).
            Recording matched = null;
            for (int i = 0; i < pool.Count && matched == null; i++)
            {
                if (MatchesSpawnStamp(pool[i], candidatePid, candidateGuid, strict: i >= sameTreeCount))
                {
                    matched = pool[i];
                    kind = OverlapBlockerKind.Spawn;
                }
            }
            for (int i = 0; i < pool.Count && matched == null; i++)
            {
                if (VesselLaunchIdentity.LiveVesselIsPositivelyRecordedLaunch(pool[i], candidatePid, candidateGuid))
                {
                    matched = pool[i];
                    kind = OverlapBlockerKind.Original;
                }
            }
            if (matched == null) return TreeSiblingOverlapVerdict.NotTreeSibling;

            Recording latest = matched;
            for (int i = 0; i < pool.Count; i++)
            {
                Recording r = pool[i];
                if (ReferenceEquals(r, latest) || !PositivelySameLaunch(r, matched)) continue;
                if (IsLaterSegment(r, latest)) latest = r;
            }
            blocker = latest;
            displacementMeters = SiblingDisplacementMeters(
                latest, candidateBodyName, candidateLat, candidateLon, bodyRadius);

            bool sameTree = !string.IsNullOrEmpty(spawning.TreeId)
                && string.Equals(latest.TreeId, spawning.TreeId, StringComparison.Ordinal);
            if (sameTree)
            {
                double arrivalUT = double.NaN;
                if (!double.IsNaN(candidateUT)
                    && TryGetSiblingSpawnSpot(latest, out string spotBody, out double spotLat, out double spotLon, out _))
                {
                    arrivalUT = SiblingArrivalAtSpotUT(
                        latest, spotBody, spotLat, spotLon, bodyRadius, PlacementToleranceMeters);
                }
                return Classify(spawning, latest, displacementMeters, PlacementToleranceMeters,
                    candidateUT, arrivalUT);
            }

            int spawningIdx = treeCommitIndex != null && !string.IsNullOrEmpty(spawning.TreeId)
                ? treeCommitIndex(spawning.TreeId) : -1;
            int blockerIdx = treeCommitIndex != null && !string.IsNullOrEmpty(latest.TreeId)
                ? treeCommitIndex(latest.TreeId) : -1;
            return ClassifyOtherTree(spawning, spawningKind, latest,
                spawningIdx, blockerIdx, displacementMeters, PlacementToleranceMeters,
                SpawningArrivalUT(spawning, spawningKind, bodyRadius), candidateUT);
        }

        /// <summary>
        /// True when <paramref name="rec"/> is an EVA kerbal (an EVA branch's
        /// <see cref="Recording.EvaCrewName"/>, or a recording whose own vessel is a kerbal on EVA:
        /// start situation EVA or snapshot <c>type = EVA</c>, as when recording started after the
        /// kerbal left) or a placed ground part (<see cref="GroundPartPlacement.IsPlacedPartMember"/>).
        /// The scope of the other-tree exemption.
        /// </summary>
        internal static bool IsKerbalOrPlacedPartMember(RecordingTree tree, Recording rec)
        {
            return ClassifySpawningMember(tree, rec) != SpawningMemberKind.Other;
        }

        /// <summary>See <see cref="IsKerbalOrPlacedPartMember"/>; also tells the two apart.</summary>
        internal static SpawningMemberKind ClassifySpawningMember(RecordingTree tree, Recording rec)
        {
            if (rec == null) return SpawningMemberKind.Other;
            if (GroundPartPlacement.IsPlacedPartMember(tree, rec)) return SpawningMemberKind.PlacedPart;
            if (!string.IsNullOrEmpty(rec.EvaCrewName)) return SpawningMemberKind.EvaKerbal;
            if (string.Equals(rec.StartSituation, "EVA", StringComparison.OrdinalIgnoreCase))
                return SpawningMemberKind.EvaKerbal;
            string snapshotType = rec.VesselSnapshot != null ? rec.VesselSnapshot.GetValue("type") : null;
            if (string.Equals(snapshotType, "EVA", StringComparison.Ordinal)) return SpawningMemberKind.EvaKerbal;
            return SpawningMemberKind.Other;
        }

        /// <summary>Live wrapper, bool form of <see cref="ResolveExemption"/>.</summary>
        internal static bool IsExemptBlocker(
            Recording spawning, uint candidatePid, string candidateGuid, string candidateName,
            string candidateBodyName, double candidateLat, double candidateLon, double bodyRadius,
            string site, double candidateUT = double.NaN, SurfacePosition? spawnPlace = null)
        {
            return ResolveExemption(spawning, candidatePid, candidateGuid, candidateName,
                candidateBodyName, candidateLat, candidateLon, bodyRadius, site, candidateUT, spawnPlace: spawnPlace)
                != OverlapExemptionScope.None;
        }

        /// <summary>
        /// Live wrapper: resolves <paramref name="spawning"/>'s committed tree, the effective
        /// recordings of the other committed trees (<see cref="EffectiveState.ComputeERS"/>) and
        /// the committed-tree order, and decides whether the candidate vessel is an exempt blocker
        /// (<paramref name="candidateUT"/> NaN at the end-of-recording position, the candidate's
        /// recorded UT during a walkback). Logs one Info line per (spawning recording, candidate)
        /// pair and verdict, rate-limited so walkback sub-steps and per-frame blocked rechecks do
        /// not spam; logs nothing for a candidate that is no committed recording's vessel. A
        /// candidate that is no vessel of the spawning recording's own tree and is not exempt gets
        /// the ship-on-ship rule (<see cref="ClassifyStoodOnShip"/>) with its own line;
        /// <paramref name="world"/> is null outside tests, which reads the real ships, and
        /// <paramref name="spawnPlace"/> is where the ship is about to be put (read by that rule only).
        /// </summary>
        internal static OverlapExemptionScope ResolveExemption(
            Recording spawning, uint candidatePid, string candidateGuid, string candidateName,
            string candidateBodyName, double candidateLat, double candidateLon, double bodyRadius,
            string site, double candidateUT = double.NaN, IList<StandingShipView> world = null,
            SurfacePosition? spawnPlace = null)
        {
            if (spawning == null || string.IsNullOrEmpty(spawning.TreeId) || candidatePid == 0)
                return OverlapExemptionScope.None;

            List<RecordingTree> trees = RecordingStore.CommittedTrees;
            RecordingTree tree = FindCommittedTree(trees, spawning.TreeId, out _);
            if (tree == null || tree.Recordings == null) return OverlapExemptionScope.None;

            SpawningMemberKind spawningKind = ClassifySpawningMember(tree, spawning);
            TreeSiblingOverlapVerdict verdict = EvaluateBlocker(
                tree.Recordings.Values, EffectiveState.ComputeERS(),
                treeId => { FindCommittedTree(trees, treeId, out int idx); return idx; },
                spawning, spawningKind,
                candidatePid, candidateGuid, candidateBodyName, candidateLat, candidateLon, bodyRadius,
                out Recording blocker, out OverlapBlockerKind kind, out double displacement, candidateUT);
            bool known = verdict != TreeSiblingOverlapVerdict.NotTreeSibling && blocker != null;
            bool exempt = known && verdict == TreeSiblingOverlapVerdict.Exempt;
            bool sameTree = known && string.Equals(blocker.TreeId, spawning.TreeId, StringComparison.Ordinal);
            if (!exempt && !sameTree
                && IsStoodOnShipBlocker(spawning, spawningKind, candidatePid, candidateGuid, candidateName,
                    bodyRadius, site, candidateUT, world, spawnPlace))
                return OverlapExemptionScope.StoodOnShip;
            if (!known) return OverlapExemptionScope.None;

            string kindWord = kind == OverlapBlockerKind.Original ? "original" : "spawn";
            string displacementText = double.IsInfinity(displacement) || double.IsNaN(displacement)
                ? "unknown"
                : displacement.ToString("F2", IC) + "m";
            string candidateText = double.IsNaN(candidateUT) ? "end" : candidateUT.ToString("F2", IC);
            string message;
            if (sameTree)
            {
                message = string.Format(IC,
                    "{0} {1}: site={2} tree={3} spawning='{4}' rec={5} blocker='{6}' pid={7} siblingRec={8} " +
                    "verdict={9} displacement={10} tolerance={11}m candidateUT={12}",
                    exempt ? ExemptLogLiteral : NotExemptLogLiteral,
                    kindWord,
                    site ?? "?",
                    spawning.TreeId,
                    Recording.ResolveLocalizedName(spawning.VesselName),
                    spawning.RecordingId,
                    candidateName ?? "?",
                    candidatePid,
                    blocker.RecordingId,
                    verdict,
                    displacementText,
                    PlacementToleranceMeters.ToString("F1", IC),
                    candidateText);
            }
            else
            {
                double referenceUT = OtherTreeReferenceUT(
                    SpawningArrivalUT(spawning, spawningKind, bodyRadius), candidateUT);
                message = string.Format(IC,
                    "{0}: site={1} tree={2} spawning='{3}' rec={4} blocker='{5}' pid={6} blockerKind={7} " +
                    "blockerTree={8} blockerRec={9} blockerEndUT={10} referenceUT={11} " +
                    "verdict={12} displacement={13} tolerance={14}m candidateUT={15}",
                    exempt ? OtherTreeExemptLogLiteral : OtherTreeNotExemptLogLiteral,
                    site ?? "?",
                    spawning.TreeId,
                    Recording.ResolveLocalizedName(spawning.VesselName),
                    spawning.RecordingId,
                    candidateName ?? "?",
                    candidatePid,
                    kindWord,
                    blocker.TreeId ?? "?",
                    blocker.RecordingId,
                    blocker.EndUT.ToString("F2", IC),
                    double.IsNaN(referenceUT) || double.IsInfinity(referenceUT) ? "?" : referenceUT.ToString("F2", IC),
                    verdict,
                    displacementText,
                    PlacementToleranceMeters.ToString("F1", IC),
                    candidateText);
            }
            ParsekLog.InfoRateLimited(Tag,
                (sameTree ? "tree-sibling-" : "other-tree-") + verdict + "-" + spawning.RecordingId + "-"
                    + candidatePid.ToString(IC),
                message);
            if (!exempt) return OverlapExemptionScope.None;
            return sameTree ? OverlapExemptionScope.SameTree : OverlapExemptionScope.OtherTree;
        }

        private static bool IsStoodOnShipBlocker(
            Recording spawning, SpawningMemberKind spawningKind, uint candidatePid, string candidateGuid,
            string candidateName, double bodyRadius, string site, double candidateUT, IList<StandingShipView> world,
            SurfacePosition? spawnPlace)
        {
            // Before the world is read: most recordings have no note.
            List<StandingShipNote> notes = spawning.TerminalPosition?.standingShips;
            if (notes == null || notes.Count == 0 || !double.IsNaN(candidateUT)) return false;
            StoodOnShipVerdict verdict = ClassifyStoodOnShip(
                spawning, spawningKind, candidatePid, candidateGuid, world ?? StandingShipCapture.ReadWorld(),
                EffectiveState.ComputeERS(), bodyRadius, candidateUT, out string reason, spawnPlace);
            if (verdict == StoodOnShipVerdict.NotApplicable) return false;
            bool exempt = verdict == StoodOnShipVerdict.Exempt;
            ParsekLog.InfoRateLimited(Tag,
                "stood-on-ship-" + verdict + "-" + spawning.RecordingId + "-" + candidatePid.ToString(IC),
                string.Format(IC,
                    "{0}: site={1} tree={2} spawning='{3}' rec={4} blocker='{5}' pid={6} verdict={7} reason={8} notedShips={9}",
                    exempt ? StoodOnShipExemptLogLiteral : StoodOnShipNotExemptLogLiteral,
                    site ?? "?",
                    spawning.TreeId,
                    Recording.ResolveLocalizedName(spawning.VesselName),
                    spawning.RecordingId,
                    candidateName ?? "?",
                    candidatePid,
                    verdict,
                    reason ?? "none",
                    notes.Count));
            return exempt;
        }

        private static RecordingTree FindCommittedTree(List<RecordingTree> trees, string treeId, out int index)
        {
            index = -1;
            if (trees == null || string.IsNullOrEmpty(treeId)) return null;
            for (int i = 0; i < trees.Count; i++)
            {
                if (trees[i] != null && string.Equals(trees[i].Id, treeId, StringComparison.Ordinal))
                {
                    index = i;
                    return trees[i];
                }
            }
            return null;
        }
    }
}
