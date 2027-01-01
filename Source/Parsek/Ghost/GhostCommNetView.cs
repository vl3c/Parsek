using System;
using System.Runtime.CompilerServices;
using CommNet;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The map's CommNet view for a replayed ship. Stock's <c>CommNetUI</c> (KSP 1.12.5) draws the
    /// view around one vessel, the active one or, in the Tracking Station, the focused one, and reads
    /// its <c>Vessel.connection</c>. With none, <c>UpdateDisplay</c> leaves the flight map's view for
    /// the Tracking Station's and sets that one to Network for good when it was First hop, Path or
    /// Vessel links; <c>ClampAndSetMode</c> then steps between None and Network only. A replay's map
    /// vessel and the far-watch camera have none on purpose (<c>GhostCommNetVesselPatch</c>), so for
    /// the length of these two stock calls the vessel gets this stand-in: the replay's own CommNet
    /// node (<see cref="GhostCommNetManager"/>) with its path home, or an empty node for a replay
    /// that takes no part in CommNet, such as a looped one.
    /// </summary>
    internal static class GhostCommNetView
    {
        // A node of a ship with no links; it is never added to the network.
        private sealed class NoLinksNode : CommNode
        {
            public override CommNetwork Net => CommNetNetwork.Instance != null ? CommNetNetwork.Instance.CommNet : null;
        }

        private static CommNetVessel standIn;
        private static CommNode noLinks;
        private static string loggedFor;

        /// <summary>PURE: is a stand-in needed? Not for a ship with a connection of its own, and not
        /// for a real ship without one, which stays stock's case.</summary>
        internal static bool IsNeeded(bool isReplayOrCamera, bool hasConnection, bool networkUp)
            => isReplayOrCamera && !hasConnection && networkUp;

        /// <summary>
        /// Gives <paramref name="shown"/> the stand-in when it is a replay or the camera; the caller
        /// takes it back with <see cref="TakeBack"/> in the same call. <paramref name="recordingId"/>
        /// is the recording replayed or watched, null when there is none.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Lend(Vessel shown, string recordingId)
        {
            CommNetwork network = CommNetNetwork.Instance != null ? CommNetNetwork.Instance.CommNet : null;
            if (shown == null || !IsNeeded(
                    GhostMapPresence.IsGhostOrDroneVessel(shown.persistentId), shown.connection != null, network != null))
                return false;
            shown.connection = StandInFor(NodeOf(recordingId), network,
                DrawsAPath(CommNetUI.ModeFlightMap) || DrawsAPath(CommNetUI.ModeTrackingStation));
            if (!string.Equals(loggedFor, recordingId ?? "", StringComparison.Ordinal))
            {
                loggedFor = recordingId ?? "";
                ParsekLog.Info(GhostCommNetMath.Tag, "Map CommNet view reads the replay: rec=" + (recordingId ?? "(none)")
                    + " pid=" + shown.persistentId + " ownNode=" + (!ReferenceEquals(standIn.Comm, noLinks))
                    + " flightView=" + CommNetUI.ModeFlightMap + " trackingStationView=" + CommNetUI.ModeTrackingStation);
            }
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void TakeBack(Vessel shown)
        {
            if (shown != null && ReferenceEquals(shown.connection, standIn))
                shown.connection = null;
        }

        private static bool DrawsAPath(CommNetUI.DisplayMode view)
            => view == CommNetUI.DisplayMode.FirstHop || view == CommNetUI.DisplayMode.Path;

        private static CommNode NodeOf(string recordingId)
        {
            GhostCommNetManager manager = GhostCommNetManager.Current;
            return manager != null && manager.TryGetRegisteredNode(recordingId, out CommNode node)
                && node != null && node.Net != null ? node : null;
        }

        /// <summary>The stand-in for a ship with this node in the network (null = a ship with no links),
        /// with its path home when <paramref name="withPath"/>.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static CommNetVessel StandInFor(CommNode node, CommNetwork network, bool withPath)
        {
            if (standIn == null)
            {
                // On an object that is never active Unity runs none of the module's own methods, so it
                // joins no network and no vessel.
                var holder = new GameObject("ParsekCommNetView");
                holder.SetActive(false);
                standIn = holder.AddComponent<CommNetVessel>();
                noLinks = new NoLinksNode();
            }
            standIn.Comm = node ?? noLinks;
            CommPath path = standIn.ControlPath;
            // Searched for every picture, never kept: a relay on a kept path can be gone. Stock's own
            // order (CommNetVessel.CreateControlConnection).
            if (node == null || !withPath
                || (!network.FindHome(node, path) && !network.FindClosestControlSource(node, path)))
                path.Clear();
            return standIn;
        }
    }
}
