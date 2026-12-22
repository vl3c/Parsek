using System.Collections;
using UnityEngine;

namespace Parsek.InGameTests.Spikes
{
    /// <summary>
    /// S4b entry points, one category per lane step (RunTests category=...). Each skips unless
    /// PARSEK_SPIKE names S4b, so the categories are harmless in an ordinary batch.
    /// </summary>
    public class SpikeS4MoveTests
    {
        private static void Armed()
        {
            if (!SpikeHost.IsArmed(SpikeS4Move.Id)) InGameAssert.Skip("PARSEK_SPIKE does not name S4b");
        }

        private static void Arm(int index)
        {
            Armed();
            if (index > SpikeS4Move.Sites.Length) InGameAssert.Skip("no site " + index);
            SpikeS4Move.Wanted = index == 0 ? SpikeS4Math.Stock : SpikeS4Move.Sites[index - 1];
            ParsekLog.Info(SpikeS4Move.Tag, "wanted " + SpikeS4Move.Wanted.Label + ", applied at the next scene request");
        }

        [InGameTest(Category = "SpikeS4bBaseline", Scene = GameScenes.SPACECENTER,
            Description = "Spike S4b: reads the stock KSC (positions, heights, camera, ids) before any move")]
        public IEnumerator CaptureStock()
        {
            Armed();
            // First, so the per-frame terrain counter knows which city to count during the wait.
            SpikeS4Move.Capture();
            yield return new WaitForSecondsRealtime(6f);
            InGameAssert.IsTrue(SpikeS4MoveChecks.CaptureBaseline() != null, "stock KSC not captured, see [Spike.S4b]");
        }

        [InGameTest(Category = "SpikeS4bArmStock", Description = "Spike S4b: the next scene restores the stock KSC")]
        public void ArmStock() => Arm(0);

        [InGameTest(Category = "SpikeS4bArmSite1", Description = "Spike S4b: the next scene moves the KSC to site 1")]
        public void ArmSite1() => Arm(1);

        [InGameTest(Category = "SpikeS4bArmSite2", Description = "Spike S4b: the next scene moves the KSC to site 2")]
        public void ArmSite2() => Arm(2);

        [InGameTest(Category = "SpikeS4bArmSite3", Description = "Spike S4b: the next scene moves the KSC to site 3")]
        public void ArmSite3() => Arm(3);

        [InGameTest(Category = "SpikeS4bLiveSite1", Scene = GameScenes.SPACECENTER,
            Description = "Spike S4b: moves the KSC to site 1 inside the loaded Space Center")]
        public IEnumerator LiveSite1()
        {
            Armed();
            InGameAssert.IsTrue(SpikeS4Move.MoveLive(SpikeS4Move.Sites[0]), "live move did not run");
            yield return new WaitForSecondsRealtime(4f);
        }

        [InGameTest(Category = "SpikeS4bLiveStock", Scene = GameScenes.SPACECENTER,
            Description = "Spike S4b: restores the stock KSC inside the loaded Space Center")]
        public IEnumerator LiveStock()
        {
            Armed();
            InGameAssert.IsTrue(SpikeS4Move.MoveLive(SpikeS4Math.Stock), "live restore did not run");
            yield return new WaitForSecondsRealtime(4f);
        }

        [InGameTest(Category = "SpikeS4bCheck", Scene = GameScenes.SPACECENTER,
            Description = "Spike S4b: measures the Space Center as it is now against the stock baseline")]
        public IEnumerator CheckSpaceCenter()
        {
            Armed();
            return SpikeS4MoveChecks.CheckSpaceCenter();
        }

        [InGameTest(Category = "SpikeS4bClick", Scene = GameScenes.SPACECENTER,
            Description = "Spike S4b: left-clicks the launch pad and the runway")]
        public IEnumerator ClickLaunchFacilities()
        {
            Armed();
            return SpikeS4MoveChecks.ClickLaunchFacilities();
        }

        [InGameTest(Category = "SpikeS4bFlight60", Scene = GameScenes.FLIGHT,
            Description = "Spike S4b: the launched vessel stands on the spawn point and stays whole for 60 s")]
        public IEnumerator FlightSixtySeconds()
        {
            Armed();
            return SpikeS4MoveChecks.CheckSpawn(60f);
        }

        [InGameTest(Category = "SpikeS4bFlight10", Scene = GameScenes.FLIGHT,
            Description = "Spike S4b: the same launch check for 10 s (stock comparison, sites 2 and 3)")]
        public IEnumerator FlightTenSeconds()
        {
            Armed();
            return SpikeS4MoveChecks.CheckSpawn(10f);
        }
    }
}
