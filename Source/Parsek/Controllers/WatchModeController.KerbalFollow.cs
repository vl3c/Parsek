using System;
using System.Collections.Generic;
using System.Globalization;

// [ERS-exempt] The watch keys on the watched slot's index in the raw committed list
// (as WatchModeController.cs), and a kerbal's row is that list's index too.
namespace Parsek
{
    /// <summary>
    /// The view through a kerbal's eyes stays with that kerbal (owner, 2026-12-28: "Follow the kerbal
    /// everywhere"; docs/dev/design-far-watch.md 7.12): when he leaves the watched ship by a hatch, boards
    /// one, sits down in an outside seat or flies off in a part that separates, the watch moves to the
    /// row he is on (<see cref="WatchKerbalItinerary"/>). It runs only while his eyes are the view; in every
    /// other view the watch keeps its own hand-overs. A switch the player makes, a Profile jump and the
    /// rewatch's next ship win: he is followed again only once he is on the watched row.
    /// </summary>
    internal partial class WatchModeController
    {
        /// <summary>Real seconds the view waits for the ghost he goes to before the normal view comes back.</summary>
        internal const float KerbalFollowWaitSeconds = 5f;
        // Recorded seats and the next row can start a moment after he left the last one.
        internal const double KerbalFollowLookAheadSeconds = 2.0;
        // The clocks of two rows of one flight agree; a row looped by itself runs on another one.
        private const double KerbalFollowClockSlackSeconds = 1.0;

        private WatchKerbalItinerary kerbalItinerary;
        private string kerbalItineraryTree;
        private int kerbalItineraryShip;
        private int kerbalItineraryVersion;
        private object kerbalItineraryRows;

        // He was on the watched row since the player last chose what to watch.
        private bool kerbalFollowed;
        // He left the watched row and the ghost he goes to is not there yet.
        private bool kerbalOnHisWay;
        // He is on the watched row still and gets to another one within the look-ahead.
        private bool kerbalAboutToLeave;
        private float kerbalWaitSinceReal = -1f;
        private int kerbalRowSeen = -1;
        private double kerbalWarpRowUT = double.NaN;
        private int kerbalWarpRow = -1;

        /// <summary>Test seam: the hand-over to a playback row; true when it took (null = <see cref="TransferWatchToNextSegment"/>).</summary>
        internal Func<int, bool> KerbalFollowTransferForTesting;
        /// <summary>Test seam: whose eyes the view uses (null = the chosen view's kerbal).</summary>
        internal Func<string> ViewedKerbalForTesting;

        /// <summary>The kerbal whose eyes are the view, or null.</summary>
        private string ViewedKerbal => ViewedKerbalForTesting != null
            ? ViewedKerbalForTesting() : mountedChoice?.Kerbal;

        private void StartKerbalFollow()
        {
            ResetKerbalFollow();
            kerbalFollowed = ViewedKerbal != null;
        }

        /// <summary>Nobody is followed until he is on the watched row again.</summary>
        private void ResetKerbalFollow()
        {
            kerbalFollowed = false;
            kerbalOnHisWay = false;
            kerbalAboutToLeave = false;
            kerbalWaitSinceReal = -1f;
            kerbalRowSeen = -1;
            kerbalWarpRowUT = double.NaN;
        }

