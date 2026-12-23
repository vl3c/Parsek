using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class FlagEventTests : IDisposable
    {
        public FlagEventTests()
        {
            RecordingStore.SuppressLogging = true;
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void FlagEvent_SerializationRoundTrip()
        {
            var rec = new Recording();
            rec.FlagEvents.Add(new FlagEvent
            {
                ut = 12345.678,
                flagSiteName = "First Landing",
                placedBy = "Jeb Kerman",
                plaqueText = "One small step",
                flagURL = "Squad/Flags/default",
                latitude = -0.0972,
                longitude = -74.5575,
                altitude = 66.5,
                rotX = 0.1f,
                rotY = 0.2f,
                rotZ = 0.3f,
                rotW = 0.9f,
                bodyName = "Kerbin"
            });
            rec.FlagEvents.Add(new FlagEvent
            {
                ut = 12400.0,
                flagSiteName = "Second Flag",
                placedBy = "Bill Kerman",
                plaqueText = "",
                flagURL = "Squad/Flags/stiny",
                latitude = 1.5,
                longitude = 80.0,
                altitude = 1200.0,
                rotX = 0f,
                rotY = 0f,
                rotZ = 0f,
                rotW = 1f,
                bodyName = "Mun"
            });

            // Serialize
            var targetNode = new ConfigNode("PARSEK_RECORDING");
            TrajectoryTextSidecarCodec.SerializeTrajectoryInto(targetNode, rec);

            // Deserialize
            var deserialized = new Recording();
            TrajectoryTextSidecarCodec.DeserializeFlagEvents(targetNode, deserialized);

            Assert.Equal(2, deserialized.FlagEvents.Count);

            var evt0 = deserialized.FlagEvents[0];
            Assert.Equal(12345.678, evt0.ut);
            Assert.Equal("First Landing", evt0.flagSiteName);
            Assert.Equal("Jeb Kerman", evt0.placedBy);
            Assert.Equal("One small step", evt0.plaqueText);
            Assert.Equal("Squad/Flags/default", evt0.flagURL);
            Assert.Equal(-0.0972, evt0.latitude, 6);
            Assert.Equal(-74.5575, evt0.longitude, 6);
            Assert.Equal(66.5, evt0.altitude, 6);
            Assert.Equal(0.1f, evt0.rotX);
            Assert.Equal(0.2f, evt0.rotY);
            Assert.Equal(0.3f, evt0.rotZ);
            Assert.Equal(0.9f, evt0.rotW);
            Assert.Equal("Kerbin", evt0.bodyName);

            var evt1 = deserialized.FlagEvents[1];
            Assert.Equal("Second Flag", evt1.flagSiteName);
            Assert.Equal("Bill Kerman", evt1.placedBy);
            Assert.Equal("Mun", evt1.bodyName);
        }

        [Fact]
        public void FlagEvent_EmptyRecording_NoFlagEvents()
        {
            var rec = new Recording();

            var targetNode = new ConfigNode("PARSEK_RECORDING");
            TrajectoryTextSidecarCodec.SerializeTrajectoryInto(targetNode, rec);

            var deserialized = new Recording();
            TrajectoryTextSidecarCodec.DeserializeFlagEvents(targetNode, deserialized);

            Assert.Empty(deserialized.FlagEvents);
        }

        [Fact]
        public void FlagEvent_SpecialCharactersInText()
        {
            var rec = new Recording();
            rec.FlagEvents.Add(new FlagEvent
            {
                ut = 100.0,
                flagSiteName = "Flag with \"quotes\"",
                placedBy = "Val Kerman",
                plaqueText = "Line1\nLine2",
                flagURL = "MyMod/Flags/custom flag",
                latitude = 0,
                longitude = 0,
                altitude = 0,
                rotW = 1f,
                bodyName = "Eve"
            });

            var targetNode = new ConfigNode("PARSEK_RECORDING");
            TrajectoryTextSidecarCodec.SerializeTrajectoryInto(targetNode, rec);

            var deserialized = new Recording();
            TrajectoryTextSidecarCodec.DeserializeFlagEvents(targetNode, deserialized);

            Assert.Single(deserialized.FlagEvents);
            Assert.Equal("Flag with \"quotes\"", deserialized.FlagEvents[0].flagSiteName);
            // ConfigNode strips newlines — verify the rest survives
            Assert.Contains("Line1", deserialized.FlagEvents[0].plaqueText);
            Assert.Contains("Line2", deserialized.FlagEvents[0].plaqueText);
            Assert.Equal("MyMod/Flags/custom flag", deserialized.FlagEvents[0].flagURL);
            Assert.Equal("Eve", deserialized.FlagEvents[0].bodyName);
        }

        [Fact]
        public void RecordingBuilder_AddFlagEvent_ProducesConfigNode()
        {
            var builder = new RecordingBuilder("Test Vessel")
                .AddPoint(100, 0, 0, 70)
                .AddPoint(110, 0, 0, 70)
                .AddFlagEvent(105, "Test Flag", "Jeb Kerman", "Hello!",
                    "Squad/Flags/default", -0.1, -74.5, 66.0,
                    body: "Kerbin");

            var node = builder.Build();
            var flagNodes = node.GetNodes("FLAG_EVENT");
            Assert.Single(flagNodes);

            var ic = CultureInfo.InvariantCulture;
            Assert.Equal("Test Flag", flagNodes[0].GetValue("name"));
            Assert.Equal("Jeb Kerman", flagNodes[0].GetValue("placedBy"));
            Assert.Equal("Hello!", flagNodes[0].GetValue("plaqueText"));
            Assert.Equal("Squad/Flags/default", flagNodes[0].GetValue("flagURL"));
            Assert.Equal("Kerbin", flagNodes[0].GetValue("body"));

            double ut;
            double.TryParse(flagNodes[0].GetValue("ut"), NumberStyles.Float, ic, out ut);
            Assert.Equal(105.0, ut);
        }

        [Fact]
        public void RecordingBuilder_FlagEvent_InTrajectoryNode()
        {
            var builder = new RecordingBuilder("Test Vessel")
                .AddPoint(100, 0, 0, 70)
                .AddPoint(110, 0, 0, 70)
                .AddFlagEvent(105, "Test Flag", "Jeb Kerman", "plaque",
                    "Squad/Flags/default", 0, 0, 70);

            var trajNode = builder.BuildTrajectoryNode();
            var flagNodes = trajNode.GetNodes("FLAG_EVENT");
            Assert.Single(flagNodes);
            Assert.Equal("Test Flag", flagNodes[0].GetValue("name"));
        }

        [Fact]
        public void CreateRecordingFromFlightData_WithFlagEvents_Preserved()
        {
            var points = new List<TrajectoryPoint>();
            for (int i = 0; i < 5; i++)
                points.Add(new TrajectoryPoint { ut = 100 + i * 10, latitude = i * 0.01 });

            var flagEvents = new List<FlagEvent>
            {
                new FlagEvent { ut = 120, flagSiteName = "Flag1", placedBy = "Jeb", bodyName = "Kerbin" }
            };

            var rec = RecordingStore.CreateRecordingFromFlightData(points, "TestVessel", flagEvents: flagEvents);
            Assert.NotNull(rec);
            Assert.Single(rec.FlagEvents);
            Assert.Equal("Flag1", rec.FlagEvents[0].flagSiteName);
        }

        [Fact]
        public void CreateRecordingFromFlightData_FlagEvents_RetimeBeforeTrim()
        {
            // Create points where the first few are stationary (same position, low speed)
            var points = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 100, latitude = 0, longitude = 0, altitude = 70, velocity = new UnityEngine.Vector3(0, 0, 0) },
                new TrajectoryPoint { ut = 110, latitude = 0, longitude = 0, altitude = 70, velocity = new UnityEngine.Vector3(0, 0, 0) },
                new TrajectoryPoint { ut = 120, latitude = 0.01, longitude = 0, altitude = 80, velocity = new UnityEngine.Vector3(0, 10, 0) },
                new TrajectoryPoint { ut = 130, latitude = 0.02, longitude = 0, altitude = 100, velocity = new UnityEngine.Vector3(0, 20, 0) },
                new TrajectoryPoint { ut = 140, latitude = 0.03, longitude = 0, altitude = 130, velocity = new UnityEngine.Vector3(0, 30, 0) },
            };

            var flagEvents = new List<FlagEvent>
            {
                new FlagEvent { ut = 105, flagSiteName = "EarlyFlag", bodyName = "Kerbin" }
            };

            var rec = RecordingStore.CreateRecordingFromFlightData(points, "TrimTest", flagEvents: flagEvents);
            Assert.NotNull(rec);

            // If trimming occurred, the flag event UT should be >= the first point's UT
            double firstPointUT = rec.Points[0].ut;
            Assert.True(rec.FlagEvents[0].ut >= firstPointUT,
                $"Flag event UT {rec.FlagEvents[0].ut} should be >= first point UT {firstPointUT}");
        }

        [Fact]
        public void FlagEvent_ToString_FormatsReadably()
        {
            var evt = new FlagEvent
            {
                ut = 12345.67,
                flagSiteName = "My Flag",
                placedBy = "Jeb",
                latitude = -0.1,
                longitude = -74.5,
                altitude = 66.0,
                bodyName = "Kerbin"
            };
            string s = evt.ToString();
            Assert.Contains("My Flag", s);
            Assert.Contains("Jeb", s);
            Assert.Contains("Kerbin", s);
        }

        [Fact]
        public void Recording_FlagEvents_DefaultsToEmptyList()
        {
            var rec = new Recording();
            Assert.NotNull(rec.FlagEvents);
            Assert.Empty(rec.FlagEvents);
        }

        [Fact]
        public void FlagEvent_MultipleFlags_AllSerialized()
        {
            var rec = new Recording();
            for (int i = 0; i < 5; i++)
            {
                rec.FlagEvents.Add(new FlagEvent
                {
                    ut = 100 + i * 50,
                    flagSiteName = $"Flag {i}",
                    placedBy = "Jeb Kerman",
                    plaqueText = $"Message {i}",
                    flagURL = "Squad/Flags/default",
                    latitude = i * 0.1,
                    longitude = i * 1.0,
                    altitude = 70 + i,
                    rotW = 1f,
                    bodyName = "Kerbin"
                });
            }

            var targetNode = new ConfigNode("PARSEK_RECORDING");
            TrajectoryTextSidecarCodec.SerializeTrajectoryInto(targetNode, rec);

            var deserialized = new Recording();
            TrajectoryTextSidecarCodec.DeserializeFlagEvents(targetNode, deserialized);

            Assert.Equal(5, deserialized.FlagEvents.Count);
            for (int i = 0; i < 5; i++)
            {
                Assert.Equal($"Flag {i}", deserialized.FlagEvents[i].flagSiteName);
                Assert.Equal($"Message {i}", deserialized.FlagEvents[i].plaqueText);
            }
        }
        // A Vessel cannot pass the null check headlessly (an uninitialized MonoBehaviour
        // compares equal to null), so every placedBy here reaches only the vessel half of
        // the guard. The placedBy half is redundant with CrewContainsKerbalNamed's own name
        // guard, which the cell below pins.
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("Jeb Kerman")]
        public void ShouldRecordFlagEvent_NullVessel_ReturnsFalse(string placedBy)
        {
            Assert.False(ParsekFlight.ShouldRecordFlagEvent(placedBy, null));
        }

        // The crew carries a null entry and an empty-named member, so without the name
        // guard a null name matches the null entry and an empty name matches the member.
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void CrewContainsKerbalNamed_NullOrEmptyName_ReturnsFalse(string kerbalName)
        {
            var crew = CreateCrewList("", "Jeb Kerman");
            crew.Insert(0, null);

            Assert.False(ParsekFlight.CrewContainsKerbalNamed(crew, kerbalName));
        }

        [Fact]
        public void CrewContainsKerbalNamed_MatchingCrewMember_ReturnsTrue()
        {
            var crew = CreateCrewList("Jeb Kerman", "Bill Kerman");

            Assert.True(ParsekFlight.CrewContainsKerbalNamed(crew, "Jeb Kerman"));
        }

        [Fact]
        public void CrewContainsKerbalNamed_NullCrew_ReturnsFalse()
        {
            Assert.False(ParsekFlight.CrewContainsKerbalNamed(null, "Jeb Kerman"));
        }

        [Fact]
        public void CrewContainsKerbalNamed_NullEntry_Ignored()
        {
            var crew = CreateCrewList("Bill Kerman");
            crew.Insert(0, null);

            Assert.True(ParsekFlight.CrewContainsKerbalNamed(crew, "Bill Kerman"));
        }

        [Fact]
        public void CrewContainsKerbalNamed_MissingCrewMember_ReturnsFalse()
        {
            var crew = CreateCrewList("Bill Kerman", "Bob Kerman");

            Assert.False(ParsekFlight.CrewContainsKerbalNamed(crew, "Jeb Kerman"));
        }

        [Fact]
        public void ResolveBackgroundFlagOwnerPid_MatchingCrew_ReturnsPid()
        {
            var crewByPid = new Dictionary<uint, List<ProtoCrewMember>>
            {
                { 100u, CreateCrewList("Bob Kerman") },
                { 200u, CreateCrewList("Valentina Kerman") },
            };
            var map = new List<KeyValuePair<uint, string>>
            {
                new KeyValuePair<uint, string>(100u, "recBob"),
                new KeyValuePair<uint, string>(200u, "recVal"),
            };

            uint pid = ParsekFlight.ResolveBackgroundFlagOwnerPid(
                "Valentina Kerman", map, p => crewByPid.TryGetValue(p, out var c) ? c : null);

            Assert.Equal(200u, pid);
        }

        [Fact]
        public void ResolveBackgroundFlagOwnerPid_NoMatch_ReturnsZero()
        {
            var crewByPid = new Dictionary<uint, List<ProtoCrewMember>>
            {
                { 100u, CreateCrewList("Bob Kerman") },
            };
            var map = new List<KeyValuePair<uint, string>>
            {
                new KeyValuePair<uint, string>(100u, "recBob"),
            };

            uint pid = ParsekFlight.ResolveBackgroundFlagOwnerPid(
                "Valentina Kerman", map, p => crewByPid.TryGetValue(p, out var c) ? c : null);

            Assert.Equal(0u, pid);
        }

        [Fact]
        public void ResolveBackgroundFlagOwnerPid_NullOrEmptyPlacedBy_ReturnsZero()
        {
            var map = new List<KeyValuePair<uint, string>>
            {
                new KeyValuePair<uint, string>(100u, "rec"),
            };
            Func<uint, List<ProtoCrewMember>> lookup = p => CreateCrewList("Valentina Kerman");

            Assert.Equal(0u, ParsekFlight.ResolveBackgroundFlagOwnerPid(null, map, lookup));
            Assert.Equal(0u, ParsekFlight.ResolveBackgroundFlagOwnerPid("", map, lookup));
        }

        [Fact]
        public void ResolveBackgroundFlagOwnerPid_NullArgs_ReturnsZero()
        {
            Func<uint, List<ProtoCrewMember>> lookup = p => CreateCrewList("Valentina Kerman");
            var map = new List<KeyValuePair<uint, string>>
            {
                new KeyValuePair<uint, string>(100u, "rec"),
            };

            Assert.Equal(0u, ParsekFlight.ResolveBackgroundFlagOwnerPid("Valentina Kerman", null, lookup));
            Assert.Equal(0u, ParsekFlight.ResolveBackgroundFlagOwnerPid("Valentina Kerman", map, null));
        }

        [Fact]
        public void ResolveBackgroundFlagOwnerPid_ZeroPidEntry_Skipped()
        {
            // pid 0 is not a real vessel and must be skipped before any crew lookup.
            var map = new List<KeyValuePair<uint, string>>
            {
                new KeyValuePair<uint, string>(0u, "recZero"),
                new KeyValuePair<uint, string>(200u, "recVal"),
            };
            var crewByPid = new Dictionary<uint, List<ProtoCrewMember>>
            {
                { 0u, CreateCrewList("Valentina Kerman") },
                { 200u, CreateCrewList("Valentina Kerman") },
            };

            uint pid = ParsekFlight.ResolveBackgroundFlagOwnerPid(
                "Valentina Kerman", map, p => crewByPid.TryGetValue(p, out var c) ? c : null);

            Assert.Equal(200u, pid);
        }

        [Fact]
        public void ResolveBackgroundFlagOwnerPid_FirstMatchWins()
        {
            var map = new List<KeyValuePair<uint, string>>
            {
                new KeyValuePair<uint, string>(300u, "recA"),
                new KeyValuePair<uint, string>(400u, "recB"),
            };
            // Both vessels report the kerbal as crew; the first enumerated entry wins.
            Func<uint, List<ProtoCrewMember>> lookup = p => CreateCrewList("Valentina Kerman");

            uint pid = ParsekFlight.ResolveBackgroundFlagOwnerPid("Valentina Kerman", map, lookup);

            Assert.Equal(300u, pid);
        }

        [Fact]
        public void ResolveBackgroundFlagOwnerPid_NullCrewFromLookup_Skipped()
        {
            var map = new List<KeyValuePair<uint, string>>
            {
                new KeyValuePair<uint, string>(100u, "recNull"),
                new KeyValuePair<uint, string>(200u, "recVal"),
            };
            var crewByPid = new Dictionary<uint, List<ProtoCrewMember>>
            {
                { 200u, CreateCrewList("Valentina Kerman") },
            };

            uint pid = ParsekFlight.ResolveBackgroundFlagOwnerPid(
                "Valentina Kerman", map, p => crewByPid.TryGetValue(p, out var c) ? c : null);

            Assert.Equal(200u, pid);
        }

        [Fact]
        public void AppendFlagEventToTreeRecording_AddsEventAndMarksDirty()
        {
            var rec = new Recording();
            Assert.False(rec.FilesDirty);

            ParsekFlight.AppendFlagEventToTreeRecording(rec,
                new FlagEvent { ut = 100, flagSiteName = "Mun Flag", placedBy = "Valentina Kerman", bodyName = "Mun" });

            Assert.Single(rec.FlagEvents);
            Assert.Equal("Mun Flag", rec.FlagEvents[0].flagSiteName);
            // Load-bearing: without MarkFilesDirty the .prec sidecar write is skipped
            // on the next OnSave and the flag is lost on reload.
            Assert.True(rec.FilesDirty);
        }

        [Fact]
        public void AppendFlagEventToTreeRecording_KeepsStableUtOrder()
        {
            var rec = new Recording();

            // Append out of order (e.g. a recording reused across a rewind/re-fly
            // already holds a higher-UT flag when the new lower-UT plant arrives).
            ParsekFlight.AppendFlagEventToTreeRecording(rec,
                new FlagEvent { ut = 300, flagSiteName = "Late" });
            ParsekFlight.AppendFlagEventToTreeRecording(rec,
                new FlagEvent { ut = 100, flagSiteName = "Early" });
            ParsekFlight.AppendFlagEventToTreeRecording(rec,
                new FlagEvent { ut = 200, flagSiteName = "Mid" });

            Assert.Equal(3, rec.FlagEvents.Count);
            Assert.Equal("Early", rec.FlagEvents[0].flagSiteName);
            Assert.Equal("Mid", rec.FlagEvents[1].flagSiteName);
            Assert.Equal("Late", rec.FlagEvents[2].flagSiteName);
        }

        [Fact]
        public void AppendFlagEventToTreeRecording_NullRecording_NoThrow()
        {
            ParsekFlight.AppendFlagEventToTreeRecording(null, new FlagEvent { ut = 1 });
        }

        [Theory]
        [InlineData("First landing!")]
        [InlineData("a - b")]
        [InlineData("")]
        public void TypedPlaque_TakesTheDateOffAgain(string typed)
        {
            const string date = "Year 1, Day 12, 3:45:30";
            Assert.Equal(typed, FlagEvent.TypedPlaque(ParsekFlight.FormatPlaqueWithDate(typed, date), date));
        }

        [Theory]
        [InlineData("Hello", "Year 1, Day 12, 3:45:30")]
        [InlineData("We came on Day 12", "Day 12")]
        [InlineData("Hello - Day 12", null)]
        public void TypedPlaque_LeavesAnotherTextAsItIs(string plaque, string date)
        {
            Assert.Equal(plaque, FlagEvent.TypedPlaque(plaque, date));
        }

        [Fact]
        public void FormatPlaqueWithDate_AppendsDateToText()
        {
            string result = ParsekFlight.FormatPlaqueWithDate("First landing!", "Year 1, Day 12, 3:45:30");
            Assert.Equal("First landing! - Year 1, Day 12, 3:45:30", result);
        }

        [Fact]
        public void FormatPlaqueWithDate_EmptyText_ReturnsDateOnly()
        {
            string result = ParsekFlight.FormatPlaqueWithDate("", "Year 1, Day 1, 0:00:00");
            Assert.Equal("Year 1, Day 1, 0:00:00", result);
        }

        [Fact]
        public void FormatPlaqueWithDate_NullText_ReturnsDateOnly()
        {
            string result = ParsekFlight.FormatPlaqueWithDate(null, "Year 1, Day 1, 0:00:00");
            Assert.Equal("Year 1, Day 1, 0:00:00", result);
        }

        [Fact]
        public void FormatPlaqueWithDate_EmptyDate_ReturnsOriginalText()
        {
            string result = ParsekFlight.FormatPlaqueWithDate("Hello", "");
            Assert.Equal("Hello", result);
        }

        [Fact]
        public void FormatPlaqueWithDate_BothEmpty_ReturnsEmpty()
        {
            string result = ParsekFlight.FormatPlaqueWithDate("", "");
            Assert.Equal("", result);
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static List<ProtoCrewMember> CreateCrewList(params string[] names)
        {
            var crew = new List<ProtoCrewMember>(names.Length);
            for (int i = 0; i < names.Length; i++)
                crew.Add(CreateCrewMember(names[i]));

            return crew;
        }

        private static ProtoCrewMember CreateCrewMember(string name)
        {
            var crew = (ProtoCrewMember)FormatterServices.GetUninitializedObject(typeof(ProtoCrewMember));
            var field = typeof(ProtoCrewMember).GetField("_name", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            field.SetValue(crew, name);
            return crew;
        }
    }
}
