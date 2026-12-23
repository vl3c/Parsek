using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The buttons and commands of KSP's debug menu that mark a race flight or its save (multiplayer design 7.12,
    /// plan R3E-09). <c>DebugActionPatches</c> tells it that one is pressed; nothing here goes by what the button
    /// calls, because the Mission Builder calls the same methods (spike S9).
    ///
    /// <para>A press marks the flight that is being recorded. With none, one that adds technology, facilities,
    /// experience or progress marks the save. What a press adds in funds, science or reputation needs nothing here:
    /// its ledger row says so (<c>RaceExportSource</c>).</para>
    /// </summary>
    internal static class DebugActions
    {
        internal const string MaxTech = "max-tech", MaxFacilities = "max-facilities", MaxExperience = "max-xp",
            MaxProgression = "max-progression", ConsoleAll = "console-b4d455", Repair = "repair", CreateKerbal = "create-kerbal",
            PhysicsLoad = "physics-load", ObjectThrower = "object-thrower", HeatGeneration = "heat-generation";

        /// <summary>So many ids are named in the line of a press.</summary>
        private const int IdsNamed = 4;

        /// <summary>The object thrower was armed, and the heat of drills and converters switched off, by a press.
        /// KSP keeps both until it is closed or they are pressed again, through every load.</summary>
        internal static bool ThrowerArmed { get; private set; }
        internal static bool HeatOff { get; private set; }

        private static string running;
        private static int depth;
        private static int completed;
        private static readonly List<string> firstIds = new List<string>();

        /// <summary>Pure: a press of it while no flight is recorded marks the save.</summary>
        internal static bool MarksSave(string action)
        {
            return action == MaxTech || action == MaxFacilities || action == MaxExperience || action == MaxProgression || action == ConsoleAll;
        }

        /// <summary>A button's handler starts. The outermost one names what happens inside.</summary>
        internal static void Enter(string action)
        {
            if (depth++ > 0)
                return;
            running = action;
            completed = 0;
            firstIds.Clear();
        }

        /// <summary>The handler that <see cref="Enter"/> announced is done.</summary>
        /// <param name="mark">What it did, by the name that marks; null when it did nothing.</param>
        internal static void Exit(string mark, double ut)
        {
            if (depth == 0 || --depth > 0)
                return;
            string action = running;
            running = null;
            if (completed > 0)
                ParsekLog.Info(FactCapture.Tag, "Milestones completed by a debug button: action=" + action
                    + " count=" + completed.ToString(CultureInfo.InvariantCulture) + " ut=" + ut.ToString("R", CultureInfo.InvariantCulture)
                    + " first=" + string.Join(",", firstIds));
            if (mark != null)
                Note(mark, ut);
        }

        /// <summary>A debug tool was used: on the flight that is being recorded, else on the save when it <see cref="MarksSave"/>.</summary>
        internal static void Note(string action, double ut)
        {
            if (!FactCapture.Armed)
                return;
            FlightRecorder recorder = Patches.PhysicsFramePatch.ActiveRecorder;
            if (recorder != null && recorder.IsRecording)
                recorder.NoteToolUse(ToolKind.DebugAction, action, ut);
            else if (MarksSave(action))
                FactCapture.NoteSaveMark(FactCapture.DebugProgression, action, ut);
            else
                ParsekLog.Verbose(FactCapture.Tag, "Debug action outside a flight, no mark: action=" + action);
        }

        /// <summary>
        /// KSP's debug menu completes a milestone that was not complete yet (<c>ProgressNode.CheatComplete</c>). In a
        /// flight or not: no flight reached it.
        /// </summary>
        internal static void NoteCompletion(string milestoneId, double ut)
        {
            if (!FactCapture.NoteDebugCompletion(milestoneId, ut))
                return;
            if (depth == 0)
            {
                ParsekLog.Info(FactCapture.Tag, "Milestone completed by KSP's cheat method, with no debug button seen: id=" + milestoneId
                    + " ut=" + ut.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            completed++;
            if (firstIds.Count < IdsNamed)
                firstIds.Add(milestoneId);
        }

        internal static void NoteThrower(bool armed, double ut)
        {
            ThrowerArmed = armed;
            if (armed)
                Note(ObjectThrower, ut);
        }

        internal static void NoteHeatSwitch(bool on, double ut)
        {
            HeatOff = !on;
            if (HeatOff)
                Note(HeatGeneration, ut);
        }

        /// <summary>The practice is over and the heat is as it was before it (<see cref="CheatSwitchMemory"/>).</summary>
        internal static void ForgetHeatPress(bool wasOff)
        {
            HeatOff = wasOff;
        }

        /// <summary>The tools a press left on, which a recording that starts now carries from its start.</summary>
        internal static List<string> LeftOn()
        {
            var on = new List<string>();
            if (ThrowerArmed)
                on.Add(ObjectThrower);
            if (HeatOff)
                on.Add(HeatGeneration);
            return on;
        }

        internal static void ResetForTesting()
        {
            ThrowerArmed = HeatOff = false;
            running = null;
            depth = 0;
        }
    }
}
