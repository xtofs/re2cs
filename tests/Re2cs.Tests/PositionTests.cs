using System.Collections.Generic;
using System.Linq;
using CsCheck;
using Xunit;

namespace Re2cs.Tests;

public class PositionTests
{
    // Line breaks inside skipped text, inside tokens, at the start of tokens and in unmatched runs.
    private const string Definition = """
        lexer L;
        [a-z]+                      => Word;
        "\"" [^"]* "\""             => Text;
        "\n" "-"                    => Dash;
        [ \r\n]+                     => skip;
        "(" [^)]* ")"               => skip;
        """;

    private static (int, int) Locate(string input, int offset)
    {
        var before = input.Substring(0, offset);
        return (before.Count(c => c == '\n') + 1, offset - before.LastIndexOf('\n'));
    }

    [Fact]
    public void LineAndColumnAreThoseOfTheLastTokensStart()
    {
        using var lexer = new CompiledLexer(Definition, true);
        var inputs = Gen.Int[0, 8].Select(i => "a \n\r\"()-!"[i]).Array[0, 60].Select(chars => new string(chars));

        Gen.Select(inputs, Gen.Int[1, 4]).Sample(
            (input, every) =>
            {
                var tokens = lexer.Run(input);
                var expected = new List<(int, int)> { (1, 1) };
                expected.AddRange(tokens.Where((_, i) => i % every == 0).Select(t => Locate(input, t.Start)));
                expected.Add(Locate(input, input.Length));
                Assert.Equal(expected, lexer.Positions(input, every));
            },
            iter: 2000);
    }

    [Theory]
    [InlineData("Line")]
    [InlineData("Column")]
    public void TheNewMembersCannotBeLexerNames(string name) =>
        Assert.Contains(
            Re2cs.Compiler.LexerCompiler.Compile($"lexer {name}; 'a' => T;").Diagnostics,
            d => d.Code == Re2cs.Compiler.DiagnosticCode.ReservedName);
}
