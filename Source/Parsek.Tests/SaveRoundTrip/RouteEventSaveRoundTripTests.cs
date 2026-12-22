using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.SaveRoundTrip
{
    /// <summary>
    /// Field-level save/load round-trip of the route event log: one <see cref="RouteEvent"/>
    /// per <see cref="RouteEventType"/> through its EVENT codec, and the whole
    /// <see cref="RouteEventLog"/> through the ROUTE_EVENT_LOG node. The event codec is not
    /// kind-specific (every field is written sparsely for every kind), so each kind must carry
    /// every field back. The log's static state is enumerated, so a new static field reds
    /// <see cref="EventLog_EveryStaticFieldIsClassified"/> until it is persisted or classified.
    /// </summary>
    [Collection("Sequential")]
    [SaveRoundTripCovers(typeof(RouteEvent))]
    [SaveRoundTripCovers(typeof(RouteEventLog))]
    // BuildRunTable authors the folded table of the RouteRunTable kind, and the diff walks its fields.
    [SaveRoundTripCovers(typeof(RouteRunTable))]
    public class RouteEventSaveRoundTripTests : IDisposable
    {
        public RouteEventSaveRoundTripTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RouteEventLog.ResetForTesting();
        }

        public void Dispose()
        {
            RouteEventLog.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        /// <summary>Every static field of <see cref="RouteEventLog"/> and how a save treats it.</summary>
        internal static readonly Dictionary<string, StaticFieldRule> EventLogStatics =
            new Dictionary<string, StaticFieldRule>(StringComparer.Ordinal)
            {
                ["events"] = StaticFieldRule.Persisted(),
                ["StateVersion"] = StaticFieldRule.NotPersisted(
                    "change counter for caches keyed on the log; a load bumps it, never restores it"),
                ["IC"] = StaticFieldRule.Constant(),
                // Not written themselves: the per-route index is rebuilt from the loaded
                // events, so it must come back equal to the one the written log had.
                ["rowsByRoute"] = StaticFieldRule.Persisted(),
                ["rowsByRouteCycle"] = StaticFieldRule.Persisted(),
                ["tablesByRoute"] = StaticFieldRule.Persisted(),
                ["eventsView"] = StaticFieldRule.NotPersisted(
                    "the expanded view of the rows, built from them when it is read"),
                ["eventsViewVersion"] = StaticFieldRule.NotPersisted(
                    "the StateVersion the expanded view was built at"),
                ["catchUpUT"] = StaticFieldRule.NotPersisted(
                    "the warp catch-up under way; a load drops to 1x, so the next warp starts its own"),
                ["NoRows"] = StaticFieldRule.Constant(),
                ["IndexDisabledForTesting"] = StaticFieldRule.NotPersisted("test seam, false outside tests"),
                // The run stamp lives only inside one catch-up window of one tick
                // (BeginRunStamp / EndRunStamp); no save happens while it is set.
                ["runStampRouteId"] = StaticFieldRule.NotPersisted(
                    "run stamp, set only inside one catch-up window of a tick, null between ticks"),
                ["runStampUT"] = StaticFieldRule.NotPersisted(
                    "run stamp, set only inside one catch-up window of a tick, NaN between ticks"),
            };

        public static IEnumerable<object[]> EventTypes() =>
            Enum.GetValues(typeof(RouteEventType)).Cast<object>().Select(v => new object[] { Convert.ToInt32(v) });

        internal static RouteEvent BuildEvent(FieldRoundTrip rt, RouteEventType type)
        {
            var e = rt.Build<RouteEvent>();
            e.Type = type;
            return type == RouteEventType.RouteRunTable ? BuildRunTable(e) : e;
        }

        // The one row kind whose data is a folded table: five runs of a two-row group, the last
        // two written in one tick.
        private static RouteEvent BuildRunTable(RouteEvent filled)
        {
            var groups = new List<List<RouteEvent>>();
            for (int run = 0; run < 5; run++)
            {
                var group = new List<RouteEvent>();
                foreach (RouteEventType type in new[] { RouteEventType.RouteDispatched, RouteEventType.RouteCargoDelivered })
                {
                    RouteEvent row = filled.CopyRow();
                    row.Type = type;
                    row.RouteCycleId = "cycle-" + (7 + 2 * run);
                    row.RunUT = 1000.25 + 300.5 * run;
                    row.UT = 1100.125 + 400.0 * Math.Min(run, 3);
                    group.Add(row);
                }
                groups.Add(group);
            }
            RouteRunTable table = RouteRunTable.TryCreate(groups);
            Assert.NotNull(table);
            return table.ToStoredRow();
        }

        [Theory]
        [MemberData(nameof(EventTypes))]
        public void Event_EveryKindRoundTripsEveryField(int typeValue)
        {
            var type = (RouteEventType)typeValue;
            FieldRoundTrip.UnderCommaCulture(() =>
            {
                var rt = new FieldRoundTrip(RouteSaveRoundTripTests.Specs(), seed: typeValue * 1000);
                RouteEvent written = BuildEvent(rt, type);

                var parent = new ConfigNode(RouteEventLog.NodeName);
                written.SerializeInto(parent);
                RouteEvent read = RouteEvent.DeserializeFrom(parent.GetNode(RouteEvent.NodeName), out string reject);

                Assert.True(read != null, "rejected: " + reject);
                var problems = rt.Diff(written, read, "RouteEvent." + type);
                Assert.True(problems.Count == 0, FieldRoundTrip.Report("RouteEvent " + type, problems));
            });
        }

        [Fact]
        public void Event_FillerReachesEveryNestedType()
        {
            var rt = new FieldRoundTrip(RouteSaveRoundTripTests.Specs(), seed: 50);
            RouteEvent e = BuildEvent(rt, RouteEventType.RouteCargoDebited);
            Assert.NotEmpty(e.RouteResourceManifest);
            Assert.NotEmpty(e.RouteRequestedResourceManifest);
            Assert.NotEmpty(e.RouteInventoryManifest);
            Assert.NotEmpty(e.RouteRequestedInventoryManifest);
            Assert.NotEmpty(e.RouteInventoryManifest[0].StoredResources);
            Assert.NotEqual(RouteDispatchEvaluator.EligibilityFailureKind.None, e.RouteHoldKind);
        }

        [Fact]
        public void EventLog_EveryStaticFieldIsClassified()
        {
            StaticFieldRule.AssertClassified(typeof(RouteEventLog), EventLogStatics);
        }

        [Fact]
        public void EventLog_RoundTripsOneEventOfEveryKindInOrder()
        {
            FieldRoundTrip.UnderCommaCulture(() =>
            {
                var rt = new FieldRoundTrip(RouteSaveRoundTripTests.Specs(), seed: 9000);
                foreach (RouteEventType type in Enum.GetValues(typeof(RouteEventType)))
                    RouteEventLog.Add(BuildEvent(rt, type));
                var written = StaticFieldRule.Snapshot(typeof(RouteEventLog), EventLogStatics);

                var parsek = new ConfigNode("PARSEK");
                RouteEventLog.SaveInto(parsek);
                IReadOnlyList<RouteEvent> decoded = RouteEventLog.ReadSavedEvents(parsek);
                RouteEventLog.ResetForTesting();
                RouteEventLog.LoadFrom(parsek);
                var read = StaticFieldRule.Snapshot(typeof(RouteEventLog), EventLogStatics);

                var problems = StaticFieldRule.Diff(rt, typeof(RouteEventLog), EventLogStatics, written, read);
                problems.AddRange(rt.Diff(RouteEventRows.Of((IReadOnlyList<RouteEvent>)written["events"]).ToList(), decoded.ToList(), "RouteEventLog.ReadSavedEvents"));
                Assert.True(problems.Count == 0, FieldRoundTrip.Report("RouteEventLog", problems));
                Assert.Equal(Enum.GetValues(typeof(RouteEventType)).Length, RouteEventLog.StoredRows.Count);
            });
        }

        [Fact]
        public void Harness_DetectsAFieldTheCodecDrops()
        {
            var rt = new FieldRoundTrip(RouteSaveRoundTripTests.Specs(), seed: 77);
            RouteEvent written = BuildEvent(rt, RouteEventType.RouteHeld);
            var parent = new ConfigNode(RouteEventLog.NodeName);
            written.SerializeInto(parent);
            parent.GetNode(RouteEvent.NodeName).RemoveValue("routeHoldShortfall");
            RouteEvent read = RouteEvent.DeserializeFrom(parent.GetNode(RouteEvent.NodeName), out _);
            var problems = rt.Diff(written, read, "RouteEvent");
            Assert.Contains(problems, p => p.StartsWith("RouteEvent.RouteHoldShortfall:", StringComparison.Ordinal));
        }
    }
}
