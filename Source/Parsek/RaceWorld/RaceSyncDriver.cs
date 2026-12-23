using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Runs the exchange of one session (design 15.3): once per session it shares what is new into the
    /// own mirror and copies to the shared folder what is not there yet. Both take longer than a frame, so
    /// the caller asks <see cref="Step"/> each frame until there is nothing left, and may stop at any
    /// point (<see cref="Stop"/>): what is written by then is used the next time.
    /// </summary>
    internal sealed class RaceSyncDriver
    {
        internal const string Tag = "RaceSync";
        /// <summary>What is read from the own model, by whoever reads it.</summary>
        internal const string ExportTag = "RaceExport";

        /// <summary>File names listed in one log line.</summary>
        private const int MaxListed = 5;

        /// <summary>What a frame gives to deriving.</summary>
        private const double StepMs = 2.0;
        /// <summary>A game that ends derives at most this many files a second time, and compares as many with the shared ones.</summary>
        private const int FilesPerSave = 64;
        private const float MessageSeconds = 8f;

        private readonly IRaceFolder folder;
        private readonly Stopwatch frame = new Stopwatch();
        private SyncPorts ports;
        private SyncInputs inputs;
        private SyncResult last;
        /// <summary>The deriving under way; null when there is none.</summary>
        private Func<bool> derive;
        /// <summary>The own index could not be written in this scene.</summary>
        private bool indexFailed;

        internal RaceSyncDriver(IRaceFolder folder)
        {
            this.folder = folder;
        }

        /// <summary>
        /// The race host's call once the scene's load is over; a second call does nothing. Not
        /// earlier: stock loads the scenario modules in the save's own order, so while the race's
        /// loads the recordings may still be the last game's.
        /// </summary>
        /// <param name="start">All but <see cref="SyncInputs.Mirror"/>, which is read here.</param>
        /// <param name="transport">To the shared folder; null when none is named.</param>
        internal void OnSessionStart(IPublicStateSource source, IRaceClock clock, IRaceTransport transport, SyncInputs start)
        {
            if (inputs != null)
                return;
            inputs = start;
            ports = new SyncPorts { Local = folder, Clock = clock, Own = source, Transport = transport };
            Guarded(() =>
            {
                inputs.Mirror = OwnMirror.Scan(folder, inputs.PlayerId);
                LogOwnMirror(inputs.Mirror);
                ReadFiles();
                source.RetryFailed();
                inputs.Memory.Shared = null;
                Run();
            });
        }

        private bool HasWork => derive != null || last != null && ports.Transport != null && (ports.Transport.HasWork || inputs.Memory.Rivals.HasWork);

        /// <summary>A frame's worth of the work. False when there is none left.</summary>
        internal bool Step()
        {
            if (!HasWork)
                return false;
            Guarded(() =>
            {
                string frozen;
                if (!RaceFreeze.WritesAllowed(out frozen))
                {
                    LetGo();
                    ParsekLog.Info(Tag, "stopped, reason=" + RaceReadReasons.FrozenPrefix + frozen);
                    return;
                }
                if (derive != null)
                    DeriveSome();
                if (ports.Transport != null)
                    CopySome();
            });
            return HasWork;
        }

        private void DeriveSome()
        {
            frame.Restart();
            while (derive())
            {
                if (frame.Elapsed.TotalMilliseconds >= StepMs)
                    return;
            }
            derive = null;
            SaveFiles();
            Run();
            // Each file is there or has failed, and a failed one holds its mission back.
            if (derive == null)
                return;
            derive = null;
            ParsekLog.Warn(Tag, "not shared: files are missing after deriving them");
        }

        private void CopySome()
        {
            ports.Transport.Step();
            if (last.Outcome == SyncOutcome.Asking)
            {
                Run();
                if (last.Outcome == SyncOutcome.Asking && !ports.Transport.HasWork)
                {
                    RaceSync.StopAsking(ports, inputs);
                    Run();
                }
            }
            else
                RaceSync.CopyOut(ports, inputs, last);
            ImportSome();
            LogShare();
            if (inputs.Memory.UnsavedFiles >= FilesPerSave || !ports.Transport.HasWork)
                SaveFiles();
        }

        private void ImportSome()
        {
            if (RaceSync.IsImportDue(ports, inputs, last))
                RaceSync.BeginImport(ports, inputs);
            bool wasFirst = RaceSync.ImportSome(inputs, last);
            if (wasFirst)
                NoteLocal(RaceManifestCodec.KeyFirstImportDone, "True");
            int look = last.NewLook;
            last.NewLook = -1;
            if (look >= 0)
            {
                inputs.Look.Look = look;
                NoteLocal(RaceManifestCodec.KeyLook, look.ToString(CultureInfo.InvariantCulture));
            }
            PostMessages();
            if (!wasFirst && look < 0)
                return;
            Run();
            RaceSync.ImportSome(inputs, last);
        }

        /// <summary>The one place where the race puts a message on the screen.</summary>
        private void PostMessages()
        {
            foreach (string text in last.Messages)
            {
                ParsekLog.ScreenMessage(text, MessageSeconds);
                ParsekLog.Info(Tag, "Message posted: " + text);
            }
            last.Messages.Clear();
        }

        /// <summary>
        /// The scene ends. No file of the shared folder stays open: the next scene may be a flight, and the
        /// player may pull the drive out.
        /// </summary>
        internal void Stop()
        {
            if (inputs == null)
                return;
            LetGo();
            indexFailed = false;
            if (RaceFreeze.WritesAllowed(out _))
                SaveFiles();
        }

        private void LetGo()
        {
            derive = null;
            last = null;
            ports.Transport?.Stop();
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
                LetGo();
                ParsekLog.Error(Tag, "failed: " + ex);
            }
        }

        private void Run()
        {
            SyncResult result = last = RaceSync.Run(ports, inputs);
            if (result.Outcome == SyncOutcome.Asking)
                return;
            if (result.PublicState != null)
                LogPublicState(result.PublicState);
            if (result.Outcome == SyncOutcome.NotShared)
                ParsekLog.Info(Tag, "not shared: reason=" + result.Reason);
            else if (result.Outcome == SyncOutcome.Unchanged)
                ParsekLog.Info(Tag, "nothing new: digest=" + result.Digest);
            // Not of a standing that was held or could not be written: with an empty mirror the next game
            // would take it for shared.
            if (result.Outcome == SyncOutcome.Unchanged || result.Outcome == SyncOutcome.Exported)
                NoteDigest(result.Digest);
            LogShare();
            PostMessages();
            if (result.Outcome == SyncOutcome.Deriving)
                derive = ports.Own.Derive(result.PublicState, Keep);
        }

        /// <summary>One line per change, over all scenes of a visit: a folder that is away stays away for long.</summary>
        private void LogShare()
        {
            // While it derives it is not known yet how many standings wait.
            if (last.Outcome == SyncOutcome.Asking || last.Outcome == SyncOutcome.Deriving || last.Share == ShareState.NoFolder)
                return;
            string state = last.Share + (last.ShareReason != null ? " reason=" + last.ShareReason : "");
            if (state == inputs.Memory.LoggedShare)
                return;
            inputs.Memory.LoggedShare = state;
            state = "shared folder: state=" + state + " left=" + last.ShareLeft.ToString(CultureInfo.InvariantCulture);
            if (last.Share == ShareState.Offline)
                ParsekLog.Warn(Tag, state);
            else
                ParsekLog.Info(Tag, state);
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

        /// <summary>
        /// A failure is left alone until the scene ends: this is asked in every frame, and the index only
        /// saves work.
        /// </summary>
        private void SaveFiles()
        {
            SyncMemory memory = inputs.Memory;
            if (memory.UnsavedFiles == 0 || indexFailed)
                return;
            byte[] bytes;
            string reason;
            if (memory.Files.TryWrite(out bytes, out reason) && folder.Replace(RacePaths.OwnIndex, bytes, out reason))
            {
                memory.UnsavedFiles = 0;
                return;
            }
            indexFailed = true;
            reason = "own index not written, reason=" + reason;
            if (memory.Warned.Add(reason))
                ParsekLog.Warn(Tag, reason);
        }

        private void NoteDigest(string digest)
        {
            if (inputs.LastStandingDigest != digest && NoteLocal(RaceManifestCodec.KeyLastStandingDigest, digest))
                inputs.LastStandingDigest = digest;
        }

        /// <summary>Notes a value in <c>local.cfg</c>. Whatever else the file holds stays.</summary>
        private bool NoteLocal(string key, string value)
        {
            byte[] bytes;
            string reason;
            ConfigNode node;
            if (folder.TryRead(RaceManifestCodec.LocalFileName, RaceCfgText.MaxBytes, out bytes, out reason)
                && RaceCfgText.TryParse(bytes, out node, out reason)
                && RaceManifestCodec.TryReadLocal(node, out _, out reason))
            {
                node.SetValue(key, value, true);
                if (RaceCfgText.TryFormat(node, out bytes, out reason))
                    folder.Replace(RaceManifestCodec.LocalFileName, bytes, out reason);
            }
            if (reason != null)
                ParsekLog.Info(Tag, "not noted: key=" + key + " reason=" + reason);
            return reason == null;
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
