using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// A saved ship whose parts are not installed. Stock's <c>ProtoVessel.Load</c> answers a part
    /// without a prefab with its modal "Vessel Loading Error" window and puts everyone aboard on
    /// the respawn timer (marked Missing, and dead later where missing crews do not come back);
    /// plain KSP does that once and drops the ship, while an end-of-recording spawn is tried
    /// again on every visit. So Parsek never hands such a ship to stock: it stays away, with its
    /// crew untouched, no attempt counted and nothing abandoned, until the parts are back
    /// (the same rule the Re-Fly gate has, design-rewind-to-separation 7.29).
    /// </summary>
    public static partial class VesselSpawner
    {
        internal const float MissingPartsMessageSeconds = 8f;
        internal const double MissingPartsLogIntervalSeconds = 60.0;
        internal const int MissingPartsNamedInMessage = 3;

        // Recording ids and rescue pods whose missing parts the player has been told about since the game started.
        private static readonly HashSet<string> missingPartsAnnounced = new HashSet<string>(StringComparer.Ordinal);

        internal static void ResetMissingPartsAnnouncedForTesting()
        {
            missingPartsAnnounced.Clear();
        }

        /// <summary>
        /// The gate every end-of-recording spawn passes first: true when the recording's saved
        /// ship has parts this install lacks, so the caller leaves the world, the recording and
        /// the crew as they are. Tells the player once per ship and game start. Runs before
        /// adoption and before a chain tip replaces its pre-claim vessel, because either would
        /// settle or change something for a tip that cannot appear. A flight that ended parked
        /// at the Space Center never becomes a vessel, so its parts do not matter.
        /// </summary>
        internal static bool TryHoldEndSpawnForMissingParts(Recording rec, int index, string site)
        {
            if (rec == null)
                return false;
            RecordingSidecarStore.TryHydrateVesselSnapshotFromSidecar(rec);
            if (!RewindInvoker.PartLoaderPrecondition.TryFindMissingParts(
                    rec.VesselSnapshot, out List<string> missing))
                return false;
            if (EvaluateKscEndOfFlightRetirement(rec).Retire)
                return false;

            string key = rec.RecordingId ?? rec.VesselName ?? "(unknown)";
            bool announce = AnnounceMissingParts(key, rec.VesselName, missing);
            ParsekLog.InfoRateLimited("Spawner",
                "missing-parts-hold|" + key + "|" + string.Join(",", missing.ToArray()),
                string.Format(CultureInfo.InvariantCulture,
                    "End spawn held for missing parts ({0}) #{1} \"{2}\" rec={3}: missing={4} [{5}] - " +
                    "no attempt counted (attempts={6}), crew untouched, playerTold={7}",
                    site ?? "(none)", index, rec.VesselName ?? "(unknown)", rec.RecordingId ?? "(none)",
                    missing.Count, string.Join(", ", missing.ToArray()), rec.SpawnAttempts,
                    announce ? "now" : "earlier"),
                MissingPartsLogIntervalSeconds);
            return true;
        }

        /// <summary>
        /// The same rule for the pod a rescued kerbal left behind, which its rewind hold brings back
        /// and no recording does: true when its saved copy has parts this install lacks, so the
        /// hold stays and the pod returns once they are there. Same message, once per game start.
        /// </summary>
        internal static bool HoldsRescuePodForMissingParts(RewindVesselHold.Hold hold)
        {
            if (hold?.Entry == null || !RewindInvoker.PartLoaderPrecondition.TryFindMissingParts(
                    hold.Snapshot, out List<string> missing))
                return false;
            string pid = hold.Entry.Pid.ToString(CultureInfo.InvariantCulture);
            bool announce = AnnounceMissingParts("pod-" + pid, hold.VesselName, missing);
            ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                "Rescue pod held for missing parts: \"{0}\" pid={1} missing={2} [{3}] - the hold stays, playerTold={4}",
                hold.VesselName ?? "(unknown)", pid, missing.Count, string.Join(", ", missing.ToArray()),
                announce ? "now" : "earlier"));
            return true;
        }

        private static bool AnnounceMissingParts(string key, string vesselName, IReadOnlyList<string> missing)
        {
            if (!missingPartsAnnounced.Add(key))
                return false;
            SettledSceneNotices.Post(FormatMissingPartsMessage(vesselName, missing), MissingPartsMessageSeconds);
            return true;
        }

        /// <summary>Pure: the message naming the ship and the parts it waits for.</summary>
        internal static string FormatMissingPartsMessage(string vesselName, IReadOnlyList<string> missing)
        {
            var named = new List<string>();
            for (int i = 0; i < missing.Count && i < MissingPartsNamedInMessage; i++)
                named.Add(missing[i]);
            string parts = string.Join(", ", named.ToArray());
            if (missing.Count > named.Count)
                parts += string.Format(CultureInfo.InvariantCulture, " and {0} more", missing.Count - named.Count);
            string ship = string.IsNullOrEmpty(vesselName) ? "A saved ship" : "\"" + vesselName + "\"";
            return ship + " stays away until its missing parts are installed: " + parts;
        }

        /// <summary>
        /// The last check before stock, in front of both spawn calls and of the crew rescue, for
        /// every caller (the end spawns above are held earlier and never reach it).
        /// </summary>
        private static bool RefuseSpawnWithMissingParts(ConfigNode vesselNode, Recording nameSource, string context)
        {
            if (!RewindInvoker.PartLoaderPrecondition.TryFindMissingParts(vesselNode, out List<string> missing))
                return false;
            string name = vesselNode.GetValue("name") ?? nameSource?.VesselName ?? "(unknown)";
            string parts = string.Join(", ", missing.ToArray());
            ParsekLog.WarnRateLimited("Spawner",
                "missing-parts-refused|" + context + "|" + name + "|" + parts,
                string.Format(CultureInfo.InvariantCulture,
                    "{0}: refused before stock's load: vessel=\"{1}\" rec={2} missing={3} [{4}] - crew untouched",
                    context, name, nameSource?.RecordingId ?? "(none)", missing.Count, parts),
                MissingPartsLogIntervalSeconds);
            return true;
        }
    }
}
