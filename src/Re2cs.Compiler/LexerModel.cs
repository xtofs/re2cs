using System;
using System.Collections.Generic;

namespace Re2cs.Compiler
{
    /// <summary>Where a rule came from, for comments in the generated code.</summary>
    public sealed class RuleSource
    {
        public RuleSource(string text, int line)
        {
            Text = text;
            Line = line;
        }

        /// <summary>The rule as written, on one line.</summary>
        public string Text { get; }

        /// <summary>Counted from 1.</summary>
        public int Line { get; }
    }

    /// <summary>Where the token of a rule with trailing context ends.</summary>
    public readonly struct HeadLength : IEquatable<HeadLength>
    {
        private HeadLength(int length, bool isContext)
        {
            Length = length;
            IsContext = isContext;
        }

        /// <summary>The rule has no context: the token is the whole match.</summary>
        public static HeadLength WholeMatch => default;

        /// <summary>The length of the token, or of the context that is cut off the match.</summary>
        public int Length { get; }

        /// <summary>Whether <see cref="Length"/> counts the context, from the end of the match.</summary>
        public bool IsContext { get; }

        public bool IsWholeMatch => Length == 0;

        public static HeadLength Fixed(int head) => new HeadLength(head, false);

        public static HeadLength AllBut(int context) => new HeadLength(context, true);

        public bool Equals(HeadLength other) => Length == other.Length && IsContext == other.IsContext;

        public override bool Equals(object? obj) => obj is HeadLength other && Equals(other);

        public override int GetHashCode() => (Length << 1) | (IsContext ? 1 : 0);
    }

    /// <summary>A mode that a scanner can be in. A lexer without modes has one, with an empty name.</summary>
    public sealed class LexerMode
    {
        public LexerMode(string name, int fallbackAction)
        {
            Name = name;
            FallbackAction = fallbackAction;
        }

        public string Name { get; }

        /// <summary>What happens to a run of characters in which no rule matches.</summary>
        public int FallbackAction { get; }
    }

    /// <summary>A validated lexer, ready to emit.</summary>
    public sealed class LexerModel
    {
        public const int SkipAction = -1;

        public LexerModel(
            string @namespace,
            string name,
            SourceSpan nameSpan,
            IReadOnlyList<string> tokenNames,
            IReadOnlyList<int> ruleActions,
            IReadOnlyList<LexerMode> modes,
            Dfa dfa,
            IReadOnlyList<RuleSource> ruleSources,
            IReadOnlyList<HeadLength> headLengths,
            IReadOnlyList<int> modeOperations)
        {
            Namespace = @namespace;
            Name = name;
            NameSpan = nameSpan;
            TokenNames = tokenNames;
            RuleActions = ruleActions;
            Modes = modes;
            Dfa = dfa;
            RuleSources = ruleSources;
            HeadLengths = headLengths;
            ModeOperations = modeOperations;
        }

        public string Namespace { get; }

        public string Name { get; }

        public SourceSpan NameSpan { get; }

        public string FullName => Namespace.Length == 0 ? Name : Namespace + "." + Name;

        /// <summary>The members of <c>TokenKind</c>; index 0 marks the end of input.</summary>
        public IReadOnlyList<string> TokenNames { get; }

        /// <summary>For each rule of each mode, an index into <see cref="TokenNames"/> or <see cref="SkipAction"/>.</summary>
        public IReadOnlyList<int> RuleActions { get; }

        /// <summary>The modes that can be entered; the first is initial. Parallel to <c>Dfa.Starts</c>.</summary>
        public IReadOnlyList<LexerMode> Modes { get; }

        public const int PopOperation = -1;

        /// <summary>
        /// Parallel to <see cref="RuleActions"/>: 0 to stay in the mode, <see cref="PopOperation"/>,
        /// or one more than the index of the mode to push.
        /// </summary>
        public IReadOnlyList<int> ModeOperations { get; }

        public Dfa Dfa { get; }

        /// <summary>Parallel to <see cref="RuleActions"/>.</summary>
        public IReadOnlyList<RuleSource> RuleSources { get; }

        /// <summary>Parallel to <see cref="RuleActions"/>.</summary>
        public IReadOnlyList<HeadLength> HeadLengths { get; }
    }
}
