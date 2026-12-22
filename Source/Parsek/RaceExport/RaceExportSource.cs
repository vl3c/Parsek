using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Reads what this player shares from the own model (design 7.5): the flights that count now and
    /// their missions. It changes nothing in the model and writes no file.
    ///
    /// <para>Only an open Re-Fly holds everything back. Any other flight that is not settled holds
    /// back its own mission alone, whole, because half a mission would show rivals a flight that
    /// begins nowhere.</para>
    /// </summary>
    internal sealed class RaceExportSource : IPublicStateSource
    {
        internal const string ReasonReFly = "re-fly";
        /// <summary>This build could not read the mission at load and holds it as it is.</summary>
        internal const string ReasonInert = "inert";
        internal const string ReasonUnsafeId = "unsafe-id";
        /// <summary>The flight has changes that no save has written yet.</summary>
        internal const string ReasonFilesDirty = "files-dirty";
        /// <summary>The flight names no trajectory file by its content, or its files could not be read.</summary>
        internal const string ReasonNoTrajectory = "no-trajectory";
        internal const string ReasonBadTime = "bad-time";

        /// <summary>Stock's text of a tag; the tag itself where stock has no texts, as in a test, which sets its own.</summary>
        internal Func<string, string[], string> Localize = StockText;

        private static string StockText(string tag, string[] arguments)
        {
            try
            {
                return KSP.Localization.Localizer.Format(tag, arguments);
            }
            catch (NullReferenceException)
            {
                return tag;
            }
        }

        public PublicStateResult Snapshot()
        {
            if (EffectiveState.HasActiveReFlySession())
                return new PublicStateResult { NotReadyReason = ReasonReFly };

            IReadOnlyList<Recording> visible = EffectiveState.ComputeERS();
            Dictionary<RecordingTree, List<Recording>> missions = ByTree(visible);
            var names = new RacePublicNames(missions.Keys, Localize);
            var recordings = new List<PublicRecording>();
            var trees = new List<PublicTree>();
            var notReady = new List<PublicTreeNotReady>();
            foreach (KeyValuePair<RecordingTree, List<Recording>> mission in missions)
            {
                RecordingTree tree = mission.Key;
                List<Recording> flights = mission.Value;
                byte[] bytes = null;
                string reason = NotReadyReason(tree, flights);
                if (reason == null)
                    RaceCfgText.TryFormat(RaceTreeProjection.Build(tree, flights, names),
                        StandingCodec.MaxBytes, StandingCodec.MaxLines, out bytes, out reason);
                if (reason != null)
                {
                    notReady.Add(new PublicTreeNotReady { TreeId = tree.Id, Reason = reason });
                    continue;
                }
                trees.Add(new PublicTree(tree.Id, names.Of(MissionStore.DisplayNameForTree(tree)), bytes));
                foreach (Recording rec in flights)
                    recordings.Add(new PublicRecording(rec.RecordingId, tree.Id, rec.StartUT, rec.EndUT,
                        names.OfVessel(rec, rec.VesselName), rec.PrecHash, RaceFormat.RecordingLayout,
                        RecordingSchema.CurrentRecordingSchemaGeneration));
            }
            foreach (InertRecordingTrees.Entry held in InertRecordingTrees.Entries)
                notReady.Add(new PublicTreeNotReady { TreeId = held.TreeId, Reason = ReasonInert });
            return new PublicStateResult { Shared = new PublicState(recordings, trees, notReady) };
        }

        /// <summary>A recording of no committed tree is left out: a standing's row names its tree.</summary>
        private static Dictionary<RecordingTree, List<Recording>> ByTree(IReadOnlyList<Recording> visible)
        {
            var missions = new Dictionary<RecordingTree, List<Recording>>();
            RecordingTree owner = null;
            foreach (Recording rec in visible)
            {
                // The one before is asked first: a mission's recordings mostly follow each other.
                owner = EffectiveState.ResolveOwningTree(rec, owner);
                if (owner == null)
                    continue;
                List<Recording> flights;
                if (!missions.TryGetValue(owner, out flights))
                    missions.Add(owner, flights = new List<Recording>());
                flights.Add(rec);
            }
            return missions;
        }

        private static string NotReadyReason(RecordingTree tree, List<Recording> flights)
        {
            if (!RaceFileNames.IsSafeSharedId(tree.Id))
                return ReasonUnsafeId;
            foreach (Recording rec in flights)
            {
                double span = rec.EndUT - rec.StartUT;
                string reason = !RaceFileNames.IsSafeSharedId(rec.RecordingId) ? ReasonUnsafeId
                    : rec.FilesDirty ? ReasonFilesDirty
                    : rec.SidecarLoadFailed || !SidecarContentHash.IsWellFormed(rec.PrecHash) ? ReasonNoTrajectory
                    : double.IsNaN(span) || double.IsInfinity(span) ? ReasonBadTime : null;
                if (reason != null)
                    return reason;
            }
            return null;
        }
    }
}
