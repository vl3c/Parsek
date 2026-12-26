using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>Something done in a race save that no recording carries, with its first date.</summary>
    internal struct SaveMark
    {
        internal string Kind;
        internal string Detail;
        internal double UT;
    }

    /// <summary>A milestone that a debug button completed, and when.</summary>
    internal struct DebugCompletion
    {
        /// <summary>As the ledger names it (<see cref="GameStateRecorder.QualifyMilestoneId"/>).</summary>
        internal string MilestoneId;
        internal double UT;
    }

    /// <summary>
    /// The ship that reached a body first, and when: a ledger row has neither. Stock dates a fly-by with the end of
    /// the time step it saw it in, which is up to half an hour long under warp.
    /// </summary>
    internal struct FlybyFact
    {
        /// <summary>As the ledger names it.</summary>
        internal string MilestoneId;
        /// <summary>The ledger's date.</summary>
        internal double UT;
        internal double CrossedUT;
        /// <summary>A flight of the ship was being recorded, so the ledger's row names it or its mission.</summary>
        internal bool RecordedNow;
        internal uint Pid;
        /// <summary>Null when it has none.</summary>
        internal string LaunchGuid;
        /// <summary>Its last finished flight at that moment; null with none, or when one was being recorded.</summary>
        internal string RecordingId;
        /// <summary>Stock's number of the launch its parts came up with; only for a piece with no flight, else 0.</summary>
        internal uint MissionId;
    }

    /// <summary>
    /// Whether this session records the facts only a race reads: which tools a flight used, and what
    /// happened to a vessel outside its recording (multiplayer design 7.12, plan R3E-06). The capture
    /// sites are ordinary Parsek code and ask <see cref="Armed"/>, so a single-player save records
    /// none of them and no base module names the race.
    ///
    /// <para>The race host arms it once a race save is loaded and Parsek runs in it; the save-scoped
    /// reset of every Cold load disarms it.</para>
    ///
    /// <para>It also keeps the two halves of the test-tools mark (plan R3E-08): which of Parsek's
    /// test tools is live in this process, whatever save is loaded, and whether one was live or ran
    /// in the loaded race save (<see cref="TestToolingUsed"/>). A tool can go live before the save
    /// loads (the command seam does at boot), so the arm marks the save with what is live then.</para>
    ///
    /// <para>And what the loaded race save's install differs in from its race (plan R3E-25), which the
    /// flights made meanwhile carry, and the dated marks of the save itself (<see cref="SaveMarks"/>).
    /// The first goes with the switch, the second with the save, and so do the milestones a debug button
    /// completed (<see cref="DebugCompletions"/>, plan R3E-09) and the ships that reached a body first
    /// (<see cref="Flybys"/>, plan R7-05).</para>
    /// </summary>
    internal static class FactCapture
    {
        internal const string Tag = "FactCapture";

        /// <summary>The names of the test tools: the detail of a <c>TestTooling</c> use.</summary>
        internal const string CommandSeamTool = "command-seam";
        internal const string TestRunnerTool = "in-game-tests";
        internal const string AutorunTool = "autorun";

        /// <summary>The kind of a <see cref="SaveMark"/>: a node bought while the tree was another one;
        /// the detail is the node's id.</summary>
        internal const string ResearchUnderOtherTree = "research-under-other-tree";

        /// <summary>The kind of a <see cref="SaveMark"/>: a debug button that adds technology or progress,
        /// pressed while no flight was recorded; the detail is the action's name.</summary>
        internal const string DebugProgression = "debug-progression";

        /// <summary>One left click on Max Progression completes 392 milestones; a save that rewinds and does it
        /// again and again must not grow without end.</summary>
        internal const int MaxDebugCompletions = 2000;

        /// <summary>There is one for each body between two rewinds.</summary>
        internal const int MaxFlybys = 2000;

        /// <summary>False until <see cref="ArmForLoadedSave"/> says otherwise, its only writer.</summary>
        internal static bool Armed { get; private set; }

        /// <summary>
        /// Parsek's test tooling was live or ran in the loaded race save (the standing's key
        /// <c>testTooling</c>). It describes the save, never one flight: a flight reads
        /// <see cref="LiveTestTooling"/>.
        /// </summary>
        internal static bool TestToolingUsed { get; private set; }

        /// <summary>The tree, the physics settings, the planets or the gameplay mods of this install are not the race's.</summary>
        internal static bool ContentTreeDiffers { get; private set; }
        internal static bool ContentPhysicsDiffers { get; private set; }
        internal static bool ContentPlanetsDiffer { get; private set; }
        internal static bool ContentModsDiffer { get; private set; }

        /// <summary>
        /// The counted parts whose values are not the race's, in dot form, and <c>name:variant</c> for one
        /// whose variant alone is; null when there is none, so that nothing looks at a vessel then.
        /// </summary>
        internal static HashSet<string> ChangedPartNames { get; private set; }

        private static List<SaveMark> saveMarks;
        private static Dictionary<string, DebugCompletion> debugCompletions;
        private static Dictionary<string, FlybyFact> flybys;
        private static Action contentLook;

        // The test tools live in this process. No load ends one: the seam stays armed until the game
        // quits, and a batch runs on across the scene loads its own tests make. No initializers:
        // this type has no static constructor, so nothing can be on before the first load.
        private static bool commandSeamArmed;
        private static string batchTool;
        private static Func<bool> batchStillRunning;

        /// <summary>
        /// Sets the switch for the save now loaded. Safe to repeat: only a change is logged. An arm
        /// marks the save when a test tool is live.
        /// </summary>
        internal static void ArmForLoadedSave(bool raceSave, string reason)
        {
            if (Armed == raceSave)
                return;
            Armed = raceSave;
            ParsekLog.Info(Tag, (raceSave ? "Armed" : "Disarmed") + ": reason=" + (reason ?? "unspecified"));
            if (!raceSave)
            {
                ForgetContentDiffers();
                return;
            }
            List<string> live = LiveTestTooling();
            if (live != null)
                NoteTestTooling(string.Join(",", live));
        }

        /// <summary>
        /// Marks the loaded race save as one test tooling ran in. Nothing outside a race save; only
        /// the first mark is logged.
        /// </summary>
        internal static void NoteTestTooling(string what)
        {
            if (!Armed || TestToolingUsed)
                return;
            TestToolingUsed = true;
            ParsekLog.Info(Tag, "Test tooling ran in this save: first=" + (what ?? "unspecified"));
        }

        /// <summary>
        /// What the install differs in from the loaded save's race. Each call says all of it; only a change
        /// is logged. Nothing outside a race save.
        /// </summary>
        internal static void NoteContentDiffers(bool tree, bool physics, bool planets, bool mods, IEnumerable<string> changedParts)
        {
            if (!Armed)
                return;
            var changed = changedParts != null ? new HashSet<string>(changedParts, StringComparer.Ordinal) : null;
            if (changed != null && changed.Count == 0)
                changed = null;
            bool same = tree == ContentTreeDiffers && physics == ContentPhysicsDiffers && planets == ContentPlanetsDiffer && mods == ContentModsDiffer
                && (changed == null ? ChangedPartNames == null : ChangedPartNames != null && changed.SetEquals(ChangedPartNames));
            if (same)
                return;
            ContentTreeDiffers = tree;
            ContentPhysicsDiffers = physics;
            ContentPlanetsDiffer = planets;
            ContentModsDiffer = mods;
            ChangedPartNames = changed;
            ParsekLog.Info(Tag, "Install differs from the race: tree=" + tree + " physics=" + physics
                + " planets=" + planets + " mods=" + mods + " changedParts="
                + (changed != null ? changed.Count : 0).ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// The race host hands over the look whether the install is still the race's. A slider of KSP's debug menu
        /// can move a physics setting in the middle of a flight. Returns the look it replaces.
        /// </summary>
        internal static Action InstallContentLook(Action look)
        {
            Action previous = contentLook;
            contentLook = look;
            return previous;
        }

        internal static void LookAtContentAgain()
        {
            if (Armed && contentLook != null)
                contentLook();
        }

        /// <summary>
        /// Marks the loaded race save, once per (kind, detail) at the least date said; only a change is
        /// logged. Nothing outside a race save.
        /// </summary>
        internal static void NoteSaveMark(string kind, string detail, double ut)
        {
            if (!Armed || string.IsNullOrEmpty(kind) || string.IsNullOrEmpty(detail) || double.IsNaN(ut) || double.IsInfinity(ut))
                return;
            saveMarks = saveMarks ?? new List<SaveMark>();
            int at = saveMarks.FindIndex(m => m.Kind == kind && m.Detail == detail);
            if (at >= 0 && saveMarks[at].UT <= ut)
                return;
            var mark = new SaveMark { Kind = kind, Detail = detail, UT = ut };
            if (at >= 0)
                saveMarks[at] = mark;
            else
                saveMarks.Add(mark);
            ParsekLog.Info(Tag, "Save marked: kind=" + kind + " detail=" + detail + " ut="
                + ut.ToString("R", CultureInfo.InvariantCulture));
        }

        /// <summary>The marks of the loaded race save, by date, then kind, then detail; empty when none.</summary>
        internal static List<SaveMark> SaveMarks()
        {
            var marks = saveMarks != null ? new List<SaveMark>(saveMarks) : new List<SaveMark>();
            marks.Sort((a, b) =>
            {
                int c = a.UT.CompareTo(b.UT);
                if (c == 0)
                    c = string.CompareOrdinal(a.Kind, b.Kind);
                return c != 0 ? c : string.CompareOrdinal(a.Detail, b.Detail);
            });
            return marks;
        }

        /// <summary>
        /// Keeps that a debug button completed a milestone, each (id, date) once. False when nothing was added.
        /// Nothing outside a race save. It writes no log line: one press completes hundreds, and its caller says so once.
        /// </summary>
        internal static bool NoteDebugCompletion(string milestoneId, double ut)
        {
            if (!Armed || string.IsNullOrEmpty(milestoneId) || double.IsNaN(ut) || double.IsInfinity(ut))
                return false;
            debugCompletions = debugCompletions ?? new Dictionary<string, DebugCompletion>(StringComparer.Ordinal);
            string key = ut.ToString("R", CultureInfo.InvariantCulture) + " " + milestoneId;
            if (debugCompletions.ContainsKey(key))
                return false;
            if (debugCompletions.Count >= MaxDebugCompletions)
            {
                ParsekLog.WarnRateLimited(Tag, "debug-completions-full", "Debug completion not kept, the list is full: "
                    + "limit=" + MaxDebugCompletions.ToString(CultureInfo.InvariantCulture) + " id=" + milestoneId);
                return false;
            }
            debugCompletions.Add(key, new DebugCompletion { MilestoneId = milestoneId, UT = ut });
            return true;
        }

        /// <summary>The milestones debug buttons completed in the loaded race save, by date, then id; empty when none.</summary>
        internal static List<DebugCompletion> DebugCompletions()
        {
            var all = debugCompletions != null ? new List<DebugCompletion>(debugCompletions.Values) : new List<DebugCompletion>();
            all.Sort((a, b) =>
            {
                int c = a.UT.CompareTo(b.UT);
                return c != 0 ? c : string.CompareOrdinal(a.MilestoneId, b.MilestoneId);
            });
            return all;
        }

        /// <summary>
        /// Keeps which ship reached a body first, each (id, date) once: the first said stays. Nothing outside a race
        /// save. It writes no log line, because every load says the save's again.
        /// </summary>
        /// <returns>False when nothing was added.</returns>
        internal static bool NoteFlyby(FlybyFact fact)
        {
            if (!Armed || string.IsNullOrEmpty(fact.MilestoneId) || double.IsNaN(fact.UT + fact.CrossedUT) || double.IsInfinity(fact.UT + fact.CrossedUT))
                return false;
            flybys = flybys ?? new Dictionary<string, FlybyFact>(StringComparer.Ordinal);
            string key = fact.UT.ToString("R", CultureInfo.InvariantCulture) + " " + fact.MilestoneId;
            if (flybys.ContainsKey(key))
                return false;
            if (flybys.Count >= MaxFlybys)
            {
                ParsekLog.WarnRateLimited(Tag, "flybys-full", "Fly-by not kept, the list is full: limit="
                    + MaxFlybys.ToString(CultureInfo.InvariantCulture) + " id=" + fact.MilestoneId);
                return false;
            }
            flybys.Add(key, fact);
            return true;
        }

        /// <summary>By date, then id; empty when none.</summary>
        internal static List<FlybyFact> Flybys()
        {
            var all = flybys != null ? new List<FlybyFact>(flybys.Values) : new List<FlybyFact>();
            all.Sort((a, b) =>
            {
                int c = a.UT.CompareTo(b.UT);
                return c != 0 ? c : string.CompareOrdinal(a.MilestoneId, b.MilestoneId);
            });
            return all;
        }

        /// <summary>How many <see cref="SaveMarks"/>, <see cref="DebugCompletions"/> and <see cref="Flybys"/> there are.</summary>
        internal static int KeptCount => (saveMarks?.Count ?? 0) + (debugCompletions?.Count ?? 0) + (flybys?.Count ?? 0);

        private static void ForgetContentDiffers()
        {
            ContentTreeDiffers = false;
            ContentPhysicsDiffers = false;
            ContentPlanetsDiffer = false;
            ContentModsDiffer = false;
            ChangedPartNames = null;
        }

        /// <summary>Forgets what is known of the save itself (the save-scoped reset). What is live stays
        /// live, so the arm that follows the reset marks the save again.</summary>
        internal static void ForgetSaveFacts()
        {
            ForgetContentDiffers();
            TestToolingUsed = false;
            saveMarks = null;
            debugCompletions = null;
            flybys = null;
        }

        /// <summary>The command seam is armed, from now until the game quits.</summary>
        internal static void NoteCommandSeamArmed()
        {
            commandSeamArmed = true;
            NoteTestTooling(CommandSeamTool);
        }

        /// <summary>
        /// A batch of in-game tests starts. It is live while <paramref name="stillRunning"/> answers
        /// true: asked, not told, because a batch whose host scene is unloaded never reaches its end.
        /// </summary>
        internal static void NoteTestBatchStarted(string tool, Func<bool> stillRunning)
        {
            batchTool = tool;
            batchStillRunning = stillRunning;
            NoteTestTooling(tool);
        }

        /// <summary>
        /// The test tools live now, which a recording that starts now carries from its start (design
        /// 7.12); null when there is none.
        /// </summary>
        internal static List<string> LiveTestTooling()
        {
            if (batchStillRunning != null && !batchStillRunning())
            {
                batchTool = null;
                batchStillRunning = null;
            }
            if (!commandSeamArmed && batchStillRunning == null)
                return null;
            var live = new List<string>();
            if (commandSeamArmed)
                live.Add(CommandSeamTool);
            if (batchStillRunning != null)
                live.Add(batchTool);
            return live;
        }

        /// <summary>Everything but the switch, which a test sets through
        /// <see cref="ArmForLoadedSave"/> as the loads do.</summary>
        internal static void ResetForTesting()
        {
            commandSeamArmed = false;
            batchTool = null;
            batchStillRunning = null;
            ForgetSaveFacts();
        }
    }
}
