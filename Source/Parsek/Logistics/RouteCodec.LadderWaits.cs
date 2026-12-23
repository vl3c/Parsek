using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    // The waits after the first dock of a route's running and announced ladder launch
    // (docs/dev/plans/plan-one-wait-schedule.md section 5).
    internal static partial class RouteCodec
    {
        private static void WriteLadderWaits(ConfigNode node, string of, LadderWait[] waits)
        {
            var ic = CultureInfo.InvariantCulture;
            for (int i = 0; waits != null && i < waits.Length; i++)
            {
                ConfigNode child = node.AddNode(LadderWaitNode);
                child.AddValue("of", of);
                child.AddValue("kind", waits[i].Kind.ToString());
                child.AddValue("at", waits[i].AtUT.ToString("R", ic));
                child.AddValue("steps", waits[i].Steps.ToString(ic));
                child.AddValue("step", waits[i].StepSeconds.ToString("R", ic));
            }
        }

        // Null for none. A wait that does not read is left out: its place is flown as recorded.
        private static LadderWait[] ReadLadderWaits(ConfigNode node, string of)
        {
            var ic = CultureInfo.InvariantCulture;
            List<LadderWait> waits = null;
            foreach (ConfigNode child in node.GetNodes(LadderWaitNode))
            {
                if (!string.Equals(child.GetValue("of"), of, StringComparison.Ordinal))
                    continue;
                string kind = child.GetValue("kind");
                if (!Enum.TryParse(kind, out WaitKind parsed) || !Enum.IsDefined(typeof(WaitKind), parsed)
                    || !double.TryParse(child.GetValue("at"), NumberStyles.Float, ic, out double at)
                    || !long.TryParse(child.GetValue("steps"), NumberStyles.Integer, ic, out long steps) || steps == 0
                    || !double.TryParse(child.GetValue("step"), NumberStyles.Float, ic, out double step))
                {
                    ParsekLog.Warn(Tag, "Route ladder wait not read: of=" + of + " kind=" + (kind ?? "-")
                        + " at=" + (child.GetValue("at") ?? "-") + " steps=" + (child.GetValue("steps") ?? "-")
                        + "; that place is flown as recorded");
                    continue;
                }
                waits = waits ?? new List<LadderWait>();
                waits.Add(new LadderWait { Kind = parsed, AtUT = at, Steps = steps, StepSeconds = step });
            }
            return waits?.ToArray();
        }
    }
}
