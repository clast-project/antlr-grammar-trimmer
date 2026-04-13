using System.Text;
using System.Text.RegularExpressions;

namespace ParserTrimmer;

/// <summary>
/// Writes trimmed grammar files, preserving formatting and comments.
/// </summary>
public static partial class GrammarWriter
{
    public static void Write(GrammarFile grammar, DependencyAnalyzer analyzer, string outputPath)
    {
        var sb = new StringBuilder();

        if (grammar.Type == GrammarType.Parser)
            WriteParser(grammar, analyzer, sb);
        else
            WriteLexer(grammar, analyzer, sb);

        File.WriteAllText(outputPath, sb.ToString());
    }

    private static void WriteParser(GrammarFile grammar, DependencyAnalyzer analyzer, StringBuilder sb)
    {
        foreach (var chunk in grammar.Chunks)
        {
            switch (chunk)
            {
                case TextChunk text:
                    sb.Append(text.RawText);
                    break;

                case RuleChunk rule:
                    if (!analyzer.SurvivingParserRules.Contains(rule.Name))
                        continue;

                    WriteParserRule(rule, analyzer, sb);
                    break;
            }
        }
    }

    private static void WriteParserRule(RuleChunk rule, DependencyAnalyzer analyzer, StringBuilder sb)
    {
        sb.Append(rule.LeadingTrivia);

        if (!analyzer.SurvivingAlternativeIndices.TryGetValue(rule.Name, out var survivingIndices))
        {
            // Keep entire rule as-is (shouldn't normally happen if analysis ran correctly)
            sb.Append(rule.RawText);
            return;
        }

        // We need to reconstruct the rule with only surviving alternatives
        var survivingAlts = new List<(int index, RuleAlternative alt)>();
        for (int i = 0; i < rule.Alternatives.Count; i++)
        {
            if (survivingIndices.Contains(i))
                survivingAlts.Add((i, rule.Alternatives[i]));
        }

        if (survivingAlts.Count == 0)
            return; // Rule is entirely eliminated

        if (survivingAlts.Count == rule.Alternatives.Count)
        {
            // All alternatives survive — emit original text
            sb.Append(rule.RawText);
            return;
        }

        // Emit surviving alternatives, reconstructing formatting
        for (int s = 0; s < survivingAlts.Count; s++)
        {
            var (origIndex, alt) = survivingAlts[s];

            if (s == 0)
            {
                if (origIndex == 0)
                {
                    // First alternative in original was also first — use its text (includes header)
                    sb.Append(alt.RawText);
                }
                else
                {
                    // First surviving alt was not first in original.
                    // We need to emit the rule header from the original first alt,
                    // then this alt's body (without the leading pipe).
                    var firstAlt = rule.Alternatives[0];
                    string header = ExtractHeader(firstAlt.RawText);
                    string body = RemoveLeadingPipe(alt.RawText);
                    sb.Append(header);
                    sb.Append(body);
                }
            }
            else
            {
                // Subsequent surviving alternatives — should include their leading pipe
                if (origIndex > 0)
                {
                    sb.Append(alt.RawText);
                }
                else
                {
                    // Shouldn't happen (origIndex 0 should be handled above), but just in case
                    sb.Append(alt.RawText);
                }
            }
        }

        sb.Append(rule.TrailingSemicolon);
    }

    /// <summary>
    /// Extract the rule header (name : ) from the first alternative's raw text.
    /// </summary>
    [GeneratedRegex(@"^(.*?:)", RegexOptions.Singleline | RegexOptions.Compiled)]
    private static partial Regex HeaderRegex();

    private static string ExtractHeader(string firstAltRawText)
    {
        var match = HeaderRegex().Match(firstAltRawText);
        return match.Success ? match.Groups[1].Value : "";
    }

    /// <summary>
    /// Remove the leading | from an alternative's text.
    /// </summary>
    private static string RemoveLeadingPipe(string altText)
    {
        // The pipe might be preceded by whitespace/newlines
        int pipePos = altText.IndexOf('|');
        if (pipePos >= 0)
        {
            // Replace the pipe with a space to maintain alignment
            return altText[..pipePos] + " " + altText[(pipePos + 1)..];
        }
        return altText;
    }

    private static void WriteLexer(GrammarFile grammar, DependencyAnalyzer analyzer, StringBuilder sb)
    {
        foreach (var chunk in grammar.Chunks)
        {
            switch (chunk)
            {
                case TextChunk text:
                    sb.Append(text.RawText);
                    break;

                case RuleChunk rule:
                    if (!analyzer.SurvivingLexerTokens.Contains(rule.Name))
                        continue;

                    sb.Append(rule.LeadingTrivia);
                    sb.Append(rule.RawText);
                    break;
            }
        }
    }
}
