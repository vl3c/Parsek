using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    // A transfer whose recording is cut in rows (todo LOOP-CUT-TRANSFER-NEVER-AIMED). A committed row is never joined
    // again, so the builder reads the ship's flight across the cut.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>
        /// The transfer of a ship none of whose recordings holds it whole: a coast out of a low orbit round a body
        /// without air is recorded as a low pass all the way to the sphere's edge, and the row is cut there. Reads the
        /// shortest run of the ship's consecutive rows the classifier supports; one row alone is what
        /// <see cref="ApplyReaim"/> has asked already. The row that holds the leg round the common ancestor is the
        /// transfer member; the ones before it turn with its launch as any row before a transfer does. A leg that is
        /// itself in more than one row (a stop in an orbit round the Sun) makes the last of them the transfer member
        /// and all of them the plan's <see cref="ReaimMissionPlan.FlightRows"/>. False, with nothing changed, when no
        /// run is supported, the leg goes round a planet, or the planet it leads to is one the ship only passes. Pure.
        /// </summary>
        internal static bool TryReadCutTransfer(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices, IBodyInfo bodyInfo, bool keepFirstLeg,
            out ReaimMissionPlan plan, out List<OrbitSegment> segments, out int transferMemberIndex)
        {
            plan = default(ReaimMissionPlan);
            segments = null;
            transferMemberIndex = -1;
            if (committed == null || memberIndices == null || bodyInfo == null)
                return false;
            foreach (List<int> ship in ShipRowsWithOrbits(committed, memberIndices))
                for (int length = 2; length <= ship.Count; length++)
                    for (int first = 0; first + length <= ship.Count; first++)
                    {
                        List<int> rows = ship.GetRange(first, length);
                        var joined = new List<OrbitSegment>();
                        foreach (int row in rows)
                            joined.AddRange(committed[row].OrbitSegments);
                        joined.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
                        ReaimMissionPlan read = ReaimClassifier.Classify(joined, bodyInfo, keepFirstLeg);
                        // Between two moons the periods time the flight as recorded, and better.
                        if (!read.Supported || !OrbitArrivalTurn.IsSystemRoot(read.CommonAncestor, bodyInfo.ReferenceBodyName))
                            continue;
                        if (OnlyPassesTheTarget(committed, ship, read))
                            return false;
                        List<int> carriers = rows.FindAll(row => ReaimSegmentAssembler.HasHeliocentricLegInWindow(
                            committed[row].OrbitSegments, read.CommonAncestor, read.RecordedSoiExitUT, read.RecordedArrivalUT));
                        if (carriers.Count == 0)
                            continue;
                        if (carriers.Count > 1)
                            read.FlightRows = new ReaimFlightRows(joined, carriers.ConvertAll(row => committed[row]));
                        plan = read;
                        segments = joined;
                        transferMemberIndex = carriers[carriers.Count - 1];
                        return true;
                    }
            return false;
        }

        // A planet the ship swings past on its way to another is no target: aimed at it, the flight after the pass would
        // start from another place than the pass ends at. A pass shows as open orbits alone before the way goes on.
        private static bool OnlyPassesTheTarget(IReadOnlyList<Recording> committed, List<int> ship, in ReaimMissionPlan plan)
        {
            var flight = new List<OrbitSegment>();
            foreach (int row in ship)
                flight.AddRange(committed[row].OrbitSegments);
            flight.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            foreach (OrbitSegment s in flight)
            {
                if (s.startUT < plan.RecordedArrivalUT)
                    continue;
                if (s.bodyName == plan.CommonAncestor)
                    return true;
                if (s.eccentricity < 1)
                    return false;
            }
            return false;
        }

        // The rows of each ship that hold orbits, in flight order: one chain, one branch, no launch that is surely another.
        private static List<List<int>> ShipRowsWithOrbits(IReadOnlyList<Recording> committed, IReadOnlyList<int> memberIndices)
        {
            var ships = new List<List<int>>();
            foreach (int idx in memberIndices)
            {
                Recording rec = idx >= 0 && idx < committed.Count ? committed[idx] : null;
                if (rec?.OrbitSegments == null || rec.OrbitSegments.Count == 0 || string.IsNullOrEmpty(rec.ChainId))
                    continue;
                List<int> ship = ships.Find(s =>
                {
                    Recording of = committed[s[0]];
                    return of.ChainId == rec.ChainId && of.ChainBranch == rec.ChainBranch
                        && !VesselLaunchIdentity.GuidsConclusivelyDiffer(of.RecordedVesselGuid, rec.RecordedVesselGuid);
                });
                if (ship == null)
                    ships.Add(ship = new List<int>());
                ship.Add(idx);
            }
            foreach (List<int> ship in ships)
                ship.Sort((a, b) => committed[a].StartUT.CompareTo(committed[b].StartUT));
            return ships;
        }

        private static void LogCutTransfer(
            Mission mission, IReadOnlyList<Recording> committed, in ReaimMissionPlan plan, int transferMemberIndex)
        {
            if (SuppressLogging)
                return;
            CultureInfo ic = CultureInfo.InvariantCulture;
            ParsekLog.InfoRateLimited("Reaim", "cut-transfer|" + mission.Id,
                $"MissionLoopUnit: mission='{mission.Name}' transfer {plan.LaunchBody}->{plan.TargetBody} is recorded in rows, " +
                $"read across the cut: transfer row={committed[transferMemberIndex].RecordingId} " +
                $"departUT={plan.RecordedDepartureUT.ToString("F1", ic)} arrivalUT={plan.RecordedArrivalUT.ToString("F1", ic)}",
                60.0);
        }
    }
}
