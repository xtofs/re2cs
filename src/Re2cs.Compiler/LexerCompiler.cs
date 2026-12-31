using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Re2cs.Compiler
{
    public sealed class CompilationResult(LexerModel? lexer, IReadOnlyList<LexerDiagnostic> diagnostics)
    {

        /// <summary><c>null</c> if the file has no lexer or the lexer has errors.</summary>
        public LexerModel? Lexer { get; } = lexer;

        public IReadOnlyList<LexerDiagnostic> Diagnostics { get; } = diagnostics;
    }

    /// <summary>Turns the text of a definition file into validated automata.</summary>
    public static class LexerCompiler
    {
        private const string EndToken = "End";
        private const string ErrorToken = "Error";

        public static CompilationResult Compile(string text, CancellationToken cancellation = default)
        {
            var diagnostics = new List<LexerDiagnostic>();
            var spec = DefinitionParser.Parse(text, diagnostics);
            cancellation.ThrowIfCancellationRequested();
            var model = spec == null ? null : CompileLexer(text, spec, diagnostics, cancellation);
            return new CompilationResult(model, diagnostics);
        }

        /// <summary>The length of every match of a resolved pattern, or -1 if they differ.</summary>
        private static int FixedLength(RegexNode node, Dictionary<RegexNode, int> known)
        {
            if (known.TryGetValue(node, out int length)) return length;
            switch (node)
            {
                case CharsNode _:
                    length = 1;
                    break;

                case ConcatNode concat:
                    foreach (var part in concat.Parts)
                    {
                        int next = FixedLength(part, known);

                        // The cap keeps shared definitions from overflowing; such a rule is too big anyway.
                        length = next < 0 || length + next > Nfa.MaxStates ? -1 : length + next;
                        if (length < 0) break;
                    }

                    break;

                case CountedNode counted when counted.Min == counted.Max:
                    int each = FixedLength(counted.Inner, known);
                    length = each < 0 || (long)each * counted.Min > Nfa.MaxStates ? -1 : each * counted.Min;
                    break;

                case AlternationNode alternation:
                    var all = alternation.Options.Select(option => FixedLength(option, known)).Distinct().ToList();
                    length = all.Count == 1 ? all[0] : -1;
                    break;

                default:
                    length = -1;
                    break;
            }

            known[node] = length;
            return length;
        }

        private static RuleSource Describe(string text, RuleSpec rule)
        {
            // The pattern is taken from the rule's start, because a node's span leaves out parentheses.
            var pattern = text.Substring(rule.Span.Start, rule.ActionSpan.Start - rule.Span.Start).TrimEnd();
            pattern = pattern.Substring(0, pattern.Length - "=>".Length);
            var lines = pattern.Split('\r', '\n', '\u0085', '\u2028', '\u2029').Select(l => l.Trim()).Where(l => l.Length != 0);
            int line = 1 + text.Take(rule.Span.Start).Count(c => c == '\n');
            var operation = rule.PushMode != null ? ", push " + rule.PushMode : rule.Pops ? ", pop" : string.Empty;
            return new RuleSource($"{string.Join(" ", lines)} => {rule.TokenName ?? "skip"}{operation}", line);
        }

        private static LexerModel? CompileLexer(string text, LexerSpec spec, List<LexerDiagnostic> diagnostics, CancellationToken cancellation)
        {
            int errorsBefore = diagnostics.Count(d => d.IsError);
            void Report(DiagnosticCode code, string message, SourceSpan span) =>
                diagnostics.Add(new LexerDiagnostic(code, message, span));

            if (spec.Name is "Token" or "TokenKind" or "TryRead" or "Line" or "Column" or "CountLines")
            {
                Report(DiagnosticCode.ReservedName, $"'{spec.Name}' cannot be used as a lexer name.", spec.NameSpan);
            }

            var resolver = new Resolver(spec.Definitions, diagnostics);
            resolver.ResolveAll();

            // The '$' rule renames the token at the end of input, which is always member 0.
            var endRules = spec.Rules.Where(r => r.IsEndOfInput).ToList();
            foreach (var duplicate in endRules.Skip(1))
            {
                Report(DiagnosticCode.DuplicateCatchAll, "A lexer can have only one '$' rule.", duplicate.Span);
            }

            var endName = endRules.Count == 0 ? EndToken : endRules[0].TokenName!;
            var tokenNames = new List<string> { endName };
            int ActionFor(string? tokenName)
            {
                if (tokenName == null) return LexerModel.SkipAction;
                int index = tokenNames.IndexOf(tokenName);
                if (index >= 0) return index;
                tokenNames.Add(tokenName);
                return tokenNames.Count - 1;
            }

            var modes = CollectModes(spec, diagnostics);
            var lengths = new Dictionary<RegexNode, int>();
            var prepared = new Dictionary<RuleSpec, PreparedRule>();
            var catchAlls = new Dictionary<int, RuleSpec>();
            foreach (var rule in spec.Rules)
            {
                if (rule.IsEndOfInput) continue;

                if (spec.Modes.Count != 0 && rule.Mode == null)
                {
                    Report(DiagnosticCode.Syntax, "Declare a mode before the first rule.", rule.Span);
                    continue;
                }

                if (rule.PushMode != null && spec.Modes.All(m => m.Name != rule.PushMode))
                {
                    Report(DiagnosticCode.UndefinedMode, $"There is no mode '{rule.PushMode}'.", rule.PushSpan);
                }

                if (rule.TokenName == endName)
                {
                    Report(DiagnosticCode.ReservedName, $"'{endName}' is reserved for the end of input.", rule.ActionSpan);
                    continue;
                }

                if (rule.Pattern == null)
                {
                    int mode = Math.Max(0, modes.FindIndex(m => m.Name == (rule.Mode ?? string.Empty)));
                    if (catchAlls.ContainsKey(mode))
                    {
                        Report(DiagnosticCode.DuplicateCatchAll, "A lexer can have only one '*' rule in each mode.", rule.Span);
                        continue;
                    }

                    catchAlls.Add(mode, rule);
                    ActionFor(rule.TokenName);
                    continue;
                }

                int action = ActionFor(rule.TokenName);
                var resolved = resolver.Resolve(rule.Pattern);
                if (resolved == null) continue;
                if (resolved.Value.Nullable)
                {
                    Report(DiagnosticCode.EmptyMatch, "The rule can match an empty string.", rule.Pattern.Span);
                    continue;
                }

                var pattern = resolved.Value.Node;
                var head = HeadLength.WholeMatch;
                if (rule.Context != null)
                {
                    var context = resolver.Resolve(rule.Context);
                    if (context == null) continue;

                    // The automaton finds where head and context end together; one fixed length splits them.
                    int contextLength = FixedLength(context.Value.Node, lengths);
                    int headLength = FixedLength(pattern, lengths);
                    if (contextLength == 0) { }
                    else if (contextLength > 0) head = HeadLength.AllBut(contextLength);
                    else if (headLength > 0) head = HeadLength.Fixed(headLength);
                    else
                    {
                        Report(DiagnosticCode.VariableContext, "Either the pattern or the context after '/' must have a fixed length.", rule.Span);
                        continue;
                    }

                    pattern = new ConcatNode([pattern, context.Value.Node], rule.Span);
                }

                prepared.Add(rule, new PreparedRule(pattern, action, head));
            }

            if (spec.Rules.Count == 0 && spec.Modes.Count == 0 && !spec.HasSyntaxErrors)
            {
                Report(DiagnosticCode.NoRules, $"Lexer '{spec.Name}' has no rules.", spec.NameSpan);
            }

            if (spec.HasSyntaxErrors || diagnostics.Count(d => d.IsError) != errorsBefore) return null;

            // Only the initial mode and the modes that are pushed need a start state.
            var rulesOfMode = modes.Select((_, mode) => RulesOf(spec, modes, mode)).ToList();
            var entered = new List<int> { 0 };
            for (int i = 0; i < entered.Count; i++)
            {
                foreach (var rule in rulesOfMode[entered[i]])
                {
                    if (rule.PushMode == null) continue;
                    int target = modes.FindIndex(m => m.Name == rule.PushMode);
                    if (!entered.Contains(target)) entered.Add(target);
                }
            }

            var instances = new List<(RuleSpec Spec, PreparedRule Rule)>();
            var patternsOfMode = new List<IReadOnlyList<RegexNode>>();
            var lexerModes = new List<LexerMode>();
            foreach (int mode in entered)
            {
                var rules = rulesOfMode[mode];
                if (rules.Count == 0 && spec.Modes.Count != 0)
                {
                    Report(DiagnosticCode.NoRules, $"Mode '{modes[mode].Name}' has no rules.", modes[mode].NameSpan);
                }

                var matching = rules.Where(prepared.ContainsKey).ToList();
                instances.AddRange(matching.Select(r => (r, prepared[r])));
                patternsOfMode.Add(matching.Select(r => prepared[r].Pattern).ToArray());

                var catchAll = rules.FirstOrDefault(r => r.Pattern == null);
                if (catchAll == null && endName == ErrorToken)
                {
                    Report(DiagnosticCode.ReservedName, "'Error' is the kind for unmatched input unless a '*' rule names another.", endRules[0].ActionSpan);
                }

                lexerModes.Add(new LexerMode(modes[mode].Name, ActionFor(catchAll == null ? ErrorToken : catchAll.TokenName)));
            }

            if (diagnostics.Count(d => d.IsError) != errorsBefore) return null;

            var actions = instances.Select(i => i.Rule.Action).ToArray();
            var heads = instances.Select(i => i.Rule.Head).ToArray();
            var operations = instances.Select(i =>
                i.Spec.Pops ? LexerModel.PopOperation
                : i.Spec.PushMode == null ? 0
                : 1 + entered.IndexOf(modes.FindIndex(m => m.Name == i.Spec.PushMode))).ToArray();

            try
            {
                var dfa = Dfa.FromNfa(Nfa.Build(patternsOfMode, cancellation), cancellation);

                var winners = new HashSet<RuleSpec>(dfa.States.Where(s => s.AcceptRule >= 0).Select(s => instances[s.AcceptRule].Spec));
                foreach (var rule in prepared.Keys.Where(r => !winners.Contains(r)).OrderBy(r => r.Span.Start))
                {
                    Report(
                        DiagnosticCode.UnreachableRule,
                        instances.Any(i => i.Spec == rule)
                            ? "The rule never matches; earlier rules take precedence."
                            : "The rule never matches; its mode is neither pushed nor included.",
                        rule.Span);
                }

                // States may be merged only if their rules agree on the kind, the token's end and the mode.
                var keys = instances.Select((_, rule) => (actions[rule], heads[rule], operations[rule])).ToList();
                var outcomes = keys.Distinct().ToList();
                var minimized = DfaMinimizer.Minimize(dfa, rule => outcomes.IndexOf(keys[rule]), cancellation);

                var sources = prepared.Keys.ToDictionary(r => r, r => Describe(text, r));
                return new LexerModel(spec.Namespace, spec.Name, spec.NameSpan, tokenNames, actions, lexerModes, minimized,
                    instances.Select(i => sources[i.Spec]).ToArray(), heads, operations);
            }
            catch (ComplexityException e)
            {
                Report(DiagnosticCode.TooComplex, e.Message, spec.NameSpan);
                return null;
            }
        }

        /// <summary>The modes as declared, or one unnamed mode if there are none.</summary>
        private static List<ModeSpec> CollectModes(LexerSpec spec, List<LexerDiagnostic> diagnostics)
        {
            var modes = new List<ModeSpec>();
            foreach (var mode in spec.Modes)
            {
                if (modes.Any(m => m.Name == mode.Name))
                {
                    diagnostics.Add(new LexerDiagnostic(DiagnosticCode.DuplicateMode, $"Mode '{mode.Name}' is already declared.", mode.NameSpan));
                }
                else
                {
                    modes.Add(mode);
                }
            }

            if (modes.Count == 0) modes.Add(new ModeSpec(string.Empty, spec.NameSpan, []));

            // Check every inclusion once, including those of modes that are never entered.
            var done = new HashSet<string>(StringComparer.Ordinal);
            var active = new HashSet<string>(StringComparer.Ordinal);
            void Check(ModeSpec mode)
            {
                if (done.Contains(mode.Name)) return;
                active.Add(mode.Name);
                foreach (var (name, span) in mode.Includes)
                {
                    var included = modes.Find(m => m.Name == name);
                    if (included == null)
                    {
                        diagnostics.Add(new LexerDiagnostic(DiagnosticCode.UndefinedMode, $"There is no mode '{name}'.", span));
                    }
                    else if (active.Contains(name))
                    {
                        diagnostics.Add(new LexerDiagnostic(DiagnosticCode.CyclicInclude, $"Mode '{name}' includes itself.", span));
                    }
                    else
                    {
                        Check(included);
                    }
                }

                active.Remove(mode.Name);
                done.Add(mode.Name);
            }

            // The limit keeps a very long chain of inclusions from overflowing the stack.
            if (modes.Count > 256)
            {
                diagnostics.Add(new LexerDiagnostic(DiagnosticCode.TooComplex, "A lexer can have at most 256 modes.", spec.NameSpan));
            }
            else
            {
                foreach (var mode in modes) Check(mode);
            }

            return modes;
        }

        /// <summary>A mode's own rules, then those of the modes it includes. This order is their priority.</summary>
        private static List<RuleSpec> RulesOf(LexerSpec lexer, List<ModeSpec> modes, int mode)
        {
            var result = new List<RuleSpec>();
            var visited = new HashSet<string>(StringComparer.Ordinal);
            void Add(ModeSpec current)
            {
                if (!visited.Add(current.Name)) return;
                result.AddRange(lexer.Rules.Where(r => !r.IsEndOfInput && (r.Mode ?? string.Empty) == current.Name));
                foreach (var (name, _) in current.Includes) Add(modes.Find(m => m.Name == name)!);
            }

            Add(modes[mode]);
            return result;
        }

        private sealed class PreparedRule(RegexNode pattern, int action, HeadLength head)
        {
            public RegexNode Pattern { get; } = pattern;

            public int Action { get; } = action;

            public HeadLength Head { get; } = head;
        }
    }
}
