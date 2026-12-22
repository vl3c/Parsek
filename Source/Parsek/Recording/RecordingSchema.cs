namespace Parsek
{
    /// <summary>
    /// Owns the recording format/schema constants. They live here rather than on
    /// <see cref="RecordingStore"/> so the <see cref="Recording"/> data type can stamp
    /// itself without referencing the store that holds it (the store sits above
    /// Recording in the dependency graph, and the field initializers made the edge
    /// bidirectional). <see cref="RecordingStore"/> forwards both names, so
    /// <c>RecordingStore.CurrentRecordingFormatVersion</c> /
    /// <c>RecordingStore.CurrentRecordingSchemaGeneration</c> remain the spelling the
    /// existing callers and the docs use.
    /// </summary>
    internal static class RecordingSchema
    {
        // The recording format names the recording's own trajectory layout, shared with the PSK0
        // header formatVersion (design-recorder-format-step.md 4.1, 6.1). 1 is the 1.0 baseline,
        // the row-per-point layout; 2 is the column layout (one Deflate block with a CRC) every
        // recording this build creates gets. A recording keeps the number it was created with:
        // an older layout loads through its decode branch and is written back in that layout,
        // never re-encoded, except that an optimizer merge with a newer-layout piece writes the
        // merged recording in the newer layout (RecordingOptimizer.MergeInto).
        public const int CurrentRecordingFormatVersion = 2;

        // Format 1 / generation 4 is the 1.0 save-format baseline. Recordings and
        // sidecars carrying a different generation are rejected on load (reasons
        // "generation-missing" / "generation-older" / "generation-newer"). Only a
        // shape change (a renamed or removed key, a changed layout) bumps it; an
        // additive enum member does not.
        public const int CurrentRecordingSchemaGeneration = 4;
    }
}
