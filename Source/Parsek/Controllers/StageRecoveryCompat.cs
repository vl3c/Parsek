using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Compatibility with the StageRecovery mod (todo ABANDONED-STAGE-STAGERECOVERY-DOUBLE-PAY;
    /// docs/dev/mod-compatibility-notes.md, "StageRecovery").
    ///
    /// <para>StageRecovery listens on <c>GameEvents.onVesselWillDestroy</c>. When KSP deletes an
    /// unloaded stage in Kerbin's atmosphere (or StageRecovery deletes a crewed one itself just
    /// before that, its pre-recovery), it pays the stage's value through
    /// <c>Funding.AddFunds(..., TransactionReasons.VesselRecovery)</c>, returns its crew to the
    /// roster and fires <c>GameEvents.onVesselRecovered(protoVessel, false)</c>, all inside one
    /// frame and before the vessel is gone. Parsek alone read that deletion as a loss: the
    /// stage's recording ended Destroyed (crew dead, the separation offered in Unfinished
    /// Flights), so a Re-Fly of the stage and a recovery of the re-flown copy paid for the same
    /// stage a second time, on top of StageRecovery's payment, which is never taken back.</para>
    ///
    /// <para>The fix records that recovery as what it is: a live-tree background vessel that
    /// StageRecovery recovered in FLIGHT ends Recovered at the recovery UT, with the crew that was
    /// aboard (read from the recording, because StageRecovery empties the vessel's crew before
    /// its event), instead of the predicted fall. A Recovered ending spawns nothing, offers no
    /// Re-Fly, and the commit pairs StageRecovery's own <c>FundsChanged(VesselRecovery)</c> with
    /// it as the stage's recovery row. Detection is by the loaded assembly's name only (no
    /// reference to StageRecovery); without the mod nothing is noted and the deletion path is
    /// unchanged.</para>
    /// </summary>
    internal static class StageRecoveryCompat
    {
        internal const string Tag = "StageRecoveryCompat";

        /// <summary>The StageRecovery plugin's assembly name (its csproj AssemblyName).</summary>
        internal const string AssemblyName = "StageRecovery";

        /// <summary>
        /// The recovery and the destruction happen in one frame (StageRecovery runs inside
        /// <c>Vessel.Die</c>, or calls it right after its pre-recovery); a note further from the
        /// destruction than this is not this destruction's.
        /// </summary>
        internal const double RecoveryToDestroyToleranceSeconds = 1.0;

        /// <summary>A recovery of a live-tree background vessel StageRecovery made.</summary>
        internal sealed class Note
        {
            internal uint VesselPid;
            internal string LaunchGuid;
            internal string VesselName;
            internal double RecoveryUT;
            /// <summary>
            /// The crew the recovered vessel still listed at the recovery event (null: not
            /// read). StageRecovery empties the vessel's crew before it fires the event, so this
            /// is usually empty; <see cref="ResolveRecoveredCrew"/> reads the recording then.
            /// </summary>
            internal List<string> Crew;
        }

        /// <summary>Where <see cref="ResolveRecoveredCrew"/> found the recovered crew.</summary>
        internal const string CrewSourceLive = "live";
        internal const string CrewSourceEndSnapshot = "end-snapshot";
        internal const string CrewSourceStartSnapshot = "start-snapshot";
        internal const string CrewSourceNone = "none";

        /// <summary>
        /// Pure: the crew a StageRecovery-recovered stage carried. StageRecovery's
        /// <c>RecoveryItem.RecoverKerbals</c> takes the kerbals out of the stage's protoVessel
        /// before it fires <c>onVesselRecovered</c>, so the event's crew list
        /// (<paramref name="liveCrew"/>) is empty for a crewed stage. A non-empty live list is
        /// used as it is; otherwise the recording's end snapshot
        /// (<paramref name="endSnapshot"/>, the vessel's last seats) names them, and without one
        /// its start snapshot (<paramref name="startSnapshot"/>, the ghost-visual snapshot the
        /// crew end states also read). With neither, the live list is returned unchanged
        /// (empty, or null when it could not be read).
        /// </summary>
        internal static List<string> ResolveRecoveredCrew(
            List<string> liveCrew, ConfigNode endSnapshot, ConfigNode startSnapshot, out string source)
        {
            if (liveCrew != null && liveCrew.Count > 0)
            {
                source = CrewSourceLive;
                return new List<string>(liveCrew);
            }
            if (endSnapshot != null)
            {
                source = CrewSourceEndSnapshot;
                return VesselSnapshotOps.ExtractCrewNamesFromSnapshot(endSnapshot);
            }
            if (startSnapshot != null)
            {
                source = CrewSourceStartSnapshot;
                return VesselSnapshotOps.ExtractCrewNamesFromSnapshot(startSnapshot);
            }
            source = liveCrew != null ? CrewSourceLive : CrewSourceNone;
            return liveCrew != null ? new List<string>(liveCrew) : null;
        }

        /// <summary>Why <see cref="DecideEnding"/> did or did not end a recording Recovered.</summary>
        internal enum EndingDecision
        {
            NoNote,
            OtherVessel,
            NotThisDestruction,
            PhantomCrashOverride,
            DisassembledOverride,
            EndRecovered,
        }

        /// <summary>Pure: does <paramref name="assemblyNames"/> name the StageRecovery assembly?</summary>
        internal static bool ContainsStageRecoveryAssembly(IEnumerable<string> assemblyNames)
        {
            if (assemblyNames == null)
                return false;
            foreach (string name in assemblyNames)
            {
                if (string.Equals(name, AssemblyName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Pure: should a recovery event be noted for the live tree? Only in FLIGHT, only for a
        /// vessel the live tree records in the background, and only with StageRecovery loaded
        /// (with it absent nothing changes).
        /// </summary>
        internal static bool ShouldNoteRecovery(bool inFlight, bool isLiveBackgroundMember, bool stageRecoveryLoaded)
        {
            return inFlight && isLiveBackgroundMember && stageRecoveryLoaded;
        }

        /// <summary>
        /// Pure: does the deferred destruction check of <paramref name="vesselPid"/> at
        /// <paramref name="destroyUT"/> end its recording Recovered from <paramref name="note"/>?
        /// The phantom terrain crash and the EVA-construction pocket keep their own verdicts.
        /// </summary>
        internal static EndingDecision DecideEnding(
            Note note, uint vesselPid, double destroyUT, bool isPhantomCrash, bool disassembled)
        {
            if (note == null)
                return EndingDecision.NoNote;
            if (note.VesselPid != vesselPid)
                return EndingDecision.OtherVessel;
            if (double.IsNaN(note.RecoveryUT) || double.IsNaN(destroyUT)
                || Math.Abs(destroyUT - note.RecoveryUT) > RecoveryToDestroyToleranceSeconds)
                return EndingDecision.NotThisDestruction;
            if (isPhantomCrash)
                return EndingDecision.PhantomCrashOverride;
            if (disassembled)
                return EndingDecision.DisassembledOverride;
            return EndingDecision.EndRecovered;
        }

        /// <summary>Logs one line for a decision that did not end the recording Recovered.</summary>
        internal static void LogNotApplied(EndingDecision decision, Note note, uint vesselPid, double destroyUT, string recordingId)
        {
            if (decision == EndingDecision.NoNote || decision == EndingDecision.EndRecovered)
                return;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "StageRecovery recovery note not applied: rec={0} pid={1} destroyUT={2:F1} noteUT={3} reason={4}",
                recordingId ?? "(null)",
                vesselPid,
                destroyUT,
                note == null ? "n/a" : note.RecoveryUT.ToString("F1", CultureInfo.InvariantCulture),
                decision));
        }

        /// <summary>
        /// True when the StageRecovery plugin assembly is loaded. Read only when a live-tree
        /// background vessel is recovered in FLIGHT, so it is not cached.
        /// </summary>
        internal static bool IsStageRecoveryLoaded()
        {
            try
            {
                return ContainsStageRecoveryAssembly(ReadLoadedAssemblyNamesCore());
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag,
                    $"Loaded assembly scan failed: {ex.GetType().Name}: {ex.Message} - StageRecovery read as absent");
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<string> ReadLoadedAssemblyNamesCore()
        {
            var names = new List<string>();
            if (AssemblyLoader.loadedAssemblies == null)
                return names;
            for (int i = 0; i < AssemblyLoader.loadedAssemblies.Count; i++)
            {
                var loaded = AssemblyLoader.loadedAssemblies[i];
                if (loaded != null && !string.IsNullOrEmpty(loaded.name))
                    names.Add(loaded.name);
            }
            return names;
        }
    }
}
