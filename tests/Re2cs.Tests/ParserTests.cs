using System.Collections.Generic;
using System.Linq;
using Re2cs.Compiler;
using Xunit;

namespace Re2cs.Tests;

public class ParserTests
{
    private static CharSet SetOf(string pattern)
    {
        var diagnostics = new List<LexerDiagnostic>();
        var lexer = DefinitionParser.Parse($"lexer L; {pattern} => T;", diagnostics)!;
        Assert.Empty(diagnostics);
        return Assert.IsType<CharsNode>(Assert.Single(lexer.Rules).Pattern).Set;
    }

    [Theory]
    [InlineData("[a-c]", "abc")]
    [InlineData("[cab]", "abc")]
    [InlineData("[-a]", "-a")]
    [InlineData("[a-]", "-a")]
    [InlineData(@"[\]\\\^]", @"\]^")]
    [InlineData(@"[\t\r\n]", "\t\n\r")]
    [InlineData(@"[\x41\u0042]", "AB")]
    [InlineData("\"q\"", "q")]
    [InlineData("'\\''", "'")]
    public void ReadsCharacterSets(string pattern, string members) =>
        Assert.Equal(members, string.Concat(SetOf(pattern).Enumerate()));

    [Fact]
    public void NegationAndDot()
    {
        Assert.Equal(0x10000 - 2, SetOf("[^ab]").Count);
        Assert.False(SetOf(".").Contains('\n'));
        Assert.Equal(0x10000 - 1, SetOf(".").Count);
    }

    [Fact]
    public void RespectsPrecedence()
    {
        var lexer = DefinitionParser.Parse("lexer L; a b* | c => T;", new List<LexerDiagnostic>())!;
        var alternation = Assert.IsType<AlternationNode>(lexer.Rules[0].Pattern);
        var concat = Assert.IsType<ConcatNode>(alternation.Options[0]);
        Assert.IsType<RepeatNode>(concat.Parts[1]);
        Assert.IsType<ReferenceNode>(alternation.Options[1]);
    }

    [Fact]
    public void ReadsNamespacesCommentsAndActions()
    {
        var diagnostics = new List<LexerDiagnostic>();
        var lexer = DefinitionParser.Parse(
            "// c\nnamespace A.B;\n/* c */ lexer L; x = 'x'; x => skip; * => Bad;", diagnostics)!;

        Assert.Empty(diagnostics);
        Assert.Equal("A.B", lexer.Namespace);
        Assert.Equal("x", Assert.Single(lexer.Definitions).Name);
        Assert.True(lexer.Rules[0].IsSkip);
        Assert.Null(lexer.Rules[1].Pattern);
        Assert.Equal("Bad", lexer.Rules[1].TokenName);
    }

    [Fact]
    public void ReadsAFileScopedLexer()
    {
        var diagnostics = new List<LexerDiagnostic>();
        var lexer = DefinitionParser.Parse(
            "namespace A;\nlexer L;\nlexer = 'x';\nlexer lexer => T;\n$ => Eof; // end", diagnostics)!;

        Assert.Empty(diagnostics);
        Assert.Equal(("A", "L"), (lexer.Namespace, lexer.Name));
        Assert.Single(lexer.Definitions);
        Assert.Equal(2, lexer.Rules.Count);
    }

