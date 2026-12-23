using System.Globalization;
using System.Text;

namespace ForcepointNotify.Core.Yaml;

/// <summary>A node of a <see cref="YamlLite"/> document. <see cref="Line"/> is 1-based.</summary>
public abstract record YamlNode(int Line);

/// <summary>
/// A scalar. <see cref="Quoted"/> is true for '...' and "..." (always text). A plain scalar is
/// untyped text: the schema decides whether it must be a number, true/false or text.
/// <see cref="IsNull"/>: empty, <c>~</c> or <c>null</c> (plain).
/// </summary>
public sealed record YamlScalar(string Value, bool Quoted, int Line) : YamlNode(Line)
{
    public bool IsNull => !Quoted && (Value.Length == 0 || Value == "~" || Value.Equals("null", StringComparison.OrdinalIgnoreCase));
}

/// <summary>A list of scalars (block "- item" lines, or a one-line flow list "[a, b]").</summary>
public sealed record YamlList(IReadOnlyList<YamlScalar> Items, int Line) : YamlNode(Line);

/// <summary>A mapping in file order. Keys are unique (case-sensitive, as written).</summary>
public sealed record YamlMap(IReadOnlyList<KeyValuePair<string, YamlNode>> Entries, int Line) : YamlNode(Line)
{
    public YamlNode? this[string key]
    {
        get
        {
            foreach (var kv in Entries) if (kv.Key == key) return kv.Value;
            return null;
        }
    }
}

/// <summary>The document is not in the YAML subset ForcepointNotify accepts. <see cref="Line"/> is 1-based (0 = whole file).</summary>
public sealed class YamlException(string message, int line) : Exception(line > 0 ? $"line {line}: {message}" : message)
{
    public int Line { get; } = line;
    public string Reason { get; } = message;
}

/// <summary>
/// A small, strict YAML subset parser (no third-party packages). Accepts: one document (an optional
/// leading <c>---</c>), nested mappings by indentation (spaces only), plain / 'single' / "double"
/// quoted scalars on one line, block lists of scalars (<c>- item</c>), one-line flow lists of scalars
/// (<c>[a, "b"]</c>), and <c># comments</c>. Rejects everything else with a <see cref="YamlException"/>:
/// tabs in indentation, anchors (&amp;), aliases (*), tags (!), directives (%), several documents,
/// block scalars (| and &gt;), flow mappings ({...}), nested flow lists, lists of mappings,
/// complex keys (?), merge keys (&lt;&lt;), duplicate keys, multi-line quoted strings and keys
/// other than [A-Za-z0-9_.-]. Never throws anything but <see cref="YamlException"/> for any input.
/// </summary>
public static class YamlLite
{
    public const int MaxDepth = 6;
    public const int MaxLines = 4000;
    public const int MaxLineLength = 4096;
    public const int MaxItems = 200;
    public const int MaxKeyLength = 64;

    private readonly record struct Token(int Indent, string Text, int Line, bool IsItem, string? Comment);

