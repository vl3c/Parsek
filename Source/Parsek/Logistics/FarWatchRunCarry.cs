using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// What a recorded supply run's mining needs across a far watch, held in memory while the player
    /// watches (design-far-watch.md 7.4, todo MINED-RUN-PROOF-THROUGH-FAR-WATCH). For a run that has
    /// mined the hand-over voids the manifest and closes the harvest window on the recording, as every
    /// switch away does, so whatever ends the watch in another way (another ship, the scene, a quit, a
    /// crash) leaves the run unproven with nothing to do. Only the recorder that goes on with the same recording on the same ship
    /// takes the proof back (<see cref="Restore"/>).
    /// <para>With a window open at the hand-over no amount is read at the return. Stock works off the time a drill was away in the physics
    /// ticks after the ship is loaded (decompiled 1.12.5 <c>BaseConverter.GetDeltaTime</c>: at most
    /// <c>MaxDeltaTime</c> a tick, <c>lastUpdateTime</c> moved on by it), so the open window goes on
    /// over the watch and its end is measured where the mining ends.</para>
    /// <para>With none open no drill worked while the player was away. The ship's recording goes on only
    /// with its first change, and a drill started before that has mined a little by then, so a window
    /// opened there starts on the tanks of the return (<see cref="StartAtTheReturn"/>). That holds for a
    /// run that has not mined yet too, whose manifest the hand-over keeps. Pure.</para>
    /// </summary>
    internal sealed class FarWatchRunCarry
    {
        internal uint ShipPid { get; private set; }
        internal string RecordingId { get; private set; }
        private RouteRunCargoManifest manifest;
        // Null when no drill ran at the hand-over: the windows closed before it are on the recording.
        private RouteHarvestWindow openWindow;
        private HashSet<uint> partIds;
        private int connectionWindows;
        // The hand-over voided the manifest (a mined run); otherwise it stayed on the recording.
        private bool voided;
        internal bool GivesTheProofBack => voided;
        private double returnUT = double.NaN;
        private Dictionary<string, ResourceAmount> returnTanks;

        /// <summary>
        /// Takes the proof before the hand-over voids it (<paramref name="voids"/>) or keeps it. Null when
        /// the ship or the recording has none to carry. <paramref name="openWindow"/> is the window open at
        /// the hand-over, or null.
        /// </summary>
        internal static FarWatchRunCarry Take(
            Recording rec, uint shipPid, ICollection<uint> shipPartIds, RouteHarvestWindow openWindow, bool voids)
        {
            if (rec == null || rec.RunManifestVoided || rec.RouteRunManifest == null
                || !rec.RouteRunManifest.HasStartHalf || shipPartIds == null || shipPartIds.Count == 0)
                return null;
            return new FarWatchRunCarry
            {
                ShipPid = shipPid,
                RecordingId = rec.RecordingId,
                manifest = rec.RouteRunManifest.DeepClone(),
                openWindow = openWindow?.DeepClone(),
                partIds = new HashSet<uint>(shipPartIds),
                connectionWindows = rec.RouteConnectionWindows?.Count ?? 0,
                voided = voids,
            };
        }

        /// <summary>The ship has the focus again. Only the first return counts: a second watch may start
        /// before the recording went on.</summary>
        internal void NoteReturn(double ut, Dictionary<string, ResourceAmount> tanks)
        {
            if (openWindow != null || !double.IsNaN(returnUT) || tanks == null)
                return;
            returnUT = ut;
            returnTanks = tanks;
        }

        /// <summary>Sets back the start of the window the recorder opens when it goes on. False when the
        /// return was not read.</summary>
        internal bool StartAtTheReturn(RouteHarvestWindow window)
        {
            if (window == null || double.IsNaN(returnUT))
                return false;
            window.StartUT = returnUT;
            window.WindowId = RouteHarvestCapture.WindowIdAt(returnUT);
            window.StartTransportResources = returnTanks;
            return true;
        }

        /// <summary>A converter makes its output from nothing under stock's input cheats; the recorder
        /// that marks such a window is not running during the watch.</summary>
        internal void NoteFreeInputsCheat(bool on)
        {
            if (on && openWindow != null)
                openWindow.FreeInputsCheat = true;
        }

        /// <summary>Why the proof does not go back to <paramref name="rec"/>, or null when it does.</summary>
        internal string RefuseReason(Recording rec, uint shipPid, ICollection<uint> shipPartIds)
        {
            if (shipPid != ShipPid) return "other-ship";
            if (rec == null || rec.RecordingId != RecordingId) return "other-recording";
            if (rec.RunManifestVoided != voided || (rec.RouteRunManifest == null) != voided) return "manifest-changed";
            if ((rec.RouteConnectionWindows?.Count ?? 0) != connectionWindows) return "docked-meanwhile";
            if (shipPartIds == null || !partIds.SetEquals(shipPartIds)) return "parts-changed";
            return null;
        }

        /// <summary>
        /// Gives a run whose proof was voided it back on <paramref name="rec"/>; true as well for a run that
        /// kept it and goes on as it was. <paramref name="reopened"/> is the harvest
        /// window the recorder goes on with; it keeps its id, so it replaces the one the hand-over closed.
        /// </summary>
        internal bool Restore(
            Recording rec, uint shipPid, ICollection<uint> shipPartIds, out RouteHarvestWindow reopened)
        {
            reopened = null;
            string refused = RefuseReason(rec, shipPid, shipPartIds);
            if (refused != null)
            {
                ParsekLog.Info("Recorder", $"RouteRunManifest not given back after the far watch: recording={RecordingId} " +
                    $"reason={refused}");
                return false;
            }
            if (!voided)
                return true;
            rec.RunManifestVoided = false;
            rec.RouteRunManifest = manifest.DeepClone();
            rec.MarkFilesDirty();
            if (openWindow != null)
            {
                reopened = openWindow.DeepClone();
                RouteHarvestCapture.ReopenWindow(reopened);
            }
            ParsekLog.Info("Recorder", $"RouteRunManifest given back after the far watch: recording={RecordingId} " +
                $"shipPid={ShipPid.ToString(CultureInfo.InvariantCulture)} window={reopened?.WindowId ?? "(none)"}");
            return true;
        }
    }
}
