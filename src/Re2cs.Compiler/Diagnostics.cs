namespace Re2cs.Compiler
{
    /// <summary>A region of a definition file, as UTF-16 offsets.</summary>
    public readonly struct SourceSpan
    {
        public SourceSpan(int start, int length)
        {
            Start = start;
            Length = length;
        }

        public int Start { get; }

        public int Length { get; }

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

    public sealed class LexerDiagnostic
    {
        public LexerDiagnostic(DiagnosticCode code, string message, SourceSpan span)
        {
            Code = code;
            Message = message;
            Span = span;
        }

        public DiagnosticCode Code { get; }

        public string Message { get; }

        public SourceSpan Span { get; }

        public string Id => FormatId(Code);

        public bool IsError => Code != DiagnosticCode.UnreachableRule;

        public static string FormatId(DiagnosticCode code) => "RE2CS" + ((int)code).ToString("D3");

        public override string ToString() => $"{Id} {Span}: {Message}";
    }
}
