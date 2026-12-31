using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Parsek
{
    /// <summary>
    /// The disk facts behind the Rewatch entry gate (design-mission-rewatch.md 5.1, 11 item 9):
    /// the size of the save folder and the free space beside it. A big career's folder holds
    /// thousands of files and adding them up takes 150 ms and more, so the Missions window's
    /// buttons, which ask on every draw, read it in small steps (<see cref="Step"/>) and see the
    /// last whole size meanwhile. A start goes by that size too, and reads the folder in one go only
    /// when there is none (<see cref="ForStart"/>).
    /// </summary>
    internal sealed class RewatchDiskFacts
    {
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>Real seconds a finished size stands before it is read again.</summary>
        internal const float RefreshSeconds = 5f;
        /// <summary>Real seconds a finished size is good enough for a start. The open Missions window keeps it far
        /// younger; what a save grows by in a minute is far below the gate's own headroom.</summary>
        internal const float StartSeconds = 60f;
        /// <summary>The most a step reads before it leaves the rest for the next frame.</summary>
        internal const double StepBudgetMs = 1.0;

        private readonly Func<string, string> dirOf;
        private readonly Func<double> clockMs;

        private string folder;
        private bool wholeKnown;
        private long wholeBytes;
        private float wholeBegunReal;
        private float wholeDoneReal;
        private int steppedFrame = -1;

        // The read under way. Names only: a directory held open between frames could not be
        // deleted or renamed by a put-back.
        private bool reading;
        private readonly Stack<string> dirsLeft = new Stack<string>();
        // The directory whose files are not listed yet, a step of its own: one can hold thousands.
        private string filesOf;
        private string[] files;
        private int nextFile;
        private long readBytes;
        private float begunReal;
        private int fileCount;
        private int stepCount;
        private double stepMsMax;
        private double readMs;

        /// <param name="dirOf">A save folder's name to its full path.</param>
        /// <param name="clockMs">The step's clock (null = a stopwatch).</param>
        internal RewatchDiskFacts(Func<string, string> dirOf, Func<double> clockMs = null)
        {
            this.dirOf = dirOf;
            if (clockMs == null)
            {
                Stopwatch watch = Stopwatch.StartNew();
                clockMs = () => watch.Elapsed.TotalMilliseconds;
            }
            this.clockMs = clockMs;
        }

        /// <summary>Free bytes on the save's drive; -1 when unknown.</summary>
        internal long FreeBytes { get; private set; } = -1;

        /// <summary>
        /// The save folder's bytes: the last whole size, or what the read under way has counted
        /// once that is more. Before the first whole size it is a lower bound, so the gate can
        /// refuse by it at once and allows until it is proven wrong.
        /// </summary>
        internal long FolderBytes => Math.Max(wholeBytes, readBytes);

        internal void Reset()
        {
            folder = null;
            wholeKnown = false;
            wholeBytes = 0;
            steppedFrame = -1;
            FreeBytes = -1;
            StopReading();
        }

        /// <summary>At most one step a frame, however many buttons ask.</summary>
        internal void Step(string saveFolder, float now, int frame)
        {
            Enter(saveFolder);
            if (frame == steppedFrame)
                return;
            steppedFrame = frame;
            if (!reading)
            {
                if (wholeKnown && now - wholeDoneReal < RefreshSeconds)
                    return;
                Begin(now);
            }
            if (Advance(StepBudgetMs))
                Finish(now, "in steps");
        }

        /// <summary>For a start: the last whole size stands while it is younger than <see cref="StartSeconds"/>, else
        /// the whole folder is read now. The free space is always read now.</summary>
        internal void ForStart(string saveFolder, float now)
        {
            Enter(saveFolder);
            if (wholeKnown && now - wholeBegunReal < StartSeconds)
            {
                FreeBytes = RewatchReturnPoint.FreeBytes(dirOf(folder));
                ParsekLog.Verbose(RewatchDecisions.Tag, "Save folder size known at the start: bytes=" + wholeBytes.ToString(ic)
                    + " free=" + FreeBytes.ToString(ic) + " age=" + (now - wholeBegunReal).ToString("F1", ic) + "s");
                return;
            }
            Begin(now);
            Advance(double.PositiveInfinity);
            Finish(now, "in one go");
        }

        private void Enter(string saveFolder)
        {
            if (string.Equals(saveFolder, folder, StringComparison.Ordinal))
                return;
            Reset();
            folder = saveFolder;
        }

        private void Begin(float now)
        {
            StopReading();
            reading = true;
            begunReal = now;
            fileCount = 0;
            stepCount = 0;
            stepMsMax = 0d;
            readMs = 0d;
            string dir = dirOf(folder);
            dirsLeft.Push(dir);
            FreeBytes = RewatchReturnPoint.FreeBytes(dir);
        }

        private void StopReading()
        {
            reading = false;
            dirsLeft.Clear();
            filesOf = null;
            files = null;
            nextFile = 0;
            readBytes = 0;
        }

        // True when the folder is read to its end.
        private bool Advance(double budgetMs)
        {
            double start = clockMs();
            double spent;
            bool done;
            do
            {
                done = !ReadNext();
                spent = clockMs() - start;
            }
            while (!done && spent < budgetMs);
            stepCount++;
            readMs += spent;
            stepMsMax = Math.Max(stepMsMax, spent);
            return done;
        }

        // One file's size, or the names of one directory's folders or files; false when nothing is left.
        private bool ReadNext()
        {
            try
            {
                if (files != null && nextFile < files.Length)
                {
                    readBytes += new FileInfo(files[nextFile++]).Length;
                    fileCount++;
                    return true;
                }
                files = null;
                nextFile = 0;
                if (filesOf != null)
                {
                    string listed = filesOf;
                    filesOf = null;
                    files = Directory.GetFiles(listed);
                    return true;
                }
                if (dirsLeft.Count == 0)
                    return false;
                filesOf = dirsLeft.Pop();
                string[] inside = Directory.GetDirectories(filesOf);
                for (int i = 0; i < inside.Length; i++)
                    dirsLeft.Push(inside[i]);
                return true;
            }
            catch (FileNotFoundException)
            {
                // A save written between two steps replaces its files: the others still count.
                return true;
            }
            catch (DirectoryNotFoundException)
            {
                return true;
            }
            catch (Exception ex)
            {
                // An unreadable folder counts as empty: the gate then asks for the headroom alone.
                ParsekLog.VerboseRateLimited(RewatchDecisions.Tag, "disk-check-unreadable",
                    "Save folder size unreadable: " + ex.GetType().Name + ": " + ex.Message, 60.0);
                readBytes = 0;
                filesOf = null;
                files = null;
                dirsLeft.Clear();
                return false;
            }
        }

        private void Finish(float now, string how)
        {
            wholeKnown = true;
            wholeBytes = readBytes;
            wholeBegunReal = begunReal;
            wholeDoneReal = now;
            StopReading();
            FreeBytes = RewatchReturnPoint.FreeBytes(dirOf(folder));
            ParsekLog.VerboseRateLimited(RewatchDecisions.Tag, "disk-check " + how, () =>
                "Save folder size read " + how + ": files=" + fileCount.ToString(ic)
                + " bytes=" + wholeBytes.ToString(ic) + " free=" + FreeBytes.ToString(ic)
                + " steps=" + stepCount.ToString(ic) + " ms=" + readMs.ToString("F2", ic)
                + " stepMsMax=" + stepMsMax.ToString("F2", ic), 30.0);
        }
    }
}
