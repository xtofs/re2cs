using System;
using System.IO;
using System.Linq;
using CsCheck;
using Xunit;

namespace Re2cs.Tests;

public class LanguageSampleTests
{
    private static string Definition => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Language", "Code.re2cs"));

    // Compiling the sample takes a while, so tests that only run it share one scanner.
    private static readonly Lazy<CompiledLexer> Shared = new(() => new CompiledLexer(Definition, true));

    [Fact]
    public void TakesTheLongestOperator()
    {
        var lexer = Shared.Value;
        var operators = new[]
        {
            "=", "==", "=>", "!", "!=", "<", "<=", "<<", "<<=", ">", ">=",
            "+", "++", "+=", "-", "--", "-=", "->", "&", "&&", "&=", "|", "||", "|=",
            "?", "?.", "??", "??=", ".", "..", ":", "::",
        };

        foreach (var text in operators)
        {
            Assert.Equal(text.Length, Assert.Single(lexer.Run(text)).Length);
        }
    }

    [Theory]
    [InlineData("<<<=", "ShiftLeft LessEqual")]
    [InlineData(">>>=", "Greater Greater GreaterEqual")]
    [InlineData("a?.5:1", "Identifier Question Real Colon Integer")]
    [InlineData("a?.b", "Identifier NullConditional Identifier")]
    [InlineData("!===", "NotEqual Equal")]
    [InlineData("a+++b", "Identifier Increment Plus Identifier")]
    [InlineData("1..5", "Integer Range Integer")]
    [InlineData("1.5.ToString", "Real Dot Identifier")]
    [InlineData("iffy if @if", "Identifier Keyword Identifier")]
    [InlineData("\"\" \"\"\"a\"\"\"", "String RawString")]
    [InlineData("\"a\\\" b", "UnterminatedString")]
    [InlineData("/* a **/ /* b", "UnterminatedComment")]
    [InlineData("//// no /// yes", "")]
    public void SplitsAmbiguousInput(string input, string kinds)
    {
        var lexer = Shared.Value;

        Assert.Equal(kinds, string.Join(' ', lexer.Run(input).Select(t => t.Kind)));
    }

    [Theory]
    [InlineData("$\"a {x} b\"", "InterpolationStart Text HoleStart Identifier HoleEnd Text InterpolationEnd")]
    [InlineData("$\"{a::b,8:N2}\"", "InterpolationStart HoleStart Identifier DoubleColon Identifier Comma Integer Format HoleEnd InterpolationEnd")]
    [InlineData("$\"{(a ? b : c)}\"", "InterpolationStart HoleStart OpenParen Identifier Question Identifier Colon Identifier CloseParen HoleEnd InterpolationEnd")]
    [InlineData("$\"{ $\"{{ {new[] { 1 }}\" }\"", "InterpolationStart HoleStart InterpolationStart Escape Text HoleStart Keyword OpenBracket CloseBracket OpenBrace Integer CloseBrace HoleEnd InterpolationEnd HoleEnd InterpolationEnd")]
    [InlineData("$\"abc\nx", "InterpolationStart Text UnterminatedString Identifier")]
    public void SwitchesModesForInterpolatedStrings(string input, string kinds) =>
        Assert.Equal(kinds, string.Join(' ', Shared.Value.Run(input).Select(t => t.Kind)));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MatchesTheReference(bool vectorize)
    {
        var definition = Definition;
        using var lexer = new CompiledLexer(definition, vectorize);
        var fragment = Gen.OneOf(
            "a", "if", "@", "_", "0", "1", "x", "e", "u", "L", "f", ".", "+", "-", "*", "/", "<", ">", "=", "!", "?", ":",
            "\"", "\"\"", "'", "\\", "$", "#", "{", "}", " ", "\n", "\r", "abcdefghijklmnop", "\u00e9", "\u4e2d", "\u0301", "\U00020000", "\U0001F600", "\ud800", "`", "///", "/*", "*/");

        fragment.Array[0, 20].Select(string.Concat).Sample(
            input => Assert.Equal(Support.Reference(definition, input), lexer.Run(input)),
            iter: 400);
    }
}
