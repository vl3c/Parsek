using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The rewind and Re-Fly temp saves are rewritten right after they are copied, while another
    /// program may still hold the fresh copy open (todo REWIND-SAVE-LOCKED-BY-OTHER-PROGRAM).
    /// </summary>
    [Collection("Sequential")]
    public class FileIOUtilsInPlaceSaveTests : IDisposable
    {
        private readonly string dir;
        private readonly string path;
        private readonly List<string> logLines = new List<string>();

        public FileIOUtilsInPlaceSaveTests()
        {
            dir = Path.Combine(Path.GetTempPath(), "parsek_inplace_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "rewind.sfs");
            File.WriteAllText(path, "UT = 1\n");
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }

        private static ConfigNode NodeWithUT(string ut)
        {
            var node = new ConfigNode();
            node.AddValue("UT", ut);
            return node;
        }

        private FileStream OpenAsAnotherReader()
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }

        [Fact]
        public void LockReleasedDuringTheWaits_SavesAndLogsTheAttempt()
        {
            FileStream reader = OpenAsAnotherReader();
            int waits = 0;
            try
            {
                FileIOUtils.SaveConfigNodeInPlace(NodeWithUT("2"), path, "Rewind", ms =>
                {
                    Assert.Equal(FileIOUtils.InPlaceSaveRetryMs, ms);
                    if (++waits == 2)
                        reader.Dispose();
                });
            }
            finally
            {
                reader.Dispose();
            }

            Assert.Equal(2, waits);
            Assert.Contains("UT = 2", File.ReadAllText(path));
            Assert.Contains(logLines, l => l.Contains("[Rewind]") && l.Contains("written on attempt 3"));
        }

        [Fact]
        public void LockNeverReleased_ThrowsAfterTheAttempts()
        {
            int waits = 0;
            using (OpenAsAnotherReader())
            {
                var ex = Assert.Throws<IOException>(() =>
                    FileIOUtils.SaveConfigNodeInPlace(NodeWithUT("2"), path, "Rewind", _ => waits++));
                Assert.True(FileIOUtils.IsSharingViolation(ex));
            }

            Assert.Equal(FileIOUtils.InPlaceSaveMaxAttempts - 1, waits);
            // Mono on Linux truncates on open before it reports the sharing violation.
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
                Assert.Contains("UT = 1", File.ReadAllText(path));
        }

        [Fact]
        public void OtherIOFailure_IsNotRetried()
        {
            int waits = 0;
            string missing = Path.Combine(dir, "no-such-folder", "rewind.sfs");
            Assert.Throws<DirectoryNotFoundException>(() =>
                FileIOUtils.SaveConfigNodeInPlace(NodeWithUT("2"), missing, "Rewind", _ => waits++));
            Assert.Equal(0, waits);
        }

        [Fact]
        public void UnlockedFile_SavesOnTheFirstAttemptWithoutALine()
        {
            FileIOUtils.SaveConfigNodeInPlace(NodeWithUT("2"), path, "Rewind",
                _ => throw new InvalidOperationException("no wait expected"));
            Assert.Contains("UT = 2", File.ReadAllText(path));
            Assert.DoesNotContain(logLines, l => l.Contains("locked by another program"));
        }
    }
}
