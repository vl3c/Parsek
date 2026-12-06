using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Parsek.Tests
{
    /// <summary>
    /// A token-level reading of one C# method that reports every write that does not land in
    /// the method's own locals: an assignment (simple or compound), an increment or decrement,
    /// or an <c>out</c> / <c>ref</c> argument whose target is a field (bare, <c>this.</c>,
    /// <c>Type.</c>), or a member or element of a local or parameter that is not a value type
    /// (a write into a shared object). A local is a parameter or a name the method declares
    /// before the write (a declaration statement, a <c>for</c> / <c>foreach</c> / pattern /
    /// <c>out var</c> / lambda variable). A member of an object initializer (<c>new T { X = 1 }</c>)
    /// is the new object's own. Anything it cannot place is reported, so an unread shape reds
    /// rather than passes. Input: comment-stripped, literal-masked source.
    /// </summary>
    internal static class CSharpWriteScan
    {
        private static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "return", "new", "else", "in", "out", "ref", "is", "as", "case", "throw", "yield", "await",
            "typeof", "nameof", "sizeof", "using", "goto", "default", "if", "for", "foreach", "while", "do",
            "switch", "break", "continue", "lock", "catch", "try", "finally", "checked", "unchecked",
            "when", "this", "base", "null", "true", "false", "and", "or", "not", "params", "static",
            "const", "readonly", "private", "public", "internal", "protected",
        };

        private static readonly HashSet<string> StatementHeads = new HashSet<string>(StringComparer.Ordinal)
        {
            "if", "while", "for", "foreach", "using", "lock", "switch", "catch", "fixed",
        };

        private static readonly HashSet<string> ValueKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "int", "double", "bool", "float", "long", "short", "byte", "sbyte", "char", "uint", "ulong",
            "ushort", "decimal",
        };

        private static readonly string[] Operators =
        {
            "<<=", ">>=", "??=", "=>", "==", "!=", "<=", ">=", "&&", "||", "??", "?.", "++", "--", "+=", "-=",
            "*=", "/=", "%=", "&=", "|=", "^=", "->", "::",
        };

        private static readonly HashSet<string> AssignOps = new HashSet<string>(StringComparer.Ordinal)
        {
            "=", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", ">>=", "??=",
        };

        internal static List<string> Tokenize(string text)
        {
            var tokens = new List<string>();
            int i = 0, n = text.Length;
            while (i < n)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (char.IsLetter(c) || c == '_' || c == '@')
                {
                    int s = i++;
                    while (i < n && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                    tokens.Add(text.Substring(s, i - s).TrimStart('@'));
                    continue;
                }
                if (char.IsDigit(c))
                {
                    int s = i++;
                    while (i < n && (char.IsLetterOrDigit(text[i]) || text[i] == '.' || text[i] == '_')) i++;
                    tokens.Add(text.Substring(s, i - s));
                    continue;
                }
                string op = Operators.FirstOrDefault(o => string.CompareOrdinal(text, i, o, 0, o.Length) == 0);
                if (op != null) { tokens.Add(op); i += op.Length; continue; }
                tokens.Add(c.ToString());
                i++;
            }
            return tokens;
        }

        private static bool IsIdent(string t)
            => t.Length > 0 && (char.IsLetter(t[0]) || t[0] == '_') && !Keywords.Contains(t);

        /// <summary>
        /// Every write of the method <paramref name="parameters"/> (the text between the
        /// declaration's parentheses) + <paramref name="body"/> that does not land in a local.
        /// <paramref name="isValueType"/> answers for a declared type's text (null: unknown).
        /// </summary>
        internal static List<string> NonLocalWrites(string parameters, string body, Func<string, bool?> isValueType)
        {
            var bad = new List<string>();
            var locals = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string p in SplitTopLevel(Tokenize(parameters ?? "")))
            {
                List<string> pt = Tokenize(p);
                int eq = pt.IndexOf("=");
                if (eq >= 0) pt = pt.Take(eq).ToList();
                pt.RemoveAll(t => t == "ref" || t == "out" || t == "in" || t == "params" || t == "this");
                if (pt.Count >= 2 && IsIdent(pt[pt.Count - 1]))
                    locals[pt[pt.Count - 1]] = string.Concat(pt.Take(pt.Count - 1));
            }

            List<string> t = Tokenize(body ?? "");
            for (int i = 0; i < t.Count; i++)
            {
                // Lambda parameters.
                if (t[i] == "=>")
                {
                    if (i > 0 && IsIdent(t[i - 1])) locals[t[i - 1]] = null;
                    else if (i > 0 && t[i - 1] == ")")
                    {
                        int open = MatchBack(t, i - 1, "(", ")");
                        for (int k = open + 1; k < i - 1; k++)
                            if (IsIdent(t[k]) && (t[k + 1] == "," || t[k + 1] == ")")) locals[t[k]] = null;
                    }
                    continue;
                }
                // A declaration: a name right after a type, followed by = ; , ) in or :.
                if (IsIdent(t[i]) && i + 1 < t.Count
                    && (t[i + 1] == "=" || t[i + 1] == ";" || t[i + 1] == "," || t[i + 1] == ")" || t[i + 1] == "in"
                        || (t[i + 1] == ":" && i > 0 && t[i - 1] != "?")))
                {
                    string type = TypeEndingAt(t, i - 1, t[i + 1]);
                    if (type != null)
                    {
                        if (type == "var" && t[i + 1] == "=" && i + 3 < t.Count && t[i + 2] == "new" && IsIdent(t[i + 3]))
                            type = NewTypeAt(t, i + 3);
                        locals[t[i]] = type;
                        if (t[i + 1] == "=") { i++; }
                        continue;
                    }
                }
                if (AssignOps.Contains(t[i]))
                {
                    int start = LvalueStart(t, i - 1);
                    if (start < 0 || start >= i) { bad.Add("unread assignment at token " + i); continue; }
                    if (InObjectInitializer(t, start)) continue;
                    Classify(t.GetRange(start, i - start), locals, isValueType, bad, t[i]);
                    continue;
                }
                if (t[i] == "++" || t[i] == "--")
                {
                    if (i > 0 && (IsIdent(t[i - 1]) || t[i - 1] == "]" || t[i - 1] == ")"))
                    {
                        int start = LvalueStart(t, i - 1);
                        if (start < 0) { bad.Add("unread increment at token " + i); continue; }
                        Classify(t.GetRange(start, i - start), locals, isValueType, bad, t[i]);
                    }
                    else
                    {
                        int end = LvalueEnd(t, i + 1);
                        Classify(t.GetRange(i + 1, end - i - 1), locals, isValueType, bad, t[i]);
                    }
                    continue;
                }
                if ((t[i] == "out" || t[i] == "ref") && i + 1 < t.Count)
                {
                    if (t[i + 1] == "_" || t[i + 1] == "var") continue;
                    int end = LvalueEnd(t, i + 1);
                    // out T name: a declaration (the name is read by the declaration rule).
                    if (end - (i + 1) >= 2 && IsIdent(t[end - 1]) && TypeEndingAt(t, end - 2, ")") != null) continue;
                    Classify(t.GetRange(i + 1, end - i - 1), locals, isValueType, bad, t[i]);
                }
            }
            return bad;
        }

        private static void Classify(List<string> lv, Dictionary<string, string> locals,
            Func<string, bool?> isValueType, List<string> bad, string op)
        {
            string text = string.Join("", lv);
            if (lv.Count == 0) { bad.Add("empty target of " + op); return; }
            if (lv[0] == "this" || lv[0] == "base") { bad.Add("field write: " + text + " " + op); return; }
            if (lv[0] == "(") { bad.Add("unread target: " + text + " " + op); return; }
            if (!IsIdent(lv[0])) { bad.Add("unread target: " + text + " " + op); return; }
            if (!locals.TryGetValue(lv[0], out string type))
            {
                bad.Add("field write: " + text + " " + op);
                return;
            }
            if (lv.Count == 1) return;
            // A member of a value-type local is the local's own; anything deeper (a member of a
            // member, an element) may be a shared object's.
            bool? value = type == null ? null : isValueType(type);
            if (value != true || lv.Count != 3 || lv[1] != "." || !IsIdent(lv[2]))
                bad.Add("write into a shared object: " + text + " " + op + " (" + (type ?? "?") + ")");
        }

        // The first token of the lvalue that ends at end: back over identifiers, dots, and
        // balanced () [] <> groups to a statement or argument boundary.
        private static int LvalueStart(List<string> t, int end)
        {
            int i = end;
            while (i >= 0)
            {
                string s = t[i];
                if (s == ")")
                {
                    int open = MatchBack(t, i, "(", ")");
                    if (open < 0) return -1;
                    // The head of an if / while / for / foreach / using / lock / switch / catch
                    // statement ends the target, it is not part of it.
                    if (open > 0 && StatementHeads.Contains(t[open - 1])) break;
                    i = open - 1;
                    continue;
                }
                if (s == "]") { i = MatchBack(t, i, "[", "]"); if (i < 0) return -1; i--; continue; }
                if (IsIdent(s) || s == "." || s == "?." || s == "this" || s == "base") { i--; continue; }
                break;
            }
            return i + 1;
        }

        private static int LvalueEnd(List<string> t, int start)
        {
            int i = start;
            while (i < t.Count)
            {
                string s = t[i];
                if (s == "(") { i = MatchForward(t, i, "(", ")") + 1; continue; }
                if (s == "[") { i = MatchForward(t, i, "[", "]") + 1; continue; }
                if (IsIdent(s) || s == "." || s == "this" || s == "var" || ValueKeywords.Contains(s)) { i++; continue; }
                break;
            }
            return i;
        }

        private static int MatchBack(List<string> t, int close, string open, string closeTok)
        {
            int depth = 0;
            for (int i = close; i >= 0; i--)
            {
                if (t[i] == closeTok) depth++;
                else if (t[i] == open && --depth == 0) return i;
            }
            return -1;
        }

        private static int MatchForward(List<string> t, int open, string openTok, string close)
        {
            int depth = 0;
            for (int i = open; i < t.Count; i++)
            {
                if (t[i] == openTok) depth++;
                else if (t[i] == close && --depth == 0) return i;
            }
            return t.Count - 1;
        }

        // The type text that ends at token end (before a declared name), or null when the
        // tokens there are not a type: a non-keyword identifier chain, a generic, an array, a
        // nullable (only before = or ;) or a tuple type.
        private static string TypeEndingAt(List<string> t, int end, string follower)
        {
            if (end < 0) return null;
            string s = t[end];
            if (s == "var" || ValueKeywords.Contains(s) || s == "string" || s == "object")
                return s;
            if (s == "?" && (follower == "=" || follower == ";"))
            {
                string inner = TypeEndingAt(t, end - 1, follower);
                return inner == null ? null : inner + "?";
            }
            if (s == "]")
            {
                int open = MatchBack(t, end, "[", "]");
                if (open < 0 || t.Skip(open + 1).Take(end - open - 1).Any(x => x != ",")) return null;
                string inner = TypeEndingAt(t, open - 1, follower);
                return inner == null ? null : inner + "[]";
            }
            if (s == ">")
            {
                int depth = 0, i = end;
                for (; i >= 0; i--)
                {
                    if (t[i] == ">") depth++;
                    else if (t[i] == "<") { if (--depth == 0) break; }
                    else if (!(IsIdent(t[i]) || ValueKeywords.Contains(t[i]) || t[i] == "," || t[i] == "."
                                 || t[i] == "?" || t[i] == "[" || t[i] == "]" || t[i] == "(" || t[i] == ")"
                                 || t[i] == "string" || t[i] == "object"))
                        return null;
                }
                if (i <= 0 || !IsIdent(t[i - 1])) return null;
                int head = i - 1;
                while (head >= 2 && t[head - 1] == "." && IsIdent(t[head - 2])) head -= 2;
                return string.Concat(t.Skip(head).Take(end - head + 1));
            }
            if (s == ")" && follower == "=")
            {
                int open = MatchBack(t, end, "(", ")");
                if (open < 0) return null;
                bool tuple = false;
                int depth = 0;
                for (int k = open + 1; k < end; k++)
                {
                    if (t[k] == "(" || t[k] == "<") depth++;
                    else if (t[k] == ")" || t[k] == ">") depth--;
                    else if (t[k] == "," && depth == 0) tuple = true;
                }
                return tuple ? string.Concat(t.Skip(open).Take(end - open + 1)) : null;
            }
            if (IsIdent(s))
            {
                int head = end;
                while (head >= 2 && t[head - 1] == "." && IsIdent(t[head - 2])) head -= 2;
                if (head > 0 && (t[head - 1] == "." || t[head - 1] == "?.")) return null;
                return string.Concat(t.Skip(head).Take(end - head + 1));
            }
            return null;
        }

        private static string NewTypeAt(List<string> t, int start)
        {
            var sb = new StringBuilder();
            int i = start;
            while (i < t.Count && (IsIdent(t[i]) || t[i] == "."))
                sb.Append(t[i++]);
            return sb.ToString();
        }

        // Is the assignment whose target starts at start a member of an object initializer
        // (directly inside `new T { ... }` or `new T(...) { ... }`)?
        private static bool InObjectInitializer(List<string> t, int start)
        {
            if (start == 0) return false;
            string before = t[start - 1];
            if (before != "{" && before != ",") return false;
            int depth = 0, i = start - 1;
            for (; i >= 0; i--)
            {
                if (t[i] == "}" || t[i] == ")" || t[i] == "]") depth++;
                else if (t[i] == "(" || t[i] == "[") { if (depth == 0) return false; depth--; }
                else if (t[i] == "{") { if (depth == 0) break; depth--; }
                else if (depth == 0 && (t[i] == ";" || t[i] == "=>")) return false;
            }
            if (i <= 0) return false;
            int j = i - 1;
            if (t[j] == ")") { j = MatchBack(t, j, "(", ")") - 1; }
            if (j >= 0 && t[j] == ">")
            {
                int d = 0;
                for (; j >= 0; j--)
                {
                    if (t[j] == ">") d++;
                    else if (t[j] == "<" && --d == 0) break;
                }
                j--;
            }
            while (j >= 0 && (IsIdent(t[j]) || t[j] == ".")) j--;
            return j >= 0 && t[j] == "new" && j + 1 < i && IsIdent(t[j + 1]);
        }

        private static IEnumerable<string> SplitTopLevel(List<string> tokens)
        {
            var cur = new StringBuilder();
            int depth = 0;
            foreach (string s in tokens)
            {
                if (s == "(" || s == "<" || s == "[") depth++;
                else if (s == ")" || s == ">" || s == "]") depth--;
                if (s == "," && depth == 0)
                {
                    yield return cur.ToString();
                    cur.Clear();
                    continue;
                }
                cur.Append(s).Append(' ');
            }
            if (cur.Length > 0) yield return cur.ToString();
        }
    }
}
