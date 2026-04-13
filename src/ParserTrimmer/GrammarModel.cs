namespace ParserTrimmer;

/// <summary>
/// Represents an entire .g4 grammar file as a sequence of chunks.
/// </summary>
public class GrammarFile
{
    public string FilePath { get; set; } = "";
    public GrammarType Type { get; set; }

    /// <summary>
    /// Ordered chunks that make up the file: header text, rules, inter-rule comments, etc.
    /// Reassembling all chunks reproduces the original file.
    /// </summary>
    public List<GrammarChunk> Chunks { get; set; } = [];
}

public enum GrammarType
{
    Lexer,
    Parser
}

/// <summary>
/// A contiguous piece of a .g4 file. Either a rule or raw text (header, comments, blank lines).
/// </summary>
public abstract class GrammarChunk
{
    /// <summary>The exact original text of this chunk, including trailing newlines.</summary>
    public string RawText { get; set; } = "";
}

/// <summary>
/// Non-rule text: file header, grammar declaration, options block, @members block,
/// or inter-rule comments/blank lines.
/// </summary>
public class TextChunk : GrammarChunk
{
    public bool IsHeader { get; set; }
}

/// <summary>
/// A single grammar rule (parser rule or lexer token rule or fragment).
/// </summary>
public class RuleChunk : GrammarChunk
{
    public string Name { get; set; } = "";
    public bool IsFragment { get; set; }
    public bool IsLexerRule { get; set; }

    /// <summary>
    /// Leading comment/whitespace that belongs to this rule (immediately before it).
    /// </summary>
    public string LeadingTrivia { get; set; } = "";

    /// <summary>
    /// The alternatives within this rule. For rules without pipe-separated alternatives,
    /// there is a single alternative.
    /// </summary>
    public List<RuleAlternative> Alternatives { get; set; } = [];

    /// <summary>The text of the trailing semicolon line including any trailing whitespace/newline.</summary>
    public string TrailingSemicolon { get; set; } = "";
}

/// <summary>
/// One alternative within a rule (separated by | at the rule level).
/// </summary>
public class RuleAlternative
{
    /// <summary>The exact original text of this alternative, including the leading pipe if not the first.</summary>
    public string RawText { get; set; } = "";

    /// <summary>Optional label like #statementDefault.</summary>
    public string? Label { get; set; }

    /// <summary>Referenced parser rule names (lowercase identifiers).</summary>
    public HashSet<string> ReferencedParserRules { get; set; } = [];

    /// <summary>Referenced lexer token names (UPPERCASE identifiers).</summary>
    public HashSet<string> ReferencedLexerTokens { get; set; } = [];
}
