using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The restored-world reconcile for vessels no Parsek recording covers (todo
    /// REWIND-RESTORED-WORLD-PHASE-3 part B, owner ruling 2026-12-11 10:25Z: "The ship, as before
    /// going back"). A rescue pod, a contract-built ship, a ship flown without recording or
    /// another mod's vessel that existed by the landing UT and that the restored save lacks is
    /// copied from the pre-rewind world (<see cref="PreRewindWorldCapture"/>) as it was just
    /// before the rewind, its identity (pid, launch guid, part ids, crew) kept; asteroids and
    /// comets only when the player tracked them. The mirror: an unrecorded vessel the player
    /// recovered, terminated or lost (<see cref="UnrecordedDepartures"/>) and that the restored
    /// save still holds leaves the world at or before the landing, or is held until its
    /// departure after it. Pure: the live appliers are in the Controllers module.
    /// </summary>
    internal static class UnrecordedWorldVessels
    {
        internal const string Tag = "RestoredWorld";

        /// <summary>Stock <c>DiscoveryLevels.StateVectors</c>: set while the player tracks a space object.</summary>
        internal const int DiscoveryStateVectorsBit = 8;

        // Absorbs serialization noise between a launch time and the landing UT.
        internal const double EpsilonSeconds = 1e-3;

        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>What the copy pass does with one pre-rewind vessel.</summary>
        internal enum CopyVerdict
        {
            /// <summary>Copied into the restored world, identity kept.</summary>
            BringBack,
            /// <summary>A Parsek ghost map vessel or the camera drone.</summary>
            Ghost,
            /// <summary>No persistent id or no launch guid: not positively identifiable.</summary>
            NoIdentity,
            /// <summary>A vessel the Re-Fly start strips or re-flies.</summary>
            Excluded,
            /// <summary>The restored world (or the restored save) already holds it.</summary>
            InSave,
            /// <summary>A Parsek recording covers it, or a committed flight docks, boards or rescues from it.</summary>
            Recorded,
            /// <summary>It is held out of the restored world until a later flight needs it.</summary>
            Held,
            /// <summary>A vessel a recording's end spawn made: its recording spawns it again.</summary>
            ParsekSpawn,
            /// <summary>A flag: a recorded flag comes back through its replay.</summary>
            Flag,
            /// <summary>Debris follows its recorded parent; never copied on its own.</summary>
            Debris,
            /// <summary>An asteroid or comet the player did not track.</summary>
            UntrackedSpaceObject,
            /// <summary>Its creation time is unknown: not copied (no paradox).</summary>
            UnknownCreation,
            /// <summary>It came into being after the landing UT.</summary>
            AfterLanding,
            /// <summary>Its persistent id belongs to another vessel of the restored world.</summary>
            PidInUse,
            /// <summary>A kerbal on EVA whose kerbal the restored world has elsewhere (an empty EVA is no vessel).</summary>
            EvaKerbalElsewhere,
            /// <summary>A vessel whose spot, on a surface (landed, splashed or on its launch site) or on
            /// its orbit, a vessel of the restored world holds: it waits for its place
            /// (<see cref="RewindVesselHold.HoldForItsPlace"/>).</summary>
            SpotOccupied,
        }

        /// <summary>Where the creation time the copy pass judges a vessel by comes from.</summary>
        internal enum CreationBasis
        {
            /// <summary>Stock's <c>lct</c> (creation, or liftoff for a launched ship).</summary>
            LaunchTime,
            /// <summary>The vessel's <c>VesselRollout</c> ledger row (matched by launch guid).</summary>
            Rollout,
            /// <summary>A PRELAUNCH ship with no rollout row: stock rewrites its <c>lct</c> to the
            /// current UT every frame the ship is loaded on the site, so the time is an upper bound
            /// on its creation (a ship it bounds at or before the landing is older than the
            /// landing; one it bounds after the landing has an unknown creation time).</summary>
            PrelaunchUpperBound,
        }

        /// <summary>Surface clearance around a surface copy: a vessel of the restored world
        /// standing closer than this on the same body holds its spot.</summary>
        internal const double SurfaceClearanceMeters = 50.0;

        /// <summary>A restored-world vessel this close to where the capture had it (same pid and
        /// launch) stood there in the pre-rewind world too.</summary>
        internal const double SameSpotMeters = 1.0;

        /// <summary>A vessel of the restored world standing on a body's surface, or, as the blocker of a
        /// copy, one that is where the copy's orbit would put it.</summary>
        internal struct SurfacePresence
        {
            internal uint Pid;
            internal string Guid;
            internal string Name;
            internal int BodyIndex;
            internal double Latitude;
            internal double Longitude;
        }

        /// <summary>Pure: flat surface distance in metres between two points on a sphere, the
        /// longitude difference wrapped into (-180, 180]; valid for short distances.</summary>
        internal static double SurfaceDistanceMeters(double lat1, double lon1, double lat2, double lon2, double radius)
        {
            double dLonDeg = (lon1 - lon2) % 360.0;
            if (dLonDeg > 180.0) dLonDeg -= 360.0;
            else if (dLonDeg <= -180.0) dLonDeg += 360.0;
            double dLat = (lat1 - lat2) * Math.PI / 180.0;
            double dLon = dLonDeg * Math.PI / 180.0;
            double avgLat = (lat1 + lat2) * 0.5 * Math.PI / 180.0;
            double dx = dLon * Math.Cos(avgLat) * radius;
            double dy = dLat * radius;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>
        /// Pure: when a captured vessel came into being, and from what. A rollout row is the
        /// placement itself, so it wins over <c>lct</c> (which a launched ship froze at liftoff);
        /// a PRELAUNCH ship without one has only an upper bound (stock's <c>Vessel.Update</c>
        /// sets <c>launchTime</c> to the current UT every frame the vessel is loaded and
        /// PRELAUNCH, so its <c>lct</c> is the last such frame, not its creation:
        /// <see cref="CreationBasis.PrelaunchUpperBound"/>); otherwise <c>lct</c>. NaN when
        /// unknown.
        /// </summary>
        internal static double ResolveCreationUT(CapturedWorldVessel v, out CreationBasis basis)
        {
            basis = CreationBasis.LaunchTime;
            if (v == null)
                return double.NaN;
            if (!double.IsNaN(v.RolloutUT) && !double.IsInfinity(v.RolloutUT) && v.RolloutUT >= 0.0)
            {
                basis = CreationBasis.Rollout;
                return v.RolloutUT;
            }
            if (v.IsPrelaunch)
                basis = CreationBasis.PrelaunchUpperBound;
            return v.LaunchUT;
        }

        /// <summary>Pure: sets each captured vessel's <see cref="CapturedWorldVessel.RolloutUT"/> from
        /// <paramref name="rolloutUtOf"/> (pid, launch guid -> rollout UT or NaN; the live caller
        /// passes <c>LedgerRolloutAdoption.FindRolloutUTForLaunch</c> over the effective ledger).
        /// Returns how many have one.</summary>
        internal static int StampRolloutEvidence(
            IReadOnlyList<CapturedWorldVessel> captured, Func<uint, string, double> rolloutUtOf)
        {
            int stamped = 0;
            for (int i = 0; captured != null && i < captured.Count; i++)
            {
                CapturedWorldVessel v = captured[i];
                if (v == null)
                    continue;
                v.RolloutUT = rolloutUtOf != null ? rolloutUtOf(v.Pid, v.Guid) : double.NaN;
                if (!double.IsNaN(v.RolloutUT))
                    stamped++;
            }
            return stamped;
        }

        /// <summary>Pure: how many captured vessels stand on their launch site (PRELAUNCH).</summary>
        internal static int CountPrelaunch(IReadOnlyList<CapturedWorldVessel> captured)
        {
            int n = 0;
            for (int i = 0; captured != null && i < captured.Count; i++)
                if (captured[i] != null && captured[i].IsPrelaunch)
                    n++;
            return n;
        }

        /// <summary>
        /// Pure: the vessel of <paramref name="world"/> holding a surface vessel's spot: on the
        /// same body, closer than <see cref="SurfaceClearanceMeters"/>, not the vessel itself, and
        /// not a vessel that stood at that same spot in the pre-rewind world
        /// (<paramref name="captured"/>: same pid and launch, within <see cref="SameSpotMeters"/>),
        /// because the two stood that close before the rewind and copying the vessel puts back
        /// what the world held. Null when the spot is free, the vessel is not on a surface or its
        /// position is unknown.
        /// </summary>
        internal static SurfacePresence? FindSurfaceBlocker(
            CapturedWorldVessel v, IReadOnlyList<SurfacePresence> world, Func<int, double> bodyRadius,
            IReadOnlyList<CapturedWorldVessel> captured, out double distance)
        {
            distance = double.NaN;
            if (v == null || !v.IsOnSurface || world == null || bodyRadius == null || v.BodyIndex < 0
                || double.IsNaN(v.Latitude) || double.IsNaN(v.Longitude))
                return null;
            double radius = bodyRadius(v.BodyIndex);
            if (double.IsNaN(radius) || radius <= 0.0)
                return null;
            SurfacePresence? nearest = null;
            for (int i = 0; i < world.Count; i++)
            {
                SurfacePresence w = world[i];
                if (w.BodyIndex != v.BodyIndex || w.Pid == v.Pid || double.IsNaN(w.Latitude) || double.IsNaN(w.Longitude))
                    continue;
                double d = SurfaceDistanceMeters(v.Latitude, v.Longitude, w.Latitude, w.Longitude, radius);
                if (d >= SurfaceClearanceMeters || (nearest.HasValue && d >= distance))
                    continue;
                if (StoodThereBeforeTheRewind(w, captured, radius))
                    continue;
                nearest = w;
                distance = d;
            }
            return nearest;
        }

        /// <summary>Pure: whether the pre-rewind world had <paramref name="w"/> (same pid, launch
        /// not conclusively another) within <see cref="SameSpotMeters"/> of where it stands now.</summary>
        internal static bool StoodThereBeforeTheRewind(
            SurfacePresence w, IReadOnlyList<CapturedWorldVessel> captured, double radius)
        {
            for (int i = 0; captured != null && i < captured.Count; i++)
            {
                CapturedWorldVessel c = captured[i];
                if (c == null || c.Pid != w.Pid || c.BodyIndex != w.BodyIndex
                    || double.IsNaN(c.Latitude) || double.IsNaN(c.Longitude))
                    continue;
                string cg = VesselLaunchIdentity.NormalizeGuid(c.Guid);
                string wg = VesselLaunchIdentity.NormalizeGuid(w.Guid);
                if (cg != null && wg != null && !string.Equals(cg, wg, StringComparison.Ordinal))
                    continue;
                if (SurfaceDistanceMeters(c.Latitude, c.Longitude, w.Latitude, w.Longitude, radius) < SameSpotMeters)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Pure: was vessel (<paramref name="pid"/>, <paramref name="guid"/>) of the restored world, which is
        /// at <paramref name="at"/> at the landing UT, in the pre-rewind world on that same orbit
        /// (<paramref name="placeAtLanding"/>: where a captured vessel's own orbit has it then)? The two then
        /// flew beside each other before the rewind.
        /// </summary>
        internal static bool FlewThereBeforeTheRewind(
            uint pid, string guid, int bodyIndex, Vector3d at, IReadOnlyList<CapturedWorldVessel> captured,
            Func<CapturedWorldVessel, Vector3d?> placeAtLanding)
        {
            string wg = VesselLaunchIdentity.NormalizeGuid(guid);
            for (int i = 0; captured != null && i < captured.Count; i++)
            {
                CapturedWorldVessel c = captured[i];
                if (c == null || c.Pid != pid || c.BodyIndex != bodyIndex) continue;
                string cg = VesselLaunchIdentity.NormalizeGuid(c.Guid);
                if (cg != null && wg != null && !string.Equals(cg, wg, StringComparison.Ordinal)) continue;
                Vector3d? there = placeAtLanding(c);
                if (there.HasValue && (there.Value - at).magnitude < SameSpotMeters) return true;
            }
            return false;
        }

        /// <summary>
        /// Pure: decides one pre-rewind vessel, in order: ghost; no positive identity
        /// (pid 0 or no launch guid); excluded; in the restored world or save (pid equal, guid
        /// not conclusively another launch); a vessel a recording spawned (marked at the capture,
        /// before the load's spawn-state resets zero the recordings' spawned pids); recorded or
        /// claimed (<paramref name="isRecorded"/>); flag; debris; an untracked asteroid or comet
        /// (stock <c>DiscoveryLevels.StateVectors</c> unset); unknown creation time; created
        /// after <paramref name="landingUT"/> (both per <see cref="ResolveCreationUT"/>); its pid
        /// used by another restored vessel; else <see cref="CopyVerdict.BringBack"/>.
        /// </summary>
        internal static CopyVerdict ClassifyCapturedWorldVessel(
            CapturedWorldVessel v,
            IReadOnlyList<(uint pid, string guid)> restoredWorld,
            double landingUT,
            Func<uint, string, bool> isRecorded,
            ICollection<uint> excludedPids,
            IReadOnlyList<(uint pid, string guid)> held = null)
        {
            if (v == null || v.IsGhost || IsGhostName(v.Name))
                return CopyVerdict.Ghost;
            if (v.Pid == 0u || VesselLaunchIdentity.NormalizeGuid(v.Guid) == null)
                return CopyVerdict.NoIdentity;
            // A bare pid match on purpose: the Re-Fly start's strip and hold sets are pid sets,
            // and a false match only keeps a vessel out of the copy (never a second copy).
            if (excludedPids != null && excludedPids.Contains(v.Pid))
                return CopyVerdict.Excluded;
            if (FindInWorld(restoredWorld, v.Pid, v.Guid, sameLaunch: true))
                return CopyVerdict.InSave;
            if (FindInWorld(held, v.Pid, v.Guid, sameLaunch: true))
                return CopyVerdict.Held;
            if (v.IsParsekSpawn)
                return CopyVerdict.ParsekSpawn;
            if (isRecorded != null && isRecorded(v.Pid, v.Guid))
                return CopyVerdict.Recorded;
            CopyVerdict? byType = ClassifyByType(v);
            if (byType.HasValue)
                return byType.Value;
            double created = ResolveCreationUT(v, out CreationBasis basis);
            if (double.IsNaN(created) || double.IsInfinity(created) || created < 0.0)
                return CopyVerdict.UnknownCreation;
            if (created > landingUT + EpsilonSeconds)
                return basis == CreationBasis.PrelaunchUpperBound
                    ? CopyVerdict.UnknownCreation
                    : CopyVerdict.AfterLanding;
            if (FindInWorld(restoredWorld, v.Pid, v.Guid, sameLaunch: false))
                return CopyVerdict.PidInUse;
            return CopyVerdict.BringBack;
        }

        private static CopyVerdict? ClassifyByType(CapturedWorldVessel v)
        {
            if (string.Equals(v.TypeName, "Flag", StringComparison.Ordinal))
                return CopyVerdict.Flag;
            if (string.Equals(v.TypeName, "Debris", StringComparison.Ordinal))
                return CopyVerdict.Debris;
            if (string.Equals(v.TypeName, "SpaceObject", StringComparison.Ordinal) && !IsTrackedSpaceObject(v.DiscoveryLevel))
                return CopyVerdict.UntrackedSpaceObject;
            return null;
        }

        /// <summary>
        /// Pure: stock's "tracked" test (<c>DiscoveryInfo.trackingStatus</c> reads
        /// <c>HaveKnowledgeAbout(StateVectors)</c>): the <c>StateVectors</c> bit of the saved
        /// level. No <c>DISCOVERY</c> node reads untracked.
        /// </summary>
        internal static bool IsTrackedSpaceObject(int discoveryLevel)
        {
            return discoveryLevel != CapturedWorldVessel.NoDiscoveryLevel && (discoveryLevel & DiscoveryStateVectorsBit) != 0;
        }

        /// <summary>The <c>Ghost: </c> name prefix a Parsek ghost map ProtoVessel carries.</summary>
        internal static bool IsGhostName(string name)
        {
            return name != null && name.StartsWith("Ghost: ", StringComparison.Ordinal);
        }

        /// <summary>
        /// Pure: does <paramref name="world"/> hold a vessel with <paramref name="pid"/>? With
        /// <paramref name="sameLaunch"/> its guid must not conclusively differ (the same vessel);
        /// otherwise it must (another vessel on that pid).
        /// </summary>
        internal static bool FindInWorld(
            IReadOnlyList<(uint pid, string guid)> world, uint pid, string guid, bool sameLaunch)
        {
            if (world == null || pid == 0u)
                return false;
            for (int i = 0; i < world.Count; i++)
            {
                if (world[i].pid != pid)
                    continue;
                bool differ = VesselLaunchIdentity.GuidsConclusivelyDiffer(world[i].guid, guid);
                if (sameLaunch != differ)
                    return true;
            }
            return false;
        }

        /// <summary>The log verb of a copy verdict.</summary>
        internal static string CopyVerdictReason(CopyVerdict verdict)
        {
            switch (verdict)
            {
                case CopyVerdict.BringBack: return "existed by the landing and the restored save lacks it";
                case CopyVerdict.Ghost: return "a Parsek ghost or the camera drone";
                case CopyVerdict.NoIdentity: return "no persistent id or launch guid";
                case CopyVerdict.Excluded: return "stripped or re-flown by the Re-Fly start";
                case CopyVerdict.InSave: return "the restored world holds it";
                case CopyVerdict.Recorded: return "a Parsek recording covers or claims it";
                case CopyVerdict.Held: return "it is held until a later flight needs it";
                case CopyVerdict.ParsekSpawn: return "a recording's end spawn made it (its recording spawns it again)";
                case CopyVerdict.Flag: return "a flag (recorded flags come back through replay)";
                case CopyVerdict.Debris: return "debris (follows its recorded parent, never copied alone)";
                case CopyVerdict.UntrackedSpaceObject: return "an asteroid or comet nobody tracked";
                case CopyVerdict.UnknownCreation: return "its creation time is unknown";
                case CopyVerdict.AfterLanding: return "it came into being after the landing";
                case CopyVerdict.PidInUse: return "its persistent id belongs to another vessel of the restored world";
                case CopyVerdict.EvaKerbalElsewhere: return "a kerbal on EVA whose kerbal the restored world has elsewhere";
                case CopyVerdict.SpotOccupied: return "it waits for its place: a vessel of the restored world holds that spot";
                default: return verdict.ToString();
            }
        }

        // ---- crew ----

        /// <summary>A kerbal of a copied vessel, as the restored world knows him.</summary>
        internal enum CrewFact
        {
            /// <summary>No roster entry of that name.</summary>
            Absent,
            /// <summary>Alive, aboard no vessel of the restored world, and not crew standing at the complex (an Unowned or Tourist kerbal, or Assigned to nothing).</summary>
            Free,
            /// <summary>Crew, Available at the complex.</summary>
            AtComplex,
            /// <summary>Aboard a vessel of the restored world (or an earlier copy of this pass).</summary>
            Aboard,
            /// <summary>Dead or Missing.</summary>
            DeadOrMissing,
            /// <summary>A committed flight reserves him at the landing UT.</summary>
            Reserved,
        }

        /// <summary>What the copy does with one of its kerbals.</summary>
        internal enum CrewSeat
        {
            /// <summary>Kept in his seat (the roster's own entry, set Assigned).</summary>
            Seat,
            /// <summary>Added to the roster from the pre-rewind roster's copy of him, then seated.</summary>
            CreateAndSeat,
            /// <summary>Taken out of the copy: one kerbal is never in two places.</summary>
            Strip,
        }

        /// <summary>
        /// Pure: one kerbal of a copied vessel. Absent from the restored roster: recreated from
        /// his pre-rewind roster entry (<paramref name="hasCapturedNode"/>), else stripped.
        /// Free: seated. Aboard another vessel, crew at the complex, dead or missing: stripped
        /// (history moved him; the vessel comes back without him).
        /// </summary>
        internal static CrewSeat DecideCrewSeat(CrewFact fact, bool hasCapturedNode, out string reason)
        {
            switch (fact)
            {
                case CrewFact.Absent:
                    reason = hasCapturedNode ? "added from the pre-rewind roster" : "not in the restored roster and not captured";
                    return hasCapturedNode ? CrewSeat.CreateAndSeat : CrewSeat.Strip;
                case CrewFact.Free:
                    reason = "free in the restored roster";
                    return CrewSeat.Seat;
                case CrewFact.AtComplex:
                    reason = "at the complex in the restored roster";
                    return CrewSeat.Strip;
                case CrewFact.Aboard:
                    reason = "aboard another vessel of the restored world";
                    return CrewSeat.Strip;
                case CrewFact.Reserved:
                    reason = "reserved for a committed flight";
                    return CrewSeat.Strip;
                default:
                    reason = "dead or missing in the restored roster";
                    return CrewSeat.Strip;
            }
        }

        /// <summary>
        /// Pure: the roster fact of one kerbal from his roster entry (<paramref name="present"/>,
        /// <paramref name="kerbalType"/> and <paramref name="rosterStatus"/> as stock names them)
        /// whether a restored vessel carries him and whether a committed flight reserves him.
        /// </summary>
        internal static CrewFact ClassifyCrewFact(
            bool present, string kerbalType, string rosterStatus, bool aboardRestored, bool reserved)
        {
            if (!present)
                return CrewFact.Absent;
            if (string.Equals(rosterStatus, "Dead", StringComparison.Ordinal)
                || string.Equals(rosterStatus, "Missing", StringComparison.Ordinal))
                return CrewFact.DeadOrMissing;
            if (aboardRestored)
                return CrewFact.Aboard;
            if (reserved)
                return CrewFact.Reserved;
            if (string.Equals(kerbalType, "Crew", StringComparison.Ordinal)
                && string.Equals(rosterStatus, "Available", StringComparison.Ordinal))
                return CrewFact.AtComplex;
            return CrewFact.Free;
        }

        // ---- what a recording covers ----

        /// <summary>
        /// Pure: the identities Parsek recordings cover or claim: each recording's own vessel
        /// (pid with its recorded launch guid, pid alone when the guid is unknown), each Parsek
        /// spawn (pid alone: a spawn pid is unique), each committed dock, board or rescue claim,
        /// and each recording of a tree kept inert (its saved RECORDING nodes).
        /// </summary>
        internal static List<(uint pid, string guid)> CollectRecordedIdentities(
            IReadOnlyList<Recording> recordings,
            IReadOnlyList<(uint pid, string guid)> claims,
            IReadOnlyList<ConfigNode> inertRecordingNodes)
        {
            var result = new List<(uint pid, string guid)>();
            for (int i = 0; recordings != null && i < recordings.Count; i++)
            {
                Recording r = recordings[i];
                if (r == null)
                    continue;
                if (r.VesselPersistentId != 0u)
                    result.Add((r.VesselPersistentId, r.RecordedVesselGuid));
                if (r.SpawnedVesselPersistentId != 0u)
                    result.Add((r.SpawnedVesselPersistentId, null));
            }
            for (int i = 0; claims != null && i < claims.Count; i++)
                if (claims[i].pid != 0u)
                    result.Add(claims[i]);
            for (int i = 0; inertRecordingNodes != null && i < inertRecordingNodes.Count; i++)
                AddInertRecordingIdentities(inertRecordingNodes[i], result);
            return result;
        }

        private static void AddInertRecordingIdentities(ConfigNode n, List<(uint pid, string guid)> into)
        {
            if (n == null)
                return;
            uint pid;
            if (uint.TryParse(n.GetValue("vesselPersistentId"), NumberStyles.Integer, ic, out pid) && pid != 0u)
                into.Add((pid, n.GetValue("recordedVesselGuid")));
            if (uint.TryParse(n.GetValue("spawnedPid"), NumberStyles.Integer, ic, out pid) && pid != 0u)
                into.Add((pid, null));
        }

        /// <summary>
        /// Pure: the "a recording covers it" predicate the copy and departure passes read: the
        /// identity resolver's legs (<paramref name="legsOf"/>, the one same-vessel resolver),
        /// a launch guid the resolver reaches (<paramref name="guidResolves"/>: a recording's own
        /// launch guid, or one its link rows reach, such as the fresh guid of a vessel a
        /// recording's end spawn made, which the spawn-state resets of every restored-world load
        /// leave with no spawned pid to match; a launch guid is launch-unique, so a guid alone
        /// is a positive identity), or any of <paramref name="recordedIdentities"/> (pid equal,
        /// guid not conclusively another launch; an unknown guid on either side matches on pid,
        /// the safe direction).
        /// </summary>
        internal static Func<uint, string, bool> BuildRecordedPredicate(
            Func<uint, string, List<Recording>> legsOf,
            IReadOnlyList<(uint pid, string guid)> recordedIdentities,
            Func<string, bool> guidResolves = null)
        {
            return (pid, guid) =>
            {
                if (guidResolves != null && VesselLaunchIdentity.NormalizeGuid(guid) != null && guidResolves(guid))
                    return true;
                if (legsOf != null)
                {
                    List<Recording> legs = legsOf(pid, guid);
                    if (legs != null && legs.Count > 0)
                        return true;
                }
                return FindInWorld(recordedIdentities, pid, guid, sameLaunch: true);
            };
        }

        // ---- the copy plan ----

        /// <summary>One decided pre-rewind vessel.</summary>
        internal sealed class CopyDecision
        {
            internal CapturedWorldVessel Vessel;
            internal CopyVerdict Verdict;
            /// <summary>For a BringBack or a SpotOccupied: the kerbals taken out, with the reason.</summary>
            internal readonly List<KeyValuePair<string, string>> StrippedCrew = new List<KeyValuePair<string, string>>();
            /// <summary>For those too: the kerbals added to the roster from the capture.</summary>
            internal readonly List<string> CreatedCrew = new List<string>();
            /// <summary>For a SpotOccupied: the vessel holding the spot, and how far.</summary>
            internal SurfacePresence? Blocker;
            internal double BlockerDistance = double.NaN;
        }

        /// <summary>The copy pass's decisions and counts.</summary>
        internal sealed class CopyPlan
        {
            internal readonly List<CopyDecision> Decisions = new List<CopyDecision>();
            internal readonly Dictionary<CopyVerdict, int> Counts = new Dictionary<CopyVerdict, int>();
            internal int Captured;

            internal int Count(CopyVerdict verdict)
            {
                int n;
                return Counts.TryGetValue(verdict, out n) ? n : 0;
            }
        }

        /// <summary>
        /// Pure apart from logging: runs one copy as a unit with its crew. Creates
        /// <paramref name="createdCrew"/> (<paramref name="create"/> returns false for a kerbal it
        /// did not add), seats <paramref name="seatedCrew"/> (<paramref name="seat"/> reports
        /// whether it changed the kerbal and his prior state), then runs <paramref name="copy"/>.
        /// When the copy fails or anything throws, every kerbal it seated gets his prior state
        /// back (last first) and every kerbal it created is removed, so no kerbal is left
        /// Assigned to a vessel that is not there. Returns true when the copy succeeded.
        /// </summary>
        internal static bool CopyWithCrewRollback<TPrior>(
            IList<string> createdCrew,
            IList<string> seatedCrew,
            Func<string, bool> create,
            Action<string> remove,
            Func<string, (bool changed, TPrior prior)> seat,
            Action<string, TPrior> restore,
            Func<bool> copy,
            string context, uint pid, string name)
        {
            var created = new List<string>();
            var seated = new List<KeyValuePair<string, TPrior>>();
            bool ok = false;
            string failure = "the copy returned no vessel";
            try
            {
                for (int i = 0; createdCrew != null && i < createdCrew.Count; i++)
                    if (create(createdCrew[i]))
                        created.Add(createdCrew[i]);
                for (int i = 0; seatedCrew != null && i < seatedCrew.Count; i++)
                {
                    (bool changed, TPrior prior) r = seat(seatedCrew[i]);
                    if (r.changed)
                        seated.Add(new KeyValuePair<string, TPrior>(seatedCrew[i], r.prior));
                }
                ok = copy();
            }
            catch (Exception ex)
            {
                ok = false;
                failure = ex.GetType().Name + ": " + ex.Message;
            }
            if (ok)
                return true;
            int restored = 0, removed = 0;
            for (int i = seated.Count - 1; i >= 0; i--)
            {
                try { restore(seated[i].Key, seated[i].Value); restored++; }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, string.Format(ic,
                        "Restored-world unrecorded vessel ({0}): kerbal '{1}' not restored after a failed copy: {2}: {3}",
                        context, seated[i].Key, ex.GetType().Name, ex.Message));
                }
            }
            for (int i = created.Count - 1; i >= 0; i--)
            {
                try { remove(created[i]); removed++; }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, string.Format(ic,
                        "Restored-world unrecorded vessel ({0}): kerbal '{1}' not removed after a failed copy: {2}: {3}",
                        context, created[i], ex.GetType().Name, ex.Message));
                }
            }
            ParsekLog.Warn(Tag, string.Format(ic,
                "Restored-world unrecorded vessel ({0}): copying pid={1} ('{2}') failed ({3}); not copied, "
                + "crew rolled back: seatedRestored={4} createdRemoved={5}",
                context, pid, name ?? "", failure, restored, removed));
            return false;
        }

        /// <summary>
        /// Pure: the line that checks a copy kept its persistent id (stock's
        /// <c>FlightGlobals.CheckVesselpersistentId</c> regenerates one it sees in use). A changed
        /// pid is a Warn: the departure and hold rules key on the captured pid.
        /// </summary>
        internal static string FormatCopiedPidCheck(string context, uint capturedPid, uint copiedPid, string name, out bool kept)
        {
            kept = capturedPid != 0u && capturedPid == copiedPid;
            return kept
                ? string.Format(ic,
                    "Restored-world unrecorded vessel ({0}): copied pid={1} ('{2}') kept its persistent id",
                    context, capturedPid, name ?? "")
                : string.Format(ic,
                    "Restored-world unrecorded vessel ({0}): copied pid={1} ('{2}') came back as pid={3}: "
                    + "stock gave it a new persistent id",
                    context, capturedPid, name ?? "", copiedPid);
        }

        internal static void TakeOut(ConfigNode vessel, IReadOnlyList<KeyValuePair<string, string>> crew)
        {
            if (crew.Count == 0) return;
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < crew.Count; i++)
                names.Add(crew[i].Key);
            VesselSnapshotOps.RemoveSpecificCrewFromSnapshot(vessel, names);
            FrozenCrewSnapshot.Drop(vessel, names.Contains);
        }

        /// <summary>
        /// Pure apart from logging: decides every captured vessel
        /// (<see cref="ClassifyCapturedWorldVessel"/>), and for each BringBack each of its kerbals
        /// (<see cref="DecideCrewSeat"/>) through <paramref name="crewFactOf"/>, which sees the
        /// kerbals seated by earlier copies of the same pass as aboard. A surface copy (landed,
        /// splashed or PRELAUNCH) whose spot a vessel of <paramref name="surfaceWorld"/> holds waits for it
        /// (<see cref="FindSurfaceBlocker"/>), any other one when <paramref name="orbitBlockerOf"/> names a
        /// vessel where its orbit has it at the landing, unless that vessel is the ship itself; an earlier copy of the pass never holds a
        /// later one's spot, because every copy stood at its captured spot in the pre-rewind
        /// world beside the others. Logs one Info
        /// line per copied or skipped vessel (debris and untracked space objects Verbose: there
        /// are many).
        /// </summary>
        internal static CopyPlan ResolveCopyPlan(
            IReadOnlyList<CapturedWorldVessel> captured,
            IReadOnlyList<(uint pid, string guid)> restoredWorld,
            double landingUT,
            Func<uint, string, bool> isRecorded,
            ICollection<uint> excludedPids,
            Func<string, CrewFact> crewFactOf,
            Func<string, bool> hasCapturedKerbal,
            string context,
            IReadOnlyList<SurfacePresence> surfaceWorld = null,
            Func<int, double> bodyRadius = null,
            IReadOnlyList<(uint pid, string guid)> held = null,
            Func<CapturedWorldVessel, (SurfacePresence blocker, double distance)?> orbitBlockerOf = null)
        {
            var plan = new CopyPlan();
            var seatedThisPass = new HashSet<string>(StringComparer.Ordinal);
            var world = new List<(uint pid, string guid)>();
            if (restoredWorld != null)
                world.AddRange(restoredWorld);
            for (int i = 0; captured != null && i < captured.Count; i++)
            {
                CapturedWorldVessel v = captured[i];
                if (v == null)
                    continue;
                plan.Captured++;
                var d = new CopyDecision
                {
                    Vessel = v,
                    Verdict = ClassifyCapturedWorldVessel(v, world, landingUT, isRecorded, excludedPids, held),
                };
                if (d.Verdict == CopyVerdict.BringBack)
                {
                    SurfacePresence? blocker = FindSurfaceBlocker(v, surfaceWorld, bodyRadius, captured, out double away);
                    if (!v.IsOnSurface && orbitBlockerOf?.Invoke(v) is (SurfacePresence inOrbit, double apart))
                    {
                        blocker = inOrbit;
                        away = apart;
                    }
                    if (blocker.HasValue && VesselLaunchIdentity.NormalizeGuid(blocker.Value.Guid) is string there
                        && string.Equals(there, VesselLaunchIdentity.NormalizeGuid(v.Guid), StringComparison.OrdinalIgnoreCase))
                    {
                        // Stock gave it another persistent id; it does not wait for itself.
                        d.Verdict = CopyVerdict.InSave;
                    }
                    else if (blocker.HasValue)
                    {
                        d.Blocker = blocker;
                        d.BlockerDistance = away;
                        d.Verdict = CopyVerdict.SpotOccupied;
                    }
                }
                if (d.Verdict == CopyVerdict.BringBack || d.Verdict == CopyVerdict.SpotOccupied)
                {
                    var seatedHere = new List<string>();
                    DecideCopyCrew(d, crewFactOf, hasCapturedKerbal, seatedThisPass, seatedHere);
                    if (string.Equals(v.TypeName, "EVA", StringComparison.Ordinal) && d.StrippedCrew.Count > 0)
                    {
                        d.Verdict = CopyVerdict.EvaKerbalElsewhere;
                        d.CreatedCrew.Clear();
                        for (int k = 0; k < seatedHere.Count; k++)
                            seatedThisPass.Remove(seatedHere[k]);
                    }
                    else
                    {
                        world.Add((v.Pid, v.Guid));
                    }
                }
                int n;
                plan.Counts.TryGetValue(d.Verdict, out n);
                plan.Counts[d.Verdict] = n + 1;
                plan.Decisions.Add(d);
                LogCopyDecision(d, landingUT, context);
            }
            return plan;
        }

        /// <summary>
        /// Pure: the copy of one ship that comes back whatever recording covers it (a held ship no
        /// saved flight uses any more). Its crew is decided as for any other copy, with two differences:
        /// a kerbal who stands at the complex is seated, because the hold sent him there when it took
        /// his ship out of the world; and one who is reserved is seated unless
        /// <paramref name="fliesElsewhereLater"/>, because the flight that left him aboard this very ship
        /// reserves him for as long as he is there.
        /// </summary>
        internal static CopyDecision DecideReturn(
            CapturedWorldVessel ship, Func<string, CrewFact> crewFactOf, Func<string, bool> hasCapturedKerbal,
            Func<string, bool> fliesElsewhereLater)
        {
            var d = new CopyDecision { Vessel = ship, Verdict = CopyVerdict.BringBack };
            DecideCopyCrew(d, name =>
                {
                    CrewFact fact = crewFactOf(name);
                    return fact == CrewFact.AtComplex
                        || fact == CrewFact.Reserved && !fliesElsewhereLater(name) ? CrewFact.Free : fact;
                }, hasCapturedKerbal, new HashSet<string>(StringComparer.Ordinal), new List<string>());
            return d;
        }

        private static void DecideCopyCrew(
            CopyDecision d, Func<string, CrewFact> crewFactOf, Func<string, bool> hasCapturedKerbal,
            HashSet<string> seatedThisPass, List<string> seatedHere)
        {
            for (int k = 0; k < d.Vessel.Crew.Count; k++)
            {
                string name = d.Vessel.Crew[k];
                CrewFact fact = seatedThisPass.Contains(name)
                    ? CrewFact.Aboard
                    : (crewFactOf != null ? crewFactOf(name) : CrewFact.Absent);
                string reason;
                CrewSeat seat = DecideCrewSeat(fact, hasCapturedKerbal != null && hasCapturedKerbal(name), out reason);
                if (seat == CrewSeat.Strip)
                {
                    d.StrippedCrew.Add(new KeyValuePair<string, string>(name, reason));
                    continue;
                }
                if (seat == CrewSeat.CreateAndSeat)
                    d.CreatedCrew.Add(name);
                seatedThisPass.Add(name);
                seatedHere.Add(name);
            }
        }

        private static void LogCopyDecision(CopyDecision d, double landingUT, string context)
        {
            CapturedWorldVessel v = d.Vessel;
            string line = string.Format(ic,
                "Restored-world unrecorded vessel ({0}): {1} pid={2} guid={3} ('{4}') type={5} lct={6} landingUT={7}: {8}",
                context, d.Verdict == CopyVerdict.BringBack ? "copy" : d.Verdict == CopyVerdict.SpotOccupied ? "hold" : "skip", v.Pid, v.Guid ?? "<none>",
                v.Name ?? "<unnamed>", v.TypeName ?? "<none>", FormatCreation(v),
                landingUT.ToString("F1", ic), CopyVerdictReason(d.Verdict));
            if (d.Verdict == CopyVerdict.UnknownCreation)
            {
                ResolveCreationUT(v, out CreationBasis basis);
                if (basis == CreationBasis.PrelaunchUpperBound)
                    line += " (PRELAUNCH with no rollout row: its lct only bounds its creation from above)";
            }
            if (d.Verdict == CopyVerdict.SpotOccupied && d.Blocker.HasValue)
                line += string.Format(ic, " (pid={0} '{1}' at {2}m)",
                    d.Blocker.Value.Pid, d.Blocker.Value.Name ?? "<unnamed>", d.BlockerDistance.ToString("F1", ic));
            if (d.Verdict == CopyVerdict.Debris || d.Verdict == CopyVerdict.UntrackedSpaceObject
                || d.Verdict == CopyVerdict.Ghost)
            {
                ParsekLog.Verbose(Tag, line);
                return;
            }
            if (d.Verdict == CopyVerdict.PidInUse)
            {
                ParsekLog.Warn(Tag, line);
                return;
            }
            if (d.Verdict == CopyVerdict.BringBack || d.Verdict == CopyVerdict.SpotOccupied)
                line += string.Format(ic, " (crew={0} added={1} stripped={2})",
                    d.Vessel.Crew.Count, d.CreatedCrew.Count, d.StrippedCrew.Count);
            ParsekLog.Info(Tag, line);
            if (d.StrippedCrew.Count > 0)
                ParsekLog.Info(Tag, string.Format(ic,
                    "Restored-world unrecorded vessel ({0}): pid={1} copied without {2}",
                    context, v.Pid, FormatStripped(d.StrippedCrew)));
        }

        /// <summary>
        /// The <c>lct=</c> field of the decision line: the creation time the pass judged by,
        /// with its basis when that is not stock's <c>lct</c> (the saved one beside it).
        /// </summary>
        internal static string FormatCreation(CapturedWorldVessel v)
        {
            double created = ResolveCreationUT(v, out CreationBasis basis);
            string saved = double.IsNaN(v.LaunchUT) ? "<unknown>" : v.LaunchUT.ToString("F1", ic);
            switch (basis)
            {
                case CreationBasis.Rollout:
                    return created.ToString("F1", ic) + " (rollout row; saved lct=" + saved + ")";
                case CreationBasis.PrelaunchUpperBound:
                    // The plain saved lct (a bound at or before the landing reads like any lct);
                    // the verdict's reason says when the bound is past the landing.
                    return saved;
                default:
                    return saved;
            }
        }

        private static string FormatStripped(List<KeyValuePair<string, string>> stripped)
        {
            var parts = new List<string>(stripped.Count);
            for (int i = 0; i < stripped.Count; i++)
                parts.Add("'" + stripped[i].Key + "' (" + stripped[i].Value + ")");
            return string.Join(", ", parts.ToArray());
        }

        // ---- the mirror: departures ----

        /// <summary>What the departure pass does with one vessel of the restored world.</summary>
        internal enum DepartureVerdict
        {
            /// <summary>No departure of it is known, or a recording covers it (Phase 2 decides those).</summary>
            None,
            /// <summary>It left the world at or before the landing: removed, no ledger row, no payout.</summary>
            Remove,
            /// <summary>It leaves after the landing: held until its departure UT, never back.</summary>
            HoldUntilDeparture,
        }

        /// <summary>One restored vessel's departure decision.</summary>
        internal sealed class DepartureDecision
        {
            internal uint Pid;
            internal string Guid;
            internal DepartureVerdict Verdict;
            internal UnrecordedDepartures.Entry Departure;
        }

        /// <summary>
        /// Pure: an unrecorded vessel (<paramref name="isRecorded"/> false) of the restored world
        /// with a positively matching departure (<see cref="UnrecordedDepartures.FindPositive"/>):
        /// at or before <paramref name="landingUT"/> it is removed; after it, held until then.
        /// A recorded vessel is Phase 2's (ledger rows), never this pass's.
        /// </summary>
        internal static DepartureDecision ClassifyRestoredVesselDeparture(
            uint pid, string guid, double landingUT,
            IReadOnlyList<UnrecordedDepartures.Entry> departures,
            Func<uint, string, bool> isRecorded)
        {
            var d = new DepartureDecision { Pid = pid, Guid = guid, Verdict = DepartureVerdict.None };
            if (pid == 0u || double.IsNaN(landingUT) || double.IsInfinity(landingUT))
                return d;
            UnrecordedDepartures.Entry e = UnrecordedDepartures.FindPositive(departures, pid, guid);
            if (e == null)
                return d;
            if (isRecorded != null && isRecorded(pid, guid))
                return d;
            d.Departure = e;
            d.Verdict = e.UT <= landingUT + EpsilonSeconds ? DepartureVerdict.Remove : DepartureVerdict.HoldUntilDeparture;
            return d;
        }

        /// <summary>
        /// Pure apart from logging: decides every vessel of <paramref name="restoredWorld"/> not
        /// in <paramref name="excludedPids"/>; logs one Info line per decided vessel.
        /// </summary>
        internal static List<DepartureDecision> ResolveDeparturePlan(
            IReadOnlyList<(uint pid, string guid)> restoredWorld,
            ICollection<uint> excludedPids,
            double landingUT,
            IReadOnlyList<UnrecordedDepartures.Entry> departures,
            Func<uint, string, bool> isRecorded,
            string context)
        {
            var result = new List<DepartureDecision>();
            if (restoredWorld == null || departures == null || departures.Count == 0)
                return result;
            for (int i = 0; i < restoredWorld.Count; i++)
            {
                if (excludedPids != null && excludedPids.Contains(restoredWorld[i].pid))
                    continue;
                DepartureDecision d = ClassifyRestoredVesselDeparture(
                    restoredWorld[i].pid, restoredWorld[i].guid, landingUT, departures, isRecorded);
                if (d.Verdict == DepartureVerdict.None)
                    continue;
                result.Add(d);
                ParsekLog.Info(Tag, string.Format(ic,
                    "Restored-world unrecorded vessel ({0}): {1} pid={2} guid={3} ('{4}') departed={5} ut={6} landingUT={7}: {8}",
                    context, d.Verdict == DepartureVerdict.Remove ? "remove" : "hold", d.Pid, d.Guid ?? "<none>",
                    d.Departure.Name ?? "<unnamed>", d.Departure.Kind, d.Departure.UT.ToString("F1", ic),
                    landingUT.ToString("F1", ic),
                    d.Verdict == DepartureVerdict.Remove
                        ? "it left the world at or before the landing: removed, no ledger row, no payout"
                        : "it leaves after the landing: held until then, never back"));
            }
            return result;
        }
    }
}
