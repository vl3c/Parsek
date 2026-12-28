using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    // The waits after the first dock of a route's running and announced ladder launch
    // (docs/dev/plans/plan-one-wait-schedule.md section 5), and their circling before it
    // (docs/dev/plans/plan-route-catch-up-hop.md section 6).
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
                if (waits[i].Turned)
                    child.AddValue("turned", bool.TrueString);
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
                waits.Add(new LadderWait { Kind = parsed, AtUT = at, Steps = steps, StepSeconds = step, Turned = bool.TryParse(child.GetValue("turned"), out bool turned) && turned });
            }
            return waits?.ToArray();
        }

        private static void WriteLadderCircling(ConfigNode node, string of, LadderCircling circling)
        {
            if (circling == null)
                return;
            var ic = CultureInfo.InvariantCulture;
            ConfigNode child = node.AddNode(LadderCircleNode);
            child.AddValue("of", of);
            child.AddValue("at", circling.AtUT.ToString("R", ic));
            child.AddValue("laps", circling.Laps.ToString(ic));
            child.AddValue("lap", circling.LapSeconds.ToString("R", ic));
            child.AddValue("dv", circling.DeltaV.ToString("R", ic));
        }

        // Null for none and for one that does not read: rung 3 without it is a half-written point.
        private static LadderCircling ReadLadderCircling(ConfigNode node, string of)
        {
            var ic = CultureInfo.InvariantCulture;
            foreach (ConfigNode child in node.GetNodes(LadderCircleNode))
            {
                if (!string.Equals(child.GetValue("of"), of, StringComparison.Ordinal))
                    continue;
                if (double.TryParse(child.GetValue("at"), NumberStyles.Float, ic, out double at)
                    && long.TryParse(child.GetValue("laps"), NumberStyles.Integer, ic, out long laps)
                    && double.TryParse(child.GetValue("lap"), NumberStyles.Float, ic, out double lap)
                    && LadderCircling.IsValid(at, laps, lap))
                {
                    // Only a log reads the fuel.
                    double.TryParse(child.GetValue("dv"), NumberStyles.Float, ic, out double dv);
                    return new LadderCircling(at, laps, lap, dv);
                }
                ParsekLog.Warn(Tag, "Route ladder circling not read: of=" + of + " at=" + (child.GetValue("at") ?? "-")
                    + " laps=" + (child.GetValue("laps") ?? "-") + " lap=" + (child.GetValue("lap") ?? "-")
                    + "; that launch is dropped");
            }
            return null;
        }
    }
}
