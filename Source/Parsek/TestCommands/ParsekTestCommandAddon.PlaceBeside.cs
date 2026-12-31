using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>
    /// The thin Unity applier for the automation-only <c>PlaceBeside</c> verb; the contract is
    /// on <see cref="TestCommandPlaceBeside"/>. SINGLE-PHASE: stock's
    /// <c>FlightGlobals.SetShipOrbitRendezvous</c> sets the active vessel's orbit inside the
    /// call.
    /// </summary>
    public partial class ParsekTestCommandAddon
    {
        private void PlaceBesideImpl(ParsedCommand cmd)
        {
            string rawPid = ArgOrNull(cmd, TestCommandPlaceBeside.TargetPidKey);
            string rawCrew = ArgOrNull(cmd, TestCommandPlaceBeside.CrewKey);
            string rawDistance = ArgOrNull(cmd, TestCommandPlaceBeside.DistanceKey);
            string reason = TestCommandPlaceBeside.ParseArgs(rawPid, rawCrew, rawDistance,
                out uint targetPid, out string crew, out double distance);
            if (reason != null)
            {
                RejectPlaceBeside(reason, $"targetPid={rawPid ?? string.Empty} crew={rawCrew ?? string.Empty} " +
                    $"distance={rawDistance ?? string.Empty}");
                return;
            }

            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || FlightGlobals.fetch == null)
            {
                RejectPlaceBeside(TestCommandPlaceBeside.NoActiveVesselReason, "no active vessel");
                return;
            }

            if (active.packed && active.LandedOrSplashed)
            {
                RejectPlaceBeside(TestCommandPlaceBeside.StillPackedOnTheGroundReason,
                    $"vessel={active.vesselName} pid={active.persistentId.ToString(CultureInfo.InvariantCulture)} situation={active.situation}");
                return;
            }

            // Every live non-ghost vessel is a candidate; a Parsek ghost map vessel is a
            // rendering artifact, never a place to put a ship.
            var vessels = new List<Vessel>();
            var candidates = new List<TestCommandPlaceBeside.Candidate>();
            List<Vessel> all = FlightGlobals.Vessels;
            for (int i = 0; all != null && i < all.Count; i++)
            {
                Vessel v = all[i];
                if (v == null || GhostMapPresence.IsGhostMapVessel(v.persistentId)) continue;
                vessels.Add(v);
                candidates.Add(new TestCommandPlaceBeside.Candidate
                {
                    Pid = v.persistentId,
                    Crew = ReadCrewNames(v),
                    InFlight = v.situation == Vessel.Situations.ORBITING
                        || v.situation == Vessel.Situations.SUB_ORBITAL
                        || v.situation == Vessel.Situations.ESCAPING,
                });
            }
            reason = TestCommandPlaceBeside.PickTarget(candidates, targetPid, crew, active.persistentId, out int index);
            if (reason != null)
            {
                RejectPlaceBeside(reason, $"targetPid={rawPid ?? string.Empty} crew={crew ?? string.Empty} " +
                    $"candidates={Int(candidates.Count)} active={active.persistentId.ToString(CultureInfo.InvariantCulture)}");
                return;
            }

            Vessel target = vessels[index];
            double before = Vector3d.Distance(active.GetWorldPos3D(), target.GetWorldPos3D());
            double ut = Planetarium.GetUniversalTime();
            // The stock cheat's Rendezvous page: the active vessel goes on rails at the
            // target's position plus the offset (here straight ahead along the target's
            // velocity), with the target's velocity plus the relative one (none).
            FlightGlobals.fetch.SetShipOrbitRendezvous(target,
                new Vector3d(0.0, distance, 0.0), Vector3d.zero);

            ParsekLog.Info(Tag, TestCommandPlaceBeside.FormatAppliedLine(active.vesselName,
                active.persistentId, target.vesselName, target.persistentId,
                target.situation.ToString(), distance, before, ut));
            SetExecResult("OK", TestCommandPlaceBeside.BuildOkPayload(active.persistentId,
                target.persistentId, target.vesselName, distance, ut), null);
        }

        private static IList<string> ReadCrewNames(Vessel v)
        {
            var names = new List<string>();
            try
            {
                List<ProtoCrewMember> crew = v.loaded || v.protoVessel == null
                    ? v.GetVesselCrew() : v.protoVessel.GetVesselCrew();
                for (int i = 0; crew != null && i < crew.Count; i++)
                    if (crew[i] != null && !string.IsNullOrEmpty(crew[i].name))
                        names.Add(crew[i].name);
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose(Tag, $"placebeside crew read of pid={v.persistentId} threw {ex.GetType().Name}: {ex.Message}");
            }
            return names;
        }

        private void RejectPlaceBeside(string reason, string detail)
        {
            ParsekLog.Warn(Tag, $"placebeside rejected reason={reason} {detail}");
            SetExecResult("REJECTED", null, reason);
        }
    }
}
