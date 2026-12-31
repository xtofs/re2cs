using System.Collections.Generic;

namespace Re2cs.Compiler
{
    public sealed class DefinitionSpec
    {
        public DefinitionSpec(string name, RegexNode pattern, SourceSpan nameSpan)
        {
            Name = name;
            Pattern = pattern;
            NameSpan = nameSpan;
        }

        public string Name { get; }

        public RegexNode Pattern { get; }

        public SourceSpan NameSpan { get; }
    }

    public sealed class RuleSpec
    {
        public RuleSpec(RegexNode? pattern, string? tokenName, SourceSpan span, SourceSpan actionSpan, bool isEndOfInput = false, RegexNode? context = null)
        {
            Pattern = pattern;
            IsEndOfInput = isEndOfInput;
            Context = context;
            TokenName = tokenName;
            Span = span;
            ActionSpan = actionSpan;
        }

        /// <summary>The pattern, or <c>null</c> for the rules <c>*</c> and <c>$</c>.</summary>
        public RegexNode? Pattern { get; }

        /// <summary>The token kind to produce, or <c>null</c> to skip the match.</summary>
        public string? TokenName { get; }

        public bool IsSkip => TokenName == null;

        public SourceSpan Span { get; }

        public SourceSpan ActionSpan { get; }

        /// <summary>What must follow the match, written <c>pattern / context</c>. It is not consumed.</summary>
        public RegexNode? Context { get; }

        /// <summary>Whether this is the <c>$</c> rule, which names the token at the end of input.</summary>
        public bool IsEndOfInput { get; }

        /// <summary>The mode the rule is declared in, or <c>null</c> if it precedes any mode.</summary>
        public string? Mode { get; internal set; }

        /// <summary>The mode to enter after the match, written <c>, push Name</c>.</summary>
        public string? PushMode { get; internal set; }

        public SourceSpan PushSpan { get; internal set; }

        /// <summary>Whether the rule ends with <c>, pop</c>.</summary>
        public bool Pops { get; internal set; }
    }

    /// <summary>A <c>mode Name includes A, B;</c> header.</summary>
    public sealed class ModeSpec
    {
        public ModeSpec(string name, SourceSpan nameSpan, IReadOnlyList<(string Name, SourceSpan Span)> includes)
        {
            Name = name;
            NameSpan = nameSpan;
            Includes = includes;
        }

        public string Name { get; }

        public SourceSpan NameSpan { get; }

        public IReadOnlyList<(string Name, SourceSpan Span)> Includes { get; }
    }

    /// <summary>The lexer a file declares, before names are resolved.</summary>
    public sealed class LexerSpec
    {
        public LexerSpec(
            string @namespace,
            string name,
            SourceSpan nameSpan,
            IReadOnlyList<DefinitionSpec> definitions,
            IReadOnlyList<RuleSpec> rules,
            bool hasSyntaxErrors,
            IReadOnlyList<ModeSpec> modes)
        {
            Namespace = @namespace;
            Name = name;
            NameSpan = nameSpan;
            Definitions = definitions;
            Rules = rules;
            HasSyntaxErrors = hasSyntaxErrors;
            Modes = modes;
        }

        /// <summary>Empty for the global namespace.</summary>
        public string Namespace { get; }

        public string Name { get; }

        public SourceSpan NameSpan { get; }

        public IReadOnlyList<DefinitionSpec> Definitions { get; }

        public IReadOnlyList<RuleSpec> Rules { get; }

        public bool HasSyntaxErrors { get; }

        /// <summary>In declaration order; the first is the initial mode. Empty if the lexer has none.</summary>
        public IReadOnlyList<ModeSpec> Modes { get; }
    }
}
