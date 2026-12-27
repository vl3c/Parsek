using System;
using System.Collections.Generic;

namespace Parsek.Tests
{
    /// <summary>
    /// Shared text preparation for the source-scanning test cells (the ones that assert a
    /// PRODUCT call site exists, because the site itself is an IMGUI draw path with no
    /// headless seam).
    ///
    /// <para><b>Why this exists.</b> A raw substring / regex scan over source text reads
    /// COMMENTS as code. Every such cell is therefore vacuously green the moment the needle
    /// it looks for appears in a comment near the site - which is exactly what a comment
    /// explaining the guard says. The house rule ("guards that derive a set from source walk
    /// the AST, never regex over source text") has no Roslyn in this test assembly, so the
    /// next best thing is this: blank the comments out first, so what the scan matches is
    /// code.</para>
    ///
    /// <para><b>Length is preserved.</b> Every helper here replaces characters one-for-one
    /// with spaces (newlines kept as newlines), so an index into the prepared text is the
    /// SAME index in the original file. Line numbers, line-based slicing and offsets taken
    /// from one can be used against the other.</para>
    /// </summary>
    internal static class SourceScanText
    {
        /// <summary>
        /// <paramref name="source"/> with every line ending made <c>\n</c> (a <c>\r\n</c> pair
        /// and a lone <c>\r</c> alike). A gate that anchors on a multi-line literal or splits on
        /// <c>\n</c> reads its sources through this, so a Windows checkout
        /// (<c>core.autocrlf=true</c>) gets the same verdicts as a Linux one.
        /// </summary>
        internal static string NormalizeLineEndings(string source)
            => source == null ? null
                : source.IndexOf('\r') < 0 ? source // the same instance, so the caches keyed by it hit
                : source.Replace("\r\n", "\n").Replace('\r', '\n');

        /// <summary>A source file read with its line endings normalized
        /// (<see cref="NormalizeLineEndings"/>).</summary>
        internal static string ReadSourceText(string path)
            => NormalizeLineEndings(SourceTextCache.ReadAllText(path));

        /// <summary>The code of a source file, its comments blanked (<see cref="StripCSharpComments"/>): what a gate reads that
        /// asserts a call is there, so that a call commented out is a call that is gone.</summary>
        internal static string ReadCode(string path)
            => StripCSharpComments(SourceTextCache.ReadAllText(path));

        /// <summary>
        /// Returns <paramref name="source"/> with every <c>//</c> line comment (<c>///</c>
        /// doc comments included) and every <c>/* */</c> block comment replaced by spaces,
        /// leaving string and character literals untouched: <c>"http://x"</c> and
        /// <c>"/* not a comment */"</c> survive whole. Verbatim (<c>@"..."</c>, <c>$@"..."</c>,
        /// <c>@$"..."</c>) and interpolated strings are handled; newlines are preserved, so
        /// the result has the same length and the same line count as the input.
        /// </summary>
        internal static string StripCSharpComments(string source)
        {
            if (string.IsNullOrEmpty(source)) return source ?? string.Empty;
            return Stripped.GetValue(source, s => new Derived(StripCSharpCommentsCore(s))).Text;
        }

        /// <summary>
        /// Whether <paramref name="raw"/> holds any of <paramref name="literals"/>: the cheap
        /// question a gate asks of a file's raw text before it strips the file. Blanking
        /// comments and literal contents only turns characters into spaces, so a literal with
        /// no whitespace in it is in the stripped text only where it is in the raw text, and a
        /// file this refuses has no hit. A literal WITH whitespace could appear by blanking
        /// (<c>new/**/X</c>), so it is refused as a question.
        /// </summary>
        internal static bool HoldsAny(string raw, params string[] literals)
        {
            if (literals == null || literals.Length == 0)
                throw new ArgumentException("no literal to look for", nameof(literals));
            bool found = false;
            foreach (string literal in literals)
            {
                if (string.IsNullOrEmpty(literal) || HasWhiteSpace(literal))
                    throw new ArgumentException("a literal must be non-empty and hold no whitespace: '" + literal + "'",
                        nameof(literals));
                found = found || raw.IndexOf(literal, StringComparison.Ordinal) >= 0;
            }
            return found;
        }

        private static bool HasWhiteSpace(string literal)
        {
            foreach (char c in literal)
                if (char.IsWhiteSpace(c)) return true;
            return false;
        }

