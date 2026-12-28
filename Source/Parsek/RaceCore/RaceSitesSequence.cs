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
        /// <summary>What the home world is like while no race's sites stand on it.</summary>
        KerbinReading ReadKerbin();

        /// <summary>Lays the flat ground of every given site.</summary>
        string AddGround(IReadOnlyList<SiteRow> sites);
        void RemoveGround();

        /// <summary>Stands the working space center at <paramref name="home"/>, one of the sites
        /// other than the stock one.</summary>
        string MoveHome(SiteRow home);
        void MoveHomeBack();

        /// <summary>Stands scenery at every given site, the space center being at
        /// <paramref name="home"/>.</summary>
        string BuildCopies(SiteRow home, IReadOnlyList<SiteRow> sites);
        void DestroyCopies();

        /// <summary>Lowers the Space Center's camera; false while there is none to lower.</summary>
        bool LowerCamera(double meters);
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
        internal const string StepMoveHome = "move-home";
        internal const string StepMoveHomeBack = "move-home-back";
        internal const string StepBuildCopies = "build-copies";
        internal const string StepDestroyCopies = "destroy-copies";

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
            IReadOnlyList<SiteRow> rows = SiteTable.Get(wanted.SiteTableId);
            SiteRow home = rows[wanted.HomeSlot];
            var sites = new List<SiteRow>();
            var others = new List<SiteRow>();
            foreach (SiteRow row in rows)
            {
                // Site 0 stands on stock's own ground, which is never touched.
                if (row.SiteSlot != 0)
                    sites.Add(row);
                if (row != home)
                    others.Add(row);
            }

            string step = StepAddGround;
            string reason = Try(() => world.AddGround(sites));
            if (reason == null && home.SiteSlot != 0)
            {
                step = StepMoveHome;
                reason = Try(() => world.MoveHome(home));
            }
            if (reason == null)
            {
                step = StepBuildCopies;
                reason = Try(() => world.BuildCopies(home, others));
            }
            if (reason == null)
                return new SitesOutcome(wanted, null, null);
            Restore(world);
            return new SitesOutcome(SitesState.Stock, step, reason);
        }

        private static SitesOutcome Restore(IRaceSitesWorld world)
        {
            // What stands on the ground leaves before the ground does. Each step runs whatever the others did.
            string copies = Try(() => { world.DestroyCopies(); return null; });
            string back = Try(() => { world.MoveHomeBack(); return null; });
            string ground = Try(() => { world.RemoveGround(); return null; });
            return new SitesOutcome(SitesState.Stock,
                copies != null ? StepDestroyCopies : back != null ? StepMoveHomeBack : ground != null ? StepRemoveGround : null,
                copies ?? back ?? ground);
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
