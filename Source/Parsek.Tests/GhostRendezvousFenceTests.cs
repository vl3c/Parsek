using System;
using System.IO;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    // Todo GHOST-MAP-RENDEZVOUS-PAYS: stock's Rendezvous world-first tracks any loaded vessel in
    // orbit against the active ship with no ownership test, and a ghost's map vessel is Owned
    // and loads within physics range, so parking beside a looped ghost paid the ship's
    // Rendezvous. The fence refuses a ghost map vessel on either side, with or without a drone.
    public class GhostRendezvousFenceTests
    {
        [Theory]
        [InlineData(true, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, true, true)]
        [InlineData(false, false, false)]
        public void EitherSideAGhostMapVessel_Refused(bool loadedIsGhost, bool activeIsGhost, bool expected)
        {
            Assert.Equal(expected, FarWatchFencePolicy.ShouldRefuseGhostRendezvous(loadedIsGhost, activeIsGhost));
        }

        private static string PrefixBody()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Patches", "FarWatchCareerFencePatches.cs");
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
            int cls = src.IndexOf("internal static class FarWatchRendezvousFencePatch", StringComparison.Ordinal);
            Assert.True(cls >= 0);
            int prefix = src.IndexOf("static bool Prefix(Vessel __0)", cls, StringComparison.Ordinal);
            Assert.True(prefix > cls);
            int end = src.IndexOf("private static bool IsGhostMapVesselCore(", prefix, StringComparison.Ordinal);
            Assert.True(end > prefix);
            return src.Substring(prefix, end - prefix);
        }

        [Fact]
        public void Prefix_RefusesTheGhostBeforeTheNoDroneEarlyReturn()
        {
            string body = PrefixBody();
            int ghost = body.IndexOf("FarWatchFencePolicy.ShouldRefuseGhostRendezvous(", StringComparison.Ordinal);
            int noDrone = body.IndexOf("if (!CameraDroneIdentity.Exists)", StringComparison.Ordinal);
            Assert.True(ghost >= 0, "the prefix reads the ghost predicate");
            Assert.True(noDrone > ghost, "the ghost refusal must not wait for a drone to exist");
            Assert.Contains("IsGhostMapVesselCore(__0)", body);
            Assert.Contains("ActiveIsGhostMapVesselCore()", body);
        }
    }
}
