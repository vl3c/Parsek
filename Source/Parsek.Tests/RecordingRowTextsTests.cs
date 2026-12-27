using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo LIST-WINDOW-HITCH-EVERY-5-S: the texts the Recordings and Missions rows keep between
    /// passes. After a change to any value a text is made of, the kept text equals one made from
    /// scratch; without a change it is the same object.
    /// </summary>
    [Collection("Sequential")]
    public class RecordingRowTextsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RecordingRowTextsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.ResetForTesting();
            ParsekTimeFormat.KerbinTimeOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekTimeFormat.KerbinTimeOverrideForTesting = null;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static string Show(GUIContent content) => content.text + "\n--\n" + content.tooltip;

        // ---- a recording's row ----

        private static Recording Evaluated() => new Recording
        {
            RecordingId = "r1", VesselName = "Kerbal <X>", SegmentPhase = "exo", SegmentBodyName = "Kerbin",
            SegmentRole = "ascent", EvaCrewName = null, LaunchSiteName = "Launch Pad", StartSituation = "Prelaunch",
            StartBiome = "KSC", StartBodyName = "Kerbin", EndBiome = "Shores", TerminalOrbitBody = "Kerbin",
            TerminalStateValue = TerminalState.Landed,
        };

        private static string RowText(RecordingsTableUI.RecordingRowTexts texts, Recording rec)
            => Show(RecordingsTableUI.RowName(texts, rec)) + "\n==\n" + RecordingsTableUI.RowPhaseLabel(texts, rec) + "\n==\n" + Show(Status(texts, rec));

        private static GUIContent Status(RecordingsTableUI.RecordingRowTexts texts, Recording rec, string parent = "Lander",
            string word = "Landed", double altitude = 100, double speed = 50, int points = 5, string manifest = "5 fuel",
            string visual = "seen", string chain = "2 of 3", string partner = "docked")
            => RecordingsTableUI.RowStatus(texts, rec, parent, word,
                new RecordingStats { maxAltitude = altitude, maxSpeed = speed, pointCount = points },
                manifest, visual, chain, partner);

        // catches: a row text that reads a field of the recording its snapshot does not list.
        [Fact]
        public void EveryFieldOfARecording_ReachesTheRowTexts()
        {
            var other = Evaluated();
            other.RecordingId = "r2";
            other.VesselName = "Other";
            other.SegmentPhase = "surface";
            other.SegmentBodyName = other.StartBodyName = other.TerminalOrbitBody = "Mun";
            var texts = new RecordingsTableUI.RecordingRowTexts();
            int changes = 0, changed = 0;
            // On foot and aboard: the EVA rows compose their places from other fields.
            foreach (string kerbal in new[] { null, "Jeb Kerman" })
            {
                Recording rec = Evaluated();
                rec.EvaCrewName = kerbal;
                foreach (KeyValuePair<string, Action> change in RecordingFieldChanges.Of(rec, other))
                {
                    string before = RowText(texts, rec);
                    change.Value();
                    changes++;
                    string expected = RowText(new RecordingsTableUI.RecordingRowTexts(), rec);
                    Assert.True(expected == RowText(texts, rec), change.Key + ": the row still shows " + before);
                    if (expected != before) changed++;
                }
            }
            Assert.True(changes > 100 && changed >= 15, changed + " of " + changes + " changes moved a text");
        }

        [Fact]
        public void EveryArgumentOfTheStatusCell_ReachesIt()
        {
            Recording rec = Evaluated();
            var texts = new RecordingsTableUI.RecordingRowTexts();
            GUIContent first = Status(texts, rec);
            Assert.Same(first, Status(texts, rec));
            string plain = Show(first);
            foreach (GUIContent moved in new[]
                     {
                         Status(texts, rec, word: "T-5m"),
                         Status(texts, rec, altitude: 71000),
                         Status(texts, rec, speed: 2200),
                         Status(texts, rec, points: 0),
                         Status(texts, rec, manifest: "6 fuel"),
                         Status(texts, rec, visual: "hidden"),
                         Status(texts, rec, chain: "3 of 3"),
                         Status(texts, rec, partner: null),
                     })
                Assert.NotEqual(plain, Show(moved));
            rec.EvaCrewName = "Jeb Kerman";
            Assert.NotEqual(Show(Status(texts, rec, parent: "Lander")), Show(Status(texts, rec, parent: "Rover")));
        }

        [Fact]
        public void SameRow_KeepsItsObjects()
        {
            Recording rec = Evaluated();
            var texts = new RecordingsTableUI.RecordingRowTexts();
            GUIContent name = RecordingsTableUI.RowName(texts, rec);
            string phase = RecordingsTableUI.RowPhaseLabel(texts, rec);
            rec.VesselName = new string(rec.VesselName.ToCharArray());
            Assert.Same(name, RecordingsTableUI.RowName(texts, rec));
            Assert.Same(phase, RecordingsTableUI.RowPhaseLabel(texts, rec));
        }

        // ---- numbers, dates, durations ----

        // catches: a date in the old calendar after the player changes the setting.
        [Fact]
        public void Figures_FollowTheCalendar()
        {
            int printed = 0;
            var figures = new KeptRowTexts(ut => "date " + ut.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + " print " + (++printed));
            figures.BeginPass();
            string date = figures.Date(100), duration = figures.Duration(100000);
            Assert.Equal(ParsekTimeFormat.FormatDuration(100000), duration);
            figures.BeginPass();
            Assert.Same(date, figures.Date(100));
            Assert.Same(duration, figures.Duration(100000));
            Assert.NotEqual(date, figures.Date(100.5));
            Assert.Equal(2, printed);

            ParsekTimeFormat.KerbinTimeOverrideForTesting = false;
            figures.BeginPass();
            Assert.NotEqual(date, figures.Date(100));
            Assert.NotEqual(duration, figures.Duration(100000));
            Assert.Equal(ParsekTimeFormat.FormatDuration(100000), figures.Duration(100000));
            Assert.Contains(logLines, l => l.Contains("[UI]") && l.Contains("Kept date and duration texts dropped"));
        }

        [Fact]
        public void Figures_NumbersReadLikeTheNumber()
        {
            var figures = new KeptRowTexts(ut => "");
            foreach (int n in new[] { 0, 7, 551, 4095, 4096, 100000, -3 })
                Assert.Equal(n.ToString(System.Globalization.CultureInfo.InvariantCulture), figures.Number(n));
            Assert.Same(figures.Number(551), figures.Number(551));
        }

        // ---- the snapshot ----

        private static bool Read(InputSnapshot inputs, params object[] values)
        {
            inputs.Begin();
            foreach (object v in values)
                if (v is double d) inputs.Number(d);
                else if (v is bool b) inputs.Flag(b);
                else inputs.Text((string)v);
            return inputs.End();
        }

        [Fact]
        public void Snapshot_SeesEveryDifference_AndOnlyThat()
        {
            var inputs = new InputSnapshot(1, 1);
            Assert.True(Read(inputs), "the first read is always a change");
            Assert.False(Read(inputs));
            Assert.True(Read(inputs, "a", "b", 1.0, false));
            Assert.False(Read(inputs, "a", new string('b', 1), 1.0, false));
            Assert.True(Read(inputs, "a", "c", 1.0, false));
            Assert.True(Read(inputs, "a", "c", 1.5, false));
            Assert.True(Read(inputs, "a", "c", 1.5, true));
            Assert.True(Read(inputs, "a", null, 1.5, true));
            Assert.True(Read(inputs, "a", 1.5, true), "a value less");
            Assert.True(Read(inputs, "a", null, 1.5, true), "a value more");
            Assert.False(Read(inputs, "a", null, 1.5, true));
            Assert.True(Read(inputs, "a", null, double.NaN, true));
            Assert.False(Read(inputs, "a", null, double.NaN, true));
        }

        // catches: a value left over from an older, longer pass read as the last pass's one.
        [Fact]
        public void Snapshot_ForgetsWhatAShorterPassLeftOut()
        {
            var inputs = new InputSnapshot();
            Read(inputs, "a", "b");
            Read(inputs, "a");
            Assert.True(Read(inputs, "a", null));
            Assert.True(Read(inputs, "a", "b"));
        }

        // catches: a pass that threw half way hiding what it had read so far.
        [Fact]
        public void Snapshot_AnUnfinishedPassIsStillAChange()
        {
            var inputs = new InputSnapshot();
            Read(inputs, "a", "b");
            inputs.Begin();
            inputs.Text("changed");
            Assert.True(Read(inputs, "changed", "b"));
            Assert.False(Read(inputs, "changed", "b"));
        }

        [Fact]
        public void Snapshot_ComparesAListByIdentity()
        {
            var inputs = new InputSnapshot();
            var list = new int[1];
            inputs.Begin(); inputs.Same(list); inputs.End();
            inputs.Begin(); inputs.Same(list); Assert.False(inputs.End());
            inputs.Begin(); inputs.Same(new int[1]); Assert.True(inputs.End());
        }

        // ---- the Missions rows ----

        [Fact]
        public void VesselRow_EveryPartReachesTheKeptText()
        {
            var labels = new KeptLabels();
            GUIContent Row(string connector = "|", string caret = "v ", string name = "Lander", string partial = "",
                string phrase = "docked", string aboard = "pod x1", bool renameable = true, bool locked = false)
            {
                labels.BeginPass();
                return MissionsWindowUI.VesselRowContent(labels.Next(), connector, caret, name, partial, phrase,
                    aboard, renameable, locked);
            }

            GUIContent first = Row();
            Assert.Same(first, Row());
            string plain = Show(first);
            foreach (Func<GUIContent> moved in new Func<GUIContent>[]
                     {
                         () => Row(connector: "+"), () => Row(caret: "> "), () => Row(name: "Rover"),
                         () => Row(partial: " (partial)"), () => Row(phrase: "undocked"), () => Row(aboard: "pod x2"),
                         () => Row(renameable: false), () => Row(locked: true),
                     })
            {
                Assert.NotEqual(plain, Show(moved()));
                Assert.Equal(plain, Show(Row()));
            }
        }

        [Fact]
        public void SummaryLine_EveryPartReachesTheKeptText()
        {
            var labels = new KeptLabels();
            var facts = new MissionPresentation.MissionSummaryFacts
            {
                BodyPath = "Kerbin -> Mun", CrewCount = 1, CrewNames = new List<string> { "Jeb Kerman" },
                TerminalWord = "Landed", DetailTooltip = "Detail",
            };
            GUIContent Line(MissionPresentation.MissionSummaryFacts f, string start = "Y1, D1", string end = "Y1, D2",
                string duration = "1d", string next = "Next launch T- 5m", bool warned = false, bool authoring = true,
                string cell = "T- 5m", string warning = "late")
            {
                labels.BeginPass();
                return MissionsWindowUI.SummaryContent(labels.Next(), f, start, end, duration, next, warned,
                    authoring, cell, warning);
            }

            GUIContent first = Line(facts);
            Assert.Same(first, Line(facts));
            string plain = Show(first);
            MissionPresentation.MissionSummaryFacts With(Func<MissionPresentation.MissionSummaryFacts,
                MissionPresentation.MissionSummaryFacts> edit) => edit(facts);
            foreach (Func<GUIContent> moved in new Func<GUIContent>[]
                     {
                         () => Line(With(f => { f.BodyPath = "Kerbin"; return f; })),
                         () => Line(With(f => { f.CrewNames = new List<string> { "Bob Kerman" }; return f; })),
                         () => Line(With(f => { f.CrewNames = null; f.CrewCount = 3; return f; })),
                         () => Line(With(f => { f.TerminalWord = "Lost"; return f; })),
                         () => Line(With(f => { f.DetailTooltip = "Other detail"; return f; })),
                         () => Line(facts, duration: "2d"), () => Line(facts, next: "Next launch T- 4m"),
                         () => Line(facts, warned: true), () => Line(facts, authoring: false),
                         () => Line(facts, warning: "early"),
                     })
            {
                Assert.NotEqual(plain, Show(moved()));
                Assert.Equal(plain, Show(Line(facts)));
            }
            // The dates show only on a mission with no body path.
            facts.BodyPath = null;
            string dated = Show(Line(facts));
            Assert.NotEqual(dated, Show(Line(facts, start: "Y2, D1")));
            Assert.Equal(dated, Show(Line(facts)));
            Assert.NotEqual(dated, Show(Line(facts, end: "Y2, D2")));
        }

        // catches: two rows of one pass sharing a text, or a scrolled list showing the row that
        // had this place in the last pass.
        [Fact]
        public void KeptLabels_FollowTheRowsThatTookTheirPlaces()
        {
            var labels = new KeptLabels();
            List<string> Pass(params string[] names)
            {
                labels.BeginPass();
                return names.Select(n => MissionsWindowUI.VesselRowContent(
                    labels.Next(), "", "", n, "", "", null, true, false).text).ToList();
            }

            Assert.Equal(new[] { "A", "B", "C" }, Pass("A", "B", "C"));
            Assert.Equal(new[] { "B", "C", "D" }, Pass("B", "C", "D"));
            Assert.Equal(new[] { "D" }, Pass("D"));
            Assert.Equal(new[] { "D", "C", "D" }, Pass("D", "C", "D"));
        }
    }
}
