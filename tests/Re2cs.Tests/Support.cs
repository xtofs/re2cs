using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Re2cs.Compiler;
using Xunit;

namespace Re2cs.Tests;

public readonly record struct Lexeme(string Kind, int Start, int Length);

internal static class Support
{
    public static readonly IReadOnlyList<MetadataReference> References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToArray();

    public static LexerModel Model(string definition)
    {
        var result = LexerCompiler.Compile(definition);
        Assert.DoesNotContain(result.Diagnostics, d => d.IsError);
        return Assert.IsType<LexerModel>(result.Lexer);
    }

    /// <summary>A maximal-munch lexer that simulates the NFA directly, as the specification of the generated code.</summary>
    public static List<Lexeme> Reference(string definition, string input)
    {
        var spec = DefinitionParser.Parse(definition, new List<LexerDiagnostic>())!;
        var resolver = new Resolver(spec.Definitions, new List<LexerDiagnostic>());
        RegexNode Resolve(RegexNode node) => resolver.Resolve(node)!.Value.Node;

        // A mode's own rules come first, then those of the modes it includes.
        IEnumerable<RuleSpec> RulesOf(string mode) => spec.Rules
            .Where(r => (r.Mode ?? "") == mode && !r.IsEndOfInput)
            .Concat(spec.Modes.Where(m => m.Name == mode).SelectMany(m => m.Includes).SelectMany(i => RulesOf(i.Name)));

        var automata = new Dictionary<string, (List<RuleSpec> Rules, Nfa Nfa, string? Fallback)>();
        (List<RuleSpec> Rules, Nfa Nfa, string? Fallback) Mode(string name)
        {
            if (automata.TryGetValue(name, out var known)) return known;
            var all = RulesOf(name).Distinct().ToList();
            var rules = all.Where(r => r.Pattern != null).ToList();
            var whole = rules.Select(r => r.Context == null
                ? Resolve(r.Pattern!)
                : new ConcatNode(new[] { Resolve(r.Pattern!), Resolve(r.Context) }, default)).ToList();
            var catchAll = all.FirstOrDefault(r => r.Pattern == null);
            return automata[name] = (rules, Nfa.Build(whole), catchAll == null ? "Error" : catchAll.TokenName);
        }

        var tokens = new List<Lexeme>();
        var stack = new Stack<string>();
        string current = spec.Modes.Count == 0 ? "" : spec.Modes[0].Name;
        int position = 0;
        bool inUnmatchedRun = false;
        while (position < input.Length)
        {
            var (rules, nfa, fallback) = Mode(current);
            var (length, index) = LongestMatch(nfa, input, position);
            var rule = index < 0 ? null : rules[index];
            var kind = rule == null ? fallback : rule.TokenName;
            if (rule == null) length = 1;

            // With trailing context, only the part that the head matches is consumed.
            if (rule?.Context != null)
            {
                var head = Nfa.Build(new[] { Resolve(rule.Pattern!) });
                var tail = Nfa.Build(new[] { Resolve(rule.Context) });
                int total = length;
                length = Assert.Single(
                    Enumerable.Range(1, total),
                    split => Matches(head, input.Substring(position, split)) && Matches(tail, input.Substring(position + split, total - split)));
            }

            if (rule == null && inUnmatchedRun && kind != null)
            {
                tokens[^1] = tokens[^1] with { Length = tokens[^1].Length + 1 };
            }
            else if (kind != null)
            {
                tokens.Add(new Lexeme(kind, position, length));
            }

            inUnmatchedRun = rule == null;
            position += length;
            if (rule?.PushMode != null)
            {
                stack.Push(current);
                current = rule.PushMode;
            }
            else if (rule?.Pops == true && stack.Count > 0)
            {
                current = stack.Pop();
            }
        }

        return tokens;
    }

    private static bool Matches(Nfa nfa, string text) => text.Length > 0 && LongestMatch(nfa, text, 0).Length == text.Length;

    public static (int Length, int Rule) LongestMatch(Nfa nfa, string input, int start)
    {
        var current = Closure(nfa, new[] { nfa.Start });
        var best = (Length: 0, Rule: -1);
        for (int i = start; i < input.Length && current.Count > 0; i++)
        {
            char c = input[i];
            current = Closure(nfa, current.Where(s => nfa.States[s].On?.Contains(c) == true).Select(s => nfa.States[s].Next).ToList());
            var accepted = current.Select(s => nfa.States[s].AcceptRule).Where(r => r >= 0).ToList();
            if (accepted.Count > 0) best = (i - start + 1, accepted.Min());
        }

        return best;
    }

