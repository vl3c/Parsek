using System;
using System.Collections.Generic;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The name a player reads for a route depot or stop (<see cref="RouteEndpointNames"/>):
    /// live vessel, then recorded name, then place, matched by the launch identity rules.
    /// </summary>
    [Collection("Sequential")]
    public class RouteEndpointNamesTests : IDisposable
    {
        private const uint Pid = 4001u;
        private const string LaunchOne = "11111111111111111111111111111111";
        private const string LaunchTwo = "22222222222222222222222222222222";

        private readonly List<string> logLines = new List<string>();

        public RouteEndpointNamesTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            RouteEndpointNames.ResetForTesting();
        }

        public void Dispose()
        {
            RouteEndpointNames.ResetForTesting();
            VesselNameStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording Rec(string id, string name, string guid, double startUT, uint pid = Pid)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = name,
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                ExplicitStartUT = startUT,
                ExplicitEndUT = startUT + 10.0,
                MergeState = MergeState.Immutable,
            };
        }

        private static RouteEndpoint Endpoint(string guid = null, uint pid = Pid, uint root = 0u)
        {
            return new RouteEndpoint
            {
                VesselPersistentId = pid, RootPartUId = root, LaunchGuid = guid, BodyName = "Mun", IsSurface = true,
            };
        }

        private static string Find(RouteEndpoint endpoint, out string source, params Recording[] recordings)
            => new RouteEndpointNames.RecordedNameIndex(recordings).Find(endpoint, out source);

        // catches: the order live, recorded, place being broken, or an unknown name losing
        // the place text.
        [Fact]
        public void NameOrPlace_LiveThenRecordedThenPlace()
        {
            Assert.Equal("Mun (surface)", RouteCreationFormatters.EndpointNameOrPlace(Endpoint()));

            RecordingStore.AddCommittedInternal(Rec("r1", "Mun Depot", null, 10.0));
            RecordingStore.BumpStateVersion();
            Assert.Equal("Mun Depot", RouteCreationFormatters.EndpointNameOrPlace(Endpoint()));
            Assert.Contains(logLines, l => l.Contains("[Logistics]") && l.Contains("Endpoint named by a recording: "
                + "pid=4001 root=0 name='Mun Depot' source=recording-pid"));

            RouteEndpointNames.LiveNameForTesting = e => "Mun Depot Two";
            Assert.Equal("Mun Depot Two", RouteCreationFormatters.EndpointNameOrPlace(Endpoint()));
            // A name the caller stored for this vessel goes before a pid match, after the live one.
            RouteEndpointNames.LiveNameForTesting = null;
            Assert.Equal("Stored", RouteCreationFormatters.EndpointVesselName(Endpoint(), "Stored"));
            // An endpoint with no vessel identity (a Space Center origin) names no vessel.
            Assert.Null(RouteCreationFormatters.EndpointVesselName(new RouteEndpoint { BodyName = "Kerbin" }));
        }

        // catches: a craft-baked pid naming another launch of the same craft.
        [Fact]
        public void Find_RefusesAPidOfAnotherLaunch()
        {
            Assert.Null(Find(Endpoint(LaunchTwo), out string source, Rec("r1", "First", LaunchOne, 10.0)));
            Assert.Equal("none", source);
            Assert.Equal("Second", Find(Endpoint(LaunchTwo), out source,
                Rec("r2", "Second", LaunchTwo, 5.0), Rec("r1", "First", LaunchOne, 10.0)));
            Assert.Equal("recording-guid", source);
            // The guid names the ship also under another pid.
            Assert.Equal("Second", Find(Endpoint(LaunchTwo, pid: 9u), out source, Rec("r2", "Second", LaunchTwo, 5.0)));
        }

        // catches: a guess between two launches that share a pid, and one ship under two
        // names (a later recording holds its later name) read as two.
        [Fact]
        public void Find_UnknownLaunch_AnswersOnlyWhenThePidNamesOneShip()
        {
            Assert.Null(Find(Endpoint(), out _, Rec("r1", "First", LaunchOne, 10.0), Rec("r2", "Second", LaunchTwo, 50.0)));
            Assert.Equal("Same", Find(Endpoint(), out _, Rec("r1", "Same", LaunchOne, 10.0), Rec("r2", "Same", LaunchTwo, 50.0)));
            Assert.Equal("Later", Find(Endpoint(), out _, Rec("r2", "Later", LaunchOne, 50.0), Rec("r1", "Early", LaunchOne, 10.0)));
        }

        // catches: a never-recorded base losing the name its docking node stored, or that
        // launch-unique match losing to a bare pid.
        [Fact]
        public void Find_ByTheRootPartOfADockedHalf()
        {
            Recording docked = Rec("r1", "Carrier", LaunchOne, 10.0, pid: 77u);
            docked.RouteOriginProof = new RouteOriginProof
            {
                StartDockedPair = new StartDockedSeamPair
                {
                    HalfA = new StartDockedSeamHalf { RootPartUId = 501u, VesselName = "Carrier" },
                    HalfB = new StartDockedSeamHalf { RootPartUId = 502u, VesselName = "Old Base" },
                },
            };
            Assert.Equal("Old Base", Find(Endpoint(root: 502u), out string source, docked, Rec("r2", "Other", null, 20.0)));
            Assert.Equal("docked-root", source);
        }

        // catches: the name index going stale after a rename (it moves DisplayNames.Version
        // and rewrites VesselName, no state version) or after a commit.
        [Fact]
        public void RecordedName_FollowsARenameAndACommit()
        {
            Recording rec = Rec("r1", "Before", LaunchOne, 10.0);
            RecordingStore.AddCommittedInternal(rec);
            RecordingStore.BumpStateVersion();
            Assert.Equal("Before", RouteCreationFormatters.RecordedEndpointName(Endpoint()));
            rec.VesselName = "After";
            DisplayNames.NoteChanged("test", "rename");
            Assert.Equal("After", RouteCreationFormatters.RecordedEndpointName(Endpoint()));

            RecordingStore.AddCommittedInternal(Rec("r2", "New Base", LaunchTwo, 20.0, pid: 88u));
            RecordingStore.BumpStateVersion();
            Assert.Equal("New Base", RouteCreationFormatters.RecordedEndpointName(Endpoint(pid: 88u)));
        }

        // catches: a mid-flight docked depot shown as "vessel #4001" although it is known,
        // also when the window kept no endpoint, only the partner's pid.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void MidTreeDockedOrigin_IsNamedByItsVessel(bool withEndpoint)
        {
            RecordingStore.AddCommittedInternal(Rec("r1", "Mun Depot", null, 10.0));
            RecordingStore.BumpStateVersion();
            var analysis = new RouteAnalysisResult
            {
                Status = RouteAnalysisStatus.Eligible,
                IsMidTreeDockedOrigin = true,
                OriginConnectionWindow = new RouteConnectionWindow
                {
                    TransferTargetVesselPid = Pid,
                    EndpointAtDock = withEndpoint ? Endpoint() : (RouteEndpoint?)null,
                },
            };
            Assert.Equal("Mun Depot", RouteCreationFormatters.FormatOriginName(
                RouteCreationFormatters.ResolveOriginIdentity(analysis, null), false, "-"));
        }
    }
}
