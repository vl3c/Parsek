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
    /// part stands. One instance per flight scene, on <see cref="ParsekPlaybackPolicy"/>; the damaged
    /// ships themselves outlive it (<see cref="DamagedShips"/>).
    /// </summary>
    internal sealed class RecordedShipLosses
    {
        internal const double CauseRangeMetres = 300.0;
        internal const double EndedShipMemorySeconds = 10.0;

        private readonly Dictionary<uint, uint> shipOfPiece = new Dictionary<uint, uint>();
        // Ship pid -> the flightIDs of the split-off parts that keep it from being lost.
        private readonly Dictionary<uint, HashSet<uint>> vitalParts = new Dictionary<uint, HashSet<uint>>();
        private readonly List<(string recordingId, double ut, Dictionary<uint, double> metresTo)> ended =
            new List<(string, double, Dictionary<uint, double>)>();

        /// <summary>The running flight's ships near a dying vessel (pid), live; tests replace it.</summary>
        internal Func<uint, List<(string recordingId, double metres)>> ShipsNear;
        /// <summary>Does a part with one of these flightIDs stand in the world, live; tests replace it.</summary>
        internal Func<ICollection<uint>, bool> AnyPartStands = parts => DamagedShips.AnyPartStandsInWorld(parts);

        /// <summary>The parts a recorded ship lost while it stands on, until they are a row's.</summary>
        internal readonly RecordedShipDamage Damage = new RecordedShipDamage();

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
        private (string recordingId, double metres) Nearest(uint leavingPid, double ut, string what = "Destroyed")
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
                "{6} ship's nearest: pid={0} flight={1} metres={2:F1} standing={3} brokenUp={4} ut={5:F1}",
                leavingPid, cause.recordingId ?? "(none within 300 m)", cause.metres, live, ships.Count - live, ut, what));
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
                NoteDamagedShipEnding(v, ut);
                JoinByParts(v);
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

        // The live notes run inside stock events the recorder shares: a throw would cost it them.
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

        // ---------- what a ship that stands on has lost ----------

        /// <summary>
        /// A part dies (<c>onPartWillDie</c>): stock's first act in <c>Part.Die</c>, with everything
        /// that hangs on the part still on it. The children it then lets go break no joint.
        /// </summary>
        internal void NotePartDying(Part p, bool sceneChange)
        {
            NoteLostPartLive(p, null, sceneChange);
        }

        /// <summary>
        /// A joint breaks (<c>onPartJointBreak</c>, before stock splits the vessel). Stock raises it
        /// without a force for every joint it takes down on purpose: a decoupler, an undocking,
        /// autostruts, a part moved in EVA construction, the children of a part that dies.
        /// </summary>
        internal void NoteJointBroke(PartJoint joint, float breakForce, bool sceneChange)
        {
            if (joint != null && breakForce > 0f)
                NoteLostPartLive(joint.Child, joint, sceneChange);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void NoteLostPartLive(Part p, PartJoint broke, bool sceneChange)
        {
            try
            {
                Vessel v = p != null ? p.vessel : null;
                if (v == null)
                    return;
                uint pid = v.persistentId;
                NoteLostPart(new ShipHitFacts
                {
                    Pid = pid,
                    SceneChange = sceneChange,
                    LiveFlight = GameStateRecorder.IsLiveFlightVessel(pid),
                    Ghost = GhostMapPresence.IsGhostOrDroneVessel(pid),
                    ParsekRemoval = RewindContext.IsRewinding || ParsekScenario.IsParsekRemovingVessel(v, v.id),
                    Unloaded = !v.loaded,
                    Kerbal = v.isEVA,
                    TypeName = v.vesselType.ToString(),
                    Root = p == v.rootPart,
                    Weld = JointWeld.HangsAgain || DockedEndSwitchCall.IsRunningOn(pid)
                        || JointWeld.DeathEvent(p.persistentId, PartEventType.Destroyed) != PartEventType.Destroyed,
                    JointBreak = broke != null,
                    OwnJoint = broke != null && p.attachJoint == broke,
                }, v.id != Guid.Empty ? v.id.ToString("N", CultureInfo.InvariantCulture) : null, v.vesselName,
                    p.flightID, Planetarium.GetUniversalTime(), () => LostWith(p), ParsekScenario.IsFreshSpawnNow);
            }
            catch (Exception ex)
            {
                WarnNotNoted("a lost part", ex);
            }
        }

        /// <summary>
        /// One lost part of a vessel: gathered when the vessel is a ship a committed recording left
        /// in the world. <paramref name="lost"/> walks what hangs on the part, asked only then.
        /// </summary>
        internal void NoteLostPart(ShipHitFacts facts, string guid, string name, uint partUid, double ut,
            Func<LostParts> lost, Func<uint, double, bool> isFreshSpawn)
        {
            string skip = RecordedShipDamage.SkipReason(facts);
            if (skip == null)
            {
                if (Damage.IsNoted(facts.Pid, partUid) || Damage.IsKnownNotRecorded(facts.Pid, ut))
                    return;
                ShipHit hit = Damage.Find(facts.Pid);
                if (hit == null)
                {
                    List<Recording> owners = ParsekScenario.OwnersOfHitShip(facts.Pid, guid, ut, isFreshSpawn, out skip);
                    if (skip == null)
                        hit = Damage.Begin(new ShipHit
                        {
                            Pid = facts.Pid, Guid = guid, Name = name, UT = ut, Owners = owners,
                            FlightId = TagOf(Nearest(facts.Pid, ut, "Hit")) ?? TagOfFlightAwaitingMerge()
                                ?? GameStateRecorder.ResolveCurrentRecordingTag(),
                        });
                    else if (skip != RecordedShipDamage.FreshSpawnSkip)
                        Damage.NoteNotRecorded(facts.Pid, ut);
                }
                if (hit != null)
                    RecordedShipDamage.AddLost(hit, lost(), ut);
            }
            if (skip != null)
                Damage.LogSkip(facts.Pid, name, skip, ut);
        }

        // The part and everything that hangs on it, itself first.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static LostParts LostWith(Part lost)
        {
            var result = new LostParts();
            var open = new List<Part> { lost };
            for (int i = 0; i < open.Count; i++)
            {
                Part p = open[i];
                result.Uids.Add(p.flightID);
                // A kerbal in an open seat is a part of the ship with a crew of one: himself.
                bool crewed = p.protoModuleCrew != null && p.protoModuleCrew.Count > 0;
                for (int c = 0; crewed && c < p.protoModuleCrew.Count; c++)
                    if (p.protoModuleCrew[c] != null)
                        result.Crew.Add(p.protoModuleCrew[c].name);
                if (crewed || p.FindModuleImplementing<ModuleCommand>() != null)
                    result.Vital.Add(p.flightID);
                for (int c = 0; p.children != null && c < p.children.Count; c++)
                    if (p.children[c] != null && !open.Contains(p.children[c]))
                        open.Add(p.children[c]);
            }
            return result;
        }

        // A ship Parsek takes away keeps what it lost before; one that is destroyed is the loss row's.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void NoteDamagedShipEnding(Vessel v, double ut)
        {
            if (!Damage.Any || RewindContext.IsRewinding)
                return;
            if (ParsekScenario.IsParsekRemovingVessel(v, v.id))
                FlushDamage("Parsek removes a vessel");
            else
                Damage.ShipEnded(v.persistentId, ut);
        }

        /// <summary>Every frame: hands over each ship's lost parts once no further one follows.</summary>
        internal void SettleDamage(double ut) => Damage.Settle(ut, AnyPartStands, ParsekScenario.NoteRecordedVesselDamaged);

        /// <summary>Hands them over now: the scene ends, the game is saved or a flight is committed.</summary>
        internal void FlushDamage(string reason) => Damage.Flush(reason, AnyPartStands, ParsekScenario.NoteRecordedVesselDamaged);

        // ---------- whether it is a loss ----------

        private uint ShipOf(uint pid) => shipOfPiece.TryGetValue(pid, out uint ship) ? ship : pid;

        /// <summary>
        /// Knows a piece of a ship damaged before this stay in flight by its parts: the vessels it
        /// split into then were noted by an instance that is gone.
        /// </summary>
        internal void JoinByParts(uint pid, IEnumerable<uint> flightIds)
        {
            DamagedShip ship = DamagedShips.Any ? DamagedShips.FindByParts(flightIds) : null;
            if (ship != null && pid != ship.PiecesOf)
                shipOfPiece[pid] = ship.PiecesOf;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void JoinByParts(Vessel v)
        {
            if (!DamagedShips.Any || v.parts == null)
                return;
            var ids = new List<uint>();
            for (int i = 0; i < v.parts.Count; i++)
                if (v.parts[i] != null)
                    ids.Add(v.parts[i].flightID);
            JoinByParts(v.persistentId, ids);
        }

        /// <summary>A piece came off a vessel (<c>onPartDeCoupleNewVesselComplete</c>).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal void NotePieceSplit(Vessel from, Vessel piece)
        {
            if (from == null || piece == null || GhostMapPresence.IsGhostOrDroneVessel(from.persistentId)
                || GameStateRecorder.IsLiveFlightVessel(from.persistentId))
                return;
            try
            {
                JoinByParts(from);
                JoinByParts(piece);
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

        /// <summary>
        /// Does a piece of the ship <paramref name="pid"/> with crew or a command part stand? A pid is
        /// baked into the craft file, so a ship damaged earlier counts only when
        /// <paramref name="guid"/> does not say this is another launch of that craft.
        /// </summary>
        internal bool PieceStands(uint pid, string guid)
        {
            if (vitalParts.TryGetValue(pid, out HashSet<uint> parts) && AnyPartStands(parts))
                return true;
            foreach (DamagedShip ship in DamagedShips.Rows)
                if ((ship.Pid == pid || ship.PiecesOf == pid)
                    && !VesselLaunchIdentity.GuidsConclusivelyDiffer(ship.Guid, guid) && AnyPartStands(ship.Parts))
                    return true;
            return false;
        }

        /// <summary>
        /// The ship that leaves with vessel <paramref name="leavingPid"/> is not lost while a piece
        /// stands: true, and <see cref="SettleDamagedShips"/> hands it over when the last one is gone.
        /// </summary>
        internal bool HoldWhilePieceStands(uint leavingPid, DamagedShip ship, double ut)
        {
            if (!PieceStands(leavingPid, ship.Guid))
                return false;
            if (vitalParts.TryGetValue(leavingPid, out HashSet<uint> parts))
            {
                ship.PiecesOf = leavingPid;
                ship.Parts.AddRange(parts);
                ship.Cause = Nearest(leavingPid, ut);
                DamagedShips.Add(ship);
            }
            return true;
        }

        internal void NotePieceEnding(uint pid, double ut)
        {
            foreach (DamagedShip ship in DamagedShips.Rows)
            {
                // The ship itself is gone: a vessel with its pid is another launch of the craft.
                if (pid == ship.PiecesOf || ship.PiecesOf != ShipOf(pid))
                    continue;
                (string recordingId, double metres) cause = Nearest(pid, ut);
                if (cause.metres < ship.Cause.metres)
                    ship.Cause = cause;
            }
        }

        /// <summary>Every frame, with a damaged ship: hands each one whose last piece is gone to <paramref name="lost"/>.</summary>
        internal void SettleDamagedShips(double ut, Action<DamagedShip, double> lost)
            => DamagedShips.Settle(ut, AnyPartStands, lost);
    }
}