    /// <summary>Parses <paramref name="text"/>. An empty document (only comments) is an empty map.</summary>
    public static YamlMap Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var tokens = Tokenize(text);
        if (tokens.Count == 0) return new YamlMap([], 1);
        var p = new Parser(tokens);
        if (tokens[0].IsItem) throw new YamlException("the file must be a set of 'key: value' settings, not a list", tokens[0].Line);
        if (tokens[0].Indent != 0) throw new YamlException("the first setting must not be indented", tokens[0].Line);
        var map = p.ParseMap(0, depth: 1);
        if (p.Pos < tokens.Count) throw new YamlException("unexpected indentation", tokens[p.Pos].Line);
        return map;
    }

    private static List<Token> Tokenize(string text)
    {
        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        var tokens = new List<Token>();
        int lineNo = 0;
        bool sawContent = false, sawDocStart = false;
        int start = 0;
        while (start <= text.Length)
        {
            int nl = text.IndexOfAny(['\n', '\r'], start);
            string raw = nl < 0 ? text[start..] : text[start..nl];
            if (nl >= 0 && text[nl] == '\r' && nl + 1 < text.Length && text[nl + 1] == '\n') nl++;
            start = nl < 0 ? text.Length + 1 : nl + 1;
            lineNo++;
            if (lineNo > MaxLines) throw new YamlException($"too many lines (more than {MaxLines})", 0);
            if (raw.Length > MaxLineLength) throw new YamlException($"line is longer than {MaxLineLength} characters", lineNo);
            foreach (char ch in raw)
            {
                if (ch == '\t' || ch == '\u0085' || ch == '\u2028' || ch == '\u2029') continue; // tab checked below; others are just text
                if (char.IsControl(ch)) throw new YamlException("control characters are not allowed", lineNo);
                if (char.IsSurrogate(ch)) continue; // pairs are fine; lone ones are caught by the UTF-8 reader
            }

            int indent = 0;
            while (indent < raw.Length && raw[indent] == ' ') indent++;
            if (indent < raw.Length && raw[indent] == '\t') throw new YamlException("tabs are not allowed for indentation; use spaces", lineNo);

            var (content, comment) = StripComment(raw, indent, lineNo);
            content = content.TrimEnd(' ', '\t');
            if (content.Length == 0) continue;

            if (content == "---" || content.StartsWith("--- ", StringComparison.Ordinal))
            {
                if (sawContent || sawDocStart || indent != 0 || content != "---")
                    throw new YamlException("only one document is allowed (remove extra '---')", lineNo);
                sawDocStart = true;
                continue;
            }
            if (content == "..." && indent == 0) throw new YamlException("document end markers ('...') are not supported", lineNo);
            if (content[indent] == '%') throw new YamlException("directives ('%') are not supported", lineNo);
            sawContent = true;

            string body = content[indent..];
            bool isItem = body == "-" || body.StartsWith("- ", StringComparison.Ordinal);
            if (isItem)
            {
                string item = body.Length == 1 ? "" : body[2..].TrimStart(' ');
                if (item.Length > 0 && item[0] == '\t') throw new YamlException("tabs are not allowed; use spaces", lineNo);
                tokens.Add(new Token(indent, item, lineNo, true, comment));
            }
            else tokens.Add(new Token(indent, body, lineNo, false, comment));
        }
        return tokens;
    }

    /// <summary>Splits off a comment: '#' at the start or after a space/tab, outside quotes.</summary>
    private static (string Content, string? Comment) StripComment(string raw, int from, int lineNo)
    {
        char quote = '\0';
        for (int i = from; i < raw.Length; i++)
        {
            char c = raw[i];
            if (quote == '"')
            {
                if (c == '\\') { i++; continue; }
                if (c == '"') quote = '\0';
                continue;
            }
            if (quote == '\'')
            {
                if (c == '\'')
                {
                    if (i + 1 < raw.Length && raw[i + 1] == '\'') { i++; continue; }
                    quote = '\0';
                }
                continue;
            }
            if (c == '#' && (i == from || raw[i - 1] is ' ' or '\t')) return (raw[..i], raw[i..]);
            // A quote only opens a quoted scalar where a scalar starts (after ": ", "- ", "[", "," or at the start).
            if (c is '"' or '\'' && StartsScalar(raw, from, i)) quote = c;
        }
        return (raw, null);
    }

    private static bool StartsScalar(string raw, int from, int i)
    {
        int j = i - 1;
        while (j >= from && raw[j] == ' ') j--;
        if (j < from) return true;
        char p = raw[j];
        if (p is '[' or ',') return true;
        if (p == ':' && j + 1 < i) return true; // "key: 'x'"
        if (p == '-' && j == from && j + 1 < i) return true; // "- 'x'"
        return false;
    }

    private sealed class Parser(List<Token> tokens)
    {
        public int Pos;

        public YamlMap ParseMap(int indent, int depth)
        {
            if (depth > MaxDepth) throw new YamlException($"settings are nested too deeply (more than {MaxDepth} levels)", tokens[Pos].Line);
            var entries = new List<KeyValuePair<string, YamlNode>>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int line = tokens[Pos].Line;
            while (Pos < tokens.Count)
            {
                var t = tokens[Pos];
                if (t.Indent < indent) break;
                if (t.Indent > indent) throw new YamlException("unexpected indentation", t.Line);
                if (t.IsItem) throw new YamlException("a list item ('- ...') is not expected here", t.Line);
                Pos++;
                var (key, rest) = SplitKey(t);
                if (!seen.Add(key)) throw new YamlException($"'{key}' appears twice", t.Line);
                if (entries.Count >= MaxItems) throw new YamlException($"too many settings in one section (more than {MaxItems})", t.Line);

                YamlNode value;
                if (rest.Length == 0)
                {
                    if (t.Comment is { } c && LooksLikeColour(c))
                        throw new YamlException($"the value of '{key}' starts with '#', which YAML reads as a comment: put it in quotes, e.g. {key}: \"{c.Trim()}\"", t.Line);
                    if (Pos < tokens.Count && tokens[Pos].Indent > indent)
                    {
                        var next = tokens[Pos];
                        value = next.IsItem ? ParseList(next.Indent) : ParseMap(next.Indent, depth + 1);
                    }
                    else if (Pos < tokens.Count && tokens[Pos].Indent == indent && tokens[Pos].IsItem)
                    {
                        value = ParseList(indent); // "key:\n- a\n- b" (items at the key's indentation)
                    }
                    else value = new YamlScalar("", false, t.Line);
                }
                else
                {
                    value = rest[0] == '[' ? ParseFlowList(rest, t.Line) : ParseScalar(rest, t.Line, inFlow: false);
                    if (Pos < tokens.Count && tokens[Pos].Indent > indent)
                        throw new YamlException($"unexpected indentation after '{key}: ...' (a setting has either a value or nested settings, not both)", tokens[Pos].Line);
                }
                entries.Add(new(key, value));
            }
            return new YamlMap(entries, line);
        }

        private YamlList ParseList(int indent)
        {
            var items = new List<YamlScalar>();
            int line = tokens[Pos].Line;
            while (Pos < tokens.Count)
            {
                var t = tokens[Pos];
                if (t.Indent < indent || !t.IsItem) break;
                if (t.Indent > indent) throw new YamlException("unexpected indentation", t.Line);
                Pos++;
                if (t.Text.Length == 0) throw new YamlException("empty list item (nested lists are not supported)", t.Line);
                if (t.Text[0] == '[') throw new YamlException("nested lists are not supported", t.Line);
                if (t.Text == "-" || t.Text.StartsWith("- ", StringComparison.Ordinal)) throw new YamlException("nested lists are not supported", t.Line);
                if (LooksLikeKey(t.Text)) throw new YamlException("lists of settings ('- key: value') are not supported; list items must be plain values", t.Line);
                if (items.Count >= MaxItems) throw new YamlException($"too many list items (more than {MaxItems})", t.Line);
                items.Add(ParseScalar(t.Text, t.Line, inFlow: false));
                if (Pos < tokens.Count && tokens[Pos].Indent > indent && !tokens[Pos].IsItem)
                    throw new YamlException("unexpected indentation inside a list", tokens[Pos].Line);
            }
            return new YamlList(items, line);
        }

        private static (string Key, string After) SplitKey(Token t)
        {
            string s = t.Text;
            char first = s[0];
            if (first is '"' or '\'') throw new YamlException("quoted keys are not supported; write the setting name without quotes", t.Line);
            if (first == '?') throw new YamlException("complex keys ('?') are not supported", t.Line);
            if (first == '{') throw new YamlException("flow mappings ('{...}') are not supported; use one 'key: value' per line", t.Line);
            if (first == '[') throw new YamlException("a list is not expected here", t.Line);
            if (first is '&' or '*' or '!') throw new YamlException(Special(first), t.Line);
            int colon = -1;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == ':' && (i + 1 == s.Length || s[i + 1] == ' ')) { colon = i; break; }
            }
            if (colon < 0) throw new YamlException("expected 'key: value'", t.Line);
            string key = s[..colon].TrimEnd(' ');
            if (key.StartsWith("<<", StringComparison.Ordinal)) throw new YamlException("merge keys ('<<') are not supported", t.Line);
            if (key.Length == 0) throw new YamlException("empty key", t.Line);
            if (key.Length > MaxKeyLength) throw new YamlException($"key is longer than {MaxKeyLength} characters", t.Line);
            foreach (char c in key)
                if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))
                    throw new YamlException($"key '{Shorten(key)}' may only contain letters, digits, '_', '-' and '.'", t.Line);
            string rest = colon + 1 < s.Length ? s[(colon + 1)..].Trim(' ') : "";
            return (key, rest);
        }

        private static bool LooksLikeKey(string s)
        {
            if (s.Length == 0 || s[0] is '"' or '\'') return false;
            for (int i = 0; i < s.Length; i++)
                if (s[i] == ':' && (i + 1 == s.Length || s[i + 1] == ' ')) return true;
            return false;
        }

        private static bool LooksLikeColour(string comment)
        {
            string c = comment.Trim();
            if (c.Length is < 4 or > 9 || c[0] != '#') return false;
            for (int i = 1; i < c.Length; i++) if (!char.IsAsciiHexDigit(c[i])) return false;
            return true;
        }

        private static YamlList ParseFlowList(string s, int line)
        {
            if (s[^1] != ']') throw new YamlException("a flow list must end with ']' on the same line", line);
            string inner = s[1..^1];
            var items = new List<YamlScalar>();
            int i = 0;
            SkipSpaces(inner, ref i);
            if (i == inner.Length) return new YamlList(items, line);
            while (true)
            {
                SkipSpaces(inner, ref i);
                if (i >= inner.Length) throw new YamlException("empty item in a flow list", line);
                char c = inner[i];
                if (c is '[' or '{') throw new YamlException("nested lists or mappings inside '[...]' are not supported", line);
                int startItem = i;
                if (c is '"' or '\'')
                {
                    i = EndOfQuoted(inner, i, line);
                }
                else
                {
                    while (i < inner.Length && inner[i] != ',')
                    {
                        if (inner[i] is '[' or ']' or '{' or '}') throw new YamlException("'[', ']', '{' and '}' must be quoted inside a flow list", line);
                        i++;
                    }
                }
                string itemText = inner[startItem..i].Trim(' ');
                if (itemText.Length == 0) throw new YamlException("empty item in a flow list", line);
                if (items.Count >= MaxItems) throw new YamlException($"too many list items (more than {MaxItems})", line);
                items.Add(ParseScalar(itemText, line, inFlow: true));
                SkipSpaces(inner, ref i);
                if (i >= inner.Length) break;
                if (inner[i] != ',') throw new YamlException("expected ',' between list items", line);
                i++;
                SkipSpaces(inner, ref i);
                if (i >= inner.Length) throw new YamlException("trailing ',' in a flow list", line);
            }
            return new YamlList(items, line);
        }

        private static void SkipSpaces(string s, ref int i)
        {
            while (i < s.Length && s[i] == ' ') i++;
        }

        /// <summary>Index just past the closing quote of the quoted scalar starting at <paramref name="i"/>.</summary>
        private static int EndOfQuoted(string s, int i, int line)
        {
            char q = s[i];
            for (int j = i + 1; j < s.Length; j++)
            {
                if (q == '"' && s[j] == '\\') { j++; continue; }
                if (s[j] == q)
                {
                    if (q == '\'' && j + 1 < s.Length && s[j + 1] == '\'') { j++; continue; }
                    return j + 1;
                }
            }
            throw new YamlException("unterminated quoted string (quoted strings must end on the same line)", line);
        }

        private static YamlScalar ParseScalar(string s, int line, bool inFlow)
        {
            char c = s[0];
            if (c is '"' or '\'')
            {
                int end = EndOfQuoted(s, 0, line);
                if (end != s.Length) throw new YamlException("unexpected text after a quoted string", line);
                string value = c == '"' ? Unescape(s[1..^1], line) : s[1..^1].Replace("''", "'", StringComparison.Ordinal);
                return new YamlScalar(value, true, line);
            }
            if (c is '&' or '*' or '!' or '|' or '>' or '{' or '%' or '@' or '`' or '?')
                throw new YamlException(Special(c), line);
            if (c == '[') throw new YamlException("a list is not allowed here", line);
            if (c == ']' || c == '}') throw new YamlException($"unexpected '{c}'", line);
            if (c == '-' && (s.Length == 1 || s[1] == ' ')) throw new YamlException("a list item is not allowed here", line);
            if (!inFlow)
            {
                for (int i = 0; i < s.Length; i++)
                    if (s[i] == ':' && (i + 1 == s.Length || s[i + 1] == ' '))
                        throw new YamlException("a value may not contain ': ' (put it in quotes)", line);
            }
            if (s.Contains(" #", StringComparison.Ordinal)) throw new YamlException("unexpected '#'", line); // defensive: comments are already stripped
            return new YamlScalar(s, false, line);
        }

        private static string Special(char c) => c switch
        {
            '&' => "anchors ('&') are not supported",
            '*' => "aliases ('*') are not supported",
            '!' => "tags ('!') are not supported",
            '|' or '>' => "multi-line text ('|' or '>') is not supported; put the text in quotes on one line",
            '{' => "flow mappings ('{...}') are not supported; use one 'key: value' per line",
            '%' => "directives ('%') are not supported",
            '?' => "complex keys ('?') are not supported",
            _ => $"a value may not start with '{c}' (put it in quotes)",
        };

        private static string Unescape(string s, int line)
        {
            if (!s.Contains('\\')) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\') { sb.Append(c); continue; }
                if (++i >= s.Length) throw new YamlException("bad escape at the end of a string", line);
                switch (s[i])
                {
                    case '\\': sb.Append('\\'); break;
                    case '"': sb.Append('"'); break;
                    case '/': sb.Append('/'); break;
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 >= s.Length || !ushort.TryParse(s.AsSpan(i + 1, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort code))
                            throw new YamlException("bad \\u escape (needs 4 hex digits)", line);
                        char u = (char)code;
                        if (char.IsSurrogate(u) || (char.IsControl(u) && u is not '\n' and not '\t'))
                            throw new YamlException("\\u escape of a control or surrogate character is not allowed", line);
                        sb.Append(u);
                        i += 4;
                        break;
                    default:
                        throw new YamlException($"unsupported escape '\\{s[i]}' (allowed: \\\\ \\\" \\/ \\n \\t \\uXXXX)", line);
                }
            }
            return sb.ToString();
        }

        private static string Shorten(string s) => s.Length <= 40 ? s : s[..40] + "...";
    }
}
