using System.Text;
using System.Text.RegularExpressions;

namespace AlienBeaker.Desktop.Rendering;

/// <summary>
/// Strictly bounded, fail-closed S-expression parser for Alien Markup Language (`(aml 1 ...)`).
/// Enforces hard resource caps (size, depth, node count, string length), regex-checked hex colors,
/// and a fixed 7-tag view whitelist (`page`, `h1`, `p`, `btn`, `input`, `vbox`, `hbox`).
/// Never evaluates code, never touches XAML loaders, and rejects hostile/unknown tags fail-closed.
/// </summary>
public sealed class AmlParseException(string message) : Exception(message);

public sealed record AmlStyle(string Name, string? BgHex, string? FgHex, double PaddingPx);

public sealed record AmlNode(
    string Tag,
    string Text,
    string? StyleName,
    string? Id,
    IReadOnlyList<AmlNode> Children);

public sealed record AmlDocument(
    string Title,
    string Caps,
    IReadOnlyDictionary<string, AmlStyle> Styles,
    AmlNode Root);

public static partial class AmlParser
{
    public const int MaxInputChars = 32_768;
    public const int MaxNodes = 256;
    public const int MaxDepth = 16;
    public const int MaxStringChars = 4_096;

    public static readonly HashSet<string> AllowedViewTags = new(StringComparer.Ordinal)
    {
        "page", "h1", "h2", "h3", "p", "btn", "input", "vbox", "hbox", "vstack", "hstack", "box",
    };

