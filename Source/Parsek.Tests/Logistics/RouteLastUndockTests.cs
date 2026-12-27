using System.Collections.Generic;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// <see cref="RouteLastUndock"/>: where the part of a flight a supply route uses ends
    /// (owner ruling 2026-12-27).
    /// </summary>
    public class RouteLastUndockTests
    {
        private static RouteConnectionWindow Window(double dock, double undock, uint station = 500u)
            => new RouteConnectionWindow
            {
                WindowId = "w" + dock,
                DockUT = dock,
                UndockUT = undock,
                TransferTargetVesselPid = station,
                TransferKind = RouteConnectionKind.DockingPort,
                TransportPartPersistentIds = new List<uint> { 1u, 2u },
                EndpointPartPersistentIds = new List<uint> { station + 1u },
                EndpointAtDock = new RouteEndpoint { VesselPersistentId = station, BodyName = "Kerbin" }
            };

        private static RecordingTree Tree(params RouteConnectionWindow[] windows)
        {
            var tree = new RecordingTree { Id = "t" };
            for (int i = 0; i < windows.Length; i++)
                tree.AddOrReplaceRecording(new Recording
                {
                    RecordingId = "r" + i, TreeId = "t",
                    RouteConnectionWindows = new List<RouteConnectionWindow> { windows[i] }
                });
            return tree;
        }

        [Fact]
        public void OfStop_ReadsTheLastDockOfTheVisit()
        {
            RouteConnectionWindow first = Window(100, 150), second = Window(160, 220);
            Assert.Equal(150.0, RouteLastUndock.OfStop(new RouteAnalysisStop { ConnectionWindow = first }));
            Assert.Equal(220.0, RouteLastUndock.OfStop(new RouteAnalysisStop
            {
                ConnectionWindow = first,
                MemberWindows = new List<RouteConnectionWindow> { first, second }
            }));
            Assert.True(double.IsNaN(RouteLastUndock.OfStop(null)));
        }

        // The stored value wins: a later dock of a re-flown tail is not the route's.
        [Fact]
        public void Of_PrefersTheStoredValue()
        {
            var route = new Route { RecordedDockUT = 100, LastUsedUndockUT = 150 };
            Assert.Equal(150.0, RouteLastUndock.Of(route, Tree(Window(100, 150), Window(160, 220))));
        }

        // A route saved by an older build has only its last dock.
        [Fact]
        public void Of_WithoutAStoredValue_FindsTheVisitInTheFlight()
        {
            var route = new Route { RecordedDockUT = 100 };
            // A dock at another station, later on, is not the route's last stop.
            Assert.Equal(150.0, RouteLastUndock.Of(route,
                Tree(Window(300, 350, 900u), Window(100, 150), Window(20, 40, 900u))));
            // A second dock of the same visit is.
            Assert.Equal(220.0, RouteLastUndock.Of(route, Tree(Window(160, 220), Window(100, 150))));
        }

        [Fact]
        public void Of_Unknown_IsNaN()
        {
            Assert.True(double.IsNaN(RouteLastUndock.Of(null, Tree())));
            Assert.True(double.IsNaN(RouteLastUndock.Of(new Route(), Tree(Window(100, 150)))));
            Assert.True(double.IsNaN(RouteLastUndock.Of(new Route { RecordedDockUT = 100 }, null)));
            Assert.True(double.IsNaN(RouteLastUndock.Of(
                new Route { RecordedDockUT = 100 }, Tree(Window(100, double.NaN), Window(200, 250)))));
        }
    }
}
