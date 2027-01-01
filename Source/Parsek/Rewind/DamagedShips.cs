using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>A recorded ship that died while a piece of it with crew or a command part stands.</summary>
    internal sealed class DamagedShip
    {
        internal uint Pid;
        /// <summary>Normalized launch guid, null when it is not known.</summary>
        internal string Guid;
        internal string Name;
        internal string TypeName;
        /// <summary>The vessel it left the world with: itself, or the one it was docked into.</summary>
        internal uint PiecesOf;
        /// <summary>The flightIDs of the split-off parts with crew or a command module.</summary>
        internal List<uint> Parts = new List<uint>();
        internal string Source;
        /// <summary>The nearest of the running flight's ships when it or a piece of it was destroyed.</summary>
        internal (string recordingId, double metres) Cause = (null, double.PositiveInfinity);
    }

    /// <summary>
    /// The damaged ships of the world (design 12.9.6): each is lost when the last of its
    /// <see cref="DamagedShip.Parts"/> leaves the world, in this stay in flight, in a later one or
    /// outside flight, and is not put back before that. A row says which parts of the save's own
    /// world are pieces of which ship, so every load takes the loaded save's copy
    /// (<see cref="LoadStateCategory.DamagedShips"/>), a stock revert and an F9 included; the
    /// persistent.sfs splice of a plain rewind and of a Discard Re-fly keeps the landed file's
    /// (<c>RevertInterceptor.SpliceLiveParsekScenarioNode</c>).
    /// </summary>
    internal static class DamagedShips
    {
        internal const string NodeName = "DAMAGED_SHIPS";
        internal const string RowName = "DAMAGED_SHIP";
        private const string PartKey = "part";
        private const string CommandModule = "ModuleCommand";

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly List<DamagedShip> rows = new List<DamagedShip>();

        internal static IReadOnlyList<DamagedShip> Rows => rows;
        internal static bool Any => rows.Count > 0;

        internal static void ResetForTesting() => rows.Clear();

        internal static void Add(DamagedShip ship)
        {
            if (!rows.Exists(d => d.Pid == ship.Pid && !VesselLaunchIdentity.GuidsConclusivelyDiffer(d.Guid, ship.Guid)))
                rows.Add(ship);
        }

        /// <summary>The damaged ship one of these parts is a piece of, or null.</summary>
        internal static DamagedShip FindByParts(IEnumerable<uint> flightIds)
        {
            foreach (uint id in flightIds)
                for (int i = 0; i < rows.Count; i++)
                    if (rows[i].Parts.Contains(id))
                        return rows[i];
            return null;
        }

        /// <summary>
        /// The damaged ship a vessel with these parts is the rest of, or null. A vessel with a command part
        /// that is none of the ship's pieces (a tug docked to one) is more than a piece and stands on
        /// without it.
        /// </summary>
        internal static DamagedShip ShipOfPiece(List<(uint flightId, bool command)> parts)
        {
            DamagedShip ship = FindByParts(parts.ConvertAll(p => p.flightId));
            return ship == null || parts.Exists(p => p.command && !ship.Parts.Contains(p.flightId)) ? null : ship;
        }

        internal static DamagedShip ShipOfPiece(ProtoVessel vessel)
        {
            if (!Any || vessel?.protoPartSnapshots == null)
                return null;
            var parts = new List<(uint, bool)>();
            foreach (ProtoPartSnapshot part in vessel.protoPartSnapshots)
                if (part != null)
                    parts.Add((part.flightID, part.modules != null && part.modules.Exists(m => m?.moduleName == CommandModule)));
            return ShipOfPiece(parts);
        }

        internal static DamagedShip ShipOfPiece(ConfigNode vessel)
        {
            if (!Any || vessel == null)
                return null;
            var parts = new List<(uint, bool)>();
            foreach (ConfigNode part in vessel.GetNodes("PART"))
                if (uint.TryParse(part.GetValue("uid"), NumberStyles.None, IC, out uint id))
                    parts.Add((id, Array.Exists(part.GetNodes("MODULE"), m => m.GetValue("name") == CommandModule)));
            return ShipOfPiece(parts);
        }

        /// <summary>
        /// Is the ship <paramref name="rec"/> left in the world one of them? It stands as its
        /// pieces, so it is not put back beside them.
        /// </summary>
        internal static bool IsShipOf(Recording rec)
        {
            for (int i = 0; i < rows.Count; i++)
                if (VesselLaunchIdentity.LiveVesselIsShipOfRecording(rec, rows[i].Pid, rows[i].Guid))
                    return true;
            return false;
        }

        /// <summary>
        /// Hands each ship no piece of which stands any more to <paramref name="lost"/>, once.
        /// The row is gone before the call, so the loss itself reads no damaged ship. After a rewind a ship
        /// whose loss is still ahead stands until then, whatever a saved flight does with its pieces.
        /// </summary>
        internal static void Settle(double ut, Func<ICollection<uint>, bool> anyPartStands, Action<DamagedShip, double> lost)
        {
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                DamagedShip ship = rows[i];
                if (anyPartStands(ship.Parts) || IsLostLater(ship, ut))
                    continue;
                rows.RemoveAt(i);
                lost(ship, ut);
            }
        }

        /// <summary>Is the loss of <paramref name="ship"/> saved for after <paramref name="ut"/>? Not by a flight
        /// that is being flown again: it may not happen.</summary>
        private static bool IsLostLater(DamagedShip ship, double ut)
        {
            // The recordings that count leave out what a running Re-Fly replaces.
            IReadOnlyList<Recording> ers = EffectiveState.ComputeERS();
            Recording Find(string id) => ers.FirstOrDefault(r => r?.RecordingId == id);
            return ReFlyInvokeHold.CollectLossClaims(
                    EffectiveState.ComputeELS(), ut, id => Find(id) == null, out _, Find)
                .Exists(loss => loss.Names(ship.Pid, ship.Guid));
        }

        /// <summary>
        /// Does a part with one of these flightIDs stand in the world? Not counting the vessel
        /// <paramref name="leavingPid"/>, which is about to leave it. In the VAB and SPH, where stock
        /// recovers a ship to clear the launch pad, the world is the flight state's saved vessels. A piece a
        /// rewind holds until its later end stands too, as a ghost.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool AnyPartStandsInWorld(ICollection<uint> flightIds, uint leavingPid = 0u)
        {
            return AnyPartStandsReal(flightIds, leavingPid)
                || RewindVesselHold.AnyPartWaits(flightIds, Planetarium.GetUniversalTime());
        }

        private static bool AnyPartStandsReal(ICollection<uint> flightIds, uint leavingPid)
        {
            if (HighLogic.LoadedSceneIsEditor)
                return AnyPartStandsIn(HighLogic.CurrentGame?.flightState?.protoVessels, flightIds, leavingPid);
            List<Vessel> vessels = FlightGlobals.Vessels;
            for (int i = 0; i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v == null || v.state == Vessel.State.DEAD || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)
                    || (leavingPid != 0u && v.persistentId == leavingPid))
                    continue;
                if (v.loaded)
                {
                    for (int p = 0; p < v.parts.Count; p++)
                        if (v.parts[p] != null && v.parts[p].State != PartStates.DEAD
                            && flightIds.Contains(v.parts[p].flightID))
                            return true;
                }
                else if (v.protoVessel != null)
                {
                    for (int p = 0; p < v.protoVessel.protoPartSnapshots.Count; p++)
                        if (flightIds.Contains(v.protoVessel.protoPartSnapshots[p].flightID))
                            return true;
                }
            }
            return false;
        }

        /// <summary>The same of saved vessels. A list that is not there says nothing: the ship stands.</summary>
        internal static bool AnyPartStandsIn(List<ProtoVessel> saved, ICollection<uint> flightIds, uint leavingPid)
        {
            if (saved == null)
                return true;
            foreach (ProtoVessel pv in saved)
            {
                if (pv?.protoPartSnapshots == null || (leavingPid != 0u && pv.persistentId == leavingPid)
                    || GhostMapPresence.IsGhostOrDroneVessel(pv.persistentId))
                    continue;
                foreach (ProtoPartSnapshot part in pv.protoPartSnapshots)
                    if (part != null && flightIds.Contains(part.flightID))
                        return true;
            }
            return false;
        }

        // ---------- save and load ----------

        /// <summary>Installs <paramref name="loaded"/> (a load's copy) in place of the rows.</summary>
        internal static void Replace(List<DamagedShip> loaded, string reason)
        {
            int before = rows.Count;
            rows.Clear();
            if (loaded != null)
                rows.AddRange(loaded);
            string line = string.Format(IC, "Damaged ships installed ({0}): rows={1} (was {2})",
                reason ?? "unspecified", rows.Count, before);
            if (rows.Count > 0 || before > 0)
                ParsekLog.Info(UnrecordedDepartures.Tag, line);
            else
                ParsekLog.Verbose(UnrecordedDepartures.Tag, line);
        }

        /// <summary>Writes the rows as a <see cref="NodeName"/> child, nothing when there is none.</summary>
        internal static int SaveInto(ConfigNode parsekNode)
        {
            if (parsekNode == null)
                return 0;
            parsekNode.RemoveNodes(NodeName);
            if (rows.Count == 0)
                return 0;
            ConfigNode root = parsekNode.AddNode(NodeName);
            foreach (DamagedShip ship in rows)
            {
                ConfigNode n = root.AddNode(RowName);
                n.AddValue("pid", ship.Pid.ToString(IC));
                n.AddValue("piecesOf", ship.PiecesOf.ToString(IC));
                if (ship.Guid != null)
                    n.AddValue("guid", ship.Guid);
                if (!string.IsNullOrEmpty(ship.Name))
                    n.AddValue("name", ship.Name);
                if (!string.IsNullOrEmpty(ship.TypeName))
                    n.AddValue("type", ship.TypeName);
                foreach (uint part in ship.Parts)
                    n.AddValue(PartKey, part.ToString(IC));
            }
            return rows.Count;
        }

        /// <summary>Reads what <see cref="SaveInto"/> wrote; a row with no readable ship or part is skipped.</summary>
        internal static List<DamagedShip> LoadFrom(ConfigNode parsekNode)
        {
            var result = new List<DamagedShip>();
            ConfigNode root = parsekNode?.GetNode(NodeName);
            if (root == null)
                return result;
            int skipped = 0;
            foreach (ConfigNode n in root.GetNodes(RowName))
            {
                var ship = new DamagedShip
                {
                    Guid = VesselLaunchIdentity.KnownGuidOrNull(n.GetValue("guid")),
                    Name = n.GetValue("name"),
                    TypeName = n.GetValue("type"),
                    Source = "damaged before this load",
                };
                foreach (string value in n.GetValues(PartKey))
                    if (uint.TryParse(value, NumberStyles.None, IC, out uint part) && part != 0u)
                        ship.Parts.Add(part);
                if (!uint.TryParse(n.GetValue("pid"), NumberStyles.None, IC, out ship.Pid) || ship.Pid == 0u
                    || !uint.TryParse(n.GetValue("piecesOf"), NumberStyles.None, IC, out ship.PiecesOf)
                    || ship.Parts.Count == 0)
                {
                    skipped++;
                    continue;
                }
                result.Add(ship);
            }
            if (skipped > 0)
                ParsekLog.Warn(UnrecordedDepartures.Tag, string.Format(IC,
                    "Damaged ships: skipped {0} unreadable row(s), read {1}", skipped, result.Count));
            return result;
        }
    }
}
