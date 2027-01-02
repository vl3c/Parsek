using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Reads what this player shares from the own model (design 7.5): the flights that count now,
    /// their missions and the dates they reached milestones at. It changes nothing in the model and writes no file.
    ///
    /// <para>Only an open Re-Fly holds everything back. Any other flight that is not settled holds
    /// back its own mission alone, whole, because half a mission would show rivals a flight that
    /// begins nowhere.</para>
    ///
    /// <para>The files a flight is shared as are not derived here: that takes too long for one frame
    /// (<see cref="PublicPayloadPass"/>). A snapshot after such a pass says the names of the files that
    /// were kept, and holds back a mission with a flight whose files could not be made or kept.</para>
    /// </summary>
    internal sealed partial class RaceExportSource : IPublicStateSource
    {
        internal const string ReasonReFly = RaceSync.ReasonReFly;
        /// <summary>This build could not read the mission at load and holds it as it is.</summary>
        internal const string ReasonInert = "inert";
        internal const string ReasonUnsafeId = "unsafe-id";
        /// <summary>The flight has changes that no save has written yet.</summary>
        internal const string ReasonFilesDirty = RaceSync.ReasonFilesDirty;
        /// <summary>The flight names no trajectory file by its content, or its files could not be read.</summary>
        internal const string ReasonNoTrajectory = "no-trajectory";
        internal const string ReasonBadTime = "bad-time";
        /// <summary>The flight names no snapshot by its content, neither its ghost's nor its craft's:
        /// a flight is never shared without its look.</summary>
        internal const string ReasonNoGhost = "no-ghost";
        /// <summary>The mission is flown on and waits to be merged. Its flights, or one whose file could not
        /// be read, are out of the committed ones meanwhile, though they are not gone.</summary>
        internal const string ReasonNotMerged = "not-merged";

        // They live as long as this source, so one source serves a save across its scenes.
        private readonly PublicPayloadFailures failures = new PublicPayloadFailures();

        private readonly OwnMirrorIndex files;
        private readonly Func<string, double> gravParameterOf;
        private readonly Func<RecordingTree> flownTree;
        private readonly Func<bool> hasOwnVessel;

        /// <param name="files">The shared files there are. This only asks; who keeps a file adds it.</param>
        /// <param name="gravParameterOf">Of a body by its name; 0 for one this install does not have.</param>
        /// <param name="flownTree">The mission that is being flown, or null.</param>
        /// <param name="hasOwnVessel"><see cref="HasVessel"/>.</param>
        /// <param name="content">The race's content table; null in a race that names none, where every part counts.</param>
        /// <param name="partSets">The part sets that count in the race.</param>
        internal RaceExportSource(OwnMirrorIndex files, Func<string, double> gravParameterOf, Func<RecordingTree> flownTree,
            Func<bool> hasOwnVessel, RaceContentTable content = null, ICollection<string> partSets = null)
        {
            worlds = StatWorld.AllOf(content);
            walk = content != null ? new UncountedPathWalk(content, partSets ?? new string[0]) : null;
            this.files = files;
            this.gravParameterOf = gravParameterOf;
            this.flownTree = flownTree;
            this.hasOwnVessel = hasOwnVessel;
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

        /// <summary>The missions of one moment, and what was made of them so far.</summary>
        private sealed class Reading
        {
            internal IReadOnlyList<Recording> Visible;
            internal int NamesVersion;
            internal Dictionary<RecordingTree, List<Recording>> Missions;
            internal RacePublicNames Names;
            internal readonly Dictionary<RecordingTree, byte[]> Files = new Dictionary<RecordingTree, byte[]>();
            internal readonly Dictionary<RecordingTree, Dictionary<string, List<StandingMark>>> Uncounted =
                new Dictionary<RecordingTree, Dictionary<string, List<StandingMark>>>();
            internal Queue<RecordingTree> Left;
        }

        // Made by Prepare for the next Snapshot, which takes it.
        private Reading prepared;

        private Reading Read()
        {
            IReadOnlyList<Recording> visible = EffectiveState.ComputeERS();
            // ERS answers with the same list for as long as nothing in it changed.
            if (prepared != null && prepared.Visible == visible && prepared.NamesVersion == DisplayNames.Version)
                return prepared;
            Dictionary<RecordingTree, List<Recording>> missions = ByTree(visible);
            return new Reading
            {
                Visible = visible, NamesVersion = DisplayNames.Version, Missions = missions, Names = new RacePublicNames(missions.Keys, Localize),
                Left = new Queue<RecordingTree>(missions.Keys),
            };
        }

        public bool Prepare()
        {
            if (EffectiveState.HasActiveReFlySession())
                return false;
            Reading before = prepared, reading = prepared = Read();
            if (reading == before && reading.Left.Count > 0)
            {
                RecordingTree tree = reading.Left.Dequeue();
                List<Recording> flights = reading.Missions[tree];
                byte[] bytes;
                if (NotReadyReason(tree, flights, out _) == null && TryBuildFile(tree, flights, reading.Names, out bytes, out _))
                {
                    reading.Files[tree] = bytes;
                    reading.Uncounted[tree] = Uncounted(tree);
                }
            }
            return reading.Left.Count > 0;
        }

        private bool TryBuildFile(RecordingTree tree, List<Recording> flights, RacePublicNames names, out byte[] bytes, out string reason)
        {
            ConfigNode file = RaceTreeProjection.Build(tree, flights, names, rec => MayLeaveAShipInSpace(rec, tree) && CanSolveTerminalOrbit(rec));
            AddProofs(file, flights);
            return RaceCfgText.TryFormat(file, StandingCodec.MaxBytes, StandingCodec.MaxLines, out bytes, out reason);
        }

        public PublicStateResult Snapshot(ICollection<string> sharedFlights)
        {
            if (EffectiveState.HasActiveReFlySession())
                return new PublicStateResult { NotReadyReason = ReasonReFly };

            Reading reading = Read();
            prepared = null;
            RacePublicNames names = reading.Names;
            Dictionary<string, double> firstStarts = FirstStarts(reading.Visible);
            var recordings = new List<PublicRecording>();
            var trees = new List<PublicTree>();
            var notReady = new List<PublicTreeNotReady>();
            List<RecordingTree> awaitingMerge = EffectiveState.TreesAwaitingMerge(flownTree());
            foreach (KeyValuePair<RecordingTree, List<Recording>> mission in reading.Missions)
            {
                RecordingTree tree = mission.Key;
                List<Recording> flights = mission.Value;
                // Before any other reason: that one would name the flights left, without the kept one.
                if (EffectiveState.HasFlightKeptForMerge(tree, awaitingMerge, sharedFlights))
                {
                    notReady.Add(new PublicTreeNotReady { TreeId = tree.Id, Reason = ReasonNotMerged, CanPass = true });
                    continue;
                }
                byte[] bytes = null;
                bool canPass;
                string reason = NotReadyReason(tree, flights, out canPass);
                if (reason == null && !reading.Files.TryGetValue(tree, out bytes))
                    TryBuildFile(tree, flights, names, out bytes, out reason);
                Dictionary<string, List<StandingMark>> uncounted = null;
                if (reason == null && !reading.Uncounted.TryGetValue(tree, out uncounted))
                    uncounted = Uncounted(tree);
                List<PublicRecording> rows = flights.ConvertAll(rec => Public(rec, tree, names, MarksOf(uncounted, rec), LaunchSiteOf(rec, tree, firstStarts)));
                if (reason != null)
                {
                    notReady.Add(new PublicTreeNotReady
                    {
                        TreeId = tree.Id, Reason = reason, CanPass = canPass, Recordings = rows,
                        FlightIds = flights.ConvertAll(rec => rec.RecordingId),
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
                    notReady.Add(new PublicTreeNotReady { TreeId = waiting.Id, Reason = ReasonNotMerged, CanPass = true });
            }
            return new PublicStateResult { Shared = WithStats(new PublicState(recordings, trees, notReady, Milestones(reading.Missions.Keys),
                Leftovers(recordings), Flags(reading.Visible, recordings, awaitingMerge.Count > 0),
                SaveMarks(EffectiveState.ComputeELS()), DebugCompletions(), Loops()), reading) };
        }

        public bool HasPendingFlight()
        {
            return EffectiveState.TreesAwaitingMerge(flownTree()).Count > 0;
        }

        public bool HasVessel()
        {
            return hasOwnVessel();
        }

        public bool HasUnsavedFlight()
        {
            foreach (Recording rec in EffectiveState.ComputeERS())
            {
                if (rec.FilesDirty)
                    return true;
            }
            return false;
        }

        public int DiscardsByPlayer()
        {
            return EffectiveState.DiscardsByPlayer;
        }

        // The lists the last token was made of: both are the same ones for as long as nothing in them changed.
        private IReadOnlyList<Recording> tokenFlights;
        private IReadOnlyList<GameAction> tokenActions;
        private ulong token;

        public ulong ChangeToken()
        {
            IReadOnlyList<Recording> flights = EffectiveState.ComputeERS();
            IReadOnlyList<GameAction> actions = EffectiveState.ComputeELS();
            if (flights != tokenFlights || actions != tokenActions)
            {
                tokenFlights = flights;
                tokenActions = actions;
                token = EffectiveState.ContentToken(flights, actions);
            }
            // No flight and no row says that a debug button was pressed. Nothing takes one back while a save is played.
            return unchecked(token + (ulong)KeptFacts * 1099511628211);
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
            var proofs = new ConfigNode(RaceTreeFile.NodeProofs);
            foreach (Recording rec in sorted)
            {
                string prec, ghost;
                if (!files.TryFind(rec.RecordingId, PrecFrom(rec), out _, out prec)
                    || !files.TryFind(rec.RecordingId, GhostFrom(rec), out _, out ghost))
                    return;
                ConfigNode row = proofs.AddNode(RaceTreeFile.NodeProof);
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

        private PublicRecording Public(Recording rec, RecordingTree tree, RacePublicNames names, StandingMark[] uncounted, string launchSite)
        {
            string ghostHash, precName, ghostName;
            bool ghostFromVessel = GhostSource(rec, out ghostHash);
            files.TryFind(rec.RecordingId, PrecFrom(rec), out precName, out _);
            files.TryFind(rec.RecordingId, GhostFrom(rec), out ghostName, out _);
            return new PublicRecording(rec.RecordingId, tree.Id, rec.StartUT, rec.EndUT,
                names.OfVessel(rec, rec.VesselName), rec.ParentAnchorRecordingId != null,
                rec.PrecHash, precName, ghostHash, ghostFromVessel, ghostName,
                RaceFormat.RecordingLayout, RecordingSchema.CurrentRecordingSchemaGeneration, Tools(rec), uncounted,
                launchSite == null ? null : names.Of(launchSite));
        }

        /// <summary>
        /// By the name of the kind. One this build does not know goes by its number: it marks the flight
        /// all the same. A changed part is no tool, whose mark is on the whole mission: it is on the way of the
        /// vessels that had it (<see cref="Uncounted"/>).
        /// </summary>
        private static StandingMark[] Tools(Recording rec)
        {
            return rec.ToolUses == null ? NoMarks : rec.ToolUses.FindAll(use => !IsChangedPart(use)).ConvertAll(use => new StandingMark
                { MarkKind = use.Kind.ToString(), Detail = string.IsNullOrEmpty(use.Detail) ? null : use.Detail, UT = use.FirstUT }).ToArray();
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

        // Only such a flight's end orbit is of use to a reader. A load works one out for a predicted crash and for
        // a middle piece of a flight too, which would change the file of a mission that is shared already.
        private static bool MayLeaveAShipInSpace(Recording rec, RecordingTree tree)
        {
            TerminalState? ending = rec.TerminalStateValue;
            return ending.HasValue ? ending == TerminalState.Orbiting || ending == TerminalState.SubOrbital
                : !StandWindowQuery.GoesOnInItsMission(rec, tree);
        }

        // As the reader asks it of the tree file (RivalFlightLoader.CanSolveTerminalOrbit). A part that comes off
        // on the pad ends with a semi-major axis of 0, which the own game reads as no orbit too.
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

        private string NotReadyReason(RecordingTree tree, List<Recording> flights, out bool canPass)
        {
            canPass = false;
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
                    : ghostHash == null ? ReasonNoGhost
                    // Its rivals would see parts that this standing does not say.
                    : walk != null && PartsOf(rec) == null ? PublicPayloadJob.ReasonFileMissing
                    : failures.Of(rec.RecordingId, PrecFrom(rec), out canPass) ?? failures.Of(rec.RecordingId, GhostFrom(rec), out canPass);
                if (reason != null)
                {
                    // A missing file is looked for again too, and yet it may never come back.
                    canPass = reason == ReasonFilesDirty || canPass && reason != PublicPayloadJob.ReasonFileMissing;
                    return reason;
                }
            }
            return null;
        }
    }
}
