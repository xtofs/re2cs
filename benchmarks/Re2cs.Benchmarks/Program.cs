using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Re2cs.Compiler;

BenchmarkSwitcher.FromAssembly(typeof(ScanBenchmarks).Assembly).Run(args);

/// <summary>Every method scans the same input and returns the number of tokens.</summary>
[MemoryDiagnoser]
public partial class ScanBenchmarks
{
    private string _input = "";
    private TableLexer _table = null!;

    /// <summary>"Code" has short tokens; "LongRuns" has long identifiers, strings, comments and indentation.</summary>
    [Params("Code", "LongRuns")]
    public string Shape { get; set; } = "Code";

    [GlobalSetup]
    public void Setup()
    {
        _input = Inputs.Create(Shape);
        using var reader = new StreamReader(typeof(ScanBenchmarks).Assembly.GetManifestResourceStream("lexer.re2cs")!);
        _table = new TableLexer(LexerCompiler.Compile(reader.ReadToEnd()).Lexer!);

        int expected = Vectorized();
        if (Scalar() != expected || Table() != expected || GeneratedRegex() != expected)
        {
            throw new InvalidOperationException("The implementations disagree.");
        }
    }

    [Benchmark(Baseline = true)]
    public int Vectorized()
    {
        var lexer = new Bench.Vectorized.CodeLexer(_input);
        int count = 0;
        while (lexer.TryRead(out _)) count++;
        return count;
    }

    [Benchmark]
    public int Scalar()
    {
        var lexer = new Bench.Scalar.CodeLexer(_input);
        int count = 0;
        while (lexer.TryRead(out _)) count++;
        return count;
    }

    [Benchmark]
    public int Table() => _table.Count(_input);

    [Benchmark]
    public int GeneratedRegex()
    {
        int count = 0;
        foreach (var match in Tokens().EnumerateMatches(_input))
        {
            // Comments and whitespace are matched so that they can be left out.
            char first = _input[match.Index];
            bool comment = first == '/' && match.Length > 1;
            if (!comment && first is not (' ' or '\t' or '\r' or '\n')) count++;
        }

        return count;
    }

    // Alternation order stands in for longest match; the two agree for these rules.
    [GeneratedRegex("""//[^\n]*|[a-zA-Z_][a-zA-Z0-9_]*|[0-9]+(\.[0-9]+)?|"([^"\\\n]|\\.)*"|[+\-*/=<>!;,(){}.]|[ \t\r\n]+|[\s\S]""")]
    private static partial Regex Tokens();
}

internal static class Inputs
{
    public static string Create(string shape)
    {
        var random = new Random(1);
        var text = new StringBuilder();
        bool longRuns = shape == "LongRuns";

        string Word(int length) => string.Concat(Enumerable.Range(0, length).Select(_ => (char)('a' + random.Next(26))));

        while (text.Length < 64 * 1024)
        {
            if (longRuns)
            {
                text.Append(' ', 24).Append(Word(random.Next(20, 60))).Append(" = \"").Append(Word(random.Next(40, 120)))
                    .Append("\"; // ").Append(Word(random.Next(40, 120))).Append('\n');
            }
            else
            {
                text.Append("    ").Append(Word(random.Next(1, 8))).Append(" = ").Append(Word(random.Next(1, 8)))
                    .Append("(x, ").Append(random.Next(1000)).Append(") + y.z; // n\n");
            }
        }

        return text.ToString();
    }
}

/// <summary>The same automaton driven by tables, to compare against direct-coded branching.</summary>
internal sealed class TableLexer
{
    private readonly byte[] _classOf = new byte[0x10000];
    private readonly short[] _next;
    private readonly int[] _action;
    private readonly int _classes;
    private readonly int _fallback;

    public TableLexer(LexerModel model)
    {
        var states = model.Dfa.States;
        var columns = new System.Collections.Generic.Dictionary<string, byte>();
        for (int c = 0; c <= 0xffff; c++)
        {
            var column = string.Join(",", states.Select(s => s.Next((char)c)));
            if (!columns.TryGetValue(column, out byte id)) columns.Add(column, id = checked((byte)columns.Count));
            _classOf[c] = id;
        }

        _classes = columns.Count;
        _next = new short[states.Count * _classes];
        foreach (var (column, id) in columns)
        {
            var targets = column.Split(',');
            for (int s = 0; s < states.Count; s++) _next[s * _classes + id] = short.Parse(targets[s]);
        }

        // -2 marks a state that does not accept; -1 is skip.
        _action = states.Select(s => s.AcceptRule < 0 ? -2 : model.RuleActions[s.AcceptRule]).ToArray();
        _fallback = model.Modes[0].FallbackAction;
    }

    public int Count(ReadOnlySpan<char> input)
    {
        int count = 0;
        int position = 0;
        while (position < input.Length)
        {
            int action = _fallback;
            int end = position + 1;
            int state = 0;
            for (int i = position; i < input.Length; i++)
            {
                state = _next[state * _classes + _classOf[input[i]]];
                if (state < 0) break;
                if (_action[state] != -2)
                {
                    action = _action[state];
                    end = i + 1;
                }
            }

            position = end;
            if (action >= 0) count++;
        }

        return count;
    }
}
