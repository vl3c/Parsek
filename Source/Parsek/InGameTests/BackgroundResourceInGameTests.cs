using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The mod Background Resource Processing and the tanks of an unloaded ship (todo
    /// BACKGROUND-RESOURCE-PROCESSING): a supply route reads what the ship holds now, and what it
    /// takes stays taken when the mod goes on producing. Lane PP-130 flies it with an unloaded
    /// rover whose drills run.
    /// </summary>
    public class BackgroundResourceInGameTests
    {
        private const string Ore = "Ore";
        private const float ProduceSeconds = 4f;
        /// <summary>Far below what the rover's drills make in <see cref="ProduceSeconds"/>, far
        /// above the rounding of the sums.</summary>
        private const double MinProduced = 1e-5;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private static double SavedOre(Vessel v)
        {
            double sum = 0.0;
            foreach (ProtoPartSnapshot part in v.protoVessel.protoPartSnapshots)
                foreach (ProtoPartResourceSnapshot r in part.resources)
                    if (r.resourceName == Ore) sum += r.amount;
            return sum;
        }

        private static double RouteReads(Vessel v)
        {
            return new LiveOriginCargoProbe(v, false).ProbeResourceStored(Ore);
        }

        private static Vessel RequireOreShip()
        {
            if (!BackgroundResourceBridge.Available) InGameAssert.Skip("Background Resource Processing is not installed");
            foreach (Vessel v in FlightGlobals.Vessels)
                if (v != null && !v.loaded && v.protoVessel != null
                    && !GhostMapPresence.IsGhostOrDroneVessel(v.persistentId) && SavedOre(v) > 0.0)
                    return v;
            InGameAssert.Skip("no unloaded ship holds Ore; needs one whose drills run");
            return null;
        }

        private static IEnumerator Produce()
        {
            double until = Planetarium.GetUniversalTime() + ProduceSeconds;
            float deadline = Time.realtimeSinceStartup + 10f * ProduceSeconds;
            while (Planetarium.GetUniversalTime() < until)
            {
                InGameAssert.IsTrue(Time.realtimeSinceStartup < deadline, "game time does not run");
                yield return null;
            }
        }

        [InGameTest(Category = "BackgroundResources", Scene = GameScenes.FLIGHT,
            Description = "Background Resource Processing: a supply route reads the Ore an unloaded miner holds now, not at its last saved change, and Ore it takes stays taken while the drills go on")]
        public IEnumerator RouteReadsAndTakesFromAnUnloadedMiner()
        {
            Vessel miner = RequireOreShip();
            double first = RouteReads(miner);
            IEnumerator wait = Produce();
            while (wait.MoveNext()) yield return wait.Current;

            double saved = SavedOre(miner);
            double now = RouteReads(miner);
            InGameAssert.IsTrue(now > first + MinProduced, string.Format(IC,
                "the route does not see what the drills made: first={0:R} saved={1:R} now={2:R}", first, saved, now));
            InGameAssert.ApproxEqual(now, RouteReads(miner), 1e-9, "a second read in the same tick changes the tanks");

            List<KeyValuePair<ProtoPartResourceSnapshot, double>> before = OreTanks(miner);
            try
            {
                // Full tanks: the drills rest, and what a route takes must set them going again.
                foreach (KeyValuePair<ProtoPartResourceSnapshot, double> tank in before) tank.Key.amount = tank.Key.maxAmount;
                BackgroundResourceBridge.NoteTanksChanged(miner, nameof(BackgroundResourceInGameTests));
                wait = Produce();
                while (wait.MoveNext()) yield return wait.Current;
                double full = RouteReads(miner);

                double take = full / 2.0;
                var plan = new OriginDebitPlan(new List<OriginDebitLine> { new OriginDebitLine(Ore, take, full) }, false);
                var writer = new LiveOriginDebitWriters("ingame-background", miner, plan, false);
                writer.WriteResourceDebit(Ore, take);
                double taken = writer.ReadActualDebited(Ore);
                double left = RouteReads(miner);
                InGameAssert.ApproxEqual(take, taken, 1e-6, "the route did not take what it asked for");
                InGameAssert.ApproxEqual(full - take, left, 1e-6, "the tanks do not hold what the route left");

                wait = Produce();
                while (wait.MoveNext()) yield return wait.Current;
                double after = RouteReads(miner);
                InGameAssert.IsTrue(after > left + MinProduced && after < full - take / 2.0, string.Format(IC,
                    "after the route took {0:R} of {1:R} the tanks went from {2:R} to {3:R}", take, full, left, after));
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "Background miner: pid={0} first={1:F5} saved={2:F5} now={3:F5} full={4:F5} taken={5:F5} after={6:F5}",
                    miner.persistentId, first, saved, now, full, taken, after));
            }
            finally
            {
                RouteReads(miner);
                foreach (KeyValuePair<ProtoPartResourceSnapshot, double> tank in before) tank.Key.amount = tank.Value;
                BackgroundResourceBridge.NoteTanksChanged(miner, nameof(BackgroundResourceInGameTests));
            }
        }

        private static List<KeyValuePair<ProtoPartResourceSnapshot, double>> OreTanks(Vessel v)
        {
            var tanks = new List<KeyValuePair<ProtoPartResourceSnapshot, double>>();
            foreach (ProtoPartSnapshot part in v.protoVessel.protoPartSnapshots)
                foreach (ProtoPartResourceSnapshot r in part.resources)
                    if (r.resourceName == Ore)
                        tanks.Add(new KeyValuePair<ProtoPartResourceSnapshot, double>(r, r.amount));
            return tanks;
        }
    }
}
