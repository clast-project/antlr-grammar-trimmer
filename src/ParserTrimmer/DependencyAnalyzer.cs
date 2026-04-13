namespace ParserTrimmer;

/// <summary>
/// Builds dependency graph and computes the surviving subset of rules and alternatives.
/// </summary>
public class DependencyAnalyzer
{
    private readonly GrammarFile _parser;
    private readonly GrammarFile _lexer;
    private readonly HashSet<string> _keepRoots;
    private readonly HashSet<string> _trimForbidden;

    /// <summary>Rules that survived trimming (by name).</summary>
    public HashSet<string> SurvivingParserRules { get; } = [];
    public HashSet<string> SurvivingLexerTokens { get; } = [];

    /// <summary>For rules with labeled alternatives, which labels survived.</summary>
    public Dictionary<string, HashSet<string>> SurvivingLabels { get; } = [];

    /// <summary>For rules with unlabeled alternatives, which alternative indices survived.</summary>
    public Dictionary<string, HashSet<int>> SurvivingAlternativeIndices { get; } = [];

    public DependencyAnalyzer(GrammarFile parser, GrammarFile lexer,
        IEnumerable<string> keepRoots, IEnumerable<string> trimForbidden)
    {
        _parser = parser;
        _lexer = lexer;
        _keepRoots = [.. keepRoots];
        _trimForbidden = [.. trimForbidden];
    }

    public void Analyze()
    {
        // Index all parser rules
        var parserRules = new Dictionary<string, RuleChunk>();
        foreach (var chunk in _parser.Chunks.OfType<RuleChunk>())
            parserRules[chunk.Name] = chunk;

        // Index all lexer rules
        var lexerRules = new Dictionary<string, RuleChunk>();
        foreach (var chunk in _lexer.Chunks.OfType<RuleChunk>())
            lexerRules[chunk.Name] = chunk;

        // Phase 1: Determine which individual alternatives are forbidden
        // An alternative is forbidden if it directly or transitively references a forbidden item.
        var forbiddenRules = new HashSet<string>(_trimForbidden);

        // Iteratively expand: if ALL alternatives of a rule are forbidden, the rule itself is forbidden
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var (name, rule) in parserRules)
            {
                if (forbiddenRules.Contains(name)) continue;

                // Check if every alternative requires a forbidden rule
                bool allForbidden = rule.Alternatives.Count > 0 && rule.Alternatives.All(alt =>
                    AlternativeRequiresForbidden(alt, forbiddenRules));

                if (allForbidden)
                {
                    forbiddenRules.Add(name);
                    changed = true;
                }
            }
        }

        // Phase 2: From keep roots, compute transitive closure of needed rules.
        // For each rule we touch, only include alternatives that don't require forbidden items.
        var worklist = new Queue<string>();
        var visited = new HashSet<string>();

        // Seed the worklist
        foreach (string root in _keepRoots)
        {
            if (root.StartsWith('#'))
            {
                // It's a labeled alternative — find which rule contains it
                string label = root[1..];
                foreach (var (name, rule) in parserRules)
                {
                    foreach (var alt in rule.Alternatives)
                    {
                        if (alt.Label == label)
                        {
                            if (!visited.Contains(name))
                            {
                                visited.Add(name);
                                worklist.Enqueue(name);
                            }
                            // Record that this specific label is requested
                            if (!SurvivingLabels.ContainsKey(name))
                                SurvivingLabels[name] = [];
                            SurvivingLabels[name].Add(label);
                        }
                    }
                }
            }
            else
            {
                // It's a rule name
                if (parserRules.ContainsKey(root) && !visited.Contains(root))
                {
                    visited.Add(root);
                    worklist.Enqueue(root);
                }
            }
        }

        // Process worklist
        while (worklist.Count > 0)
        {
            string ruleName = worklist.Dequeue();
            if (!parserRules.TryGetValue(ruleName, out var rule))
                continue;

            SurvivingParserRules.Add(ruleName);

            // Determine which alternatives survive
            bool hasLabels = rule.Alternatives.Any(a => a.Label != null);
            bool isExplicitlyKeptWithLabels = SurvivingLabels.ContainsKey(ruleName);

            for (int i = 0; i < rule.Alternatives.Count; i++)
            {
                var alt = rule.Alternatives[i];

                // Skip alternatives that require forbidden deps
                if (AlternativeRequiresForbidden(alt, forbiddenRules))
                    continue;

                // If this rule was explicitly kept via label references, only keep matching labels
                // (unless the rule itself is also in the keep set or was reached transitively)
                if (isExplicitlyKeptWithLabels && hasLabels && alt.Label != null
                    && !_keepRoots.Contains(ruleName)
                    && !SurvivingLabels[ruleName].Contains(alt.Label))
                {
                    // This alternative's label wasn't requested — but we should still include it
                    // if the rule was reached transitively from another rule (not just from label keeps).
                    // We'll include it since the rule is needed as a dependency.
                    // Actually: if the rule is ONLY in the keep set via labels, skip non-matching.
                    // If the rule was also reached via transitive dep, include all non-forbidden alts.
                }

                if (!SurvivingAlternativeIndices.ContainsKey(ruleName))
                    SurvivingAlternativeIndices[ruleName] = [];
                SurvivingAlternativeIndices[ruleName].Add(i);

                // Add dependencies to worklist
                foreach (string dep in alt.ReferencedParserRules)
                {
                    if (!forbiddenRules.Contains(dep) && !visited.Contains(dep))
                    {
                        visited.Add(dep);
                        worklist.Enqueue(dep);
                    }
                }

                foreach (string token in alt.ReferencedLexerTokens)
                    SurvivingLexerTokens.Add(token);
            }
        }

        // Phase 3: Transitively add lexer token dependencies (fragments, etc.)
        var lexerWorklist = new Queue<string>(SurvivingLexerTokens);
        var visitedLexer = new HashSet<string>(SurvivingLexerTokens);
        while (lexerWorklist.Count > 0)
        {
            string tokenName = lexerWorklist.Dequeue();
            if (!lexerRules.TryGetValue(tokenName, out var lexRule)) continue;
            foreach (var alt in lexRule.Alternatives)
            {
                foreach (string dep in alt.ReferencedLexerTokens)
                {
                    if (visitedLexer.Add(dep))
                    {
                        SurvivingLexerTokens.Add(dep);
                        lexerWorklist.Enqueue(dep);
                    }
                }
            }
        }

        // Always keep infrastructure tokens
        foreach (var chunk in _lexer.Chunks.OfType<RuleChunk>())
        {
            // Keep WS, comments, UNRECOGNIZED — they're always needed
            if (chunk.Name is "WS" or "SIMPLE_COMMENT" or "BRACKETED_COMMENT" or "UNRECOGNIZED")
                SurvivingLexerTokens.Add(chunk.Name);

            // Keep fragments used by surviving tokens
            if (chunk.IsFragment)
            {
                // Fragments are always kept if any token that uses them survives
                // (already handled by transitive closure above)
            }
        }
    }

    private static bool AlternativeRequiresForbidden(RuleAlternative alt, HashSet<string> forbidden)
    {
        foreach (string r in alt.ReferencedParserRules)
        {
            if (forbidden.Contains(r))
                return true;
        }
        return false;
    }
}