        // Both transforms are pure, and the gates hand them the same text instance again and
        // again (SourceTextCache keeps one instance per file and per joined partial class), so
        // each result is kept for as long as its input instance lives.
        private sealed class Derived
        {
            internal readonly string Text;
            internal Derived(string text) { Text = text; }
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, Derived> Stripped =
            new System.Runtime.CompilerServices.ConditionalWeakTable<string, Derived>();

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, Derived> LiteralMasked =
            new System.Runtime.CompilerServices.ConditionalWeakTable<string, Derived>();

        private static string StripCSharpCommentsCore(string source)
        {

            // Length-preserving: every source character maps to one output character, so the
            // output starts as a copy and only the blanked characters are written.
            char[] buf = source.ToCharArray();
            int i = 0;
            int n = source.Length;
            while (i < n)
            {
                char c = source[i];
                // The only characters any arm below starts on.
                if (c != '/' && c != '"' && c != '\'' && c != '@' && c != '$') { i++; continue; }
                char d = i + 1 < n ? source[i + 1] : '\0';

                if (c == '/' && d == '/')
                {
                    while (i < n && source[i] != '\n' && source[i] != '\r') { buf[i] = ' '; i++; }
                    continue;
                }
                if (c == '/' && d == '*')
                {
                    buf[i] = ' '; buf[i + 1] = ' ';
                    i += 2;
                    while (i < n && !(source[i] == '*' && i + 1 < n && source[i + 1] == '/'))
                    {
                        if (source[i] != '\n' && source[i] != '\r') buf[i] = ' ';
                        i++;
                    }
                    if (i < n) { buf[i] = ' '; buf[i + 1] = ' '; i += 2; }
                    continue;
                }
                if (IsVerbatimStringStart(source, i, out int verbatimPrefix))
                {
                    i += verbatimPrefix + 1;                         // the prefix and the opening quote
                    while (i < n)
                    {
                        if (source[i] == '"')
                        {
                            // "" is an escaped quote INSIDE a verbatim string, not the end.
                            if (i + 1 < n && source[i + 1] == '"') { i += 2; continue; }
                            i++; break;
                        }
                        i++;
                    }
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    char quote = c;
                    i++;
                    while (i < n)
                    {
                        if (source[i] == '\\' && i + 1 < n) { i += 2; continue; }
                        if (source[i] == quote) { i++; break; }
                        // A non-verbatim literal cannot span a line. Bailing here keeps an
                        // apostrophe inside a comment (already blanked) or a stray quote from
                        // swallowing the rest of the file.
                        if (source[i] == '\n') break;
                        i++;
                    }
                    continue;
                }

                i++;
            }

            return new string(buf);
        }

        /// <summary>
        /// Returns <paramref name="source"/> with the CONTENT of every string / character
        /// literal replaced by spaces (the quotes stay). Length-preserving like
        /// <see cref="StripCSharpComments"/>. Use it before counting braces: an interpolated
        /// string's <c>{hole}</c> and a literal <c>"}"</c> otherwise unbalance the count.
        /// </summary>
        internal static string MaskStringLiteralContents(string source)
        {
            if (string.IsNullOrEmpty(source)) return source ?? string.Empty;
            return LiteralMasked.GetValue(source, s => new Derived(MaskStringLiteralContentsCore(s))).Text;
        }

        private static string MaskStringLiteralContentsCore(string source)
        {

            char[] buf = source.ToCharArray();
            int i = 0;
            int n = source.Length;
            while (i < n)
            {
                char c = source[i];
                if (c != '"' && c != '\'' && c != '@' && c != '$') { i++; continue; }
                if (IsVerbatimStringStart(source, i, out int verbatimPrefix))
                {
                    i += verbatimPrefix + 1;
                    while (i < n)
                    {
                        if (source[i] == '"')
                        {
                            if (i + 1 < n && source[i + 1] == '"') { buf[i] = ' '; buf[i + 1] = ' '; i += 2; continue; }
                            i++; break;
                        }
                        if (source[i] != '\n' && source[i] != '\r') buf[i] = ' ';
                        i++;
                    }
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    char quote = c;
                    i++;
                    while (i < n)
                    {
                        if (source[i] == '\\' && i + 1 < n) { buf[i] = ' '; buf[i + 1] = ' '; i += 2; continue; }
                        if (source[i] == quote) { i++; break; }
                        if (source[i] == '\n') break;
                        buf[i] = ' '; i++;
                    }
                    continue;
                }
                i++;
            }

            return new string(buf);
        }

        /// <summary>
        /// Comments blanked AND literal contents masked - the form to count braces over.
        /// </summary>
        internal static string StripCommentsAndMaskLiterals(string source)
        {
            return MaskStringLiteralContents(StripCSharpComments(source));
        }

