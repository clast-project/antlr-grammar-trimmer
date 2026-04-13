using ParserTrimmer;

if (args.Length == 0 || args.Contains("--help") || args.Contains("-h"))
{
    PrintUsage();
    return 0;
}

string? parserPath = null, lexerPath = null;
string? outParser = null, outLexer = null;
List<string> keepList = [];
List<string> trimList = [];

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--parser":
            parserPath = args[++i];
            break;
        case "--lexer":
            lexerPath = args[++i];
            break;
        case "--out-parser":
            outParser = args[++i];
            break;
        case "--out-lexer":
            outLexer = args[++i];
            break;
        case "--keep":
            keepList.AddRange(args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            break;
        case "--trim":
            trimList.AddRange(args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            break;
        default:
            Console.Error.WriteLine($"Unknown argument: {args[i]}");
            PrintUsage();
            return 1;
    }
}

if (string.IsNullOrEmpty(parserPath) || string.IsNullOrEmpty(lexerPath))
{
    Console.Error.WriteLine("Error: --parser and --lexer are required.");
    return 1;
}

if (keepList.Count == 0)
{
    Console.Error.WriteLine("Error: --keep must specify at least one rule or label.");
    return 1;
}

outParser ??= Path.GetFileNameWithoutExtension(parserPath) + ".trimmed.g4";
outLexer ??= Path.GetFileNameWithoutExtension(lexerPath) + ".trimmed.g4";

try
{
    Console.WriteLine($"Parsing {parserPath}...");
    var parserGrammar = GrammarParser.Parse(parserPath);

    Console.WriteLine($"Parsing {lexerPath}...");
    var lexerGrammar = GrammarParser.Parse(lexerPath);

    Console.WriteLine($"Analyzing dependencies...");
    Console.WriteLine($"  Keep: {string.Join(", ", keepList)}");
    Console.WriteLine($"  Trim: {string.Join(", ", trimList)}");

    var analyzer = new DependencyAnalyzer(parserGrammar, lexerGrammar, keepList, trimList);
    analyzer.Analyze();

    Console.WriteLine($"  Surviving parser rules: {analyzer.SurvivingParserRules.Count}");
    Console.WriteLine($"  Surviving lexer tokens: {analyzer.SurvivingLexerTokens.Count}");

    Console.WriteLine($"Writing {outParser}...");
    GrammarWriter.Write(parserGrammar, analyzer, outParser);

    Console.WriteLine($"Writing {outLexer}...");
    GrammarWriter.Write(lexerGrammar, analyzer, outLexer);

    Console.WriteLine("Done.");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    return 1;
}

static void PrintUsage()
{
    Console.WriteLine("""
        ParserTrimmer - Trim ANTLR grammars to a subset of productions

        Usage:
          ParserTrimmer --parser <parser.g4> --lexer <lexer.g4> --keep <rules> [--trim <rules>]
                        [--out-parser <output.g4>] [--out-lexer <output.g4>]

        Options:
          --parser       Path to the parser grammar (.g4) file
          --lexer        Path to the lexer grammar (.g4) file
          --keep         Comma-separated list of rules or #labels to keep (required)
          --trim         Comma-separated list of rules or #labels that are forbidden
          --out-parser   Output path for trimmed parser grammar (default: <parser>.trimmed.g4)
          --out-lexer    Output path for trimmed lexer grammar (default: <lexer>.trimmed.g4)

        Semantics:
          The keep list specifies root productions. All transitive dependencies are
          automatically included. The trim list specifies "forbidden" dependencies -
          any alternative that transitively requires a trimmed item is removed.

        Examples:
          ParserTrimmer --parser SqlBaseParser.g4 --lexer SqlBaseLexer.g4 \
                        --keep booleanExpression --trim query

          ParserTrimmer --parser SqlBaseParser.g4 --lexer SqlBaseLexer.g4 \
                        --keep "#createTable,#dropTable" --trim unsupportedHiveNativeCommands
        """);
}
