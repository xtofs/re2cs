namespace Re2cs.Compiler
{
    /// <summary>A region of a definition file, as UTF-16 offsets.</summary>
    public readonly struct SourceSpan(int start, int length)
    {
        public int Start { get; } = start;

        public int Length { get; } = length;

        public int End => Start + Length;

        public override string ToString() => $"[{Start}..{End})";
    }

    public enum DiagnosticCode
    {
        Syntax = 1,
        UndefinedName = 2,
        DuplicateDefinition = 3,
        CyclicDefinition = 4,
        EmptyMatch = 5,
        NoRules = 7,
        UnreachableRule = 8,
        TooComplex = 9,
        ReservedName = 10,
        DuplicateCatchAll = 11,
        TypeNameConflict = 12,
        VariableContext = 13,
        UndefinedMode = 14,
        DuplicateMode = 15,
        CyclicInclude = 16,
    }

    public sealed class LexerDiagnostic(DiagnosticCode code, string message, SourceSpan span)
    {
        public DiagnosticCode Code { get; } = code;

        public string Message { get; } = message;

        public SourceSpan Span { get; } = span;

        public string Id => FormatId(Code);

        public bool IsError => Code != DiagnosticCode.UnreachableRule;

        public static string FormatId(DiagnosticCode code) => "RE2CS" + ((int)code).ToString("D3");

        public override string ToString() => $"{Id} {Span}: {Message}";
    }
}
