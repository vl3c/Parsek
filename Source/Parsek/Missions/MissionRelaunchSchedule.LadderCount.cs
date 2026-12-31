using System;

namespace Parsek
{
    // How often a chain launches, to choose between two ways to time a flight.
    internal sealed partial class MissionRelaunchSchedule
    {
        // A chain that parks is searched on for at most as many stretches.
        private const int StretchesCounted = 64;

        /// <summary>How many of the launches up to <paramref name="untilUT"/> meet every station the flight docks with, at most
        /// <paramref name="most"/>; <paramref name="lastUT"/> is the last of them, NaN for none.</summary>
        internal int CountLaunchesThatMeetAll(double untilUT, int most, out double lastUT)
        {
            lastUT = double.NaN;
            int count = 0, stretches = 0;
            double ut = floorUT - 1.0;
            while (count < most && ut < untilUT)
            {
                if (!TryGetLadderLaunchAfter(ut, out LadderLaunch launch))
                {
                    if (!LadderIsParked || ++stretches > StretchesCounted)
                        break;
                    ut = Math.Max(ut, ladderSearchFromUT);
                    continue;
                }
                if (launch.LaunchUT > untilUT)
                    break;
                ut = launch.LaunchUT;
                if (!LadderMeetsAll(launch))
                    continue;
                count++;
                lastUT = ut;
            }
            return count;
        }

        private bool LadderMeetsAll(in LadderLaunch launch)
        {
            foreach (StationLadderStrict s in ladder.Strict)
            {
                double error = s.Role == StationRole.Return ? launch.ReturnErrorSeconds
                    : s.Role == StationRole.Next ? launch.NextErrorSeconds : launch.DestinationErrorSeconds;
                if (!(Math.Abs(error) <= s.ToleranceSeconds))
                    return false;
            }
            for (int leg = 0; leg < ladder.FurtherLegs.Length; leg++)
                if (!(Math.Abs(LadderFurtherError(launch, leg)) <= ladder.FurtherLegs[leg].Station.ToleranceSeconds))
                    return false;
            return true;
        }
    }
}
