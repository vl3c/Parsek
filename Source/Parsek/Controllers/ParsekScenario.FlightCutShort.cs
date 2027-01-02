using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    // The ending of a flight the end of the game cut short: a save written in flight holds its
    // running recording (and every background one) with no ending, because an ending is taken when a
    // recording stops. The loaded save is the moment those recordings were last written, so their
    // ships in it are the ships at their ends. Rules and traces:
    // docs/dev/design-load-restores-the-save.md 4.4, "A flight the end of the game cut short".
    public partial class ParsekScenario
    {
        private const string CutShortTag = "FlightCutShort";

        /// <summary>
        /// How far before the save a recording may end and still be the recording the save caught
        /// running. The active recording is written up to the save; a background one on rails moves
        /// its end every 30 s (<c>BackgroundRecorder.ExplicitEndUpdateInterval</c>).
        /// </summary>
        internal const double SavedShipMaxLagSeconds = 60.0;

        /// <summary>How far past the save a recording may end: rounding only. One that goes on past
        /// the save was not cut by it.</summary>
        internal const double SavedShipMaxLeadSeconds = 1.0;

        /// <summary>
        /// Pure: the recordings of <paramref name="tree"/> a save in flight left with no ending: the
        /// last recording of each vessel line, debris included (a piece left in orbit or on the
        /// ground comes back at the end of its recording like any vessel). Not one that already has
        /// an ending or was seen destroyed, and not one the committed copy of the tree already holds
        /// unless it is the one being flown: committed history is not rewritten.
        /// </summary>
        internal static List<Recording> CollectRecordingsWithoutEnding(
            RecordingTree tree, RecordingTree committedCopy)
        {
            var result = new List<Recording>();
            if (tree?.Recordings == null)
                return result;
            foreach (Recording rec in tree.Recordings.Values)
            {
                if (rec == null || rec.TerminalStateValue.HasValue || rec.VesselDestroyed
                    || rec.VesselPersistentId == 0u)
                    continue;
                if (rec.ChildBranchPointId != null && !GhostPlaybackLogic.IsEffectiveLeafForVessel(rec, tree))
                    continue;
                if (ParsekFlight.IsNonFinalChainSegmentInTree(rec, tree, out string _))
                    continue;
                if (committedCopy?.Recordings != null
                    && committedCopy.Recordings.ContainsKey(rec.RecordingId)
                    && !string.Equals(rec.RecordingId, tree.ActiveRecordingId, StringComparison.Ordinal))
                    continue;
                result.Add(rec);
            }
            return result;
        }

        /// <summary>
        /// The commit of a flight in progress on a cold load outside flight: gives each recording
        /// with no ending the one its ship has in the loaded save. A recording whose ship is not
        /// there (destroyed, docked, recovered) or that does not end at the save keeps none.
        /// </summary>
        private static void TakeEndingsFromLoadedSave(RecordingTree tree, double saveUT, string context)
        {
            List<Recording> open = CollectRecordingsWithoutEnding(tree, FindCommittedTreeById(tree?.Id, exclude: tree));
            int taken = 0;
            for (int i = 0; i < open.Count; i++)
            {
                ConfigNode ship = CaptureSavedShip(open[i], context);
                if (TakeEndingFromSavedShip(open[i], tree, ship, saveUT, context))
                    taken++;
            }
            ParsekLog.Info(CutShortTag,
                $"Endings taken from the loaded save ({context}): tree='{tree?.TreeName}' id={tree?.Id} " +
                $"withoutEnding={open.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"taken={taken.ToString(CultureInfo.InvariantCulture)} " +
                $"saveUT={saveUT.ToString("R", CultureInfo.InvariantCulture)}");
        }

        // ---------------------------------------------------------------- capture

        /// <summary>
        /// The ship of <paramref name="rec"/> (same launch: pid and launch guid) as the loaded save
        /// holds it, in the shape <see cref="FlightRecorder.TryBackupSnapshot(Vessel)"/> gives a
        /// live one, or null. Read from the save's vessel list: no live vessel exists inside OnLoad.
        /// </summary>
        private static ConfigNode CaptureSavedShip(Recording rec, string context)
        {
            try
            {
                return CaptureSavedShipCore(rec, context);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(CutShortTag,
                    $"Ship of rec={rec.RecordingId} pid={rec.VesselPersistentId} could not be read from the " +
                    $"loaded save ({context}): {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ConfigNode CaptureSavedShipCore(Recording rec, string context)
        {
            List<ProtoVessel> ships = HighLogic.CurrentGame?.flightState?.protoVessels;
            for (int i = 0; ships != null && i < ships.Count; i++)
            {
                ProtoVessel pv = ships[i];
                if (pv == null || pv.persistentId != rec.VesselPersistentId)
                    continue;
                string guid = pv.vesselID != Guid.Empty ? pv.vesselID.ToString("N") : null;
                if (!VesselLaunchIdentity.LiveVesselIsRecordedLaunch(rec, pv.persistentId, guid))
                    continue;
                var ship = new ConfigNode("VESSEL");
                LiveVesselSnapshot.WriteSavedShip(pv, ship);
                LiveVesselSnapshot.ResolveLocalizedVesselNameInSnapshot(ship);
                CrewInventorySnapshot.CaptureFromSavedVessel(pv, ship);
                CrewFlightLogSnapshot.CaptureFromSavedVessel(pv, ship);
                FrozenCrewReader.Capture(ship, context);
                KerbalsModule.ReverseMapCrewNamesInSnapshot(
                    ship, CrewReservationManager.CrewReplacements,
                    $"{context} rec={rec.RecordingId} pid={rec.VesselPersistentId}");
                return ship;
            }
            return null;
        }

        // ---------------------------------------------------------------- apply

        /// <summary>
        /// Ends <paramref name="rec"/> with <paramref name="ship"/>, a VESSEL node of the save
        /// written at <paramref name="saveUT"/>, the way leaving for the Space Center at that moment
        /// ends it (<see cref="ParsekFlight.StampTerminalStateFromLiveVessel"/> and the snapshot
        /// refresh after it). What only a live vessel gives is left out: the predicted fall of a
        /// ship caught in the air, which ends SubOrbital at the save. False, with the reason logged
        /// and the recording untouched, when the ship is not the one at the recording's end.
        /// </summary>
        internal static bool TakeEndingFromSavedShip(
            Recording rec, RecordingTree tree, ConfigNode ship, double saveUT, string context)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            double endUT = PredictedEndingTakeover.ResolveRecordedEndUT(rec);
            string refused = DescribeSavedShipRefusal(rec, tree, ship, saveUT, endUT);
            Vessel.Situations situation = Vessel.Situations.FLYING;
            if (refused == null && !TryParseSituation(ship.GetValue("sit"), out situation))
                refused = "the ship's situation is unreadable";
            if (refused != null)
            {
                ParsekLog.Info(CutShortTag,
                    $"No ending taken ({context}): {refused} rec={rec.RecordingId} '{rec.VesselName}' " +
                    $"pid={rec.VesselPersistentId} debris={rec.IsDebris} endUT={endUT.ToString("R", ic)} " +
                    $"saveUT={saveUT.ToString("R", ic)}");
                return false;
            }

            if (saveUT > rec.EndUT)
                rec.ExplicitEndUT = saveUT;
            rec.SceneExitSituation = (int)situation;
            if (IsSavedShipWreck(rec, tree, ship))
                rec.MarkDestroyedAtTerminal(rec.EndUT, "FlightCutShort.identityLost", vesselSurvives: true);
            else
            {
                StampEndingFromSavedShip(rec, ship, situation, context);
                EndFacts.TakeBiome(rec, LiveVesselSnapshot.TryResolveBiome);
                EndFacts.TakeAmounts(rec, node => VesselSpawner.ExtractCrewManifest(node));
                RouteProofCapture.CompleteRunCargoManifestFromSavedShip(rec, ship);
            }

            RecordingEndpointResolver.RefreshEndpointDecision(rec, "FlightCutShort");
            ParsekFlight.ApplyFinalEndpointSegmentPhase(rec, tree, finalizeVesselFound: false, finalizeVessel: null);
            ParsekFlight.BackfillFinalizeMaxDistance(rec);
            rec.MarkFilesDirty();
            ParsekLog.Info(CutShortTag,
                $"Ending taken from the ship in the save ({context}): rec={rec.RecordingId} '{rec.VesselName}' " +
                $"pid={rec.VesselPersistentId} debris={rec.IsDebris} terminal={rec.TerminalStateValue} " +
                $"situation={situation} orbitBody={rec.TerminalOrbitBody ?? "<none>"} " +
                $"surfaceBody={rec.TerminalPosition?.body ?? "<none>"} snapshot={rec.VesselSnapshot != null} " +
                $"recordedEndUT={endUT.ToString("R", ic)} saveUT={saveUT.ToString("R", ic)}");
            return true;
        }

        /// <summary>Pure: why <paramref name="ship"/> cannot end <paramref name="rec"/>, or null.</summary>
        internal static string DescribeSavedShipRefusal(
            Recording rec, RecordingTree tree, ConfigNode ship, double saveUT, double endUT)
        {
            if (rec.TerminalStateValue.HasValue) return "it already has an ending";
            if (ship == null) return "its ship is not in the save";
            if (double.IsNaN(saveUT) || double.IsInfinity(saveUT)) return "the save's time is not known";
            if (double.IsNaN(endUT)) return "it holds no recorded time";
            if (endUT < saveUT - SavedShipMaxLagSeconds && !RanOnRailsToTheSave(rec, saveUT))
                return "it ended before the save";
            if (endUT > saveUT + SavedShipMaxLeadSeconds) return "it ends after the save";
            if (ParsekFlight.HasSameVesselContinuationInTree(rec, tree, out string laterId))
                return "its ship flew on in recording " + laterId;
            return null;
        }

        /// <summary>
        /// Pure: whether the recorder of <paramref name="rec"/> ran up to the save on rails though its
        /// data ends where the warp began: a save writes no orbit for a ship that spins through
        /// time warp (PersistentRotation; <c>FlightRecorder.SplitOpenRailsSegmentForSerialization</c>),
        /// only the warp's section, empty and closed at the save.
        /// </summary>
        private static bool RanOnRailsToTheSave(Recording rec, double saveUT)
        {
            if (rec.TrackSections == null || rec.TrackSections.Count == 0)
                return false;
            TrackSection last = rec.TrackSections[rec.TrackSections.Count - 1];
            return last.referenceFrame == ReferenceFrame.OrbitalCheckpoint
                && (last.checkpoints == null || last.checkpoints.Count == 0)
                && last.endUT >= saveUT - SavedShipMaxLagSeconds;
        }

        private static void StampEndingFromSavedShip(
            Recording rec, ConfigNode ship, Vessel.Situations situation, string context)
        {
            SavedShipOrbit orbit = SavedShipOrbit.Read(ship.GetNode("ORBIT"));
            CelestialBody body = null;
            if (orbit.BodyName != null)
                LiveVesselSnapshot.TryResolveBodyByName(orbit.BodyName, out body);
            bool isEva = ship.GetValue("type") == VesselType.EVA.ToString();
            double height = ReadDouble(ship, "hgt", -1.0);
            Vessel.Situations resolved = RecordingTree.ResolveTerminalSituation(
                situation, isEva, height, rec.VesselPersistentId, "FlightCutShort");
            TerminalState terminal = ResolveSavedShipTerminal(situation, resolved, orbit, body);
            rec.StampTerminalState(terminal, "FlightCutShort:" + context);

            bool onSurface = resolved == Vessel.Situations.LANDED || resolved == Vessel.Situations.SPLASHED
                || resolved == Vessel.Situations.PRELAUNCH;
            if (onSurface)
            {
                double altitude = ReadDouble(ship, "alt", 0.0);
                rec.TerminalPosition = new SurfacePosition
                {
                    body = orbit.BodyName ?? "Kerbin",
                    latitude = ReadDouble(ship, "lat", 0.0),
                    longitude = ReadDouble(ship, "lon", 0.0),
                    altitude = altitude,
                    // VESSEL.rot is the surface-relative rotation, the one TerminalPosition stores.
                    rotation = ParseRotation(ship.GetValue("rot")),
                    rotationRecorded = true,
                    situation = resolved == Vessel.Situations.SPLASHED
                        ? SurfaceSituation.Splashed
                        : SurfaceSituation.Landed,
                };
                // hgt is Vessel.heightFromTerrain, buildings included, which no height read here
                // could be. Stock measures it as it packs a landed ship and keeps it until the ship
                // leaves the ground (Vessel.GoOnRails, UpdatePosVel), so -1 means its ray hit nothing.
                if (height > -1.0)
                    rec.TerrainHeightAtEnd = altitude - height;
            }
            else if (orbit.BodyName != null)
            {
                rec.TerminalOrbitInclination = orbit.Inclination;
                rec.TerminalOrbitEccentricity = orbit.Eccentricity;
                rec.TerminalOrbitSemiMajorAxis = orbit.SemiMajorAxis;
                rec.TerminalOrbitLAN = orbit.Lan;
                rec.TerminalOrbitArgumentOfPeriapsis = orbit.ArgumentOfPeriapsis;
                rec.TerminalOrbitMeanAnomalyAtEpoch = orbit.MeanAnomalyAtEpoch;
                rec.TerminalOrbitEpoch = orbit.Epoch;
                rec.TerminalOrbitBody = orbit.BodyName;
            }

            rec.VesselSnapshot = LiveVesselSnapshot.NormalizeStableSnapshotForPersistence(
                ship.CreateCopy(), terminal, onSurface ? body : null, "FlightCutShort rec=" + rec.RecordingId);
            if (rec.GhostVisualSnapshot == null)
                rec.GhostVisualSnapshot = rec.VesselSnapshot.CreateCopy();
        }

        private static TerminalState ResolveSavedShipTerminal(
            Vessel.Situations situation, Vessel.Situations resolved, SavedShipOrbit orbit, CelestialBody body)
        {
            // An EVA kerbal on the ground: no orbit evidence applies, as for a live one.
            if (resolved != situation || ReferenceEquals(body, null))
                return RecordingTree.DetermineTerminalState((int)resolved);
            return RecordingTree.DetermineTerminalStateFromOrbitEvidence(
                (int)situation, orbit.Eccentricity, orbit.SemiMajorAxis * (1.0 - orbit.Eccentricity),
                body.Radius, OrbitClearance.ResolveDeletionAltitude(body),
                OrbitClearance.ResolveMaxTerrainAltitude(body));
        }

        /// <summary>
        /// Whether the ship kept none of the recorded controllers and has no command part: a
        /// breakup remnant, which the finalization ends Destroyed too
        /// (<see cref="IdentityLossClassifier"/>), unless the controllers left in a separation.
        /// </summary>
        private static bool IsSavedShipWreck(Recording rec, RecordingTree tree, ConfigNode ship)
        {
            if (rec.Controllers == null || rec.Controllers.Count == 0)
                return false;
            var controllers = new List<uint>(rec.Controllers.Count);
            for (int i = 0; i < rec.Controllers.Count; i++)
                controllers.Add(rec.Controllers[i].partPersistentId);
            var parts = new List<uint>();
            bool hasCommand = false;
            foreach (ConfigNode part in ship.GetNodes("PART"))
            {
                if (uint.TryParse(part.GetValue("persistentId"), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out uint partPid))
                    parts.Add(partPid);
                hasCommand = hasCommand || SavedPartCarriesCommand(part);
            }
            string type = ship.GetValue("type");
            bool typeTrackable = type == VesselType.EVA.ToString() || type == VesselType.SpaceObject.ToString();
            return IdentityLossClassifier.ShouldClassifyRecordedIdentityLostFromSources(
                    rec.IsDebris, controllers, typeTrackable, vesselDead: false, vesselLoaded: false,
                    loadedPartPids: null, loadedHasCommand: false, protoPartPids: parts,
                    protoHasCommand: hasCommand, source: out IdentityLossClassifier.PartSource _)
                && !IdentityLossClassifier.ControllersHandedOffBySeparation(
                    rec, tree?.BranchPoints, tree?.Recordings, out string _, out string _);
        }

        private static bool SavedPartCarriesCommand(ConfigNode part)
        {
            bool? prefab = IdentityLossClassifier.ResolvePrefabImplementsCommand(part.GetValue("name"));
            if (prefab.HasValue)
                return prefab.Value;
            foreach (ConfigNode module in part.GetNodes("MODULE"))
            {
                if (module.GetValue("name") == "ModuleCommand")
                    return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- node reads

        /// <summary>A VESSEL node's ORBIT, as stock <c>OrbitSnapshot.Save</c> writes it: the live
        /// orbit's own elements, the ones a terminal orbit stores. No body name = unreadable.</summary>
        private struct SavedShipOrbit
        {
            internal double SemiMajorAxis, Eccentricity, Inclination, ArgumentOfPeriapsis, Lan,
                MeanAnomalyAtEpoch, Epoch;
            internal string BodyName;

            internal static SavedShipOrbit Read(ConfigNode orbit)
            {
                var read = new SavedShipOrbit
                {
                    SemiMajorAxis = ReadDouble(orbit, "SMA", double.NaN),
                    Eccentricity = ReadDouble(orbit, "ECC", double.NaN),
                    Inclination = ReadDouble(orbit, "INC", double.NaN),
                    ArgumentOfPeriapsis = ReadDouble(orbit, "LPE", double.NaN),
                    Lan = ReadDouble(orbit, "LAN", double.NaN),
                    MeanAnomalyAtEpoch = ReadDouble(orbit, "MNA", double.NaN),
                    Epoch = ReadDouble(orbit, "EPH", double.NaN),
                };
                if (orbit != null
                    && int.TryParse(orbit.GetValue("REF"), NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out int bodyIndex)
                    && !double.IsNaN(read.SemiMajorAxis) && !double.IsNaN(read.Eccentricity))
                    LiveVesselSnapshot.TryResolveBodyNameByIndex(bodyIndex, out read.BodyName);
                return read;
            }
        }

        private static double ReadDouble(ConfigNode node, string key, double fallback)
        {
            return node != null
                && double.TryParse(node.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                ? v : fallback;
        }

        private static bool TryParseSituation(string text, out Vessel.Situations situation)
        {
            situation = Vessel.Situations.FLYING;
            return !string.IsNullOrEmpty(text) && Enum.TryParse(text, out situation)
                && Enum.IsDefined(typeof(Vessel.Situations), situation);
        }

        private static UnityEngine.Quaternion ParseRotation(string text)
        {
            var q = new float[4];
            string[] fields = (text ?? "").Split(',');
            for (int i = 0; i < 4; i++)
            {
                if (fields.Length != 4 || !float.TryParse(
                        fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out q[i]))
                    return new UnityEngine.Quaternion(0f, 0f, 0f, 1f);
            }
            return new UnityEngine.Quaternion(q[0], q[1], q[2], q[3]);
        }

        // ---------------------------------------------------------------- held flights

        private const string HeldShipEndsNodeName = "HELD_SHIP_ENDS";
        private const string HeldShipEndNodeName = "SHIP_END";

        /// <summary>
        /// The ships of a flight being set aside, read from the save that held it in progress: at
        /// the return the world can be days later. Kept as one optional child of the held node, or
        /// null when no recording of it is without an ending. The recording's own end is checked at
        /// the return, when its file can be read.
        /// </summary>
        private static ConfigNode CaptureHeldShipEnds(RecordingTree tree)
        {
            double saveUT = KerbalsModule.ReadLoadedSaveUT();
            var ends = new ConfigNode(HeldShipEndsNodeName);
            ends.AddValue("saveUT", saveUT.ToString("R", CultureInfo.InvariantCulture));
            List<Recording> open = CollectRecordingsWithoutEnding(tree, null);
            int kept = 0;
            for (int i = 0; i < open.Count; i++)
            {
                ConfigNode ship = CaptureSavedShip(open[i], "held flight");
                if (ship == null)
                    continue;
                ConfigNode end = ends.AddNode(HeldShipEndNodeName);
                end.AddValue("recordingId", open[i].RecordingId);
                end.AddNode(ship);
                kept++;
            }
            ParsekLog.Info(CutShortTag,
                $"Ships of the held flight kept with it: tree='{tree.TreeName}' id={tree.Id} " +
                $"withoutEnding={open.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"kept={kept.ToString(CultureInfo.InvariantCulture)} " +
                $"saveUT={saveUT.ToString("R", CultureInfo.InvariantCulture)}");
            return kept > 0 ? ends : null;
        }

        /// <summary>Gives each recording of a returning flight the ending kept at its hold.</summary>
        private static void TakeEndingsKeptAtHold(ConfigNode heldNode, RecordingTree tree)
        {
            ConfigNode ends = heldNode?.GetNode(HeldShipEndsNodeName);
            if (ends == null)
                return;
            double saveUT = ReadDouble(ends, "saveUT", double.NaN);
            foreach (ConfigNode end in ends.GetNodes(HeldShipEndNodeName))
            {
                string id = end.GetValue("recordingId");
                if (!string.IsNullOrEmpty(id) && tree.Recordings.TryGetValue(id, out Recording rec) && rec != null)
                    TakeEndingFromSavedShip(rec, tree, end.GetNode("VESSEL"), saveUT, "held flight");
            }
        }
    }
}
