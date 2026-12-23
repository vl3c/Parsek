using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Runs the exchange of one session (design 15.3): once per session it shares what is new into the
    /// own mirror. The files of new flights take longer than a frame, so the caller asks
    /// <see cref="Step"/> each frame until there is nothing left, and may stop at any point: what is
    /// written by then is used the next time.
    /// </summary>
    internal sealed class RaceSyncDriver
    {
        internal const string Tag = "RaceSync";
        /// <summary>What is read from the own model, by whoever reads it.</summary>
        internal const string ExportTag = "RaceExport";
        internal const string BoardTag = "RaceBoard";

        /// <summary>File names listed in one log line.</summary>
        private const int MaxListed = 5;

        /// <summary>What a frame gives to deriving.</summary>
        private const double StepMs = 2.0;
        /// <summary>A game that ends while deriving derives at most this many files a second time.</summary>
        private const int FilesPerSave = 64;

        private readonly IRaceFolder folder;
        private readonly Stopwatch frame = new Stopwatch();
        private SyncPorts ports;
        private SyncInputs inputs;
        /// <summary>The deriving under way; null when there is none.</summary>
        private Func<bool> derive;
        private string boardSaid;
        private SyncMemory memory;

        /// <summary><see cref="SyncMemory.Board"/>.</summary>
        internal RaceBoard Board => memory?.Board;

        internal RaceSyncDriver(IRaceFolder folder)
        {
            this.folder = folder;
        }

        /// <summary>What is known without a run: all a scene has that shares nothing.</summary>
        internal void Recall(SyncMemory known)
        {
            memory = known;
        }

        /// <summary>
        /// The race host's call once the scene's load is over; a second call does nothing. Not
        /// earlier: stock loads the scenario modules in the save's own order, so while the race's
        /// loads the recordings may still be the last game's.
        /// </summary>
        /// <param name="start">All but <see cref="SyncInputs.Mirror"/>, which is read here.</param>
        internal void OnSessionStart(IPublicStateSource source, IRaceClock clock, SyncInputs start)
        {
            if (inputs != null)
                return;
            inputs = start;
            Recall(start.Memory);
            ports = new SyncPorts { Local = folder, Clock = clock, Own = source };
            Guarded(() =>
            {
                inputs.Mirror = OwnMirror.Scan(folder, inputs.PlayerId);
                LogOwnMirror(inputs.Mirror);
                ReadFiles();
                source.RetryFailed();
                SyncResult result = Run();
                if (result.Outcome == SyncOutcome.Deriving)
                    derive = source.Derive(result.PublicState, Keep);
            });
        }

        /// <summary>A frame's worth of the work. False when there is none left.</summary>
        internal bool Step()
        {
            if (derive == null)
                return false;
            Guarded(() =>
            {
                string frozen;
                if (!RaceFreeze.WritesAllowed(out frozen))
                {
                    derive = null;
                    ParsekLog.Info(Tag, "deriving stopped, reason=" + RaceReadReasons.FrozenPrefix + frozen);
                    return;
                }
                frame.Restart();
                while (derive())
                {
                    if (frame.Elapsed.TotalMilliseconds >= StepMs)
                        return;
                }
                derive = null;
                SaveFiles();
                // Each file is there or has failed, and a failed one holds its mission back.
                if (Run().Outcome == SyncOutcome.Deriving)
                    ParsekLog.Warn(Tag, "not shared: files are missing after deriving them");
            });
            return derive != null;
        }

        /// <summary>The whole model is behind these calls. A fault in it costs a share, not the scene.</summary>
        private void Guarded(Action work)
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                derive = null;
                ParsekLog.Error(Tag, "failed: " + ex);
            }
        }

        private SyncResult Run()
        {
            SyncResult result = RaceSync.Run(ports, inputs);
            if (result.PublicState != null)
                LogPublicState(result.PublicState);
            if (result.Outcome == SyncOutcome.NotShared)
                ParsekLog.Info(Tag, "not shared: reason=" + result.Reason);
            else if (result.Outcome == SyncOutcome.Unchanged)
                ParsekLog.Info(Tag, "nothing new: digest=" + result.Digest);
            memory.Board = result.Board;
            LogBoard();
            if (result.Digest != null)
                NoteDigest(result.Digest);
            return result;
        }

        private string Keep(PublicFile file)
        {
            string reason = RaceSync.KeepPayload(folder, inputs.Memory.Files, file);
            if (reason == null && ++inputs.Memory.UnsavedFiles >= FilesPerSave)
                SaveFiles();
            return reason;
        }

        private void ReadFiles()
        {
            SyncMemory memory = inputs.Memory;
            if (memory.FilesRead)
                return;
            memory.FilesRead = true;
            byte[] bytes;
            string reason;
            bool read = folder.TryRead(RacePaths.OwnIndex, StandingCodec.MaxBytes, out bytes, out reason)
                && memory.Files.TryRead(bytes, out reason);
            if (!read && reason != RaceReadReasons.NotFound)
                ParsekLog.Info(Tag, "own index not used, reason=" + reason);
        }

        private void SaveFiles()
        {
            SyncMemory memory = inputs.Memory;
            if (memory.UnsavedFiles == 0)
                return;
            byte[] bytes;
            string reason;
            if (memory.Files.TryWrite(out bytes, out reason) && folder.Replace(RacePaths.OwnIndex, bytes, out reason))
                memory.UnsavedFiles = 0;
            else
                ParsekLog.Warn(Tag, "own index not written, reason=" + reason);
        }

        /// <summary>Notes in <c>local.cfg</c> what was shared last. Whatever else the file holds stays.</summary>
        private void NoteDigest(string digest)
        {
            if (inputs.LastStandingDigest == digest)
                return;
            byte[] bytes;
            string reason;
            ConfigNode node;
            if (folder.TryRead(RaceManifestCodec.LocalFileName, RaceCfgText.MaxBytes, out bytes, out reason)
                && RaceCfgText.TryParse(bytes, out node, out reason)
                && RaceManifestCodec.TryReadLocal(node, out _, out reason))
            {
                node.SetValue(RaceManifestCodec.KeyLastStandingDigest, digest, true);
                if (RaceCfgText.TryFormat(node, out bytes, out reason))
                    folder.Replace(RaceManifestCodec.LocalFileName, bytes, out reason);
            }
            if (reason == null)
                inputs.LastStandingDigest = digest;
            else
                ParsekLog.Info(Tag, "last digest not noted, reason=" + reason);
        }

        private void LogBoard()
        {
            string holders = Board == null ? "none" : Board.HoldersText();
            if (Board == null)
                ParsekLog.Verbose(BoardTag, "No board: the race's file did not read or its ladder is not known");
            else
            {
                string line = string.Format(CultureInfo.InvariantCulture, "Board computed: players={0} rows={1} held={2}",
                    Board.Players.Count, Board.Rows.Length, Array.FindAll(Board.Rows, r => r.Holders.Count > 0).Length);
                if (holders == boardSaid)
                    ParsekLog.Verbose(BoardTag, line);
                else
                    ParsekLog.Info(BoardTag, line);
            }
            boardSaid = holders;
        }

        private static void LogPublicState(PublicState state)
        {
            ParsekLog.Info(ExportTag, string.Format(CultureInfo.InvariantCulture,
                "public state: recordings={0} trees={1} frontierUT={2:R} heldTrees={3}",
                state.Recordings.Count, state.Trees.Count, state.FrontierUT, state.NotReadyTrees.Count));
            var held = new List<string>();
            foreach (PublicTreeNotReady tree in state.NotReadyTrees)
                held.Add(tree.TreeId + ":" + tree.Reason);
            if (held.Count > 0)
                ParsekLog.Verbose(ExportTag, "public state held trees: " + Listed(held));
        }

        private static void LogOwnMirror(OwnMirrorState mirror)
        {
            if (mirror.ListReason != null)
            {
                ParsekLog.Warn(Tag, "own mirror: not read, reason=" + mirror.ListReason);
                return;
            }
            CultureInfo ic = CultureInfo.InvariantCulture;
            ParsekLog.Info(Tag, string.Format(ic,
                "own mirror: standings={0} latest={1} chain={2} gaps={3} ignored={4} refused={5}",
                mirror.Standings.Count, mirror.Latest != null ? mirror.Latest.Seq : 0,
                mirror.ChainBrokenAt == 0 ? "ok" : "broken at=" + mirror.ChainBrokenAt.ToString(ic),
                mirror.Gaps, mirror.Ignored.Count, mirror.Refused.Count));
            if (mirror.Ignored.Count > 0)
                ParsekLog.Verbose(Tag, "own mirror ignored: " + Listed(mirror.Ignored));
            if (mirror.Refused.Count > 0)
                ParsekLog.Verbose(Tag, "own mirror refused: " + Listed(mirror.Refused));
        }

        private static string Listed(List<string> names)
        {
            return string.Join(", ", names.GetRange(0, Math.Min(MaxListed, names.Count)))
                + (names.Count > MaxListed ? ", ..." : "");
        }
    }
}
