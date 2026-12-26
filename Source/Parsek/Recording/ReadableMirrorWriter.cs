using System;

namespace Parsek
{
    /// <summary>
    /// Writes a readable <c>.txt</c> copy of one of a recording's files, the same characters
    /// <c>ConfigNode.Save</c> would write (todo SAVE-FREEZE-MANY-RECORDINGS). The copies are
    /// written in the save that writes the recording, never later: a copy on disk is never older
    /// than its recording.
    /// </summary>
    internal static class ReadableMirrorWriter
    {
        // One buffer for every copy: a long recording's text is megabytes, and a new array per
        // save would be garbage the player pays for later.
        private static readonly ConfigNodeFileText scratch = new ConfigNodeFileText(64 * 1024);

        internal static void Write(string path, Action<ConfigNodeFileText> fill)
        {
            scratch.Clear();
            fill(scratch);
            FileIOUtils.SafeWriteBytes(scratch.Bytes, scratch.Length, path, "RecordingStore", flushToDisk: true);
        }
    }
}
