using System;
using System.Collections.Generic;
using System.Reflection;
using Parsek.Patches;
using Xunit;

// The members of the mod Kerbal Alarm Clock 3.14.2.7 that Parsek reads, by its names and access.
// Another namespace than the mod's, so that a lookup by the mod's name still finds nothing here.
namespace KerbalAlarmClockShape
{
    internal class Extended
    {
        internal virtual void RepeatingWorker()
        {
        }
    }

    internal class Clock : Extended
    {
        internal static Vessel vesselToJumpTo = null;

        internal override void RepeatingWorker()
        {
        }

        private bool JumpToVessel(Vessel vTarget) => vTarget != null;
    }

    internal class ChangedClock : Extended
    {
        internal static string vesselToJumpTo = null;

        private void JumpToVessel(Vessel vTarget)
        {
        }
    }
}

namespace Parsek.Tests
{
    /// <summary>
    /// Kerbal Alarm Clock's "Jump to Ship" button takes Parsek's switch rules (todo
    /// KAC-JUMP-TO-SHIP-SKIPS-GATES): the members found by name and the order of the patches'
    /// steps. The route in flight is <c>KerbalEngineerSwitch.Decide</c>
    /// (<see cref="KerbalEngineerSwitchPatchTests"/>), the ghost strip outside it is pinned in
    /// <see cref="TrackingStationGhostRowAndAlarmTests"/>.
    /// </summary>
    [Collection("Sequential")]
    public class KerbalAlarmClockSwitchPatchTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public KerbalAlarmClockSwitchPatchTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ReFlySwitchGate.ResetForTesting();
        }

        public void Dispose()
        {
            ReFlySwitchGate.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        [Fact]
        public void Members_AreFoundByName()
        {
            Type clock = typeof(KerbalAlarmClockShape.Clock);
            Assert.NotNull(KerbalAlarmClockSwitch.ResolvePending(clock));
            Assert.Equal(clock, KerbalAlarmClockSwitch.ResolveWorker(clock).DeclaringType);
            Assert.NotNull(KerbalAlarmClockSwitch.ResolveJump(clock));
        }

        [Fact]
        public void AnotherShape_IsNotRead()
        {
            // catches: a patch put on the base worker, which every addon of the mod runs.
            Type changed = typeof(KerbalAlarmClockShape.ChangedClock);
            Assert.Null(KerbalAlarmClockSwitch.ResolvePending(changed));
            Assert.Null(KerbalAlarmClockSwitch.ResolveWorker(changed));
            Assert.Null(KerbalAlarmClockSwitch.ResolveJump(changed));
            Assert.Null(KerbalAlarmClockSwitch.ResolvePending(null));
            Assert.Null(KerbalAlarmClockSwitch.ResolveWorker(null));
            Assert.Null(KerbalAlarmClockSwitch.ResolveJump(null));
        }

        [Fact]
        public void ReFlyRefusal_NamesTheButton()
        {
            ReFlySwitchGate.LiveSessionProviderForTesting = () => new ReFlySwitchGate.LiveSession
            {
                Marker = new ReFlySessionMarker { SessionId = "sess-1" },
            };
            AlarmJumpSwitchPatch.JumpDecision decision = AlarmJumpSwitchPatch.DecideLive(300u, true, null, false, true,
                ReFlySwitchGate.PathKerbalAlarmClock, KerbalAlarmClockSwitch.Label, out _);
            Assert.Equal(AlarmJumpSwitchPatch.JumpDecision.RefuseReFly, decision);
            Assert.Contains(logLines, l => l.Contains("[ReFlySession]")
                && l.Contains("Switch refused sess=sess-1 path=kerbalAlarmClock target=300 "));
        }

        // catches: the stored ship left standing after the gates took or refused the switch (the
        // mod would then switch in the same run), also when a gate throws.
        [Fact]
        public void FlightPrefix_GatesThenDrops()
        {
            string prefix = FarWatchSource.Body(Patches(), "static void Prefix(out Guid __state)");
            int gates = prefix.IndexOf("PrepareOwnedVesselSwitch(", StringComparison.Ordinal);
            int final = prefix.IndexOf("finally", StringComparison.Ordinal);
            int drop = prefix.IndexOf("KerbalAlarmClockSwitch.PendingTarget = null;", StringComparison.Ordinal);
            Assert.True(gates >= 0 && final > gates && drop > final, $"gates={gates} final={final} drop={drop}");
            Assert.Contains("if (!modSwitches)", prefix);
        }

        // catches: a refused press that still reaches the mod's save and load, and an intent left
        // armed when the mod could not save.
        [Fact]
        public void JumpPrefix_RefusesBeforeItStripsAndArms()
        {
            string src = Patches();
            string prefix = FarWatchSource.Body(src, "static bool Prefix(Vessel __0, ref bool __result, out Guid __state)");
            int decide = prefix.IndexOf("AlarmJumpSwitchPatch.DecideLive(", StringComparison.Ordinal);
            int refuse = prefix.IndexOf("__result = false;", StringComparison.Ordinal);
            int prepare = prefix.IndexOf("PrepareNonFlightSwitch(", StringComparison.Ordinal);
            Assert.True(decide >= 0 && refuse > decide && prepare > refuse,
                $"decide={decide} refuse={refuse} prepare={prepare}");
            string postfix = FarWatchSource.Body(src, "static void Postfix(bool __result, Guid __state)");
            Assert.Contains("if (__result || __state == Guid.Empty) return;", postfix);
            Assert.Contains("ClearUnconsumedIntent(__state", postfix);
        }

        [Theory]
        [InlineData(typeof(KerbalAlarmClockSwitchPatch))]
        [InlineData(typeof(KerbalAlarmClockJumpPatch))]
        public void WithoutTheMod_ThePatchIsSkipped(Type patch)
        {
            MethodInfo prepare = patch.GetMethod("Prepare", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.Equal(false, prepare.Invoke(null, new object[] { null }));
            Assert.DoesNotContain(logLines, l => l.Contains("[KerbalAlarmClock]"));
        }

        private static string Patches()
            => FarWatchSource.Strip(FarWatchSource.Read("Patches", "KerbalAlarmClockSwitchPatch.cs"));
    }
}
