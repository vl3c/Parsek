using System.Collections.Generic;

namespace Parsek
{
    public partial class FlightRecorder
    {
        private readonly CheatOptionsWatch cheatOptions = new CheatOptionsWatch();

        /// <summary>
        /// Once a second of real time, so that a switch pressed in a paused game is seen too: which cheat switches
        /// are on, and whether the physics settings are still the race's (plan R3E-09). Nothing outside a race save.
        /// </summary>
        internal void TickToolLook(double realTime)
        {
            if (FactCapture.Armed && IsRecording && cheatOptions.IsDue(realTime))
                LookAtTools(cheatOptions.Look(), Planetarium.GetUniversalTime());
        }

        /// <summary>The first look of a recording.</summary>
        private void BeginToolLooks(double startUT)
        {
            if (FactCapture.Armed && IsRecording)
                LookAtTools(cheatOptions.Begin(), startUT);
        }

        /// <summary>The last look of a recording: what was switched on since the one before is still part of it.</summary>
        private void EndToolLooks(double stopUT)
        {
            if (FactCapture.Armed && IsRecording)
                LookAtTools(cheatOptions.Look(), stopUT);
        }

        private void LookAtTools(List<KeyValuePair<ToolKind, string>> used, double ut)
        {
            foreach (KeyValuePair<ToolKind, string> tool in used)
                NoteToolUse(tool.Key, tool.Value, ut);
            FactCapture.LookAtContentAgain();
            NoteContentDiffers(ut);
        }

        private void NoteContentDiffers(double ut)
        {
            if (FactCapture.ContentTreeDiffers)
                NoteToolUse(ToolKind.ContentDiffers, ToolUseDecision.TreeDetail, ut);
            if (FactCapture.ContentPhysicsDiffers)
                NoteToolUse(ToolKind.ContentDiffers, ToolUseDecision.PhysicsDetail, ut);
            if (FactCapture.ContentPlanetsDiffer)
                NoteToolUse(ToolKind.ContentDiffers, ToolUseDecision.PlanetsDetail, ut);
            if (FactCapture.ContentModsDiffer)
                NoteToolUse(ToolKind.ContentDiffers, ToolUseDecision.ModsDetail, ut);
        }

        /// <summary>
        /// Stock's settings window opened or closed. The look before it opens is the last one at which a changed
        /// setting is a debug tool's doing.
        /// </summary>
        internal void NoteSettingsWindow(bool open)
        {
            if (!FactCapture.Armed || !IsRecording)
                return;
            if (open)
                LookAtTools(cheatOptions.Look(), Planetarium.GetUniversalTime());
            cheatOptions.NoteSettingsWindow(open);
        }
    }
}
