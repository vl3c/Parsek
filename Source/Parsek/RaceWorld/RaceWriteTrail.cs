using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Parsek
{
    /// <summary>
    /// What one caller has put in a shared folder, so that exactly that can be taken back, and its
    /// patience with the locks sync programs and virus scanners hold for a moment (design 6.3). Both
    /// halves assume that the folder can go away at any time and that it can report a failure for a
    /// step that happened.
    /// </summary>
    internal sealed class RaceWriteTrail
    {
        /// <summary>
        /// The most one rename, or one whole undo, waits. The main thread stands still meanwhile: a create
        /// or join is one uninterrupted step at the main menu, so that no click there can come between
        /// its writes and their undoing.
        /// </summary>
        internal const int MaxWaitMs = 150;

        private const int FirstWaitMs = 10;

        private sealed class Written
        {
            internal string Path;
            /// <summary>Null for a temporary file, whose name nobody else has.</summary>
            internal byte[] Bytes;
        }

        private readonly string root;
        private readonly Action<string, string> move;
        private readonly Action<int> wait;
        private readonly List<Written> files = new List<Written>();
        private int waitedMs, nextWaitMs;

        /// <summary>The folders made for the files, outermost first.</summary>
        internal readonly List<string> Directories = new List<string>();

        /// <param name="move">The rename; null: the file system's.</param>
        /// <param name="wait">Takes milliseconds; null: the calling thread sleeps.</param>
        internal RaceWriteTrail(string root, Action<string, string> move = null, Action<int> wait = null)
        {
            this.root = root;
            this.move = move ?? File.Move;
            this.wait = wait ?? Thread.Sleep;
        }

        private bool IsEmpty => files.Count == 0 && Directories.Count == 0;

        /// <summary>
        /// Gives a finished temporary file its name, again for a moment while something holds it. The
        /// file is noted before the rename and not after: one that throws can have happened.
        /// </summary>
        internal void Rename(string temporary, string path, byte[] bytes)
        {
            files.Add(new Written { Path = path, Bytes = bytes });
            StartWaiting();
            while (true)
            {
                try
                {
                    move(temporary, path);
                    return;
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is UnauthorizedAccessException)
                        || !File.Exists(temporary) || File.Exists(path) || !WaitAgain())
                        throw;
                }
            }
        }

        /// <summary>Notes a temporary file whose write or rename failed.</summary>
        internal void AddTemporary(string path)
        {
            files.Add(new Written { Path = path });
        }

        /// <summary>
        /// Removes the files, and the folders that are then empty. False when something is still there
        /// or that cannot be told; it stays noted, so a later call can finish.
        /// </summary>
        internal bool Undo()
        {
            if (!RaceFreeze.WritesAllowed(out _))
                return IsEmpty;
            StartWaiting();
            for (int i = files.Count - 1; i >= 0; i--)
            {
                if (Retried(files[i], RemoveFile))
                    files.RemoveAt(i);
            }
            // A folder with one of our own files still in it stays noted: it is not somebody else's.
            for (int i = files.Count == 0 ? Directories.Count - 1 : -1; i >= 0; i--)
            {
                if (Retried(Directories[i], RemoveDirectory))
                    Directories.RemoveAt(i);
            }
            return IsEmpty;
        }

        private bool RemoveFile(Written file)
        {
            // A folder that is out of reach shows no file and still holds it. Asked on both sides of
            // the removal: it can go away in between.
            if (!Directory.Exists(root))
                return false;
            RaceFileState state = file.Bytes != null ? RaceFolder.Compare(file.Path, file.Bytes) : RaceFileState.Same;
            // Other bytes are somebody else's file, which took the name first.
            bool gone = state == RaceFileState.Absent || state == RaceFileState.Other
                || (state == RaceFileState.Same && RaceFolder.TryDeleteFile(file.Path));
            return gone && Directory.Exists(root);
        }

        private bool RemoveDirectory(string path)
        {
            try
            {
                Directory.Delete(path, false);
                return true;
            }
            catch (DirectoryNotFoundException)
            {
                return Directory.Exists(root);
            }
            catch (Exception ex)
            {
                // Another player's files may have arrived in players/ meanwhile: they stay.
                bool inUse = HoldsSomething(path);
                if (inUse)
                    ParsekLog.Verbose("Race", "A shared folder made here stays: " + ex.GetType().Name);
                return inUse;
            }
        }

        private static bool HoldsSomething(string path)
        {
            try
            {
                return Directory.EnumerateFileSystemEntries(path).Any();
            }
            catch (Exception)
            {
                return false;
            }
        }

        private bool Retried<T>(T item, Func<T, bool> remove)
        {
            while (!remove(item))
            {
                if (!Directory.Exists(root) || !WaitAgain())
                    return false;
            }
            return true;
        }

        private void StartWaiting()
        {
            waitedMs = 0;
            nextWaitMs = FirstWaitMs;
        }

        private bool WaitAgain()
        {
            if (waitedMs + nextWaitMs > MaxWaitMs)
                return false;
            wait(nextWaitMs);
            waitedMs += nextWaitMs;
            nextWaitMs *= 2;
            return true;
        }
    }
}
