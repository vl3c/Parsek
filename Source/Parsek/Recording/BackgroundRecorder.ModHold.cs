using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// A background ship Physics Range Extender lifts and sets down (<see cref="BorrowedFocus"/>):
    /// its recording stands still meanwhile and goes on when the mod lets go of it, so the replay
    /// shows a parked ship and not a jump into the air.
    /// </summary>
    internal partial class BackgroundRecorder
    {
        /// <summary>
        /// True for a held ship: a rails change now would store the lifted place as the parked one.
        /// </summary>
        private static bool SkipRailsChangeWhileHeldByMod(uint pid, string change)
        {
            if (!BorrowedFocus.IsHeldByMod(pid)) return false;
            ParsekLog.VerboseRateLimited("BgRecorder", "mod-hold-rails|" + pid.ToString(CultureInfo.InvariantCulture),
                $"Ship held by a mod, {change} left out until it lets go: pid={pid}", 5.0);
            return true;
        }

        /// <summary>What <see cref="ResumeAfterModHold"/> has to catch up on.</summary>
        internal enum ModHoldCatchUp
        {
            None,
            GoOnRails,
            GoOffRails,
        }

        /// <summary>
        /// Pure: the rails change the recorder left out during the hold.
        /// <paramref name="hasLoadedState"/>: the recorder still samples it as a ship in physics.
        /// </summary>
        internal static ModHoldCatchUp DecideModHoldCatchUp(bool packed, bool hasLoadedState)
        {
            if (packed) return hasLoadedState ? ModHoldCatchUp.GoOnRails : ModHoldCatchUp.None;
            return hasLoadedState ? ModHoldCatchUp.None : ModHoldCatchUp.GoOffRails;
        }

        /// <summary>The mod let go of the ship: catch up on a rails change it caused.</summary>
        internal void ResumeAfterModHold(uint pid)
        {
            if (tree == null || !tree.BackgroundMap.ContainsKey(pid)) return;
            Vessel v = FlightRecorder.FindVesselByPid(pid);
            if (v == null) return;
            ModHoldCatchUp catchUp = DecideModHoldCatchUp(v.packed, loadedStates.ContainsKey(pid));
            ParsekLog.Info("BgRecorder",
                $"Ship let go by a mod: pid={pid} packed={v.packed} situation={v.situation} catchUp={catchUp}");
            if (catchUp == ModHoldCatchUp.GoOnRails) OnBackgroundVesselGoOnRails(v);
            else if (catchUp == ModHoldCatchUp.GoOffRails) OnBackgroundVesselGoOffRails(v);
        }
    }
}
