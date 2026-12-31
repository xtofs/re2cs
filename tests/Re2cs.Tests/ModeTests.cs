using System.Linq;
using CsCheck;
using Re2cs.Compiler;
using Xunit;

namespace Re2cs.Tests;

public class ModeTests
{
    private const string Nested = """
        lexer L;
        mode Code includes Common;
        "}"      => Close, pop;
        mode Text;
        [a-z ]+  => Text;
        "{"      => Open, push Code;
        "'"      => Quote, pop;
        mode Common;
        [a-z]+   => Name;
        "{"      => Open, push Code;
        "'"      => Quote, push Text;
        " "+     => skip;
        """;

    private static string Kinds(CompiledLexer lexer, string input) => string.Join(' ', lexer.Run(input).Select(t => t.Kind));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReturnsToTheModeThatPushed(bool vectorize)
    {
        using var lexer = new CompiledLexer(Nested, vectorize);

        Assert.Equal("Name Quote Text Open Name Quote Text Quote Close Text Quote Name", Kinds(lexer, "a 'b c{d 'e f'}g h' i"));
    }

    [Fact]
    public void PopOnAnEmptyStackStaysInTheMode()
    {
        using var lexer = new CompiledLexer(Nested, true);

        Assert.Equal("Close Close Name", Kinds(lexer, "}}a"));
    }

    [Fact]
    public void EachModeHasItsOwnFallback()
    {
        using var lexer = new CompiledLexer(
            "lexer L; mode A; 'x' => X, push B; 'z' => X, push C; * => BadA; "
            + "mode B; 'y' => Y, pop; * => BadB; mode C; 'w' => W, pop; * => skip;",
            true);

        Assert.Equal("BadA X BadB Y BadA X W BadA", Kinds(lexer, "??x??y??z??w??"));
    }

    [Fact]
    public void SkipCanChangeModeAsForNestedComments()
    {
        using var lexer = new CompiledLexer(
            "lexer L; mode Code; [a-z] => Name; '/*' => skip, push Comment; "
            + "mode Comment; '/*' => skip, push Comment; '*/' => skip, pop; [^*/]+ | [*/] => skip;",
            true);

        Assert.Equal(new Lexeme[] { new("Name", 0, 1), new("Name", 16, 1) }, lexer.Run("a/* /* c */ d */e"));
    }

    [Fact]
    public void GeneratedModalScannersMatchTheReference()
    {
        Gen.Select(RandomLexers.ModalDefinition, Gen.Bool, RandomLexers.Input.Array[20]).Sample(
            (definition, vectorize, inputs) =>
            {
                if (LexerCompiler.Compile(definition).Lexer == null) return;
                using var lexer = new CompiledLexer(definition, vectorize);
                foreach (var input in inputs) Assert.Equal(Support.Reference(definition, input), lexer.Run(input));
            },
            iter: 200);
    }

    [Fact]
    public void ModesThatIncludeTheSameRulesShareStates()
    {
        var one = Support.Model("lexer L; mode A includes S; mode S; 'abcdef' => T, push A;");
        var two = Support.Model("lexer L; mode A includes S; 'x' => T, push B; mode B includes S; mode S; 'abcdef' => T;");

        // Mode B's start and the state after 'x' are new; the states inside "abcdef" are not repeated.
        Assert.Equal(one.Dfa.States.Count + 2, two.Dfa.States.Count);
    }

    [Fact]
    public void ALexerThatNeverPushesHasNoStack()
    {
        using var lexer = new CompiledLexer("lexer L; mode A; 'x' => X, pop;", true);

        Assert.DoesNotContain("Stack<int>", lexer.Source);
        Assert.Equal("X X", Kinds(lexer, "xx"));
    }

    [Fact]
    public void AllocatesOnlyOnceAModeIsPushed()
    {
        using var lexer = new CompiledLexer(Nested, true);
        lexer.Measure("a 'b' c", out _);

        Assert.Equal(0, lexer.Measure("abc def ghi", out _));
        Assert.True(lexer.Measure("a 'b' c", out _) > 0);
    }

    [Theory]
    [InlineData("lexer L; mode A; 'a' => T, push B;", DiagnosticCode.UndefinedMode, "B")]
    [InlineData("lexer L; mode A includes B; 'a' => T;", DiagnosticCode.UndefinedMode, "B")]
    [InlineData("lexer L; mode A; 'a' => T; mode A;", DiagnosticCode.DuplicateMode, "A")]
    [InlineData("lexer L; mode A includes B; 'a' => T; mode B includes A;", DiagnosticCode.CyclicInclude, "A")]
    [InlineData("lexer L; 'a' => T; mode A; 'b' => T;", DiagnosticCode.Syntax, "'a' => T;")]
    [InlineData("lexer L; mode A;", DiagnosticCode.NoRules, "A")]
    [InlineData("lexer L; mode A; 'a' => T; mode B; 'b' => T;", DiagnosticCode.UnreachableRule, "'b' => T;")]
    [InlineData("lexer L; mode A; 'a' => T; * => E; * => F;", DiagnosticCode.DuplicateCatchAll, "* => F;")]
    public void ReportsModeErrorsAtTheirSource(string text, DiagnosticCode code, string marked)
    {
        var diagnostic = LexerCompiler.Compile(text).Diagnostics.First(d => d.Code == code);

        Assert.Equal(marked, text.Substring(diagnostic.Span.Start, diagnostic.Span.Length));
    }

    [Theory]
    [InlineData("lexer L; 'a' => T, jump A;")]
    [InlineData("lexer L; mode A; * => T, pop;")]
    [InlineData("lexer L; mode A; $ => T, pop;")]
    public void RejectsBadModeOperations(string text) =>
        Assert.Contains(LexerCompiler.Compile(text).Diagnostics, d => d.Code == DiagnosticCode.Syntax);

    [Fact]
    public void ModeRemainsUsableAsAName() =>
        Assert.NotNull(LexerCompiler.Compile("lexer L; mode = 'm'; mode mode => T;").Lexer);
}
