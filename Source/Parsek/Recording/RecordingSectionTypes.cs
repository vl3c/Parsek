using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// One Mission Profile section as the recording-to-sections lookup returns it
    /// (docs/dev/design-mission-profile.md 4.9 and 4.10): a top-level phase of one vessel line's
    /// plan, with the label the Profile window prints for it. A Prelaunch phase is folded into
    /// the section after it, as the window folds it into Launch.
    /// </summary>
    internal sealed class RecordingSection
    {
        public string LineId;
        /// <summary>Position among its line's sections, from 0: the identity inside the line.</summary>
        public int Index;
        public double StartUT;
        public double EndUT;
        public string Label;
        public ProfilePhaseKind Kind;
        public string Body;
        public string TargetBody;
        /// <summary>The line's maneuvers whose first burn starts in this section (the last
        /// section also takes one starting at its end), in UT order: <see cref="PhasePlan.ManeuverSpans"/>.</summary>
        public IReadOnlyList<ProfileManeuverSpan> Maneuvers = Array.Empty<ProfileManeuverSpan>();
        /// <summary>The SOI changes inside the section (its own and its sub-phases'), in UT order.</summary>
        public IReadOnlyList<RecordingSoiChange> SoiChanges = Array.Empty<RecordingSoiChange>();
        /// <summary>The orbit the section starts on and the one it ends on (<see cref="ProfilePhase.FirstOrbit"/>,
        /// <see cref="ProfilePhase.LastOrbit"/>); a folded Prelaunch keeps the next phase's.</summary>
        public ProfileOrbit FirstOrbit;
        public ProfileOrbit LastOrbit;
        /// <summary>Why an Unclassified section is one (<see cref="ProfilePhase.UnclassifiedReason"/>); null otherwise.</summary>
        public string UnclassifiedReason;
        /// <summary>The conics of the line's pieces (<see cref="Recording.OrbitSegments"/>, the
        /// surface the map draws, predicted ones included) whose start lies in this section, in
        /// UT order, one per start UT. Read by the map's implicit cut (G2b), which compares
        /// adjacent conics of one orbit section.</summary>
        public IReadOnlyList<OrbitSegment> Conics = Array.Empty<OrbitSegment>();
        /// <summary>The line's atmosphere passes (dips) whose entry lies in this section, in UT
        /// order: from a <see cref="ProfileEventKind.Pass"/> or pass
        /// <see cref="ProfileEventKind.AtmosphereEntry"/> event to the line's next
        /// <see cref="ProfileEventKind.AtmosphereExit"/>. Read by the map's air-pass draw stop
        /// (design-map-lines-by-section.md 8.1 Q2).</summary>
        public IReadOnlyList<RecordingAirPass> AirPasses = Array.Empty<RecordingAirPass>();
    }

    /// <summary>One atmosphere pass of a line: entry to exit. <see cref="ExitUT"/> is NaN when
    /// the line leaves no exit after the entry (the pass lands, or the line ends in the air).</summary>
    internal struct RecordingAirPass
    {
        public double EntryUT;
        public double ExitUT;

        public RecordingAirPass(double entryUT, double exitUT)
        {
            EntryUT = entryUT;
            ExitUT = exitUT;
        }
    }

    /// <summary>One change of body on a line: the instant the next body's SOI begins.</summary>
    internal struct RecordingSoiChange
    {
        public double UT;
        public string FromBody;
        public string ToBody;

        public RecordingSoiChange(double ut, string fromBody, string toBody)
        {
            UT = ut;
            FromBody = fromBody;
            ToBody = toBody;
        }
    }

    /// <summary>Why a recording has no sections (<see cref="RecordingSectionSlice.NoneReason"/>).
    /// Kept apart from the builder so the answer types name nothing of the Profile build.</summary>
    internal static class RecordingSectionReason
    {
        internal const string NoRecordingId = "no-recording-id";
        internal const string NoTree = "tree-not-committed";
        internal const string BuildFailed = "build-failed";
        internal const string NotOnALine = "not-on-a-line";
        internal const string PartnerLeg = "partner-leg";
        internal const string CollapsedToEvent = "collapsed-to-event";
        internal const string MergedLine = "merged-into-another-line";
        internal const string HiddenLine = "hidden-line";
        internal const string NoPlan = "no-plan";
        internal const string LineHasNoSection = "line-has-no-section";
    }

    /// <summary>
    /// One drawn Profile line as the lookup returns it: every section of the line, first to
    /// last, shared by every recording that is a piece of it (a line spans pieces). A
    /// consumer that draws a whole line (the map) reads <see cref="Sections"/>; one that draws
    /// a recording reads the slice's own <see cref="RecordingSectionSlice.Sections"/>.
    /// </summary>
    internal sealed class RecordingSectionLine
    {
        public string LineId;
        public IReadOnlyList<RecordingSection> Sections;
        /// <summary>The plan's span (<see cref="PhasePlan.StartUT"/>, <see cref="PhasePlan.EndUT"/>):
        /// the first piece's start to the line's end, its predicted tail included. The first
        /// section can start later than <see cref="LineStartUT"/> (a piece that starts before
        /// its first track section).</summary>
        public double LineStartUT = double.NaN;
        public double LineEndUT = double.NaN;
        /// <summary>An EVA kerbal's line (<see cref="PhasePlan.IsEva"/>), grouped by its own rules.</summary>
        public bool IsEva;
        /// <summary>Null when the plan's phases tile the line; else what broke it
        /// (<see cref="PhasePlan.TilingProblem"/>).</summary>
        public string TilingProblem;
    }

    /// <summary>
    /// One recording's answer, never null: the line that holds it and the sections that cover
    /// the recording's own UT range (the lookup's covering rule), or a "none"
    /// answer whose <see cref="NoneReason"/> says why there are no sections (one of the
    /// <see cref="RecordingSectionReason"/> values), so every consumer can log it. Built once per
    /// plan and shared, never mutated after the build.
    /// </summary>
    internal sealed class RecordingSectionSlice
    {
        public string RecordingId;
        /// <summary>The line that holds the recording; null on a none answer that has no line.</summary>
        public RecordingSectionLine Line;
        public double StartUT;
        public double EndUT;
        /// <summary>The sections over the recording's own UT range; empty on a none answer.</summary>
        public IReadOnlyList<RecordingSection> Sections = Array.Empty<RecordingSection>();
        /// <summary>Null when the recording reads a line with sections; else why not.</summary>
        public string NoneReason;

        public string LineId => Line?.LineId;
        public IReadOnlyList<RecordingSection> LineSections => Line?.Sections ?? Array.Empty<RecordingSection>();
        public bool HasSections => NoneReason == null && Sections != null && Sections.Count > 0;

        internal static RecordingSectionSlice None(string recordingId, string reason, RecordingSectionLine line = null)
            => new RecordingSectionSlice { RecordingId = recordingId, Line = line, NoneReason = reason,
                StartUT = double.NaN, EndUT = double.NaN };
    }

    /// <summary>
    /// The read side of the recording-to-sections lookup: the answer for one recording of one
    /// committed tree, never null. Declared here, beside the answer types, so a module below
    /// Missions (the map renderer in Display) can read the lookup without naming the Missions
    /// cache that implements it.
    /// </summary>
    internal interface IRecordingSectionSource
    {
        RecordingSectionSlice ForRecording(string treeId, string recordingId);

        /// <summary>Appends every answer of one committed tree to <paramref name="into"/>,
        /// building the tree on its first question exactly as <see cref="ForRecording"/> does
        /// (the map builds a tree's groups once, from all its lines). Appends nothing for an
        /// empty tree id.</summary>
        void CollectTree(string treeId, List<RecordingSectionSlice> into);
    }
}
