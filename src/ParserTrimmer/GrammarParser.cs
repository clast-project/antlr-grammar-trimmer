using System.Text;
using System.Text.RegularExpressions;

namespace ParserTrimmer;

/// <summary>
/// Parses an ANTLR .g4 file into a GrammarFile model, preserving all original text.
/// </summary>
public static partial class GrammarParser
{
    // Matches the start of a parser rule: "ruleName\n" or "ruleName:" on its own line
    [GeneratedRegex(@"^(?<fragment>fragment\s+)?(?<name>[a-zA-Z_]\w*)\s*$", RegexOptions.Compiled)]
    private static partial Regex RuleNameOnlyLineRegex();

    [GeneratedRegex(@"^(?<fragment>fragment\s+)?(?<name>[a-zA-Z_]\w*)\s*:", RegexOptions.Compiled)]
    private static partial Regex RuleStartWithColonRegex();

    public static GrammarFile Parse(string filePath)
    {
        var text = File.ReadAllText(filePath);
        var lines = SplitKeepLineEndings(text);

        var grammarType = text.Contains("lexer grammar") ? GrammarType.Lexer
                        : text.Contains("parser grammar") ? GrammarType.Parser
                        : throw new InvalidOperationException($"Cannot determine grammar type for {filePath}");

        var file = new GrammarFile { FilePath = filePath, Type = grammarType };
        var chunks = new List<GrammarChunk>();

        int i = 0;

        // Parse header: everything before the first rule
        i = ParseHeader(lines, i, chunks);

        // Parse rules and inter-rule text
        while (i < lines.Length)
        {
            // Try to parse a rule starting at this line
            int ruleStart = TryFindRuleStart(lines, i);
            if (ruleStart < 0)
            {
                // Remaining text is trailing content (comments, etc.)
                var sb = new StringBuilder();
                for (int j = i; j < lines.Length; j++)
                    sb.Append(lines[j]);
                if (sb.Length > 0)
                    chunks.Add(new TextChunk { RawText = sb.ToString() });
                break;
            }

            // Any text between current position and rule start is inter-rule trivia
            if (ruleStart > i)
            {
                // But we need to decide which lines are "leading trivia" for the rule
                // vs standalone inter-rule text.
                // Heuristic: blank lines followed by comments immediately before the rule
                // belong to the rule as leading trivia. Separated blank-line groups are standalone text.
                int triviaStart = FindLeadingTriviaStart(lines, i, ruleStart);
                if (triviaStart > i)
                {
                    var sb = new StringBuilder();
                    for (int j = i; j < triviaStart; j++)
                        sb.Append(lines[j]);
                    chunks.Add(new TextChunk { RawText = sb.ToString() });
                }
                i = triviaStart;
            }

            // Gather leading trivia (comments/blank lines immediately before rule)
            var triviaSb = new StringBuilder();
            for (int j = i; j < ruleStart; j++)
                triviaSb.Append(lines[j]);

            // Parse the rule
            i = ParseRule(lines, ruleStart, triviaSb.ToString(), chunks);
        }

        file.Chunks = chunks;
        return file;
    }

