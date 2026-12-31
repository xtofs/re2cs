using System.Collections.Generic;

namespace Re2cs.Compiler
{
    /// <summary>A node of the regular expression tree.</summary>
    public abstract class RegexNode
    {
        protected RegexNode(SourceSpan span) => Span = span;

        public SourceSpan Span { get; }
    }

    /// <summary>Matches exactly one code unit out of a set.</summary>
    public sealed class CharsNode : RegexNode
    {
        public CharsNode(CharSet set, SourceSpan span)
            : base(span) => Set = set;

        public CharSet Set { get; }
    }

    public sealed class ConcatNode : RegexNode
    {
        public ConcatNode(IReadOnlyList<RegexNode> parts, SourceSpan span)
            : base(span) => Parts = parts;

        public IReadOnlyList<RegexNode> Parts { get; }
    }

    public sealed class AlternationNode : RegexNode
    {
        public AlternationNode(IReadOnlyList<RegexNode> options, SourceSpan span)
            : base(span) => Options = options;

        public IReadOnlyList<RegexNode> Options { get; }
    }

    public enum RepeatKind
    {
        ZeroOrMore,
        OneOrMore,
        Optional,
    }

    public sealed class RepeatNode : RegexNode
    {
        public RepeatNode(RegexNode inner, RepeatKind kind, SourceSpan span)
            : base(span)
        {
            Inner = inner;
            Kind = kind;
        }

        public RegexNode Inner { get; }

        public RepeatKind Kind { get; }
    }

    /// <summary>A use of a named definition. Resolution replaces it with the definition's tree.</summary>
    public sealed class ReferenceNode : RegexNode
    {
        public ReferenceNode(string name, SourceSpan span)
            : base(span) => Name = name;

        public string Name { get; }
    }
}
