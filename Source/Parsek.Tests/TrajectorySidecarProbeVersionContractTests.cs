using System;
using System.Globalization;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    public class TrajectorySidecarProbeVersionContractTests
    {
        [Fact]
        public void CurrentVersionPair_IsAccepted()
        {
            Assert.True(RecordingSidecarStore.IsAcceptableSidecarVersionLag(
                RecordingStore.CurrentRecordingFormatVersion,
                RecordingStore.CurrentRecordingFormatVersion));
        }

        [Fact]
        public void PreBaselineEqualVersionPair_IsRejected()
        {
            int preBaseline = SaveFormat.RecordingFormat.Baseline - 1;
            Assert.False(RecordingSidecarStore.IsAcceptableSidecarVersionLag(preBaseline, preBaseline));
        }

        [Fact]
        public void OlderRegisteredLayoutPair_IsAccepted()
        {
            // A recording committed in the row layout keeps it: format 1 metadata beside a
            // header-1 sidecar is current for that recording, never a lag to upgrade.
            Assert.Equal(2, RecordingStore.CurrentRecordingFormatVersion);
            Assert.True(RecordingSidecarStore.IsAcceptableSidecarVersionLag(
                TrajectorySidecarBinary.V1FormatVersion,
                TrajectorySidecarBinary.V1FormatVersion));
        }

        [Fact]
        public void NewerEqualVersionPair_IsRejected()
        {
            int newer = RecordingStore.CurrentRecordingFormatVersion + 1;
            Assert.False(RecordingSidecarStore.IsAcceptableSidecarVersionLag(newer, newer));
        }

        [Fact]
        public void MismatchedVersionPair_IsRejected()
        {
            Assert.False(RecordingSidecarStore.IsAcceptableSidecarVersionLag(
                RecordingStore.CurrentRecordingFormatVersion - 1,
                RecordingStore.CurrentRecordingFormatVersion));
        }

        [Fact]
        public void TextFile_CurrentVersion_IsRejectedAsMagicMismatch()
        {
            string path = SaveTextSidecar(RecordingStore.CurrentRecordingFormatVersion);
            try
            {
                TrajectorySidecarProbe probe;
                Assert.True(RecordingSidecarStore.TryProbeTrajectorySidecar(path, out probe));

                Assert.False(probe.Supported);
                Assert.Equal(TrajectorySidecarEncoding.UnknownBinary, probe.Encoding);
                Assert.Equal(-1, probe.FormatVersion);
                Assert.Equal("magic-mismatch", probe.FailureReason);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static string SaveTextSidecar(int formatVersion)
        {
            string path = Path.Combine(
                Path.GetTempPath(),
                "parsek-text-sidecar-probe-" + Guid.NewGuid().ToString("N") + ".prec");
            var node = new ConfigNode("PARSEK_RECORDING");
            node.AddValue("version", formatVersion.ToString(CultureInfo.InvariantCulture));
            node.AddValue("recordingId", "probe-rec");
            node.AddValue("sidecarEpoch", "3");
            node.Save(path);
            return path;
        }
    }
}
