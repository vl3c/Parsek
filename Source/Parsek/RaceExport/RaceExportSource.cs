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
    ///
    /// <para>The files a flight is shared as are not derived here: that takes too long for one frame
    /// (<see cref="PublicPayloadPass"/>). A snapshot after such a pass says the names of the files that
    /// were kept, and holds back a mission with a flight whose files could not be made or kept.</para>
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
        /// <summary>The flight names no snapshot by its content, neither its ghost's nor its craft's:
        /// a flight is never shared without its look.</summary>
        internal const string ReasonNoGhost = "no-ghost";
        /// <summary>The orbit kept for after the flight's end is none that stock can answer for.</summary>
        internal const string ReasonBadOrbit = "bad-orbit";
        /// <summary>The mission is flown on and waits to be merged. Its flights, or one whose file could not
        /// be read, are out of the committed ones meanwhile, though they are not gone.</summary>
        internal const string ReasonNotMerged = "not-merged";

        private const string NodeProofs = "PROOFS";
        private const string NodeProof = "P";

        // They live as long as this source, so one source serves a save across its scenes.
        private readonly PublicPayloadFailures failures = new PublicPayloadFailures();

        private readonly OwnMirrorIndex files;
        private readonly Func<string, double> gravParameterOf;
        private readonly Func<RecordingTree> flownTree;

        /// <param name="files">The shared files there are. This only asks; who keeps a file adds it.</param>
        /// <param name="gravParameterOf">Of a body by its name; 0 for one this install does not have.</param>
        /// <param name="flownTree">The mission that is being flown, or null.</param>
        internal RaceExportSource(OwnMirrorIndex files, Func<string, double> gravParameterOf, Func<RecordingTree> flownTree)
        {
            this.files = files;
            this.gravParameterOf = gravParameterOf;
            this.flownTree = flownTree;
        }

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
            List<RecordingTree> awaitingMerge = EffectiveState.TreesAwaitingMerge(flownTree());
            foreach (KeyValuePair<RecordingTree, List<Recording>> mission in missions)
            {
                RecordingTree tree = mission.Key;
                List<Recording> flights = mission.Value;
                // Before any other reason: that one would name the flights left, without the kept one.
                if (EffectiveState.HasFlightKeptForMerge(tree, awaitingMerge))
                {
                    notReady.Add(new PublicTreeNotReady { TreeId = tree.Id, Reason = ReasonNotMerged });
                    continue;
                }
                List<PublicRecording> rows = flights.ConvertAll(rec => Public(rec, tree, names));
                byte[] bytes = null;
                string reason = NotReadyReason(tree, flights);
                if (reason == null)
                {
                    ConfigNode file = RaceTreeProjection.Build(tree, flights, names);
                    AddProofs(file, flights);
                    RaceCfgText.TryFormat(file, StandingCodec.MaxBytes, StandingCodec.MaxLines, out bytes, out reason);
                }
                if (reason != null)
                {
                    notReady.Add(new PublicTreeNotReady
                    {
                        TreeId = tree.Id, Reason = reason, Recordings = rows, FlightIds = flights.ConvertAll(rec => rec.RecordingId),
                    });
                    continue;
                }
                trees.Add(new PublicTree(tree.Id, names.Of(MissionStore.DisplayNameForTree(tree)), bytes));
                recordings.AddRange(rows);
            }
            foreach (InertRecordingTrees.Entry held in InertRecordingTrees.Entries)
                notReady.Add(new PublicTreeNotReady
                {
                    TreeId = held.TreeId, Reason = ReasonInert, FlightIds = held.RecordingIds.FindAll(id => !EffectiveState.IsReplacedOrRetired(id)),
                });
            foreach (RecordingTree waiting in awaitingMerge)
            {
                if (!trees.Exists(t => t.Id == waiting.Id) && !notReady.Exists(t => t.TreeId == waiting.Id))
                    notReady.Add(new PublicTreeNotReady { TreeId = waiting.Id, Reason = ReasonNotMerged });
            }
            return new PublicStateResult { Shared = new PublicState(recordings, trees, notReady) };
        }

        public Func<bool> Derive(PublicState state, Func<PublicFile, string> keep)
        {
            return new PublicPayloadPass(state, failures, gravParameterOf, keep).Step;
        }

        public void RetryFailed()
        {
            failures.RetryThoseThatCanPass();
        }

        /// <summary>
        /// Adds the SHA-256 of both files of every flight (design 6.1), by which a rival's game checks them.
        /// None while one of them is not there yet: such a tree file is not the one that is shared.
        /// </summary>
        private void AddProofs(ConfigNode file, List<Recording> flights)
        {
            var sorted = new List<Recording>(flights);
            sorted.Sort((a, b) => string.CompareOrdinal(a.RecordingId, b.RecordingId));
            var proofs = new ConfigNode(NodeProofs);
            foreach (Recording rec in sorted)
            {
                string prec, ghost;
                if (!files.TryFind(rec.RecordingId, PrecFrom(rec), out _, out prec)
                    || !files.TryFind(rec.RecordingId, GhostFrom(rec), out _, out ghost))
                    return;
                ConfigNode row = proofs.AddNode(NodeProof);
                row.AddValue(StandingCodec.KeyId, rec.RecordingId);
                row.AddValue(StandingCodec.KeyPrec, prec);
                row.AddValue(StandingCodec.KeyGhost, ghost);
            }
            file.AddNode(proofs);
        }

        private static string PrecFrom(Recording rec)
        {
            return PublicPayloadJob.From(SidecarKind.Prec, rec.PrecHash);
        }

        private static string GhostFrom(Recording rec)
        {
            string hash;
            SidecarKind source = PublicGhostJob.SourceKind(GhostSource(rec, out hash));
            return PublicPayloadJob.From(source, hash);
        }

        private PublicRecording Public(Recording rec, RecordingTree tree, RacePublicNames names)
        {
            string ghostHash, precName, ghostName;
            bool ghostFromVessel = GhostSource(rec, out ghostHash);
            files.TryFind(rec.RecordingId, PrecFrom(rec), out precName, out _);
            files.TryFind(rec.RecordingId, GhostFrom(rec), out ghostName, out _);
            return new PublicRecording(rec.RecordingId, tree.Id, rec.StartUT, rec.EndUT,
                names.OfVessel(rec, rec.VesselName), rec.ParentAnchorRecordingId != null,
                rec.PrecHash, precName, ghostHash, ghostFromVessel, ghostName,
                RaceFormat.RecordingLayout, RecordingSchema.CurrentRecordingSchemaGeneration);
        }

        /// <summary>
        /// The snapshot the ghost is drawn from, as the load picks it
        /// (<c>RecordingSidecarStore</c>): true for the craft's own. A ghost that equals the craft has
        /// no file of its own, and either file stands in for one the save does not name.
        /// </summary>
        private static bool GhostSource(Recording rec, out string hash)
        {
            bool hasGhost = SidecarContentHash.IsWellFormed(rec.GhostSnapshotHash);
            bool hasVessel = SidecarContentHash.IsWellFormed(rec.VesselSnapshotHash);
            bool fromVessel = hasVessel && (!hasGhost || rec.GhostSnapshotMode == GhostSnapshotMode.AliasVessel);
            hash = fromVessel ? rec.VesselSnapshotHash : hasGhost ? rec.GhostSnapshotHash : null;
            return fromVessel;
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

        // As the reader asks it of the tree file (RivalFlightLoader.CanSolveTerminalOrbit).
        private bool CanSolveTerminalOrbit(Recording rec)
        {
            return string.IsNullOrEmpty(rec.TerminalOrbitBody)
                || StockOrbitLimits.CanSolve(
                    new OrbitSegment
                    {
                        startUT = rec.EndUT,
                        endUT = rec.EndUT,
                        semiMajorAxis = rec.TerminalOrbitSemiMajorAxis,
                        eccentricity = rec.TerminalOrbitEccentricity,
                        inclination = rec.TerminalOrbitInclination,
                        longitudeOfAscendingNode = rec.TerminalOrbitLAN,
                        argumentOfPeriapsis = rec.TerminalOrbitArgumentOfPeriapsis,
                        meanAnomalyAtEpoch = rec.TerminalOrbitMeanAnomalyAtEpoch,
                        epoch = rec.TerminalOrbitEpoch,
                    },
                    gravParameterOf(rec.TerminalOrbitBody));
        }

        private string NotReadyReason(RecordingTree tree, List<Recording> flights)
        {
            if (!RaceFileNames.IsSafeSharedId(tree.Id))
                return ReasonUnsafeId;
            foreach (Recording rec in flights)
            {
                double span = rec.EndUT - rec.StartUT;
                string ghostHash;
                GhostSource(rec, out ghostHash);
                string reason = !RaceFileNames.IsSafeSharedId(rec.RecordingId) ? ReasonUnsafeId
                    : rec.FilesDirty ? ReasonFilesDirty
                    : rec.SidecarLoadFailed || !SidecarContentHash.IsWellFormed(rec.PrecHash) ? ReasonNoTrajectory
                    : double.IsNaN(span) || double.IsInfinity(span) ? ReasonBadTime
                    : !CanSolveTerminalOrbit(rec) ? ReasonBadOrbit
                    : ghostHash == null ? ReasonNoGhost
                    : failures.Of(rec.RecordingId, PrecFrom(rec)) ?? failures.Of(rec.RecordingId, GhostFrom(rec));
                if (reason != null)
                    return reason;
            }
            return null;
        }
    }
}
