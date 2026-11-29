using System;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo WATCH-MAP-FOCUS-GHOST-LOOKUP. The map focus restore while watching a ghost reads the
    /// watched ghost's map vessel through <see cref="GhostMapPresence.FindGhostMapVesselByPid"/>,
    /// because <see cref="FlightRecorder.FindVesselByPid"/> refuses every ghost vessel.
    /// </summary>
    [Collection("Sequential")]
    public class GhostMapVesselLookupTests : IDisposable
    {
        public GhostMapVesselLookupTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            GhostMapPresence.ResetForTesting();
        }

        public void Dispose()
        {
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static Vessel MakeVessel(uint pid)
        {
            var v = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            // Unity's == reads an object with no native pointer as null.
            FieldInfo cachedPtr = typeof(UnityEngine.Object).GetField(
                "m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(cachedPtr);
            cachedPtr.SetValue(v, new IntPtr(1));
            v.persistentId = pid;
            return v;
        }

        [Fact]
        public void FindGhostMapVesselByPid_ReturnsTheStoredGhostOfTheRecording()
        {
            Vessel ghost = MakeVessel(4242u);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(3, ghost);

            uint pid = GhostMapPresence.GetGhostVesselPidForRecording(3);

            Assert.Equal(4242u, pid);
            Assert.Same(ghost, GhostMapPresence.FindGhostMapVesselByPid(pid));
        }

        [Fact]
        public void FindGhostMapVesselByPid_PicksTheMatchingGhostAmongSeveral()
        {
            Vessel first = MakeVessel(100u);
            Vessel second = MakeVessel(200u);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(0, first);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(1, second);

            Assert.Same(second, GhostMapPresence.FindGhostMapVesselByPid(200u));
            Assert.Same(first, GhostMapPresence.FindGhostMapVesselByPid(100u));
        }

        [Fact]
        public void FindGhostMapVesselByPid_UnknownOrZeroPid_ReturnsNull()
        {
            GhostMapPresence.TrackRecordingGhostVesselForTesting(0, MakeVessel(100u));

            Assert.Null(GhostMapPresence.FindGhostMapVesselByPid(999u));
            Assert.Null(GhostMapPresence.FindGhostMapVesselByPid(0u));
        }

        [Fact]
        public void FindGhostMapVesselByPid_AfterReset_ReturnsNull()
        {
            GhostMapPresence.TrackRecordingGhostVesselForTesting(0, MakeVessel(100u));
            GhostMapPresence.ResetForTesting();

            Assert.Null(GhostMapPresence.FindGhostMapVesselByPid(100u));
            Assert.Equal(0u, GhostMapPresence.GetGhostVesselPidForRecording(0));
        }
    }
}