    public static (int Length, int Rule) LongestMatch(Dfa dfa, string input, int start)
    {
        var best = (Length: 0, Rule: -1);
        int state = 0;
        for (int i = start; i < input.Length; i++)
        {
            state = dfa.States[state].Next(input[i]);
            if (state < 0) break;
            if (dfa.States[state].AcceptRule >= 0) best = (i - start + 1, dfa.States[state].AcceptRule);
        }

        return best;
    }

    private static HashSet<int> Closure(Nfa nfa, IEnumerable<int> seeds)
    {
        var set = new HashSet<int>();
        var pending = new Stack<int>(seeds);
        while (pending.Count > 0)
        {
            int state = pending.Pop();
            if (!set.Add(state)) continue;
            foreach (int next in nfa.States[state].Epsilon) pending.Push(next);
        }

        return set;
    }
}

/// <summary>Compiles an emitted scanner into memory together with a driver for it.</summary>
internal sealed class CompiledLexer : IDisposable
{
    private readonly AssemblyLoadContext _context = new("lexer", isCollectible: true);

    public CompiledLexer(string definition, bool vectorize)
    {
        var model = Support.Model(definition);
        var import = model.Namespace.Length == 0 ? string.Empty : $"using {model.Namespace};";
        Source = CSharpEmitter.Emit(model, new EmitOptions { Vectorize = vectorize });

        var driver = $$"""
            using System;
            using System.Collections.Generic;
            {{import}}

            public static class Driver
            {
                public static List<(string, int, int)> Run(string input)
                {
                    var result = new List<(string, int, int)>();
                    var lexer = new {{model.Name}}(input.AsSpan());
                    Token token;
                    while (lexer.TryRead(out token)) result.Add((token.Kind.ToString(), token.Start, token.Length));
                    if (token.Kind != default(TokenKind) || token.Start != input.Length || token.Length != 0) throw new Exception("Bad end token.");
                    if (lexer.TryRead(out _)) throw new Exception("Read past the end.");
                    return result;
                }

                public static List<(int, int)> Positions(string input, int every)
                {
                    var result = new List<(int, int)>();
                    var lexer = new {{model.Name}}(input.AsSpan());
                    result.Add((lexer.Line, lexer.Column));
                    for (int i = 0; lexer.TryRead(out _); i++)
                    {
                        if (i % every == 0) result.Add((lexer.Line, lexer.Column));
                    }

                    result.Add((lexer.Line, lexer.Column));
                    return result;
                }

                public static long Measure(string input, out int tokens)
                {
                    tokens = 0;
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    var lexer = new {{model.Name}}(input.AsSpan());
                    while (lexer.TryRead(out _)) tokens++;
                    return GC.GetAllocatedBytesForCurrentThread() - before;
                }
            }
            """;

        var compilation = CSharpCompilation.Create(
            "Lexer" + Guid.NewGuid().ToString("N"),
            new[] { CSharpSyntaxTree.ParseText(Source), CSharpSyntaxTree.ParseText(driver) },
            Support.References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        var problems = emitted.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems) + "\n" + Source);

        image.Position = 0;
        var driverType = _context.LoadFromStream(image).GetType("Driver")!;
        Run = input => ((List<(string, int, int)>)driverType.GetMethod("Run")!.Invoke(null, new object[] { input })!)
            .Select(t => new Lexeme(t.Item1, t.Item2, t.Item3))
            .ToList();
        Positions = driverType.GetMethod("Positions")!.CreateDelegate<Func<string, int, List<(int, int)>>>();
        Measure = driverType.GetMethod("Measure")!.CreateDelegate<MeasureDelegate>();
    }

    public delegate long MeasureDelegate(string input, out int tokens);

    public string Source { get; }

    public Func<string, List<Lexeme>> Run { get; }

    public MeasureDelegate Measure { get; }

    /// <summary>Line and column before the first token, at every n-th token, and at the end.</summary>
    public Func<string, int, List<(int, int)>> Positions { get; }

    public void Dispose() => _context.Unload();
}
