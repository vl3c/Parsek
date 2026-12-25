using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Parsek.Patches;
using Xunit;

// The members of the mod Kerbal Engineer Redux 1.1.9.5 that Parsek reads, by its names and access.
// Another namespace than the mod's, so that a lookup by the mod's name still finds nothing here.
namespace KerbalEngineerShape
{
    internal sealed class FlightEngineerCore
    {
        private static bool switchVesselOnUpdate = false;
        private static Vessel switchVesselTarget = null;
        private static ITargetable switchVesselTargetTarget = null;

        public static void SwitchToVessel(Vessel vessel, ITargetable target = null)
        {
            switchVesselTarget = vessel;
            switchVesselOnUpdate = true;
            switchVesselTargetTarget = target;
        }

        internal static bool Pending => switchVesselOnUpdate;

        private void Update()
        {
        }
    }

    internal sealed class RenamedCore
    {
        internal static bool switchVesselOnUpdate = false;
        internal static Vessel vesselToSwitchTo = null;
        internal static ITargetable switchVesselTargetTarget = null;
    }

    internal sealed class RetypedCore
    {
        internal static int switchVesselOnUpdate = 0;
        internal static Vessel switchVesselTarget = null;
        internal static ITargetable switchVesselTargetTarget = null;
    }
}

namespace Parsek.Tests
{
    /// <summary>
    /// Kerbal Engineer's "Switch to Target" button takes Parsek's switch rules (todo
    /// KER-SWITCH-TO-TARGET-SKIPS-GATES): the request read off the mod's statics, the route of
    /// one press and the order of the patch's steps.
    /// </summary>
    [Collection("Sequential")]
    public class KerbalEngineerSwitchPatchTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public KerbalEngineerSwitchPatchTests()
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

        private static Vessel BareVessel() => (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));

        [Fact]
        public void Request_IsReadAndDropped()
        {
            var read = new KerbalEngineerSwitch(typeof(KerbalEngineerShape.FlightEngineerCore));
            Assert.True(read.CanRead);
            Assert.False(read.IsPending);

            Vessel target = BareVessel(), old = BareVessel();
            KerbalEngineerShape.FlightEngineerCore.SwitchToVessel(target, old);
            Assert.True(read.IsPending);
            Assert.Same(target, read.Target);
            Assert.Same(old, read.HandOver);

            read.Drop();
            Assert.False(KerbalEngineerShape.FlightEngineerCore.Pending);
            Assert.Null((object)read.Target);
            Assert.Null(read.HandOver);
        }

        [Fact]
        public void AnotherShape_IsNotRead()
        {
            Assert.False(new KerbalEngineerSwitch(typeof(KerbalEngineerShape.RenamedCore)).CanRead);
            Assert.False(new KerbalEngineerSwitch(typeof(KerbalEngineerShape.RetypedCore)).CanRead);
            Assert.False(new KerbalEngineerSwitch(null).CanRead);
        }

        [Fact]
        public void Update_IsFoundByName()
        {
            Assert.NotNull(KerbalEngineerSwitch.ResolveUpdate(typeof(KerbalEngineerShape.FlightEngineerCore)));
            Assert.Null(KerbalEngineerSwitch.ResolveUpdate(typeof(KerbalEngineerShape.RenamedCore)));
            Assert.Null(KerbalEngineerSwitch.ResolveUpdate(null));
        }

        [Theory]
        // live, rewatch, mission ghost, ghost, refused by the Re-Fly
        [InlineData(false, false, false, false, false, "LeaveToMod")]
        [InlineData(false, true, false, false, false, "LeaveToMod")]
        [InlineData(true, false, false, false, false, "FlightGates")]
        [InlineData(true, false, false, false, true, "RefuseReFly")]
        [InlineData(true, false, false, true, false, "LeaveToMod")]
        [InlineData(true, true, false, false, false, "RefuseRewatch")]
        [InlineData(true, true, false, true, false, "RefuseRewatch")]
        [InlineData(true, true, true, true, false, "LeaveToMod")]
        public void Decide_Matrix(bool live, bool rewatch, bool missionGhost, bool ghost, bool refused, string expected)
        {
            Assert.Equal(expected, KerbalEngineerSwitch.Decide(live, rewatch, missionGhost, ghost, refused).ToString());
        }

        [Fact]
        public void ReFlyRefusal_NamesTheButton()
        {
            ReFlySwitchGate.LiveSessionProviderForTesting = () => new ReFlySwitchGate.LiveSession
            {
                Marker = new ReFlySessionMarker { SessionId = "sess-1" },
            };
            Assert.True(ReFlySwitchGate.IsRefused(300u, ReFlySwitchGate.PathKerbalEngineer));
            Assert.Contains(logLines, l => l.Contains("[ReFlySession]")
                && l.Contains("Switch refused sess=sess-1 path=kerbalEngineer target=300 "));
        }

        // catches: the request left standing after the gates took or refused the switch (the mod
        // would then switch in the same Update), and the old ship handed over only after the gates,
        // which may have switched already.
        [Fact]
        public void Prefix_HandsOverThenGatesThenDrops()
        {
            string src = FarWatchSource.Strip(FarWatchSource.Read("Patches", "KerbalEngineerSwitchPatch.cs"));
            string prefix = FarWatchSource.Body(src, "static void Prefix(out Guid __state)");
            int idle = prefix.IndexOf("if (!Request.IsPending) return;", StringComparison.Ordinal);
            int handOver = prefix.IndexOf("HandTargetOver(target, Request.HandOver);", StringComparison.Ordinal);
            int gates = prefix.IndexOf("PrepareOwnedVesselSwitch(", StringComparison.Ordinal);
            int drop = prefix.IndexOf("Request.Drop();", StringComparison.Ordinal);
            Assert.True(idle >= 0 && handOver > idle && gates > handOver && drop > gates,
                $"idle={idle} handOver={handOver} gates={gates} drop={drop}");
            Assert.Contains("if (!modSwitches)", prefix);
        }

        [Fact]
        public void WithoutTheMod_ThePatchIsSkipped()
        {
            var prepare = typeof(KerbalEngineerSwitchPatch).GetMethod("Prepare",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Assert.Equal(false, prepare.Invoke(null, new object[] { null }));
            Assert.DoesNotContain(logLines, l => l.Contains("[KerbalEngineer]"));
        }
    }
}