    private static string[] SplitKeepLineEndings(string text)
    {
        var result = new List<string>();
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                result.Add(text[start..(i + 1)]);
                start = i + 1;
            }
            else if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    result.Add(text[start..(i + 2)]);
                    start = i + 2;
                    i++;
                }
                else
                {
                    result.Add(text[start..(i + 1)]);
                    start = i + 1;
                }
            }
        }
        if (start < text.Length)
            result.Add(text[start..]);
        return [.. result];
    }

    private static int ParseHeader(string[] lines, int i, List<GrammarChunk> chunks)
    {
        // The header extends until we see the first rule.
        // The header includes: comments, grammar declaration, options block, @members block.
        // We detect "end of header" as the first line that starts a rule (lowercase or UPPERCASE identifier
        // followed by colon, or identifier alone on a line followed by colon on next line).

        // We need to handle nested braces in @members { ... }
        var sb = new StringBuilder();
        bool inBraces = false;
        int braceDepth = 0;

        while (i < lines.Length)
        {
            if (inBraces)
            {
                sb.Append(lines[i]);
                braceDepth += CountChar(lines[i], '{') - CountChar(lines[i], '}');
                if (braceDepth <= 0)
                    inBraces = false;
                i++;
                continue;
            }

            // Check if this line starts a rule
            string trimmed = lines[i].TrimStart();

            // Check for @members or @header block
            if (trimmed.StartsWith("@"))
            {
                sb.Append(lines[i]);
                if (lines[i].Contains('{'))
                {
                    braceDepth = CountChar(lines[i], '{') - CountChar(lines[i], '}');
                    if (braceDepth > 0)
                        inBraces = true;
                }
                i++;
                continue;
            }

            // Is this a rule start?
            if (IsRuleStart(lines, i))
                break;

            sb.Append(lines[i]);
            i++;
        }

        if (sb.Length > 0)
            chunks.Add(new TextChunk { RawText = sb.ToString(), IsHeader = true });

        return i;
    }

    private static bool IsRuleStart(string[] lines, int i)
    {
        string trimmed = lines[i].TrimStart();
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.StartsWith("//") || trimmed.StartsWith("/*"))
            return false;

        // "fragment IDENTIFIER" or "IDENTIFIER :" or "ruleName :" or "ruleName\n" followed by ":"
        if (RuleStartWithColonRegex().IsMatch(trimmed))
            return true;

        var nameMatch = RuleNameOnlyLineRegex().Match(trimmed);
        if (nameMatch.Success)
        {
            // Check if next non-blank, non-comment line starts with ':'
            for (int j = i + 1; j < lines.Length; j++)
            {
                string next = lines[j].TrimStart();
                if (string.IsNullOrWhiteSpace(next))
                    continue;
                if (next.StartsWith("//") || next.StartsWith("/*"))
                    continue;
                return next.StartsWith(':');
            }
        }

        return false;
    }

    private static int TryFindRuleStart(string[] lines, int i)
    {
        for (int j = i; j < lines.Length; j++)
        {
            if (IsRuleStart(lines, j))
                return j;
        }
        return -1;
    }

    private static int FindLeadingTriviaStart(string[] lines, int textStart, int ruleStart)
    {
        // Walk backwards from ruleStart to find where leading trivia begins.
        // Leading trivia = contiguous block of comments and blank lines immediately before the rule.
        // A blank line preceded by another blank line (double blank) breaks the trivia.
        int triviaStart = ruleStart;
        for (int j = ruleStart - 1; j >= textStart; j--)
        {
            string trimmed = lines[j].Trim();
            if (trimmed.StartsWith("//") || trimmed.StartsWith("/*") || trimmed.StartsWith("*") || string.IsNullOrEmpty(trimmed))
            {
                triviaStart = j;
            }
            else
            {
                break;
            }
        }
        return triviaStart;
    }

    private static int ParseRule(string[] lines, int ruleStart, string leadingTrivia, List<GrammarChunk> chunks)
    {
        var rawSb = new StringBuilder();
        string trimmedFirst = lines[ruleStart].TrimStart();
        bool isFragment = trimmedFirst.StartsWith("fragment ");
        string name;

        var colonMatch = RuleStartWithColonRegex().Match(trimmedFirst);
        if (colonMatch.Success)
        {
            name = colonMatch.Groups["name"].Value;
        }
        else
        {
            var nameMatch = RuleNameOnlyLineRegex().Match(trimmedFirst);
            name = nameMatch.Groups["name"].Value;
        }

        bool isLexerRule = char.IsUpper(name[0]);

        // Collect all lines of the rule until we find the terminating semicolon
        // We need to be careful about semicolons inside strings, comments, and action blocks
        int i = ruleStart;
        var bodyLines = new List<string>();
        bool foundSemicolon = false;
        int braceDepth = 0;
        bool inBlockComment = false;

        while (i < lines.Length)
        {
            bodyLines.Add(lines[i]);
            rawSb.Append(lines[i]);

            // Track block comments and braces to avoid false semicolons
            string line = lines[i];
            for (int c = 0; c < line.Length; c++)
            {
                if (inBlockComment)
                {
                    if (c + 1 < line.Length && line[c] == '*' && line[c + 1] == '/')
                    {
                        inBlockComment = false;
                        c++;
                    }
                    continue;
                }
                if (c + 1 < line.Length && line[c] == '/' && line[c + 1] == '*')
                {
                    inBlockComment = true;
                    c++;
                    continue;
                }
                if (c + 1 < line.Length && line[c] == '/' && line[c + 1] == '/')
                    break; // rest of line is comment
                if (line[c] == '\'')
                {
                    // Skip string literal
                    c++;
                    while (c < line.Length && line[c] != '\'')
                    {
                        if (line[c] == '\\') c++;
                        c++;
                    }
                    continue;
                }
                if (line[c] == '{') braceDepth++;
                else if (line[c] == '}') braceDepth--;
                else if (line[c] == ';' && braceDepth <= 0 && !inBlockComment)
                {
                    foundSemicolon = true;
                    break;
                }
            }

            i++;
            if (foundSemicolon) break;
        }

        // Now parse the collected body into alternatives
        var rule = new RuleChunk
        {
            Name = name,
            IsFragment = isFragment,
            IsLexerRule = isLexerRule || isFragment,
            LeadingTrivia = leadingTrivia,
            RawText = rawSb.ToString(),
        };

        ParseAlternatives(rule, bodyLines);
        chunks.Add(rule);
        return i;
    }

    private static void ParseAlternatives(RuleChunk rule, List<string> bodyLines)
    {
        // Join all body lines
        string body = string.Join("", bodyLines);

        // Find the colon that starts the rule body
        int colonPos = FindRuleColon(body, rule.Name);
        if (colonPos < 0)
        {
            // Degenerate case: treat entire body as one alternative
            rule.Alternatives.Add(new RuleAlternative { RawText = body });
            rule.TrailingSemicolon = "";
            return;
        }

        // Find the terminating semicolon
        int semiPos = FindTerminatingSemicolon(body, colonPos);
        if (semiPos < 0) semiPos = body.Length - 1;

        // The rule header is everything up to and including the colon
        string header = body[..(colonPos + 1)];
        // The trailing semicolon portion
        rule.TrailingSemicolon = body[semiPos..];
        // The body between colon and semicolon
        string altBody = body[(colonPos + 1)..semiPos];

        // Split on top-level pipe characters
        var altTexts = SplitOnTopLevelPipe(altBody);

        if (altTexts.Count == 0)
        {
            rule.Alternatives.Add(new RuleAlternative { RawText = body });
            return;
        }

        // First alternative includes the header
        for (int a = 0; a < altTexts.Count; a++)
        {
            string altText = altTexts[a];
            string? label = ExtractLabel(altText);
            var alt = new RuleAlternative
            {
                RawText = a == 0 ? header + altText : altText,
                Label = label,
            };
            ReferenceExtractor.ExtractReferences(altText, alt);
            rule.Alternatives.Add(alt);
        }
    }

    private static int FindRuleColon(string body, string ruleName)
    {
        // Find the colon after the rule name, skipping "fragment" keyword
        int namePos = body.IndexOf(ruleName, StringComparison.Ordinal);
        if (namePos < 0) return -1;
        for (int i = namePos + ruleName.Length; i < body.Length; i++)
        {
            char c = body[i];
            if (c == ':') return i;
            if (!char.IsWhiteSpace(c)) return -1;
        }
        return -1;
    }

    private static int FindTerminatingSemicolon(string body, int startAfter)
    {
        int braceDepth = 0;
        bool inBlockComment = false;

        for (int i = startAfter + 1; i < body.Length; i++)
        {
            if (inBlockComment)
            {
                if (i + 1 < body.Length && body[i] == '*' && body[i + 1] == '/')
                {
                    inBlockComment = false;
                    i++;
                }
                continue;
            }
            if (i + 1 < body.Length && body[i] == '/' && body[i + 1] == '*')
            {
                inBlockComment = true;
                i++;
                continue;
            }
            if (i + 1 < body.Length && body[i] == '/' && body[i + 1] == '/')
            {
                // Skip to end of line
                while (i < body.Length && body[i] != '\n') i++;
                continue;
            }
            if (body[i] == '\'')
            {
                i++;
                while (i < body.Length && body[i] != '\'')
                {
                    if (body[i] == '\\') i++;
                    i++;
                }
                continue;
            }
            if (body[i] == '{') braceDepth++;
            else if (body[i] == '}') braceDepth--;
            else if (body[i] == ';' && braceDepth <= 0)
                return i;
        }
        return -1;
    }

    /// <summary>
    /// Split the body on top-level pipe characters (not inside parens, braces, strings, comments).
    /// The pipe character is included at the start of each subsequent alternative.
    /// </summary>
    private static List<string> SplitOnTopLevelPipe(string body)
    {
        var results = new List<string>();
        int parenDepth = 0;
        int braceDepth = 0;
        bool inBlockComment = false;
        int segStart = 0;

        for (int i = 0; i < body.Length; i++)
        {
            if (inBlockComment)
            {
                if (i + 1 < body.Length && body[i] == '*' && body[i + 1] == '/')
                {
                    inBlockComment = false;
                    i++;
                }
                continue;
            }
            if (i + 1 < body.Length && body[i] == '/' && body[i + 1] == '*')
            {
                inBlockComment = true;
                i++;
                continue;
            }
            if (i + 1 < body.Length && body[i] == '/' && body[i + 1] == '/')
            {
                while (i < body.Length && body[i] != '\n') i++;
                continue;
            }
            if (body[i] == '\'')
            {
                i++;
                while (i < body.Length && body[i] != '\'')
                {
                    if (body[i] == '\\') i++;
                    i++;
                }
                continue;
            }
            if (body[i] == '(') parenDepth++;
            else if (body[i] == ')') parenDepth--;
            else if (body[i] == '{') braceDepth++;
            else if (body[i] == '}') braceDepth--;
            else if (body[i] == '|' && parenDepth == 0 && braceDepth == 0)
            {
                // Check it's not || (CONCAT_PIPE)
                if (i + 1 < body.Length && body[i + 1] == '|')
                {
                    i++; // skip ||
                    continue;
                }
                if (i > 0 && body[i - 1] == '|')
                {
                    continue; // second char of ||
                }

                results.Add(body[segStart..i]);
                segStart = i; // include the pipe in the next segment
            }
        }

        results.Add(body[segStart..]);
        return results;
    }

    [GeneratedRegex(@"#(\w+)\s*$", RegexOptions.Compiled)]
    private static partial Regex LabelRegex();

    private static string? ExtractLabel(string altText)
    {
        // Labels appear at the end of an alternative like #statementDefault
        // But we need to check on each line (label might be on same line as code or on comment line)
        // We look for #identifier at end of meaningful content
        var lines = altText.Split('\n');
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            string line = lines[i].Trim();
            if (string.IsNullOrEmpty(line)) continue;
            // Remove trailing comment
            string withoutComment = RemoveTrailingComment(line);
            var match = LabelRegex().Match(withoutComment);
            if (match.Success)
                return match.Groups[1].Value;
            if (!string.IsNullOrWhiteSpace(withoutComment))
                break;
        }
        return null;
    }

    private static string RemoveTrailingComment(string line)
    {
        // Remove // comment at end of line, but not inside strings
        bool inString = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '\'' && !inString)
            {
                inString = true;
                continue;
            }
            if (line[i] == '\'' && inString)
            {
                inString = false;
                continue;
            }
            if (!inString && i + 1 < line.Length && line[i] == '/' && line[i + 1] == '/')
                return line[..i];
        }
        return line;
    }

    private static int CountChar(string s, char c)
    {
        int count = 0;
        foreach (char ch in s)
            if (ch == c) count++;
        return count;
    }
}
