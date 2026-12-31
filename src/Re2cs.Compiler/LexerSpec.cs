using System.Collections.Generic;

namespace Re2cs.Compiler
{
    public sealed class DefinitionSpec(string name, RegexNode pattern, SourceSpan nameSpan)
    {
        public string Name { get; } = name;

        public RegexNode Pattern { get; } = pattern;

        public SourceSpan NameSpan { get; } = nameSpan;
    }

    public sealed class RuleSpec(RegexNode? pattern, string? tokenName, SourceSpan span, SourceSpan actionSpan, bool isEndOfInput = false, RegexNode? context = null)
    {

        /// <summary>The pattern, or <c>null</c> for the rules <c>*</c> and <c>$</c>.</summary>
        public RegexNode? Pattern { get; } = pattern;

        /// <summary>The token kind to produce, or <c>null</c> to skip the match.</summary>
        public string? TokenName { get; } = tokenName;

        public bool IsSkip => TokenName == null;

        public SourceSpan Span { get; } = span;

        public SourceSpan ActionSpan { get; } = actionSpan;

        /// <summary>What must follow the match, written <c>pattern / context</c>. It is not consumed.</summary>
        public RegexNode? Context { get; } = context;

        /// <summary>Whether this is the <c>$</c> rule, which names the token at the end of input.</summary>
        public bool IsEndOfInput { get; } = isEndOfInput;

        /// <summary>The mode the rule is declared in, or <c>null</c> if it precedes any mode.</summary>
        public string? Mode { get; internal set; }

        /// <summary>The mode to enter after the match, written <c>, push Name</c>.</summary>
        public string? PushMode { get; internal set; }

        public SourceSpan PushSpan { get; internal set; }

        /// <summary>Whether the rule ends with <c>, pop</c>.</summary>
        public bool Pops { get; internal set; }
    }

    /// <summary>A <c>mode Name includes A, B;</c> header.</summary>
    public sealed class ModeSpec(string name, SourceSpan nameSpan, IReadOnlyList<(string Name, SourceSpan Span)> includes)
    {
        public string Name { get; } = name;

        public SourceSpan NameSpan { get; } = nameSpan;

        public IReadOnlyList<(string Name, SourceSpan Span)> Includes { get; } = includes;
    }

    /// <summary>The lexer a file declares, before names are resolved.</summary>
    public sealed class LexerSpec(
        string @namespace,
        string name,
        SourceSpan nameSpan,
        IReadOnlyList<DefinitionSpec> definitions,
        IReadOnlyList<RuleSpec> rules,
        bool hasSyntaxErrors,
        IReadOnlyList<ModeSpec> modes)
    {

        /// <summary>Empty for the global namespace.</summary>
        public string Namespace { get; } = @namespace;

        public string Name { get; } = name;

        public SourceSpan NameSpan { get; } = nameSpan;

        public IReadOnlyList<DefinitionSpec> Definitions { get; } = definitions;

        public IReadOnlyList<RuleSpec> Rules { get; } = rules;

        public bool HasSyntaxErrors { get; } = hasSyntaxErrors;

        /// <summary>In declaration order; the first is the initial mode. Empty if the lexer has none.</summary>
        public IReadOnlyList<ModeSpec> Modes { get; } = modes;
    }
}
