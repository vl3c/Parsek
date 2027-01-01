using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Pins the pure priority-stepper helper <see cref="RoutePriority"/> without IMGUI. Runs Sequential
    /// because <see cref="RoutePriority.Apply"/> logs through the global static
    /// sink.
    /// </summary>
    [Collection("Sequential")]
    public class RoutePriorityTests : System.IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RoutePriorityTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        [Theory]
        [InlineData(-100, -99)]
        [InlineData(int.MinValue, -99)]
        [InlineData(-5, -5)]
        [InlineData(0, 0)]
        [InlineData(7, 7)]
        [InlineData(int.MaxValue, 99)]
        public void ClampPriority_StaysWithinTheBound(int input, int expected)
        {
            Assert.Equal(expected, Route.ClampPriority(input));
        }

        // catches: the sign turned the wrong way, so "+" makes a route less important.
        [Theory]
        [InlineData(0, "0")]
        [InlineData(1, "-1")]
        [InlineData(-1, "+1")]
        [InlineData(-400, "+99")]
        public void TheWindowShowsTheHigherNumberForTheMoreImportantRoute(int stored, string shown)
        {
            Assert.Equal(shown, RoutePriority.Format(RoutePriority.Shown(new Route { DispatchPriority = stored })));
        }

        [Fact]
        public void Step_PlusMakesMoreImportant_AndStopsAtTheBound()
        {
            var plus = new Route { Id = "a", DispatchPriority = RoutePriority.Step(0, +1) };
            var zero = new Route { Id = "b" };
            Assert.True(RouteOrchestrator.CompareRoutesForTick(plus, zero) < 0);
            Assert.Equal(3, RoutePriority.Step(2, -1));
            Assert.Equal(-99, RoutePriority.Step(-99, +1));
            Assert.Equal(99, RoutePriority.Step(99, -1));
        }

        // ==================================================================
        // Apply
        // ==================================================================

        // catches: an edit not landing on the route, or the change not being
        // Info-logged (priority edits must be greppable).
        [Fact]
        public void Apply_RaisesPriority_SetsField_AndLogs()
        {
            var route = new Route { Id = "priority-test-route", DispatchPriority = 0 };

            bool changed = RoutePriority.Apply(route, 2);

            Assert.True(changed);
            Assert.Equal(2, route.DispatchPriority);
            Assert.Contains(logLines, l =>
                l.Contains("[Route]") && l.Contains("RoutePriority") && l.Contains("priority 0->2"));
        }

        // catches: a negative number, the more important side, refused as it was before 1.0.7.
        [Fact]
        public void Apply_Negative_IsMoreImportant()
        {
            var route = new Route { Id = "priority-test-route", DispatchPriority = 4 };

            Assert.True(RoutePriority.Apply(route, -3));
            Assert.Equal(-3, route.DispatchPriority);
            Assert.Contains(logLines, l =>
                l.Contains("[Route]") && l.Contains("priority 4->-3") && l.Contains("shown=+3"));
        }

        // catches: a no-op edit (same value) being treated as a change and
        // re-logging at Info needlessly.
        [Fact]
        public void Apply_SameValue_NoOp_ReturnsFalse()
        {
            var route = new Route { Id = "priority-test-route", DispatchPriority = 2 };

            bool changed = RoutePriority.Apply(route, 2);

            Assert.False(changed);
            Assert.Equal(2, route.DispatchPriority);
            Assert.Contains(logLines, l =>
                l.Contains("[Route]") && l.Contains("RoutePriority.Apply") && l.Contains("no-op"));
        }

        // catches: a number past the bound that clamps to the current one counted as a change.
        [Fact]
        public void Apply_PastTheBound_NoOp()
        {
            var route = new Route { Id = "priority-test-route", DispatchPriority = -99 };

            Assert.False(RoutePriority.Apply(route, -120));
            Assert.Equal(-99, route.DispatchPriority);
        }

        [Fact]
        public void Apply_NullRoute_ReturnsFalse()
        {
            Assert.False(RoutePriority.Apply(null, 3));
        }
    }
}
