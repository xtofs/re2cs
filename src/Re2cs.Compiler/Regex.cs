using System.Collections.Generic;

namespace Re2cs.Compiler
{
    /// <summary>A node of the regular expression tree.</summary>
    public abstract class RegexNode(SourceSpan span)
    {
        public SourceSpan Span { get; } = span;
    }

    /// <summary>Matches exactly one code unit out of a set.</summary>
    public sealed class CharsNode(CharSet set, SourceSpan span) : RegexNode(span)
    {
        public CharSet Set { get; } = set;
    }

    public sealed class ConcatNode(IReadOnlyList<RegexNode> parts, SourceSpan span) : RegexNode(span)
    {
        public IReadOnlyList<RegexNode> Parts { get; } = parts;
    }

    public sealed class AlternationNode(IReadOnlyList<RegexNode> options, SourceSpan span) : RegexNode(span)
    {
        public IReadOnlyList<RegexNode> Options { get; } = options;
    }

    public enum RepeatKind
    {
        ZeroOrMore,
        OneOrMore,
        Optional,
    }

    public sealed class RepeatNode(RegexNode inner, RepeatKind kind, SourceSpan span) : RegexNode(span)
    {
        public RegexNode Inner { get; } = inner;

        public RepeatKind Kind { get; } = kind;
    }

    /// <summary>From <c>Min</c> to <c>Max</c> repetitions; a <c>Max</c> of -1 means no upper bound.</summary>
    public sealed class CountedNode(RegexNode inner, int min, int max, SourceSpan span) : RegexNode(span)
    {
        public RegexNode Inner { get; } = inner;

        public int Min { get; } = min;

        public int Max { get; } = max;
    }

    /// <summary>A use of a named definition. Resolution replaces it with the definition's tree.</summary>
    public sealed class ReferenceNode(string name, SourceSpan span) : RegexNode(span)
    {
        public string Name { get; } = name;
    }
}
