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
    }
}
