using System.Linq;
using CsCheck;
using Re2cs.Compiler;
using Xunit;

namespace Re2cs.Tests;

public class CountedRepetitionTests
{
    private static string Lexemes(CompiledLexer lexer, string input) =>
        string.Join(' ', lexer.Run(input).Select(t => input.Substring(t.Start, t.Length)));

    [Theory]
    [InlineData("'a'{3}", "aaaaaaa", "aaa aaa a")]
    [InlineData("'a'{2,4}", "aaaaaaaaa", "aaaa aaaa a")]
    [InlineData("'a'{3,}", "aaaaaaaaa", "aaaaaaaaa")]
    [InlineData("'a'{0,2} 'b'", "aaaabb", "aa aab b")]
    [InlineData("('a' 'b'){2}", "ababab", "abab ab")]
    [InlineData("'a'{ 2 , 3 }", "aaaaa", "aaa aa")]
    [InlineData("\\p{L}{2}", "abcde", "ab cd e")]
    [InlineData("'a'{2}{3}", "aaaaaaa", "aaaaaa a")]
    public void RepeatsTheCountedNumberOfTimes(string pattern, string input, string lexemes)
    {
        using var lexer = new CompiledLexer($"lexer L; {pattern} => T;", true);

        Assert.Equal(lexemes, Lexemes(lexer, input));
    }

    [Fact]
    public void WorksInDefinitionsAndFixedLengthContexts()
    {
        using var lexer = new CompiledLexer("lexer L; hex = [0-9a-f]; 'u' hex{4} => U; 'x' / hex{2} => X; hex+ => H;", true);

        Assert.Equal("u00e9 x 4f", Lexemes(lexer, "u00e9x4f"));
    }

    // The reference lexer shares the automaton construction, so compare with the pattern written out.
    [Fact]
    public void MatchesLikeTheRepetitionsWrittenOut()
    {
        var item = Gen.OneOf(Gen.Const("'a'"), Gen.Const("[ab]"), Gen.Const("('a' 'b')"), Gen.Const("('a' | 'b' 'c')"), Gen.Const("('c'?)"), Gen.Const("('b'+)"));
        var input = Gen.Int[0, 3].Select(i => "abc "[i]).Array[0, 30].Select(chars => new string(chars));

        Gen.Select(item, Gen.Int[0, 3], Gen.Int[0, 3], Gen.Bool, input.Array[20]).Sample(
            (x, min, extra, unbounded, inputs) =>
            {
                var count = unbounded ? $"{{{min},}}" : $"{{{min},{min + extra}}}";
                var written = string.Join(' ', Enumerable.Repeat(x, min))
                    + (unbounded ? $" {x}*" : string.Concat(Enumerable.Repeat($" {x}?", extra)));
                if (!unbounded && min + extra == 0) return;

                // The leading 'c' keeps the rule from matching the empty string.
                var counted = $"lexer L; 'c' {x}{count} => T; [ab] => U;";
                using var lexer = new CompiledLexer(counted, true);
                var expected = $"lexer L; 'c' {written} => T; [ab] => U;";
                foreach (var text in inputs) Assert.Equal(Support.Reference(expected, text), lexer.Run(text));
            },
            iter: 150);
    }

    [Theory]
    [InlineData("'a'{} => T;")]
    [InlineData("'a'{,2} => T;")]
    [InlineData("'a'{2 => T;")]
    [InlineData("'a'{3,2} => T;")]
    [InlineData("'a'{0} => T;")]
    [InlineData("'a'{1001} => T;")]
    [InlineData("'a'{99999999999} => T;")]
    [InlineData("{2} => T;")]
    public void RejectsBadCounts(string rule)
    {
        var diagnostic = Assert.Single(LexerCompiler.Compile("lexer L; " + rule).Diagnostics);

        Assert.Equal(DiagnosticCode.Syntax, diagnostic.Code);
    }

    [Theory]
    [InlineData("'a'{0,3} => T;", DiagnosticCode.EmptyMatch)]
    [InlineData("(('a'{1000}){1000}){1000} => T;", DiagnosticCode.TooComplex)]
    [InlineData("'a' / 'b'{1,2} 'c'* => T; 'x'{2,} / 'y'+ => U;", DiagnosticCode.VariableContext)]
    public void ReportsWhatCannotBeCompiled(string rules, DiagnosticCode code) =>
        Assert.Contains(LexerCompiler.Compile("lexer L; " + rules).Diagnostics, d => d.Code == code);
}