    [Theory]
    [InlineData("lexer L; 'a' => A; }")]
    [InlineData("lexer L; } } 'a' => A;")]
    [InlineData("lexer L; 'a' } => A;")]
    [InlineData("lexer L; 'a' => A; lexer M; 'b' => B;")]
    [InlineData("lexer L; 'a' => A; namespace N.M; lexer M;")]
    public void ReportsOneErrorPerMistake(string text)
    {
        var result = LexerCompiler.Compile(text);

        Assert.Null(result.Lexer);
        Assert.Equal(DiagnosticCode.Syntax, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void RecoversAtTheNextStatement()
    {
        var diagnostics = new List<LexerDiagnostic>();
        DefinitionParser.Parse("lexer L;\n [z-a] => A;\n 'x' -> B;\n 'y' => C;\n", diagnostics);

        Assert.Equal(2, diagnostics.Count);
        Assert.All(diagnostics, d => Assert.Equal(DiagnosticCode.Syntax, d.Code));
    }

    [Theory]
    [InlineData("lexer L; 'a => A;")]
    [InlineData("lexer L; [a => A;")]
    [InlineData("lexer L; ('a' => A;")]
    [InlineData("lexer L; 'a' => A")]
    [InlineData("lexer L { 'a' => A; }")]
    [InlineData("lexer L; \\q => A;")]
    [InlineData("lexer L; $ => skip;")]
    [InlineData("lexer L; \\p{Xx} => A;")]
    [InlineData("lexer L; \\p{Cs} => A;")]
    [InlineData("lexer L; \\pL => A;")]
    [InlineData("lexer L; [a-\\p{L}] => A;")]
    [InlineData("lexer ;")]
    [InlineData("lexr L;")]
    [InlineData("/* open")]
    public void ReportsSyntaxErrors(string text)
    {
        var result = LexerCompiler.Compile(text);

        Assert.Null(result.Lexer);
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCode.Syntax && d.Span.End <= text.Length);
    }

    [Theory]
    [InlineData("lexer L; x => A;", DiagnosticCode.UndefinedName, "x")]
    [InlineData("lexer L; x='a'; x='b'; x => A;", DiagnosticCode.DuplicateDefinition, "x")]
    [InlineData("lexer L; x = 'a' y; y = x;", DiagnosticCode.CyclicDefinition, "x")]
    [InlineData("lexer L; 'a'* => A;", DiagnosticCode.EmptyMatch, "'a'*")]
    [InlineData("lexer L; \"\" => A;", DiagnosticCode.EmptyMatch, "\"\"")]
    [InlineData("lexer L; e = 'a'?; e e => skip;", DiagnosticCode.EmptyMatch, "e e")]
    [InlineData("lexer L; ", DiagnosticCode.NoRules, "L")]
    [InlineData("lexer L; 'a' => End;", DiagnosticCode.ReservedName, "End")]
    [InlineData("lexer L; 'a' => A; $ => A;", DiagnosticCode.ReservedName, "A")]
    [InlineData("lexer L; 'a' => A; $ => Error;", DiagnosticCode.ReservedName, "Error")]
    [InlineData("lexer L; $ => A; $ => B;", DiagnosticCode.DuplicateCatchAll, "$ => B;")]
    [InlineData("lexer L; 'a'+ / 'b'+ => A;", DiagnosticCode.VariableContext, "'a'+ / 'b'+ => A;")]
    [InlineData("lexer L; 'a'* / 'b' => A;", DiagnosticCode.EmptyMatch, "'a'*")]
    [InlineData("lexer Token; 'a' => A;", DiagnosticCode.ReservedName, "Token")]
    [InlineData("lexer L; * => A; * => B;", DiagnosticCode.DuplicateCatchAll, "* => B;")]
    [InlineData("lexer L; [a-z]+ => Id; 'if' => If;", DiagnosticCode.UnreachableRule, "'if' => If;")]
    public void ReportsSemanticErrorsAtTheirSource(string text, DiagnosticCode code, string marked)
    {
        var diagnostic = LexerCompiler.Compile(text).Diagnostics.First(d => d.Code == code);

        Assert.Equal(marked, text.Substring(diagnostic.Span.Start, diagnostic.Span.Length));
    }

    [Fact]
    public void RejectsExponentialDefinitionsInsteadOfHanging()
    {
        var definitions = string.Concat(Enumerable.Range(1, 40).Select(i => $"d{i} = d{i - 1} d{i - 1};"));
        var result = LexerCompiler.Compile($"lexer L; d0 = 'a'; {definitions} d40 => A;");

        Assert.Equal(DiagnosticCode.TooComplex, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void RejectsDfaBlowUp()
    {
        var tail = string.Concat(Enumerable.Repeat(" [ab]", 20));
        var result = LexerCompiler.Compile($"lexer L; [ab]* 'a'{tail} => A;");

        Assert.Equal(DiagnosticCode.TooComplex, Assert.Single(result.Diagnostics).Code);
    }

    [Theory]
    [InlineData("(", 100_000)]
    [InlineData("'a'*", 1)]
    public void SurvivesDeepNesting(string unit, int count)
    {
        var text = unit == "(" ? $"lexer L; {new string('(', count)} 'a' => A;" : "lexer L; 'a'" + new string('+', 100_000) + " => A;";

        Assert.Contains(LexerCompiler.Compile(text).Diagnostics, d => d.Code == DiagnosticCode.Syntax);
    }
}