        /// <summary>
        /// Called each frame from <see cref="UpdateWatchCamera"/> before the control-split follow. True when the
        /// watch moved this frame.
        /// </summary>
        internal bool TryFollowKerbal()
        {
            int from = watchedRecordingIndex;
            int row = FindKerbalRow(from, out long? cycle);
            if (row < 0 || row == from) return false;
            IReadOnlyList<Recording> rows = PlaybackRows.All;
            string kerbal = ViewedKerbal;
            bool moved = KerbalFollowTransferForTesting != null
                ? KerbalFollowTransferForTesting(row) : TransferWatchToNextSegment(row, cycle);
            if (!moved) return false;
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch follows the kerbal whose eyes are the view: '{0}' from=#{1} {2} to=#{3} {4} vessel='{5}' ut={6:F2} waitedS={7:F2}",
                kerbal, from, IdOfRow(rows, from), row, IdOfRow(rows, row), rows[row].VesselName, CurrentUTNow(),
                kerbalWaitSinceReal >= 0f ? RealtimeNow() - kerbalWaitSinceReal : 0f));
            NoteKerbalOnWatchedRow(row);
            return true;
        }

        /// <summary>He is on the watched row and followed, so his row and not the ship's controllers decide a separation.</summary>
        private bool KerbalFollowOwnsSplits => kerbalFollowed && kerbalRowSeen == watchedRecordingIndex;

        /// <summary>He is between two rows: the part he sat in can be gone from the watched ghost already.</summary>
        private bool KerbalIsChangingRows => kerbalOnHisWay || kerbalAboutToLeave;

        /// <summary>
        /// The row he is on when the watch on <paramref name="watched"/> has to move to it: its ghost is there
        /// and runs on the watched one's clock. <paramref name="watched"/> itself while he is on it, -1 when he
        /// is nowhere, not followed, or on his way (<see cref="kerbalOnHisWay"/>).
        /// </summary>
        private int FindKerbalRow(int watched, out long? cycle)
        {
            cycle = null;
            kerbalOnHisWay = false;
            kerbalAboutToLeave = false;
            IReadOnlyList<Recording> rows = PlaybackRows.All;
            if (ViewedKerbal == null || watched < 0 || watched != watchedRecordingIndex || watched >= rows.Count || rows[watched] == null)
            {
                ResetKerbalFollow();
                return -1;
            }
            WatchKerbalItinerary itinerary = ItineraryOf(ViewedKerbal, rows[watched], rows);
            double ut = WatchedUT(rows[watched], watched, out GhostPlaybackState state);
            bool known = itinerary.TryAt(ut, out KerbalStay stay);
            if (known && stay.Row == watched)
            {
                NoteKerbalOnWatchedRow(watched);
                kerbalAboutToLeave = itinerary.TryNext(ut, KerbalFollowLookAheadSeconds, out stay) && stay.Row != watched;
                return watched;
            }
            if (!kerbalFollowed) return -1;
            if (RewatchHooks.CallIsJumpFollowActive())
            {
                StopKerbalFollow(watched, ut, "a Profile jump is running");
                return -1;
            }
            if (!known)
            {
                if (itinerary.TryNext(ut, KerbalFollowLookAheadSeconds, out stay))
                    WaitForKerbal(watched, stay.Row, ut, "he is not there yet");
                else
                    StopKerbalFollow(watched, ut, "he is on no other ghost");
                return -1;
            }
            if (!HasActiveGhost(stay.Row))
            {
                WaitForKerbal(watched, stay.Row, ut, "no ghost yet");
                return -1;
            }
            if (host.Engine.IsSelfOverlapUnitMember(watched))
            {
                cycle = watchedOverlapCycleIndex >= 0 || state == null ? watchedOverlapCycleIndex : state.loopCycleIndex;
                if (!host.Engine.TryGetCopyOfCycle(stay.Row, cycle.Value, out GhostPlaybackState _))
                {
                    WaitForKerbal(watched, stay.Row, ut, "no ghost of this launch yet");
                    return -1;
                }
            }
            else
            {
                host.Engine.TryGetGhostState(stay.Row, out GhostPlaybackState his);
                double hisUT = ResolveWatchPlaybackUT(rows[stay.Row], his, CurrentUTNow(), stay.Row);
                if (!(Math.Abs(hisUT - ut) <= KerbalFollowClockSlackSeconds))
                {
                    WaitForKerbal(watched, stay.Row, ut, "his ghost runs on another clock");
                    return -1;
                }
            }
            // The transfer itself can still be refused while the ghost is being built.
            WaitForKerbal(watched, stay.Row, ut, "his ghost is being built");
            return kerbalFollowed ? stay.Row : -1;
        }

        private void WaitForKerbal(int watched, int row, double ut, string why)
        {
            float now = RealtimeNow();
            if (kerbalWaitSinceReal < 0f)
                kerbalWaitSinceReal = now;
            else if (now - kerbalWaitSinceReal >= KerbalFollowWaitSeconds)
            {
                StopKerbalFollow(watched, ut, "gave up on #" + row.ToString(CultureInfo.InvariantCulture) + ", " + why);
                return;
            }
            kerbalOnHisWay = true;
        }

        private void StopKerbalFollow(int watched, double ut, string why)
        {
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch no longer follows the kerbal whose eyes were the view: '{0}' watched=#{1} ut={2:F2} reason={3}",
                ViewedKerbal, watched, ut, why));
            ResetKerbalFollow();
        }

        private void NoteKerbalOnWatchedRow(int row)
        {
            kerbalFollowed = true;
            kerbalOnHisWay = false;
            kerbalWaitSinceReal = -1f;
            if (kerbalRowSeen == row) return;
            bool movedWithHim = kerbalRowSeen >= 0;
            kerbalRowSeen = row;
            if (!movedWithHim) return;
            // The vessel the watch goes on with, once his eyes are no longer the view, is the one he is on.
            IReadOnlyList<Recording> rows = PlaybackRows.All;
            string guid = row < rows.Count && rows[row] != null
                ? VesselLaunchIdentity.NormalizeGuid(rows[row].RecordedVesselGuid) : null;
            if (guid != null) watchedIdentityGuid = guid;
        }

        /// <summary>
        /// The row the watch follows him to next, also before its ghost is built, for the warp hide: the one he
        /// is on, or gets to within <see cref="GhostPlaybackLogic.WatchSuccessorWarpLeadSeconds"/>; -1 for none.
        /// Asked once per ghost and frame. A loop has its own rules for what warp hides.
        /// </summary>
        internal int KerbalRowForWarp(int watched, double currentUT)
        {
            if (!kerbalFollowed || watched != watchedRecordingIndex) return -1;
            if (currentUT == kerbalWarpRowUT) return kerbalWarpRow;
            kerbalWarpRowUT = currentUT;
            kerbalWarpRow = -1;
            IReadOnlyList<Recording> rows = PlaybackRows.All;
            string kerbal = ViewedKerbal;
            if (kerbal == null || watched < 0 || watched >= rows.Count || rows[watched] == null
                || WatchedUT(rows[watched], watched, out GhostPlaybackState _) != currentUT)
                return -1;
            WatchKerbalItinerary itinerary = ItineraryOf(kerbal, rows[watched], rows);
            if ((itinerary.TryAt(currentUT, out KerbalStay stay) && stay.Row != watched)
                || itinerary.TryNext(currentUT, GhostPlaybackLogic.WatchSuccessorWarpLeadSeconds, out stay))
                kerbalWarpRow = stay.Row;
            return kerbalWarpRow;
        }

        private double WatchedUT(Recording rec, int watched, out GhostPlaybackState state)
        {
            state = ResolveWatchedStateReadOnly();
            return ResolveWatchPlaybackUT(rec, state, CurrentUTNow(), watched);
        }

        private WatchKerbalItinerary ItineraryOf(string kerbal, Recording watched, IReadOnlyList<Recording> rows)
        {
            int ship = ShipRowId.ShipOf(watched.RecordingId);
            if (kerbalItinerary != null && kerbalItinerary.Kerbal == kerbal && kerbalItineraryTree == watched.TreeId
                && kerbalItineraryShip == ship && kerbalItineraryVersion == RecordingStore.StateVersion
                && ReferenceEquals(kerbalItineraryRows, PlaybackRows.ShipRowsKey))
                return kerbalItinerary;
            ParsekScenario scenario = ParsekScenario.Instance;
            List<RecordingSupersedeRelation> supersedes = ReferenceEquals(null, scenario) ? null : scenario.RecordingSupersedes;
            kerbalItinerary = WatchKerbalItinerary.Read(kerbal, watched.TreeId, ship, rows,
                row => GhostPlaybackLogic.ResolveSupersedeIndex(row, rows, supersedes) != row, GhostVisualBuilder.TryExtractPartName);
            kerbalItineraryTree = watched.TreeId;
            kerbalItineraryShip = ship;
            kerbalItineraryVersion = RecordingStore.StateVersion;
            kerbalItineraryRows = PlaybackRows.ShipRowsKey;
            ParsekLog.Verbose("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "Watch read where '{0}' is in the flight: tree={1} ship={2} stays={3} [{4}]",
                kerbal, watched.TreeId, ship, kerbalItinerary.Stays.Count, DescribeStays(kerbalItinerary)));
            return kerbalItinerary;
        }

        // At most 12: a long career flight can have many.
        private static string DescribeStays(WatchKerbalItinerary itinerary)
        {
            var words = new List<string>();
            for (int i = 0; i < itinerary.Stays.Count && i < 12; i++)
            {
                KerbalStay stay = itinerary.Stays[i];
                words.Add(string.Format(CultureInfo.InvariantCulture, "#{0} {1:F1}..{2:F1} {3}{4}",
                    stay.Row, stay.FromUT, stay.ToUT, stay.Outside ? "eva" : "aboard", stay.Certain ? "" : "?"));
            }
            return string.Join("; ", words.ToArray());
        }

        private static string IdOfRow(IReadOnlyList<Recording> rows, int row)
            => row >= 0 && row < rows.Count && rows[row] != null ? rows[row].RecordingId : "?";
    }
}
