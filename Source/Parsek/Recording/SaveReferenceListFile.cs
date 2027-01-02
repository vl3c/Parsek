using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// The file <c>saves/&lt;folder&gt;/Parsek/save-references.cache</c>: what
    /// <see cref="ParsekFileCollector"/> read in each save file of the folder, so the next run of
    /// the game need not read an unchanged save again. A derived cache like <c>.pann</c>, outside
    /// the save format registry: it holds nothing the saves do not, and any doubt about it
    /// (missing, truncated, damaged, another version, other reading rules, another folder)
    /// reads as no file at all. The folder is stored as a hash, so a copied save folder carries no
    /// path.
    /// </summary>
    internal static class SaveReferenceListFile
    {
        internal const string FileName = "save-references.cache";
        internal const int CurrentVersion = 2;
        /// <summary>
        /// Names the rules a list was made by, and is written into it: a list made by other rules
        /// could lack a name, and a file in use would be taken for unused. It is the fingerprint of
        /// the code that reads a save and keeps the list, so a build that changes none of it keeps
        /// the lists of the build before. <c>SaveReferenceListRulesTests</c> fails when that code
        /// changes and this does not, and prints the new value.
        /// </summary>
        internal const string ReadingRules = "0bb9127dd6639c21";
        private const uint Magic = 0x46525350; // "PSRF"
        private const int RulesLength = 16;
        private const int HeaderLength = 4 + 4 + RulesLength + 32;
        private const int CrcLength = 4;
        private const long MaxFileBytes = 64L * 1024 * 1024;

        internal sealed class Entry
        {
            /// <summary>Path relative to the save folder, forward slashes.</summary>
            public string RelativePath;
            public long Length;
            public DateTime LastWriteUtc;
            public SaveReferences References;
        }

        internal static string PathFor(string saveDir)
        {
            return Path.Combine(saveDir, "Parsek", FileName);
        }

        internal static byte[] Encode(string saveDir, string rules, IReadOnlyList<Entry> entries)
        {
            var strings = new List<string>();
            var indexes = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < entries.Count; i++)
            {
                foreach (HashSet<string> set in SetsOf(entries[i].References))
                {
                    foreach (string value in set)
                    {
                        if (indexes.ContainsKey(value))
                            continue;
                        indexes[value] = strings.Count;
                        strings.Add(value);
                    }
                }
            }

            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(Magic);
                writer.Write(CurrentVersion);
                writer.Write(RulesKey(rules));
                writer.Write(FolderKey(saveDir));
                writer.Write(strings.Count);
                for (int i = 0; i < strings.Count; i++)
                    writer.Write(strings[i]);
                writer.Write(entries.Count);
                for (int i = 0; i < entries.Count; i++)
                {
                    writer.Write(entries[i].RelativePath);
                    writer.Write(entries[i].Length);
                    writer.Write(entries[i].LastWriteUtc.Ticks);
                    foreach (HashSet<string> set in SetsOf(entries[i].References))
                    {
                        writer.Write(set.Count);
                        foreach (string value in set)
                            writer.Write(indexes[value]);
                    }
                }
                writer.Flush();
                writer.Write(Crc32.Compute(stream.GetBuffer(), 0, (int)stream.Length));
                writer.Flush();
                return stream.ToArray();
            }
        }

        /// <summary>
        /// Reads the file, or returns null with the reason. Never throws and never returns a part
        /// of a file.
        /// </summary>
        internal static List<Entry> TryRead(string saveDir, string rules, out string reason)
        {
            try
            {
                var info = new FileInfo(PathFor(saveDir));
                if (!info.Exists)
                {
                    reason = "no-file";
                    return null;
                }
                if (info.Length > MaxFileBytes)
                {
                    reason = "too-large";
                    return null;
                }
                return TryDecode(File.ReadAllBytes(info.FullName), saveDir, rules, out reason);
            }
            catch (Exception ex)
            {
                reason = "unreadable:" + ex.GetType().Name;
                return null;
            }
        }

        internal static List<Entry> TryDecode(byte[] data, string saveDir, string rules, out string reason)
        {
            if (data == null || data.Length < HeaderLength + CrcLength)
            {
                reason = "truncated";
                return null;
            }
            if (BitConverter.ToUInt32(data, 0) != Magic)
            {
                reason = "not-a-list-file";
                return null;
            }
            int version = BitConverter.ToInt32(data, 4);
            if (version != CurrentVersion)
            {
                reason = "other-version";
                return null;
            }
            int bodyEnd = data.Length - CrcLength;
            if (BitConverter.ToUInt32(data, bodyEnd) != Crc32.Compute(data, 0, bodyEnd))
            {
                reason = "damaged";
                return null;
            }
            try
            {
                using (var stream = new MemoryStream(data, 8, bodyEnd - 8, false))
                using (var reader = new BinaryReader(stream, new UTF8Encoding(false, true)))
                {
                    if (!SameBytes(reader.ReadBytes(RulesLength), RulesKey(rules)))
                    {
                        reason = "other-rules";
                        return null;
                    }
                    if (!SameBytes(reader.ReadBytes(32), FolderKey(saveDir)))
                    {
                        reason = "other-folder";
                        return null;
                    }

                    var strings = new string[ReadCount(reader, stream)];
                    for (int i = 0; i < strings.Length; i++)
                        strings[i] = reader.ReadString();
                    int count = ReadCount(reader, stream);
                    var entries = new List<Entry>(count);
                    for (int i = 0; i < count; i++)
                    {
                        var entry = new Entry
                        {
                            RelativePath = reader.ReadString(),
                            Length = reader.ReadInt64(),
                            LastWriteUtc = new DateTime(reader.ReadInt64(), DateTimeKind.Utc),
                            References = new SaveReferences(),
                        };
                        foreach (HashSet<string> set in SetsOf(entry.References))
                        {
                            int values = ReadCount(reader, stream);
                            for (int v = 0; v < values; v++)
                                set.Add(strings[reader.ReadInt32()]);
                        }
                        entries.Add(entry);
                    }
                    if (stream.Position != stream.Length)
                    {
                        reason = "trailing-bytes";
                        return null;
                    }
                    reason = null;
                    return entries;
                }
            }
            catch (Exception ex)
            {
                reason = "malformed:" + ex.GetType().Name;
                return null;
            }
        }

        /// <summary>A count can never exceed the bytes left: every item takes one or more.</summary>
        private static int ReadCount(BinaryReader reader, Stream stream)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > stream.Length - stream.Position)
                throw new InvalidDataException("count");
            return count;
        }

        private static HashSet<string>[] SetsOf(SaveReferences refs)
        {
            return new[] { refs.RecordingIds, refs.RecordingVersionKeys, refs.RewindPointIds, refs.RewindSaveNames };
        }

        private static byte[] RulesKey(string rules)
        {
            byte[] key = Encoding.ASCII.GetBytes(rules);
            if (key.Length != RulesLength)
                throw new ArgumentException("rules key length", nameof(rules));
            return key;
        }

        private static bool SameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                    return false;
            }
            return true;
        }

        private static byte[] FolderKey(string saveDir)
        {
            using (var sha = SHA256.Create())
                return sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(saveDir)));
        }
    }
}
