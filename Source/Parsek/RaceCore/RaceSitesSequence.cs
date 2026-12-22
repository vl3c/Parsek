using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What <see cref="RaceSitesSequence"/> does to Kerbin, step by step. A step that can fail
    /// returns why, or null; its undo takes away whatever the step left, a half-done one included,
    /// and does nothing when nothing is there.
    /// </summary>
    internal interface IRaceSitesWorld
    {
        /// <summary>Lays the flat ground of every given site.</summary>
        string AddGround(IReadOnlyList<SiteRow> sites);
        void RemoveGround();
    }

    /// <summary>What stands after a sequence ran, and what went wrong.</summary>
    internal readonly struct SitesOutcome
    {
        internal readonly SitesState Standing;

        /// <summary>The step that failed; null when all went well.</summary>
        internal readonly string FailedStep;
        internal readonly string Reason;

        internal SitesOutcome(SitesState standing, string failedStep, string reason)
        {
            Standing = standing;
            FailedStep = failedStep;
            Reason = reason;
        }
    }

    /// <summary>
    /// Carries out a decision of <see cref="RaceSitesPlan"/>: all of it, or stock Kerbin. Apply and
    /// restore are each other's inverse, and apply always starts from stock.
    /// </summary>
    internal static class RaceSitesSequence
    {
        internal const string StepAddGround = "add-ground";
        internal const string StepRemoveGround = "remove-ground";

        internal static SitesOutcome Run(SitesDecision decision, IRaceSitesWorld world)
        {
            SitesOutcome restored = new SitesOutcome(SitesState.Stock, null, null);
            if (decision.Action == SitesAction.Restore || decision.Action == SitesAction.RestoreThenApply)
                restored = Restore(world);
            if (decision.Action == SitesAction.Restore || restored.FailedStep != null)
                return restored;
            return Apply(decision.Result, world);
        }

        private static SitesOutcome Apply(SitesState wanted, IRaceSitesWorld world)
        {
            var sites = new List<SiteRow>();
            foreach (SiteRow row in SiteTable.Get(wanted.SiteTableId))
                // Site 0 stands on stock's own ground, which is never touched.
                if (row.Slot != 0)
                    sites.Add(row);

            string reason = Try(() => world.AddGround(sites));
            if (reason == null)
                return new SitesOutcome(wanted, null, null);
            Restore(world);
            return new SitesOutcome(SitesState.Stock, StepAddGround, reason);
        }

        private static SitesOutcome Restore(IRaceSitesWorld world)
        {
            string reason = Try(() => { world.RemoveGround(); return null; });
            return new SitesOutcome(SitesState.Stock, reason == null ? null : StepRemoveGround, reason);
        }

        // A throw here would end the scene request's handler, and the race gate's work after it.
        private static string Try(Func<string> step)
        {
            try
            {
                return step();
            }
            catch (Exception e)
            {
                return e.GetType().Name + ": " + e.Message;
            }
        }
    }
}
