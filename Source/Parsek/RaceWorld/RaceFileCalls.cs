using System;
using System.IO;

namespace Parsek
{
    /// <summary>
    /// The file system as <see cref="RaceMainThreadTransport"/> uses it where a sync program can hold a
    /// call up, so that a test can. Windows says of a file that only its name is on this PC through
    /// attribute bits <see cref="FileAttributes"/> has no name for but the first; elsewhere no file has
    /// them. A program that wants its files left alone can refuse the mark, so setting it never throws.
    /// </summary>
    internal class RaceFileCalls
    {
        /// <summary>FILE_ATTRIBUTE_OFFLINE, RECALL_ON_OPEN and RECALL_ON_DATA_ACCESS: opening or reading it downloads it.</summary>
        internal const int OnlineOnly = 0x1000 | 0x40000 | 0x400000;
        /// <summary>FILE_ATTRIBUTE_PINNED: always keep it on this PC.</summary>
        internal const int Pinned = 0x80000;
        /// <summary>The bits <c>SetFileAttributes</c> takes back: read-only, hidden, system, archive, temporary, offline, not indexed.</summary>
        private const int Settable = 0x3127;

        /// <summary>False when there is no file or folder of that name.</summary>
        internal virtual bool TryGetAttributes(string path, out int attributes)
        {
            attributes = 0;
            try
            {
                attributes = (int)File.GetAttributes(path);
                return true;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (DirectoryNotFoundException)
            {
                return false;
            }
        }

        /// <summary>Asks the sync program to keep a file or folder on this PC.</summary>
        internal virtual void Pin(string path)
        {
            try
            {
                int attributes;
                if (TryGetAttributes(path, out attributes))
                    File.SetAttributes(path, (FileAttributes)(attributes & Settable | Pinned));
            }
            catch (Exception ex)
            {
                ParsekLog.Verbose("RaceSync", "not pinned: " + ex.GetType().Name);
            }
        }

        /// <summary>Until the bytes written so far are on the disk itself, and not in the system's memory.</summary>
        internal virtual void FlushToDisk(FileStream stream)
        {
            stream.Flush(true);
        }

        /// <summary>Without a lock: a sync program must be able to replace the file meanwhile.</summary>
        internal virtual Stream OpenRead(string path)
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }
    }
}
