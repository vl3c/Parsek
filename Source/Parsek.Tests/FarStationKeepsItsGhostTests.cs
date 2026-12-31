using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.LoopRules;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>Where the live station takes no part and the ship is drawn on its own path, the recorded station it leaves stays drawn: neither is hidden as a double of a live vessel.</summary>
    [Collection("Sequential")]
    public class FarStationKeepsItsGhostTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private int frame = 100;

        public FarStationKeepsItsGhostTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            RelativeAnchorResolver.ResetForTesting();
            RelativeAnchorResolver.FrameProviderForTesting = () => frame;
        }

        public void Dispose()
        {
            RelativeAnchorResolver.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        // catches: the ship leaving from empty space, and ship and station blinking every second frame.
        // Six frames as the flight scene runs them: ComputePlaybackFlags asks IsLiveAnchorDoubleSuppressed for every
        // member (a suppressed one is skipped: destroyed, not placed), then the drawn ones resolve their place.
        [Theory]
        [InlineData("duna-two-stations-recorded", false, true)]   // turned round on replay
        [InlineData("duna-two-stations-recorded", false, false)]  // the same flight, nothing turned
        [InlineData("ike-station-recorded", false, true)]
        [InlineData("ike-station-recorded", false, false)]
        [InlineData("station-trio-recorded", false, true)]
        [InlineData("kerbin-ground-duna-station-base", true, true)]
        public void TheRecordedStation_StaysDrawn_WhereTheShipIsOnItsOwnPath(string name, bool forged, bool turned)
        {
            LoopFlight f;
            if (forged) f = ForgedFlights.Play(world, name, false);
            else
            {
                f = LoopFlight.Fixture(world, name);
                if (!turned) f.Committed.ForEach(r => r.GhostVisualSnapshot = r.VesselSnapshot = null);
                f = f.Loop();
            }
            bool Live(Recording r, out uint pid) => world.TryFindStation(r.VesselPersistentId, r.RecordedVesselGuid, out pid) && pid == r.VesselPersistentId;
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(p => world.TryFindStation(p, null, out uint q) && q == p);
            var probe = new ReplayProbe(f);
            ParsekFlightGhostPositioner positioner = ReplayProbe.NewPositioner(f.Units, out _);
            var recorded = f.Committed.Cast<IPlaybackTrajectory>().ToList();
            var bodies = new LoopTurnBackBodiesCache();
            string firstBad = null;
            foreach (double undock in RuleAudit.Run(f, 1).Rows.Where(r => r.Event.Kind == LoopEventKind.Undock).Select(r => r.LiveUT))
            {
                frame += 10;
                for (int n = 0; n < 6; n++, frame++)
                {
                    double live = undock + 0.7 + n * 0.02;
                    List<ProbeGhost> due = probe.Flight(live).Where(g => !g.NextCopy && f.Committed[g.Member].TrackSections != null && g.Body != null).ToList();
                    var hidden = new HashSet<int>(due.Select(g => g.Member).Where(i => GhostPlaybackLogic.IsLiveAnchorDoubleSuppressed(f.Committed[i], true)));
                    bool nearLive = false;
                    foreach (ProbeGhost g in due.Where(g => !hidden.Contains(g.Member)))
                    {
                        world.StandAt(live, g.Body);
                        uint[] asRecorded = f.Units.StationsAsRecordedFor(f.Committed[g.Member].RecordingId, f.Committed, live);
                        positioner.LiveAnchorPoseForTesting = (r, ut) => asRecorded?.Contains(r.VesselPersistentId) == true || !Live(r, out uint pid)
                            ? ((Vector3d, Quaternion)?)null : ((world.StationPos(pid, live) - world.BodyPos(g.Body, live)).xzy, Quaternion.identity);
                        var state = new GhostPlaybackState { loopCycleIndex = g.Cycle };
                        GhostPlaybackLogic.StampLoopTurnBack(state, GhostPlaybackLogic.ResolveLoopTurnBackBodies(bodies, g.Member, recorded, f.Units), live, null);
                        positioner.TryResolvePlaybackWorldPosition(g.Member, recorded[g.Member], state, g.ReplayUT, out _);
                        nearLive |= g.Beside != 0u;
                    }
                    string line = name + " undock at " + undock.ToString("F0") + " frame " + n + ": drawn "
                        + string.Join(" ", due.Where(g => !hidden.Contains(g.Member)).Select(g => "#" + g.Member + " " + f.Committed[g.Member].VesselName))
                        + " | hidden as a double of a live vessel: " + string.Join(" ", hidden.Select(i => "#" + i + " " + f.Committed[i].VesselName));
                    output.WriteLine(line);
                    if (hidden.Count > 0 && !nearLive) firstBad = firstBad ?? line;
                }
            }
            Assert.Null(firstBad);
        }
    }
}
