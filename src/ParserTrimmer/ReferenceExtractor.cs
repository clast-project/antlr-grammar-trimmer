using System.Text.RegularExpressions;

namespace ParserTrimmer;

/// <summary>
/// Extracts parser rule and lexer token references from alternative text.
/// </summary>
public static partial class ReferenceExtractor
{
    // Matches identifiers in ANTLR grammar body text.
    // Parser rules start with lowercase, lexer tokens start with uppercase.
    // We need to skip: string literals, comments, labels (=name), actions ({...}), predicates ({...}?)
    [GeneratedRegex(@"[a-zA-Z_]\w*", RegexOptions.Compiled)]
    private static partial Regex IdentifierRegex();

    // ANTLR keywords that are not rule/token references
    private static readonly HashSet<string> AntlrKeywords =
    [
        "fragment", "grammar", "lexer", "parser", "options", "tokens",
        "channels", "import", "mode", "returns", "locals", "throws",
        "catch", "finally", "true", "false",
    ];

    // ANTLR built-in tokens / special names
    private static readonly HashSet<string> BuiltInTokens =
    [
        "EOF",
    ];

    public static void ExtractReferences(string altText, RuleAlternative alt)
    {
        // Process the text, skipping strings, comments, actions, and semantic predicates
        var cleaned = StripNonGrammarContent(altText);

        foreach (Match m in IdentifierRegex().Matches(cleaned))
        {
            string id = m.Value;

            if (AntlrKeywords.Contains(id))
                continue;
            if (BuiltInTokens.Contains(id))
                continue;

            // Skip if preceded by # (label reference)
            int pos = m.Index;
            if (pos > 0 && cleaned[pos - 1] == '#')
                continue;

            // Skip if preceded by = (named element like kind=BETWEEN)
            // Actually we DO want the value part, just not the key part.
            // A pattern like "key=identifier" — "key" is a local name, "identifier" is a rule ref.
            // Heuristic: if followed by '=', it's a local name, skip it.
            if (pos + id.Length < cleaned.Length && cleaned[pos + id.Length] == '=')
                continue;

            // Skip operator labels like +=
            if (pos + id.Length + 1 < cleaned.Length &&
                cleaned[pos + id.Length] == '+' && cleaned[pos + id.Length + 1] == '=')
                continue;

            if (char.IsUpper(id[0]))
                alt.ReferencedLexerTokens.Add(id);
            else
                alt.ReferencedParserRules.Add(id);
        }
    }

    /// <summary>
    /// Replace string literals, comments, actions/predicates with spaces to avoid
    /// false matches on identifiers within them.
    /// </summary>
    private static string StripNonGrammarContent(string text)
    {
        var chars = text.ToCharArray();
        int i = 0;
        while (i < chars.Length)
        {
            // Block comment
            if (i + 1 < chars.Length && chars[i] == '/' && chars[i + 1] == '*')
            {
                chars[i] = ' '; chars[i + 1] = ' ';
                i += 2;
                while (i < chars.Length)
                {
                    if (i + 1 < chars.Length && chars[i] == '*' && chars[i + 1] == '/')
                    {
                        chars[i] = ' '; chars[i + 1] = ' ';
                        i += 2;
                        break;
                    }
                    chars[i] = ' ';
                    i++;
                }
                continue;
            }

            // Line comment
            if (i + 1 < chars.Length && chars[i] == '/' && chars[i + 1] == '/')
            {
                while (i < chars.Length && chars[i] != '\n')
                {
                    chars[i] = ' ';
                    i++;
                }
                continue;
            }

            // String literal
            if (chars[i] == '\'')
            {
                chars[i] = ' ';
                i++;
                while (i < chars.Length && chars[i] != '\'')
                {
                    if (chars[i] == '\\' && i + 1 < chars.Length)
                    {
                        chars[i] = ' ';
                        i++;
                    }
                    chars[i] = ' ';
                    i++;
                }
                if (i < chars.Length) chars[i] = ' ';
                i++;
                continue;
            }

            // Action block or semantic predicate { ... }
            if (chars[i] == '{')
            {
                int depth = 1;
                chars[i] = ' ';
                i++;
                while (i < chars.Length && depth > 0)
                {
                    if (chars[i] == '{') depth++;
                    else if (chars[i] == '}') depth--;
                    chars[i] = ' ';
                    i++;
                }
                // Also blank a trailing '?' for semantic predicates
                if (i < chars.Length && chars[i] == '?')
                {
                    chars[i] = ' ';
                    i++;
                }
                continue;
            }

            i++;
        }
        return new string(chars);
    }
}