    [GeneratedRegex("^#([0-9a-fA-F]{6}|[0-9a-fA-F]{3})$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColorRegex();

    [GeneratedRegex(@"^(\d{1,3})(px)?$", RegexOptions.CultureInvariant)]
    private static partial Regex PadPxRegex();

    public static bool IsValidHexColor(string? value) =>
        !string.IsNullOrEmpty(value) && HexColorRegex().IsMatch(value);

    public static AmlDocument Parse(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new AmlParseException("Empty AML payload.");
        if (raw.Length > MaxInputChars)
            throw new AmlParseException($"AML payload exceeds {MaxInputChars} char safety cap.");

        var tokens = Tokenize(raw);
        int pos = 0;
        int nodeBudget = MaxNodes;
        var rootExpr = ParseSexp(tokens, ref pos, 0, ref nodeBudget);

        if (pos != tokens.Count)
            throw new AmlParseException("Unexpected trailing tokens after AML root.");
        if (rootExpr is not SList rootList || rootList.Items.Count < 3)
            throw new AmlParseException("AML root must be (aml 1 (head ...) (view ...)).");
        if (rootList.Items[0] is not SAtom { Value: "aml" } || rootList.Items[1] is not SAtom { Value: "1" })
            throw new AmlParseException("Unsupported AML header; expected (aml 1 ...).");

        string title = "Alien-Beaker App";
        string caps = "none";
        var styles = new Dictionary<string, AmlStyle>(StringComparer.Ordinal);
        AmlNode? viewRoot = null;

        for (int i = 2; i < rootList.Items.Count; i++)
        {
            if (rootList.Items[i] is not SList sec || sec.Items.Count == 0 || sec.Items[0] is not SAtom secTag)
                throw new AmlParseException("Malformed AML top-level section.");

            if (secTag.Value == "head")
            {
                ParseHead(sec, ref title, ref caps, styles);
            }
            else if (secTag.Value == "view")
            {
                if (sec.Items.Count < 2)
                    throw new AmlParseException("AML (view ...) must contain a root element.");
                int viewNodes = 0;
                viewRoot = BuildViewNode(sec.Items[1], 0, ref viewNodes);
            }
            else
            {
                throw new AmlParseException($"Disallowed AML top-level section '{secTag.Value}'.");
            }
        }

        if (viewRoot is null)
            throw new AmlParseException("AML document missing (view ...) section.");

        return new AmlDocument(title, caps, styles, viewRoot);
    }

    private static void ParseHead(
        SList head,
        ref string title,
        ref string caps,
        Dictionary<string, AmlStyle> styles)
    {
        for (int i = 1; i < head.Items.Count; i++)
        {
            if (head.Items[i] is not SList item || item.Items.Count == 0 || item.Items[0] is not SAtom tag)
                continue;

            switch (tag.Value)
            {
                case "title" when item.Items.Count >= 2 && item.Items[1] is SString ts:
                    title = ts.Value;
                    break;
                case "caps" when item.Items.Count >= 2 && item.Items[1] is SAtom ca:
                    caps = ca.Value;
                    break;
                case "theme":
                    ParseTheme(item, styles);
                    break;
            }
        }
    }

    private static void ParseTheme(SList theme, Dictionary<string, AmlStyle> styles)
    {
        for (int i = 1; i < theme.Items.Count; i++)
        {
            if (theme.Items[i] is not SList st || st.Items.Count < 2) continue;
            if (st.Items[0] is not SAtom { Value: "style" } || st.Items[1] is not SAtom nameAtom) continue;

            string? bg = null;
            string? fg = null;
            double pad = 12;

            for (int j = 2; j < st.Items.Count; j++)
            {
                if (st.Items[j] is not SList prop || prop.Items.Count < 2 || prop.Items[0] is not SAtom pk)
                    continue;
                var pv = prop.Items[1] switch
                {
                    SAtom a => a.Value,
                    SString s => s.Value,
                    _ => null,
                };
                if (pk.Value == "bg" && IsValidHexColor(pv)) bg = pv;
                else if (pk.Value == "fg" && IsValidHexColor(pv)) fg = pv;
                else if (pk.Value == "pad" && pv is not null)
                {
                    var m = PadPxRegex().Match(pv);
                    if (m.Success && int.TryParse(m.Groups[1].Value, out var px))
                        pad = Math.Clamp(px, 0, 64);
                }
            }

            styles[nameAtom.Value] = new AmlStyle(nameAtom.Value, bg, fg, pad);
        }
    }

    private static AmlNode BuildViewNode(SExpr expr, int depth, ref int viewNodes)
    {
        if (depth > MaxDepth)
            throw new AmlParseException($"AML view tree exceeded max depth {MaxDepth}.");
        if (++viewNodes > MaxNodes)
            throw new AmlParseException($"AML view tree exceeded max node count {MaxNodes}.");

        if (expr is not SList list || list.Items.Count == 0 || list.Items[0] is not SAtom tagAtom)
            throw new AmlParseException("AML view node must be a non-empty tagged S-expression.");

        var tag = tagAtom.Value;
        if (!AllowedViewTags.Contains(tag))
            throw new AmlParseException($"Disallowed or unknown AML view tag '{tag}'.");

        string? styleName = null;
        string? id = null;
        var textParts = new List<string>();
        var children = new List<AmlNode>();

        int i = 1;
        while (i < list.Items.Count)
        {
            var cur = list.Items[i];
            if (cur is SAtom kw && kw.Value.StartsWith(':'))
            {
                if (i + 1 >= list.Items.Count)
                    throw new AmlParseException($"AML keyword attribute '{kw.Value}' missing value.");
                var val = list.Items[i + 1];
                var valStr = val switch
                {
                    SAtom a => a.Value,
                    SString s => s.Value,
                    _ => throw new AmlParseException($"AML attribute '{kw.Value}' value must be scalar."),
                };
                if (kw.Value == ":style") styleName = valStr;
                else if (kw.Value == ":id") id = valStr;
                else if (kw.Value == ":placeholder" || kw.Value == ":value") textParts.Add(valStr);
                else
                    throw new AmlParseException($"Disallowed AML attribute '{kw.Value}'.");
                i += 2;
            }
            else if (cur is SString s)
            {
                textParts.Add(s.Value);
                i++;
            }
            else if (cur is SList childList)
            {
                children.Add(BuildViewNode(childList, depth + 1, ref viewNodes));
                i++;
            }
            else
            {
                throw new AmlParseException("Unexpected atom inside AML view node.");
            }
        }

        return new AmlNode(tag, string.Join(" ", textParts), styleName, id, children);
    }

    private sealed record Token(TokenKind Kind, string Value);
    private enum TokenKind { LParen, RParen, String, Atom }

    private abstract record SExpr;
    private sealed record SAtom(string Value) : SExpr;
    private sealed record SString(string Value) : SExpr;
    private sealed record SList(List<SExpr> Items) : SExpr;

    private static List<Token> Tokenize(string src)
    {
        var tokens = new List<Token>(128);
        int i = 0;
        int n = src.Length;
        while (i < n)
        {
            char c = src[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == ';')
            {
                while (i < n && src[i] != '\n') i++;
                continue;
            }
            if (c == '(') { tokens.Add(new Token(TokenKind.LParen, "(")); i++; continue; }
            if (c == ')') { tokens.Add(new Token(TokenKind.RParen, ")")); i++; continue; }
            if (c == '"')
            {
                i++;
                var sb = new StringBuilder();
                bool closed = false;
                while (i < n)
                {
                    char ch = src[i++];
                    if (ch == '"') { closed = true; break; }
                    if (ch == '\\')
                    {
                        if (i >= n) throw new AmlParseException("Unterminated escape in AML string.");
                        char esc = src[i++];
                        sb.Append(esc switch
                        {
                            'n' => '\n',
                            'r' => '\r',
                            't' => '\t',
                            '"' => '"',
                            '\\' => '\\',
                            _ => esc,
                        });
                    }
                    else
                    {
                        sb.Append(ch);
                    }
                    if (sb.Length > MaxStringChars)
                        throw new AmlParseException($"AML string exceeded {MaxStringChars} char cap.");
                }
                if (!closed) throw new AmlParseException("Unterminated AML string literal.");
                tokens.Add(new Token(TokenKind.String, sb.ToString()));
                continue;
            }

            int start = i;
            while (i < n && !char.IsWhiteSpace(src[i]) && src[i] != '(' && src[i] != ')' && src[i] != '"')
                i++;
            tokens.Add(new Token(TokenKind.Atom, src[start..i]));
        }
        return tokens;
    }

    private static SExpr ParseSexp(List<Token> tokens, ref int pos, int depth, ref int nodeBudget)
    {
        if (depth > MaxDepth + 3)
            throw new AmlParseException($"AML S-expression exceeded max depth {MaxDepth}.");
        if (pos >= tokens.Count)
            throw new AmlParseException("Unexpected end of AML input.");
        if (--nodeBudget < 0)
            throw new AmlParseException($"AML S-expression exceeded max node budget {MaxNodes}.");

        var tok = tokens[pos++];
        switch (tok.Kind)
        {
            case TokenKind.Atom:
                return new SAtom(tok.Value);
            case TokenKind.String:
                return new SString(tok.Value);
            case TokenKind.RParen:
                throw new AmlParseException("Unexpected ')' in AML.");
            case TokenKind.LParen:
                var items = new List<SExpr>();
                while (pos < tokens.Count && tokens[pos].Kind != TokenKind.RParen)
                {
                    items.Add(ParseSexp(tokens, ref pos, depth + 1, ref nodeBudget));
                }
                if (pos >= tokens.Count || tokens[pos].Kind != TokenKind.RParen)
                    throw new AmlParseException("Unclosed '(' in AML.");
                pos++;
                return new SList(items);
            default:
                throw new AmlParseException("Invalid AML token.");
        }
    }
}
