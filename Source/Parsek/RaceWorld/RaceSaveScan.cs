using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Finds this PC's multiplayer saves for the Continue page, one save per call so that the menu
    /// keeps drawing: a long career's save file is tens of megabytes. Reads only.
    /// </summary>
    internal sealed class RaceSaveScan
    {
        private const string Tag = "Race";
        private const string SaveFile = "persistent.sfs";

        private readonly Queue<string> left = new Queue<string>();
        private readonly int saves;
        private readonly Func<string, bool?> isThere;
        private readonly Queue<RaceSaveRow> unasked = new Queue<RaceSaveRow>();
        private int asked, missing, network;

        internal readonly List<RaceSaveRow> Rows = new List<RaceSaveRow>();

        internal bool Done { get; private set; }

        /// <summary>Whether there is a row whose shared folder nobody has looked for yet.</summary>
        internal bool AsksFolders => unasked.Count > 0;

        /// <param name="isThere"><see cref="RaceSharedFolder.IsThere"/>, or a test's own.</param>
        internal RaceSaveScan(string savesRoot, Func<string, bool?> isThere)
        {
            this.isThere = isThere;
            try
            {
                foreach (string directory in Directory.GetDirectories(savesRoot))
                    left.Enqueue(directory);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Continue: the saves could not be listed: " + ex.GetType().Name);
            }
            saves = left.Count;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static RaceSaveScan OfThisGame()
        {
            return new RaceSaveScan(Path.Combine(KSPUtil.ApplicationRootPath, "saves"), RaceSharedFolder.IsThere);
        }

        /// <summary>Reads the next save; the rows are in order once <see cref="Done"/>.</summary>
        internal void ReadNext()
        {
            if (left.Count > 0)
            {
                string directory = left.Dequeue();
                try
                {
                    RaceSaveRow row = Read(directory);
                    if (row != null)
                        Rows.Add(row);
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(Tag, "Continue: a save could not be read: save=" + Path.GetFileName(directory)
                        + " " + ex.GetType().Name);
                }
            }
            if (left.Count > 0 || Done)
                return;
            RaceSaveListing.Arrange(Rows);
            Done = true;
            ParsekLog.Info(Tag, "Continue: saves=" + saves + " rows=" + Rows.Count);
            foreach (RaceSaveRow row in Rows)
            {
                if (row.Problem == null)
                    unasked.Enqueue(row);
                else if (row.Loads && row.HasTwin)
                    LogNote(row);
            }
        }

        /// <summary>
        /// Looks for the shared folder of the next row that is in order so far, and notes on the row when
        /// it is gone. For after the rows are shown, one a frame.
        /// </summary>
        internal void AskNextFolder()
        {
            RaceSaveRow row = unasked.Dequeue();
            asked++;
            try
            {
                bool? there = isThere(row.SharedFolder);
                if (there == null)
                    network++;
                else if (!there.Value)
                {
                    missing++;
                    row.Problem = RaceSaveListing.NoteFolderMissing;
                    LogNote(row);
                }
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Continue: a shared folder could not be looked for: save=" + row.Save + " " + ex.GetType().Name);
            }
            if (!AsksFolders)
                ParsekLog.Info(Tag, "Continue: shared folders=" + asked + " missing=" + missing + " networkNotAsked=" + network);
        }

        private static void LogNote(RaceSaveRow row)
        {
            ParsekLog.Info(Tag, "Continue: save=" + row.Save + " loads=" + row.Loads + " note=[" + row.Problem + "]");
        }

        /// <summary>Null when the folder holds no multiplayer save. Throws what the file system throws.</summary>
        internal static RaceSaveRow Read(string directory)
        {
            string path = Path.Combine(directory, SaveFile);
            if (!File.Exists(path) || PreParsekBackup.HasBackupSentinel(directory))
                return null;
            string mark;
            using (var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete)))
                mark = RaceSaveListing.CutMark(reader);
            if (mark == null)
                return null;

            RaceFolder folder = RaceFolder.ForSave(directory);
            RaceManifest race = null;
            RaceLocal local = null;
            ConfigNode node;
            string raceReason, localReason;
            if (RaceSession.TryReadNode(folder, RaceManifestCodec.RaceFileName, out node, out raceReason))
                RaceManifestCodec.TryReadRace(node, out race, out raceReason);
            // Only a game that starts puts a cut-off swap right; here the old file is read where it lies.
            if (RaceSession.TryReadNode(folder, folder.StandingName(RaceManifestCodec.LocalFileName), out node, out localReason))
                RaceManifestCodec.TryReadLocal(node, out local, out localReason);

            RaceSaveRow row = RaceSaveListing.ToRow(Path.GetFileName(directory), File.GetLastWriteTime(path), mark, race, local);
            if (row.Problem != null)
                ParsekLog.Info(Tag, "Continue: save=" + row.Save + " loads=" + row.Loads + " note=[" + row.Problem
                    + "] race.cfg=" + (raceReason ?? "ok") + " local.cfg=" + (localReason ?? "ok"));
            return row;
        }
    }
}
