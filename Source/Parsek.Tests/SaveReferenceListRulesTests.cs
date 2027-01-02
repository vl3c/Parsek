using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The gate on <see cref="SaveReferenceListFile.ReadingRules"/>: the list of what each save
    /// names outlives an update of Parsek, so it must fall when the code that makes it changes. The
    /// constant is that code's fingerprint and is written into the list, so this test cannot be
    /// made green again without dropping the lists made by the old code. Comments, line ends and
    /// indentation do not count.
    /// </summary>
    public class SaveReferenceListRulesTests
    {
        private static readonly string RecordingDir = Path.GetFullPath(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek", "Recording"));

        private static string CodeOf(string fileName)
            => SourceScanText.ReadCode(Path.Combine(RecordingDir, fileName));

        /// <summary>The code a list hangs on, by name: what reads a save, what the list file holds,
        /// and the collector's steps that fill, take over and write it.</summary>
        private static List<KeyValuePair<string, string>> RulesCode()
        {
            string collector = CodeOf("ParsekFileCollector.cs");
            return new List<KeyValuePair<string, string>>
            {
                Part("scanner", CodeOf("SaveReferenceScanner.cs")),
                // Without the constant itself, which cannot hold its own fingerprint.
                Part("list file", CodeOf("SaveReferenceListFile.cs")
                    .Replace("\"" + SaveReferenceListFile.ReadingRules + "\"", "\"\"")),
                Part("read one save", MethodCode(collector, "private static bool TryGetReferrerReferences(")),
                Part("take the list over", MethodCode(collector, "private static void LoadListFile(")),
                Part("write the list", MethodCode(collector, "private static void WriteListFile(")),
                Part("age of a save", Statement(collector, "TimeSpan ListFileMinAge")),
            };
        }

        private static KeyValuePair<string, string> Part(string name, string code)
            => new KeyValuePair<string, string>(name, code);

        private static string MethodCode(string code, string declaration)
        {
            int start = OnlyIndexOf(code, declaration);
            string prepared = SourceScanText.MaskStringLiteralContents(code);
            int brace = prepared.IndexOf('{', start);
            return code.Substring(start, brace - start + SourceScanText.BraceMatchedBlock(prepared, brace).Length);
        }

        private static string Statement(string code, string declaration)
        {
            int start = OnlyIndexOf(code, declaration);
            return code.Substring(start, code.IndexOf(';', start) - start);
        }

        private static int OnlyIndexOf(string code, string declaration)
        {
            int at = code.IndexOf(declaration, StringComparison.Ordinal);
            Assert.True(at >= 0 && code.IndexOf(declaration, at + 1, StringComparison.Ordinal) < 0,
                "'" + declaration + "' must be in ParsekFileCollector.cs exactly once: name the code that took its place here");
            return at;
        }

        private static string Fingerprint(IEnumerable<KeyValuePair<string, string>> parts)
        {
            var text = new StringBuilder();
            foreach (var part in parts)
                text.Append(part.Key).Append('\n').Append(Regex.Replace(part.Value, @"\s+", " ").Trim()).Append('\n');
            using (var sha = SHA256.Create())
            {
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()))
                    .Take(8).Select(b => b.ToString("x2")));
            }
        }

        [Fact]
        public void ReadingRules_ChangeWithTheCodeThatMakesTheList()
        {
            string now = Fingerprint(RulesCode());
            Assert.True(now == SaveReferenceListFile.ReadingRules,
                "The code that reads what a save names, or keeps the list of it, changed: set "
                + "SaveReferenceListFile.ReadingRules to \"" + now + "\". Lists made by the old code are then "
                + "read as no list, once, and no file in use is taken for unused.");
        }

        /// <summary>A change in any part moves the fingerprint, one in its layout or comments does not.</summary>
        [Fact]
        public void Fingerprint_MovesWithEveryPart_NotWithLayoutOrComments()
        {
            List<KeyValuePair<string, string>> parts = RulesCode();
            string now = Fingerprint(parts);
            for (int i = 0; i < parts.Count; i++)
            {
                Assert.True(parts[i].Value.Trim().Length > 20, parts[i].Key);
                var changed = new List<KeyValuePair<string, string>>(parts);
                changed[i] = Part(parts[i].Key, parts[i].Value + "x");
                Assert.NotEqual(now, Fingerprint(changed));
            }

            const string before = "if (a)\n{\n    b(); // why\n}";
            const string after = "if (a)\r\n\t{\r\n\t\tb(); /* because */\r\n\t}";
            Assert.Equal(
                Fingerprint(new[] { Part("p", SourceScanText.StripCSharpComments(before)) }),
                Fingerprint(new[] { Part("p", SourceScanText.StripCSharpComments(after)) }));
        }

        /// <summary>
        /// What a list holds is decided inside the fingerprinted files: they use nothing else of
        /// Parsek but the checksum, so no change elsewhere can alter it unseen. By name in the
        /// source (a constant leaves no trace in IL) and by call in the IL (an extension method
        /// shows no type name).
        /// </summary>
        [Fact]
        public void ScannerAndListFile_UseNothingElseOfParsek()
        {
            Type[] own = { typeof(SaveReferences), typeof(SaveReferenceScanner), typeof(SaveReferenceListFile) };
            var allowed = new HashSet<Type>(own) { typeof(Crc32) };
            Type[] all;
            try { all = own[0].Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { all = e.Types.Where(t => t != null).ToArray(); }

            var foreign = new HashSet<string>(
                all.Where(t => !t.IsNested && !allowed.Contains(t)).Select(t => t.Name), StringComparer.Ordinal);
            string code = SourceScanText.MaskStringLiteralContents(CodeOf("SaveReferenceScanner.cs"))
                + SourceScanText.MaskStringLiteralContents(CodeOf("SaveReferenceListFile.cs"));
            string[] named = Regex.Matches(code, @"[A-Za-z_]\w*").Cast<Match>().Select(m => m.Value).Distinct().ToArray();
            Assert.Contains("Crc32", named);
            Assert.Empty(named.Where(foreign.Contains));

            const BindingFlags every = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
                | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            int calls = 0;
            foreach (Type type in all.Where(t => own.Contains(Outermost(t))))
            {
                foreach (MethodBase method in type.GetMethods(every).Cast<MethodBase>().Concat(type.GetConstructors(every)))
                {
                    foreach (MethodBase callee in IlFieldWriteWalk.NamedMethods(method))
                    {
                        if (callee.DeclaringType == null || callee.DeclaringType.Assembly != own[0].Assembly)
                            continue;
                        calls++;
                        Assert.True(allowed.Contains(Outermost(callee.DeclaringType)),
                            type.Name + "." + method.Name + " calls " + callee.DeclaringType.Name + "." + callee.Name);
                    }
                }
            }
            Assert.True(calls > 10, "calls seen: " + calls);
        }

        private static Type Outermost(Type type)
        {
            while (type.DeclaringType != null)
                type = type.DeclaringType;
            return type;
        }
    }
}
