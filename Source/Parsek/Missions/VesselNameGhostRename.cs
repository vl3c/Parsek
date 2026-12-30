// [ERS-exempt] A ghost rename resolves the live ghost map pid to the committed recording it
// replays (physical-identity correlation, the ghost map's own pid -> id / index maps), so it
// reads the raw committed list.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>What the stock rename dialog opens with for a ghost (design 7.12).</summary>
    internal struct GhostRenameDialogSeed
    {
        internal string Name;
        internal VesselType Type;
        /// <summary>
        /// True when <see cref="Type"/> is the ship's known type (chosen, else captured). False
        /// when no type could be resolved: <see cref="Type"/> is then only what the ghost proto
        /// shows, the type buttons are hidden and no accept of this dialog records a type.
        /// </summary>
        internal bool TypeKnown;
        /// <summary>False when the ship's type is a refused kind or unknown: the dialog hides its type buttons.</summary>
        internal bool AllowTypeChange;
    }

    /// <summary>
    /// Renaming a ghost renames the ship it replays (design-vessel-and-mission-names.md 7.12,
    /// ruling 11). The entry point is stock's own control: a double click on the name at the
    /// top of stock's Vessel Info panel for a ghost ProtoVessel focused in the flight map or the
    /// Tracking Station (<c>KbAppVessel.OnPanelHeaderTap</c> -&gt; <c>Vessel.RenameVessel</c> -&gt;
    /// <c>VesselRenameDialog.Spawn</c>). <c>VesselRenameDialogGhostSeedPatch</c> opens the dialog
    /// on the ship's bare name and current type; <c>VesselRenameAcceptCapturePatch</c>'s Prefix
    /// skips stock's accept body for a ghost (stock would rename and retype the ghost ProtoVessel
    /// itself) and lands here, where the accept becomes a ParsekRename decision on the ghost's
    /// recording, the same path as the Missions tab ship row
    /// (<see cref="VesselNameStore.RecordParsekRename"/>). Because the skipped body is the one
    /// that releases stock's <c>vesselRenameDialog</c> control lock, this path removes it on
    /// every outcome. In the Tracking Station Parsek's ghost selection focuses the planetarium
    /// camera on the ghost (<c>PlanetariumCamera.SetTarget</c>), which stock's
    /// <c>KnowledgeBase.OnMapFocusChange</c> turns into the Vessel Info panel for the ghost, so
    /// the header double-click reaches the same dialog and accept while
    /// <c>SpaceTracking.SetVessel</c> stays blocked (no selected vessel, so Fly, Recover and
    /// Delete stay locked when the dialog's lock goes). In any other scene a ghost accept is
    /// refused, still without touching the ghost ProtoVessel.
    /// </summary>
    internal static class VesselNameGhostRename
    {
        internal const string Tag = "VesselNames";

        /// <summary>The control lock <c>Vessel.RenameVessel</c> sets and <c>onVesselRenameDismiss</c> removes (decompiled, KSP 1.12.5).</summary>
        internal const string RenameDialogLockId = "vesselRenameDialog";

        internal const string OutcomeRecorded = "recorded";
        internal const string OutcomeNoRecording = "no-recording";
        internal const string OutcomeWrongScene = "refused-wrong-scene";
        internal const string OutcomeUnchanged = "unchanged";
        internal const string OutcomeThrew = "threw";

        /// <summary>Test seam: replaces <c>InputLockManager.RemoveControlLock</c>.</summary>
        internal static Action<string> RemoveControlLockForTesting;

        /// <summary>Test seam: the recording a ghost map pid replays (production: the ghost map's pid -&gt; id map).</summary>
        internal static Func<uint, Recording> GhostRecordingProviderForTesting;

        /// <summary>Test seam: the loaded scene (production: <c>HighLogic.LoadedScene</c>).</summary>
        internal static Func<GameScenes> SceneProviderForTesting;

        /// <summary>Test seam: the trees a ghost rename resolves over (production: the live trees).</summary>
        internal static Func<IEnumerable<RecordingTree>> UniverseProviderForTesting;

        private sealed class OpenedDialog
        {
            internal uint Pid;
            internal string RecordingId;
            internal GhostRenameDialogSeed Seed;
        }

        // What the last seeded dialog opened with: the accept records a type only when the
        // player moved off it. One rename dialog is open at a time.
        private static OpenedDialog openedDialog;

        // ------------------------------------------------------------------ pure

        /// <summary>
        /// A ghost's name without the map prefix (<see cref="GhostMapPresence.GhostVesselNamePrefix"/>):
        /// the ship's name as the player knows it. A name never carries the prefix into a
        /// decision. Trimmed. Pure.
        /// </summary>
        internal static string StripGhostPrefix(string name)
        {
            if (name == null) return null;
            string n = name.Trim();
            string prefix = GhostMapPresence.GhostVesselNamePrefix.Trim();
            while (n.StartsWith(prefix, StringComparison.Ordinal))
                n = n.Substring(prefix.Length).TrimStart();
            return n;
        }

        /// <summary>
        /// What the stock dialog opens with for a ghost: the recording's display name (else the
        /// ghost name without its prefix) and the ship's current type; the type buttons are
        /// hidden when that type is a refused kind (a debris ghost keeps its type; ruling 11).
        /// Pure.
        /// </summary>
        internal static GhostRenameDialogSeed DecideDialogSeed(
            string recordingDisplayName, string ghostProtoName, VesselType shipType)
            => DecideDialogSeed(recordingDisplayName, ghostProtoName, true, shipType);

        /// <summary>
        /// <see cref="DecideDialogSeed(string, string, VesselType)"/> with the type possibly
        /// unknown: with <paramref name="typeKnown"/> false, <paramref name="shipType"/> is only
        /// what the ghost proto shows, and the type buttons are hidden (a type nobody resolved
        /// is never offered as the ship's, and never recorded from this dialog). Pure.
        /// </summary>
        internal static GhostRenameDialogSeed DecideDialogSeed(
            string recordingDisplayName, string ghostProtoName, bool typeKnown, VesselType shipType)
        {
            string name = !string.IsNullOrEmpty(recordingDisplayName)
                ? recordingDisplayName
                : StripGhostPrefix(ghostProtoName);
            return new GhostRenameDialogSeed
            {
                Name = name ?? "",
                Type = shipType,
                TypeKnown = typeKnown,
                AllowTypeChange = typeKnown && !VesselNameStore.IsRefusedTypeKind(shipType),
            };
        }

        /// <summary>
        /// The type a ghost accept asks to record (ruling 11: a type is recorded only as the
        /// player's choice): <paramref name="acceptedType"/> only when it differs from the type
        /// the dialog OPENED with, the seeded type when <paramref name="seeded"/>, else the ghost
        /// proto's own type (stock's dialog read it). Null for a seed whose type was unknown, and
        /// for an accept that kept the opened type (a name-only rename). Pure.
        /// </summary>
        internal static VesselType? DecideAcceptedTypeChoice(
            bool seeded, GhostRenameDialogSeed seed, VesselType ghostProtoType, VesselType acceptedType)
        {
            if (seeded && !seed.TypeKnown) return null;
            VesselType opened = seeded ? seed.Type : ghostProtoType;
            return acceptedType == opened ? (VesselType?)null : acceptedType;
        }

        /// <summary>
        /// The scenes where a ghost accept records a rename: FLIGHT (the map view's Vessel Info
        /// panel) and the Tracking Station (the same panel for the ghost Parsek's selection
        /// focuses). Pure.
        /// </summary>
        internal static bool IsGhostRenameScene(GameScenes scene)
            => scene == GameScenes.FLIGHT || scene == GameScenes.TRACKSTATION;

        /// <summary>
        /// Whether the accept Prefix routes this accept to the ghost path (skipping stock's body):
        /// a ghost map vessel while Parsek is active. Pure.
        /// </summary>
        internal static bool ShouldRouteAccept(bool isGhostMapVessel, bool parsekInert)
            => isGhostMapVessel && !parsekInert;

        /// <summary>
        /// The ghost accept over <paramref name="rec"/> (the recording the ghost replays): the
        /// name without the ghost prefix and the chosen type become a ParsekRename decision for
        /// the ship (<see cref="VesselNameStore.RecordParsekRename"/>: a debris ghost renames its
        /// debris only, a guid-less legacy recording is refused, a refused-kind type is dropped).
        /// <paramref name="outcome"/> names what happened. Never throws.
        /// </summary>
        internal static bool RouteGhostAccept(
            Recording rec, string newName, VesselType? newType, bool renameScene,
            IEnumerable<RecordingTree> universeForTesting, out string outcome)
        {
            if (rec == null) { outcome = OutcomeNoRecording; return false; }
            if (!renameScene) { outcome = OutcomeWrongScene; return false; }
            string name = StripGhostPrefix(newName);
            try
            {
                if (VesselNameStore.RecordParsekRename(rec, name, universeForTesting, out string refusal, newType))
                {
                    outcome = OutcomeRecorded;
                    return true;
                }
                outcome = refusal == VesselNameStore.RefusalUnchanged ? OutcomeUnchanged : refusal;
                return false;
            }
            catch (Exception ex)
            {
                outcome = OutcomeThrew;
                ParsekLog.Warn(Tag, "Ghost rename threw: rec=" + (rec.RecordingId ?? "<null>") + ": " +
                    ex.GetType().Name + ": " + ex.Message);
                return false;
            }
        }

        // ------------------------------------------------------------------ production

        /// <summary>
        /// The accept Prefix's handler for a ghost map vessel: finds the recording the ghost
        /// replays, records the rename (FLIGHT or the Tracking Station; the type only when the player moved it off
        /// the type the dialog opened with, <see cref="DecideAcceptedTypeChoice"/>, so a name-only
        /// rename never records a type), logs one Info line, runs
        /// <paramref name="refreshGhosts"/> after a recorded rename (the Prefix passes the
        /// in-place ghost proto refresh, so the ghosts show the new name and type before the
        /// lock removal below makes stock's Vessel Info panel re-read the ghost's name), and
        /// always removes the <see cref="RenameDialogLockId"/> control lock the skipped stock
        /// body would have removed. Never throws into the stock dialog callback.
        /// </summary>
        internal static bool OnGhostRenameAccepted(
            uint ghostPid, string ghostProtoName, VesselType ghostProtoType, string newName, VesselType newType,
            Action refreshGhosts, out string outcome)
        {
            outcome = OutcomeThrew;
            Recording rec = null;
            try
            {
                rec = ResolveGhostRecording(ghostPid);
                bool seeded = TryTakeOpenedSeed(ghostPid, rec?.RecordingId, out GhostRenameDialogSeed opened);
                VesselType? typeChoice = DecideAcceptedTypeChoice(seeded, opened, ghostProtoType, newType);
                GameScenes scene = ReadScene();
                IEnumerable<RecordingTree> universe = UniverseProviderForTesting?.Invoke();
                bool ok = RouteGhostAccept(rec, newName, typeChoice, IsGhostRenameScene(scene), universe, out outcome);
                string line = "Ghost rename accept: pid=" + ghostPid.ToString(CultureInfo.InvariantCulture) +
                    " rec=" + (rec?.RecordingId ?? "<none>") + " ghost='" + (ghostProtoName ?? "") + "' " +
                    ghostProtoType + " -> '" + (StripGhostPrefix(newName) ?? "") + "' " + newType +
                    " opened=" + (seeded ? (opened.TypeKnown ? opened.Type.ToString() : "unknown") : "unseeded:" + ghostProtoType) +
                    " typeChoice=" + (typeChoice.HasValue ? typeChoice.Value.ToString() : "none") +
                    " scene=" + scene + " outcome=" + outcome + " (stock's accept body skipped on the ghost)";
                if (outcome == OutcomeUnchanged) ParsekLog.Verbose(Tag, line);
                else ParsekLog.Info(Tag, line);
                NoteAccept(ghostPid, rec?.RecordingId, outcome);
                if (ok && refreshGhosts != null)
                {
                    try
                    {
                        refreshGhosts();
                    }
                    catch (Exception ex)
                    {
                        ParsekLog.Warn(Tag, "Ghost rename: ghost refresh threw: " + ex.GetType().Name + ": " + ex.Message +
                            " (the per-tick refresh retries)");
                    }
                }
                return ok;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Ghost rename accept threw: pid=" + ghostPid.ToString(CultureInfo.InvariantCulture) +
                    ": " + ex.GetType().Name + ": " + ex.Message);
                NoteAccept(ghostPid, rec?.RecordingId, OutcomeThrew);
                return false;
            }
            finally
            {
                RemoveRenameDialogLock();
            }
        }

        /// <summary>
        /// Removes stock's rename dialog control lock (the line of <c>Vessel.onVesselRenameDismiss</c>
        /// the skipped accept body runs). Never throws.
        /// </summary>
        internal static void RemoveRenameDialogLock()
        {
            try
            {
                Action<string> seam = RemoveControlLockForTesting;
                if (seam != null) seam(RenameDialogLockId);
                else RemoveControlLockCore(RenameDialogLockId);
                ParsekLog.Verbose(Tag, "Ghost rename: control lock '" + RenameDialogLockId + "' removed");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Ghost rename: removing control lock '" + RenameDialogLockId + "' threw: " +
                    ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>
        /// The dialog seed for a ghost map vessel about to open the stock rename dialog: the
        /// recording's display name and the ship's type as the accept compares it
        /// (<see cref="VesselNameStore.TryResolveRowShipType"/>: chosen, else captured from the
        /// vessel snapshot, else from the ghost visual snapshot, which is all a chain head after
        /// a split, a Destroyed ending or debris has). With no type resolvable the seed shows
        /// the ghost proto's type with the type buttons hidden. The ghost's own name and type
        /// when no recording is found. The seed is remembered as what the dialog opened with,
        /// for the accept (<see cref="DecideAcceptedTypeChoice"/>).
        /// </summary>
        internal static GhostRenameDialogSeed BuildDialogSeedForGhost(uint ghostPid, string ghostProtoName, VesselType ghostProtoType)
        {
            Recording rec = ResolveGhostRecording(ghostPid);
            GhostRenameDialogSeed seed;
            if (rec == null)
            {
                seed = DecideDialogSeed(null, ghostProtoName, ghostProtoType);
            }
            else
            {
                bool known = VesselNameStore.TryResolveRowShipType(rec, UniverseProviderForTesting?.Invoke(), out VesselType type);
                seed = DecideDialogSeed(rec.VesselName, ghostProtoName, known, known ? type : ghostProtoType);
            }
            NoteDialogOpened(ghostPid, rec?.RecordingId, seed);
            return seed;
        }

        /// <summary>Remembers what the dialog for <paramref name="ghostPid"/> opened with.</summary>
        internal static void NoteDialogOpened(uint ghostPid, string recordingId, GhostRenameDialogSeed seed)
        {
            openedDialog = new OpenedDialog { Pid = ghostPid, RecordingId = recordingId, Seed = seed };
        }

        /// <summary>
        /// What the dialog for <paramref name="ghostPid"/> opened with, consumed. False when no
        /// seed is held for that ghost and recording (the seed patch did not run): the accept
        /// then compares with the ghost proto's own type, which stock's dialog opened with.
        /// </summary>
        internal static bool TryTakeOpenedSeed(uint ghostPid, string recordingId, out GhostRenameDialogSeed seed)
        {
            seed = default;
            OpenedDialog held = openedDialog;
            if (held == null || held.Pid != ghostPid
                || !string.Equals(held.RecordingId, recordingId, StringComparison.Ordinal))
                return false;
            seed = held.Seed;
            openedDialog = null;
            return true;
        }

        internal static Recording ResolveGhostRecording(uint ghostPid)
        {
            Func<uint, Recording> provider = GhostRecordingProviderForTesting;
            if (provider != null) return provider(ghostPid);
            string recId = ShipRowId.Recorded(GhostMapPresence.FindRecordingIdByVesselPid(ghostPid));
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            if (!string.IsNullOrEmpty(recId))
                for (int i = 0; i < committed.Count; i++)
                    if (committed[i] != null && string.Equals(committed[i].RecordingId, recId, StringComparison.Ordinal))
                        return committed[i];
            int index = GhostMapPresence.FindRecordingIndexByVesselPid(ghostPid);
            return index >= 0 && index < committed.Count
                ? committed[index]
                : GhostMapPresence.RecordingOfHeldShipGhost(ghostPid);
        }

        /// <summary>The outcome of the last ghost accept this process handled, for the seam's
        /// read-back (<c>RenameVessel rec=</c>); null before any.</summary>
        internal sealed class AcceptRecord
        {
            internal uint Pid;
            internal string RecordingId;
            internal string Outcome;
        }

        private static AcceptRecord lastAccept;

        /// <summary>The last ghost accept handled (any outcome), or null.</summary>
        internal static AcceptRecord LastAccept => lastAccept;

        private static void NoteAccept(uint pid, string recordingId, string outcome)
        {
            lastAccept = new AcceptRecord { Pid = pid, RecordingId = recordingId, Outcome = outcome };
        }

        /// <summary>Forgets the last accept (the seam clears it before it presses accept).</summary>
        internal static void ClearLastAccept() => lastAccept = null;

        private static GameScenes ReadScene()
        {
            Func<GameScenes> provider = SceneProviderForTesting;
            if (provider != null) return provider();
            try
            {
                return ReadSceneCore();
            }
            catch (Exception)
            {
                // Outside the Unity player: no scene a ghost lives in.
                return GameScenes.LOADING;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GameScenes ReadSceneCore() => HighLogic.LoadedScene;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RemoveControlLockCore(string id) => InputLockManager.RemoveControlLock(id);

        internal static void ResetForTesting()
        {
            RemoveControlLockForTesting = null;
            GhostRecordingProviderForTesting = null;
            SceneProviderForTesting = null;
            UniverseProviderForTesting = null;
            openedDialog = null;
            lastAccept = null;
        }
    }
}
