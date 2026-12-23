using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// What one stay in flight knows about the loss of a ship a committed recording left in the
    /// world (design 12.9.6). Whose loss it is: the running flight's ship nearest to it at that
    /// moment (<see cref="PickCause"/>), one that broke up seconds ago included. Whether it is one:
    /// stock splits a dying root part's children off as vessels of their own before the ship dies
    /// with it (<c>Part.Die</c>), so a ship is only damaged while a piece that has crew or a command
    /// part stands. One instance per flight scene, on <see cref="ParsekPlaybackPolicy"/>.
    /// </summary>
    internal sealed class RecordedShipLosses
    {
        internal const double CauseRangeMetres = 300.0;
        internal const double EndedShipMemorySeconds = 10.0;

        /// <summary>A ship that died while a piece of it with crew or a command part stands.</summary>
        internal sealed class DamagedShip
        {
            public uint Pid;
            public string Guid;
            public string Name;
            public string TypeName;
            public string Source;
            /// <summary>The nearest of the running flight's ships when it or a piece of it was destroyed.</summary>
            public (string recordingId, double metres) Cause;
            internal uint PiecesOf;
        }

        private readonly List<DamagedShip> damaged = new List<DamagedShip>();
        private readonly Dictionary<uint, uint> shipOfPiece = new Dictionary<uint, uint>();
        // Ship pid -> the flightIDs of the split-off parts that keep it from being lost.
        private readonly Dictionary<uint, HashSet<uint>> vitalParts = new Dictionary<uint, HashSet<uint>>();
        private readonly List<(string recordingId, double ut, Dictionary<uint, double> metresTo)> ended =
            new List<(string, double, Dictionary<uint, double>)>();

        /// <summary>The running flight's ships near a dying vessel (pid), live; tests replace it.</summary>
        internal Func<uint, List<(string recordingId, double metres)>> ShipsNear;
        /// <summary>Does a part with one of these flightIDs stand in the world, live; tests replace it.</summary>
        internal Func<ICollection<uint>, bool> AnyPartStands = AnyPartStandsInWorld;

        internal RecordedShipLosses()
        {
            ShipsNear = ShipsNearInWorld;
        }

        // ---------- whose loss it is ----------

        /// <summary>Pure: the nearest ship within <see cref="CauseRangeMetres"/>, or a null id.</summary>
        internal static (string recordingId, double metres) PickCause(
            IReadOnlyList<(string recordingId, double metres)> ships)
        {
            (string recordingId, double metres) best = (null, double.PositiveInfinity);
            for (int i = 0; ships != null && i < ships.Count; i++)
                if (!string.IsNullOrEmpty(ships[i].recordingId) && ships[i].metres <= CauseRangeMetres
                    && ships[i].metres < best.metres)
                    best = ships[i];
            return best;
        }

        /// <summary>
        /// Pure: the recording of the ship a piece of debris broke off, whose Re-Fly decides again
        /// what its debris hits; <paramref name="recordingId"/> itself when it is no debris.
        /// </summary>
        internal static string ShipRecordingOf(RecordingTree tree, string recordingId)
        {
            string id = recordingId;
            for (int hop = 0; hop < 32 && id != null; hop++)
            {
                if (!tree.Recordings.TryGetValue(id, out Recording rec) || rec == null || !rec.IsDebris
                    || string.IsNullOrEmpty(rec.ParentAnchorRecordingId)
                    || !tree.Recordings.ContainsKey(rec.ParentAnchorRecordingId))
                    break;
                id = rec.ParentAnchorRecordingId;
            }
            return id;
        }

        /// <summary>The nearest ship to the vessel leaving the world or to any piece of its ship.</summary>
        private (string recordingId, double metres) Nearest(uint leavingPid, double ut)
        {
            List<(string recordingId, double metres)> ships = ShipsNear(leavingPid);
            int live = ships.Count;
            ended.RemoveAll(e => ut - e.ut > EndedShipMemorySeconds);
            for (int i = 0; i < ended.Count; i++)
                foreach (KeyValuePair<uint, double> to in ended[i].metresTo)
                    if (ShipOf(to.Key) == ShipOf(leavingPid))
                        ships.Add((ended[i].recordingId, to.Value));
            (string recordingId, double metres) cause = PickCause(ships);
            ParsekLog.Info(UnrecordedDepartures.Tag, string.Format(CultureInfo.InvariantCulture,
                "Destroyed ship's nearest: pid={0} flight={1} metres={2:F1} standing={3} brokenUp={4} ut={5:F1}",
                leavingPid, cause.recordingId ?? "(none within 300 m)", cause.metres, live, ships.Count - live, ut));
            return cause;
        }

        /// <summary>
        /// The recording a loss belongs to: the nearest ship's while its flight is not committed
        /// (a commit converts only its own flight's events), else null, the caller's own tag.
        /// </summary>
        internal static string TagOf((string recordingId, double metres) cause)
            => RecordingStore.IsUncommittedLiveRecordingId(cause.recordingId)
                ? ReFlyAwardTagging.ApplyToLiveTag(cause.recordingId) : null;

        internal string CauseTag(uint leavingPid, double ut) => TagOf(Nearest(leavingPid, ut));

        /// <summary>
        /// With nothing recording and a flight awaiting its merge, that flight's own recording:
        /// what its wreck still hits is kept or dropped with it. Null otherwise.
        /// </summary>
        internal static string TagOfFlightAwaitingMerge()
        {
            RecordingTree tree = PendingTreeSlot.PendingTree;
            if (tree?.Recordings == null || GameStateRecorder.HasClaimingLiveRecorder()
                || !string.IsNullOrEmpty(GameStateRecorder.ResolveCurrentRecordingTag()))
                return null;
            return !string.IsNullOrEmpty(tree.ActiveRecordingId) && tree.Recordings.ContainsKey(tree.ActiveRecordingId)
                ? tree.ActiveRecordingId : tree.RootRecordingId;
        }

        /// <summary>
        /// A vessel is about to be destroyed (<c>onVesselWillDestroy</c>, before its own loss is
        /// noted). One of the running flight's ships leaves its distance to every ship near it for
        /// <see cref="EndedShipMemorySeconds"/>: measured now, because a moving ship's recorded
        /// position says nothing about one that has moved on since.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void NoteVesselEnding(Vessel v)
        {
            try
            {
                double ut = Planetarium.GetUniversalTime();
                NotePieceEnding(v.persistentId, ut);
                string id = OwnShipRecording(v);
                if (id == null)
                    return;
                var metresTo = new Dictionary<uint, double>();
                List<Vessel> loaded = FlightGlobals.VesselsLoaded;
                for (int i = 0; i < loaded.Count; i++)
                    if (loaded[i] != null && loaded[i] != v)
                        metresTo[loaded[i].persistentId] = NearestPartMetres(v, loaded[i]);
                NoteOwnShipEnded(id, ut, metresTo);
            }
            catch (Exception ex)
            {
                WarnNotNoted("a ship's end", ex);
            }
        }

        // Both live notes run inside stock events the recorder shares: a throw would cost it them.
        private static void WarnNotNoted(string what, Exception ex)
            => ParsekLog.Warn(UnrecordedDepartures.Tag,
                "Destroyed ships: " + what + " not noted: " + ex.GetType().Name + ": " + ex.Message);

        internal void NoteOwnShipEnded(string recordingId, double ut, Dictionary<uint, double> metresTo)
            => ended.Add((recordingId, ut, metresTo));

        [MethodImpl(MethodImplOptions.NoInlining)]
        private List<(string recordingId, double metres)> ShipsNearInWorld(uint leavingPid)
        {
            var result = new List<(string recordingId, double metres)>();
            List<Vessel> loaded = FlightGlobals.VesselsLoaded;
            for (int i = 0; i < loaded.Count; i++)
            {
                string id = OwnShipRecording(loaded[i]);
                for (int j = 0; id != null && j < loaded.Count; j++)
                    if (loaded[j] != null && ShipOf(loaded[j].persistentId) == ShipOf(leavingPid))
                        result.Add((id, NearestPartMetres(loaded[i], loaded[j])));
            }
            return result;
        }

        // The flight's own recording of a vessel; null for a kerbal, who hits nothing hard enough.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string OwnShipRecording(Vessel v)
        {
            RecordingTree tree = ParsekFlight.Instance?.activeTree ?? PendingTreeSlot.PendingTree;
            if (v == null || v.isEVA || tree == null || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
                return null;
            string id = ReFlyAwardTagging.ResolveSessionRecordingForVessel(tree, v.persistentId);
            return id == null ? null : ShipRecordingOf(tree, id);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double NearestPartMetres(Vessel a, Vessel b)
        {
            float best = float.PositiveInfinity;
            for (int i = 0; a.parts != null && b.parts != null && i < a.parts.Count; i++)
            {
                if (a.parts[i] == null)
                    continue;
                Vector3 from = a.parts[i].transform.position;
                for (int j = 0; j < b.parts.Count; j++)
                    if (b.parts[j] != null)
                        best = Math.Min(best, (b.parts[j].transform.position - from).sqrMagnitude);
            }
            return Math.Sqrt(best);
        }

        // ---------- whether it is a loss ----------

        private uint ShipOf(uint pid) => shipOfPiece.TryGetValue(pid, out uint ship) ? ship : pid;

        /// <summary>A piece came off a vessel (<c>onPartDeCoupleNewVesselComplete</c>).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void NotePieceSplit(Vessel from, Vessel piece)
        {
            if (from == null || piece == null || GhostMapPresence.IsGhostOrDroneVessel(from.persistentId)
                || GameStateRecorder.IsLiveFlightVessel(from.persistentId))
                return;
            try
            {
                var vital = new List<uint>();
                for (int i = 0; i < piece.parts.Count; i++)
                {
                    Part p = piece.parts[i];
                    // A kerbal thrown out of an open seat is no piece of the ship.
                    if (p != null && p.FindModuleImplementing<KerbalEVA>() == null
                        && (p.protoModuleCrew.Count > 0 || p.FindModuleImplementing<ModuleCommand>() != null))
                        vital.Add(p.flightID);
                }
                NotePieceSplit(from.persistentId, piece.persistentId, vital);
            }
            catch (Exception ex)
            {
                WarnNotNoted("a piece", ex);
            }
        }

        /// <summary>
        /// <paramref name="vital"/>: the flightIDs of the piece's parts with crew or a command
        /// module. A piece of a piece is the ship's; its parts were listed with the first split.
        /// </summary>
        internal void NotePieceSplit(uint fromPid, uint piecePid, IReadOnlyList<uint> vital)
        {
            uint ship = ShipOf(fromPid);
            shipOfPiece[piecePid] = ship;
            if (ship != fromPid || vital.Count == 0)
                return;
            ParsekLog.Info(UnrecordedDepartures.Tag, string.Format(CultureInfo.InvariantCulture,
                "Piece with crew or a command part split off: ship pid={0} piece pid={1} parts={2}",
                ship, piecePid, vital.Count));
            if (!vitalParts.TryGetValue(ship, out HashSet<uint> parts))
                vitalParts[ship] = parts = new HashSet<uint>();
            parts.UnionWith(vital);
        }

        /// <summary>Does a piece of the ship <paramref name="pid"/> with crew or a command part stand?</summary>
        internal bool PieceStands(uint pid)
            => vitalParts.TryGetValue(pid, out HashSet<uint> parts) && AnyPartStands(parts);

        /// <summary>
        /// The ship that leaves with vessel <paramref name="leavingPid"/> is not lost while a piece
        /// stands: true, and <see cref="SettleDamagedShips"/> hands it over when the last one is gone.
        /// </summary>
        internal bool HoldWhilePieceStands(uint leavingPid, DamagedShip ship, double ut)
        {
            if (!PieceStands(leavingPid))
                return false;
            if (!damaged.Exists(d => d.Pid == ship.Pid))
            {
                ship.PiecesOf = leavingPid;
                ship.Cause = Nearest(leavingPid, ut);
                damaged.Add(ship);
            }
            return true;
        }

        internal bool AnyDamagedShip => damaged.Count > 0;

        internal void NotePieceEnding(uint pid, double ut)
        {
            for (int i = 0; i < damaged.Count; i++)
            {
                if (damaged[i].PiecesOf != ShipOf(pid))
                    continue;
                (string recordingId, double metres) cause = Nearest(pid, ut);
                if (cause.metres < damaged[i].Cause.metres)
                    damaged[i].Cause = cause;
            }
        }

        /// <summary>Every frame: hands each damaged ship no piece of which stands any more to <paramref name="lost"/>, once.</summary>
        internal void SettleDamagedShips(double ut, Action<DamagedShip, double> lost)
        {
            for (int i = damaged.Count - 1; i >= 0; i--)
            {
                DamagedShip ship = damaged[i];
                if (PieceStands(ship.PiecesOf))
                    continue;
                damaged.RemoveAt(i);
                lost(ship, ut);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool AnyPartStandsInWorld(ICollection<uint> flightIds)
        {
            List<Vessel> vessels = FlightGlobals.Vessels;
            for (int i = 0; i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v == null || v.state == Vessel.State.DEAD || GhostMapPresence.IsGhostOrDroneVessel(v.persistentId))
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
    }
}
