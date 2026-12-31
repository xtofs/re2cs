using System;
using System.Collections.Generic;
using System.Linq;

namespace Re2cs.Compiler
{
    /// <summary>
    /// Replaces references to named definitions with their trees. Definitions are shared, not copied,
    /// so the result is a directed acyclic graph.
    /// </summary>
    internal sealed class Resolver
    {
        private const int MaxDepth = 500;

        private readonly Dictionary<string, DefinitionSpec> _definitions = new Dictionary<string, DefinitionSpec>(StringComparer.Ordinal);
        private readonly Dictionary<string, Resolved?> _resolved = new Dictionary<string, Resolved?>(StringComparer.Ordinal);
        private readonly HashSet<string> _active = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<LexerDiagnostic> _diagnostics;
        private int _depth;

        public Resolver(IEnumerable<DefinitionSpec> definitions, List<LexerDiagnostic> diagnostics)
        {
            _diagnostics = diagnostics;
            foreach (var definition in definitions)
            {
                if (_definitions.ContainsKey(definition.Name))
                {
                    Report(DiagnosticCode.DuplicateDefinition, $"'{definition.Name}' is already defined.", definition.NameSpan);
                }
                else
                {
                    _definitions.Add(definition.Name, definition);
                }
            }
        }

        /// <summary>Checks definitions that no rule uses.</summary>
        public void ResolveAll()
        {
            foreach (var definition in _definitions.Values.OrderBy(d => d.NameSpan.Start))
            {
                ResolveDefinition(definition);
            }
        }

        /// <summary>Returns <c>null</c> if the pattern could not be resolved; a diagnostic says why.</summary>
        public Resolved? Resolve(RegexNode node)
        {
            if (++_depth > MaxDepth)
            {
                _depth--;
                Report(DiagnosticCode.TooComplex, "The pattern is nested too deeply.", node.Span);
                return null;
            }

            try
            {
                switch (node)
                {
                    case CharsNode chars:
                        return new Resolved(chars, false);

                    case ReferenceNode reference:
                        if (!_definitions.TryGetValue(reference.Name, out var definition))
                        {
                            Report(DiagnosticCode.UndefinedName, $"'{reference.Name}' is not defined.", reference.Span);
                            return null;
                        }

                        if (_active.Contains(reference.Name))
                        {
                            Report(DiagnosticCode.CyclicDefinition, $"'{reference.Name}' is defined in terms of itself.", reference.Span);
                            return null;
                        }

                        return ResolveDefinition(definition);

                    case RepeatNode repeat:
                    {
                        var inner = Resolve(repeat.Inner);
                        if (inner == null) return null;
                        bool nullable = repeat.Kind != RepeatKind.OneOrMore || inner.Value.Nullable;
                        return new Resolved(new RepeatNode(inner.Value.Node, repeat.Kind, repeat.Span), nullable);
                    }

                    case CountedNode counted:
                    {
                        var inner = Resolve(counted.Inner);
                        if (inner == null) return null;
                        bool nullable = counted.Min == 0 || inner.Value.Nullable;
                        return new Resolved(new CountedNode(inner.Value.Node, counted.Min, counted.Max, counted.Span), nullable);
                    }

                    case ConcatNode concat:
                    {
                        var parts = ResolveList(concat.Parts);
                        if (parts == null) return null;
                        return new Resolved(new ConcatNode(parts.Select(p => p.Node).ToArray(), concat.Span), parts.All(p => p.Nullable));
                    }

                    case AlternationNode alternation:
                    {
                        var options = ResolveList(alternation.Options);
                        if (options == null) return null;
                        return new Resolved(new AlternationNode(options.Select(p => p.Node).ToArray(), alternation.Span), options.Any(p => p.Nullable));
                    }

                    default:
                        throw new InvalidOperationException("Unknown node type.");
                }
            }
            finally
            {
                _depth--;
            }
        }

        private Resolved? ResolveDefinition(DefinitionSpec definition)
        {
            if (_resolved.TryGetValue(definition.Name, out var known)) return known;
            _active.Add(definition.Name);
            var result = Resolve(definition.Pattern);
            _active.Remove(definition.Name);
            _resolved[definition.Name] = result;
            return result;
        }

        private List<Resolved>? ResolveList(IReadOnlyList<RegexNode> nodes)
        {
            var result = new List<Resolved>(nodes.Count);
            bool failed = false;
            foreach (var node in nodes)
            {
                var resolved = Resolve(node);
                if (resolved == null) failed = true;
                else result.Add(resolved.Value);
            }

            return failed ? null : result;
        }

        private void Report(DiagnosticCode code, string message, SourceSpan span) =>
            _diagnostics.Add(new LexerDiagnostic(code, message, span));

        internal readonly struct Resolved(RegexNode node, bool nullable)
        {
            public RegexNode Node { get; } = node;

            /// <summary>Whether the pattern can match the empty string.</summary>
            public bool Nullable { get; } = nullable;
        }
    }
}
