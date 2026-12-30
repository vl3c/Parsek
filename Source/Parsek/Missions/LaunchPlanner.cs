using System.Text;

namespace Parsek
{
    /// <summary>
    /// Decides when a looped mission or a supply route launches: the first method of the table
    /// (<see cref="MissionLoopUnitBuilder.LaunchMethods"/>) that is for the flight times it, and a
    /// flight no method is for repeats as recorded. One table for loops and routes; what differs
    /// between them is a <see cref="LaunchSettings"/> value.
    /// </summary>
    internal static class LaunchPlanner
    {
        private const double LogSeconds = 60.0;

        /// <summary>
        /// The launches of <paramref name="request"/>: <paramref name="asRecorded"/> filled in by the
        /// method that applies, or as it is when none does. Every method writes to a copy of its own,
        /// so a refusal leaves nothing behind. <paramref name="log"/> writes one line naming the method
        /// and why those before it refused.
        /// </summary>
        internal static LaunchPlan Choose(
            LaunchMethod[] methods, in LaunchPlanRequest request, LaunchPlan asRecorded, bool log)
        {
            StringBuilder refused = log ? new StringBuilder() : null;
            for (int i = 0; i < methods.Length; i++)
            {
                LaunchPlan launch = asRecorded.Copy();
                string refusal = methods[i].Apply(request, launch);
                if (refusal == null)
                {
                    if (log)
                        LogChoice(request.Mission, methods[i].Name, refused.ToString());
                    launch.Method = methods[i].Name;
                    return launch;
                }
                if (log)
                    refused.Append(refused.Length > 0 ? "; " : "").Append(methods[i].Name).Append(": ").Append(refusal);
            }
            if (log)
                LogChoice(request.Mission, "none", refused.ToString());
            return asRecorded;
        }

        // A changed method or reason prints at once: both are in the key.
        private static void LogChoice(Mission mission, string method, string refused)
        {
            ParsekLog.InfoRateLimited("Mission", "launch-plan|" + mission.Id + "|" + method + "|" + refused,
                $"Launch plan: mission='{mission.Name}' method={method} refused=[{refused}]", LogSeconds);
        }
    }
}