        /// <summary>
        /// The positions of the <c>{</c> characters still OPEN at <paramref name="index"/>,
        /// outermost first. In a conventional file that is
        /// <c>[namespace, class, method, ...inner blocks]</c>, so <c>[2]</c> is the enclosing
        /// method's body brace - derived from the file's block structure rather than from a
        /// declaration regex, so modifiers, attribute lines and wrapped signatures do not
        /// matter. <paramref name="prepared"/> must come from
        /// <see cref="StripCommentsAndMaskLiterals"/>.
        /// </summary>
        internal static List<int> OpenBlockStack(string prepared, int index)
        {
            var open = new List<int>();
            for (int i = 0; i < index && i < prepared.Length; i++)
            {
                if (prepared[i] == '{') open.Add(i);
                else if (prepared[i] == '}' && open.Count > 0) open.RemoveAt(open.Count - 1);
            }
            return open;
        }

        /// <summary>
        /// The source text of the brace-matched block that OPENS at
        /// <paramref name="openBrace"/>, braces included. Pair it with
        /// <see cref="OpenBlockStack"/> or an <c>IndexOf('{')</c> past a signature to scope a
        /// gate to one method body, so a later method's call cannot satisfy it.
        /// <paramref name="prepared"/> must come from
        /// <see cref="StripCommentsAndMaskLiterals"/>: a brace inside a comment or a string
        /// literal would otherwise unbalance the walk. Throws when the braces do not balance,
        /// which is a scan bug rather than a test failure.
        /// </summary>
        internal static string BraceMatchedBlock(string prepared, int openBrace)
        {
            int depth = 0;
            for (int i = openBrace; i < prepared.Length; i++)
            {
                if (prepared[i] == '{') depth++;
                else if (prepared[i] == '}')
                {
                    depth--;
                    if (depth == 0) return prepared.Substring(openBrace, i - openBrace + 1);
                }
            }
            throw new InvalidOperationException(
                "SourceScanText.BraceMatchedBlock: unbalanced braces from " + openBrace);
        }

        /// <summary>
        /// The enclosing method body's opening brace position for <paramref name="index"/>,
        /// or -1 when the block structure is not namespace -> type -> method (which the
        /// caller should assert on rather than silently pass).
        /// </summary>
        internal static int EnclosingMethodBodyStart(string prepared, int index)
        {
            List<int> open = OpenBlockStack(prepared, index);
            return open.Count >= 3 ? open[2] : -1;
        }

        /// <summary>
        /// Every <c>if (...)</c> condition in <paramref name="prepared"/>, as source text with
        /// the outer parentheses stripped. Parentheses are balanced, so a condition containing
        /// a call keeps its whole argument list. Used to assert that a gate is READ as a
        /// branch condition, not merely mentioned: an assignment whose result is never
        /// branched on appears nowhere in this list.
        /// </summary>
        internal static List<string> IfConditions(string prepared)
        {
            var conditions = new List<string>();
            var matches = System.Text.RegularExpressions.Regex.Matches(
                prepared ?? string.Empty, @"\bif\s*\(");
            foreach (System.Text.RegularExpressions.Match m in matches)
            {
                int openParen = m.Index + m.Length - 1;
                int depth = 0;
                for (int i = openParen; i < prepared.Length; i++)
                {
                    if (prepared[i] == '(') depth++;
                    else if (prepared[i] == ')')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            conditions.Add(prepared.Substring(openParen + 1, i - openParen - 1));
                            break;
                        }
                    }
                }
            }
            return conditions;
        }

        /// <summary>Whole-word (C# identifier boundary) containment test.</summary>
        internal static bool ContainsIdentifier(string text, string identifier)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(identifier)) return false;
            return System.Text.RegularExpressions.Regex.IsMatch(
                text, @"(?<![A-Za-z0-9_])" + System.Text.RegularExpressions.Regex.Escape(identifier)
                + @"(?![A-Za-z0-9_])");
        }

        /// <summary>
        /// True when <paramref name="i"/> starts a verbatim string literal opener - one of
        /// <c>@"</c>, <c>$@"</c>, <c>@$"</c> - and reports how many characters precede the
        /// opening quote.
        /// </summary>
        private static bool IsVerbatimStringStart(string source, int i, out int prefixLength)
        {
            prefixLength = 0;
            int n = source.Length;
            if (i + 1 < n && source[i] == '@' && source[i + 1] == '"') { prefixLength = 1; return true; }
            if (i + 2 < n && source[i + 1] == '@' && source[i + 2] == '"'
                && (source[i] == '$')) { prefixLength = 2; return true; }
            if (i + 2 < n && source[i] == '@' && source[i + 1] == '$' && source[i + 2] == '"')
            { prefixLength = 2; return true; }
            return false;
        }
    }
}
