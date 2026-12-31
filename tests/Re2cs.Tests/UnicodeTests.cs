using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CsCheck;
using Re2cs.Compiler;
using Xunit;

namespace Re2cs.Tests;

public class UnicodeTests
{
    // The tests run on a runtime with the table's Unicode version, so the runtime can referee.
    private static bool IsLetter(int c) => CharUnicodeInfo.GetUnicodeCategory(c) <= UnicodeCategory.OtherLetter;

    private const string Words = """
        lexer Words;

        [\p{L}_] [\p{L}\p{Mn}\p{Nd}_]* => Word;
        \p{Nd}+                        => Number;
        \p{Zs}+                        => skip;
        [^\p{L}\p{Mn}\p{Nd}\p{Zs}_]     => Other;
        "?" / \p{L}                    => Question;
        """;

    [Theory]
    [InlineData("L", true)]
    [InlineData("P{L}", false)]
    public void ClassesContainExactlyTheirCodePoints(string name, bool letters)
    {
        var pattern = name == "L" ? "\\p{L}" : "\\P{L}";
        var dfa = Support.Model($"lexer L; {pattern} => A;").Dfa;

        for (int c = 0; c <= 0x10FFFF; c++)
        {
            if (c is >= 0xD800 and <= 0xDFFF) continue;
            var text = char.ConvertFromUtf32(c);
            var expected = IsLetter(c) == letters ? (text.Length, 0) : (0, -1);
            if (Support.LongestMatch(dfa, text, 0) != expected) Assert.Fail($"U+{c:X4}");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ScannersMatchTheReference(bool vectorize)
    {
        using var lexer = new CompiledLexer(Words, vectorize);
        var fragment = Gen.OneOf(
            "a", "Z", "_", "7", " ", "\u3000", "\u00d7", "\u00e9", "\u0301", "\u4e2d", "\u0663", "?", "!", "abcdefghijklmnop",
            "\U00020000", "\U0001D7D9", "\U0001F600", "\U00010400", "\ud800", "\udc00");

        fragment.Array[0, 20].Select(string.Concat).Sample(
            input => Assert.Equal(Support.Reference(Words, input), lexer.Run(input)),
            iter: 300);
    }

    [Fact]
    public void KeepsSurrogatePairsTogether()
    {
        using var lexer = new CompiledLexer(Words, true);

        Assert.Equal(
            new Lexeme[] { new("Word", 0, 3), new("Other", 3, 2), new("Other", 5, 1) },
            lexer.Run("a\U00020000\U0001F600\u00d7"));

        // Half a pair is not a character, so no class matches it.
        Assert.Equal(new[] { "Word", "Error" }, lexer.Run("a\ud800").Select(t => t.Kind));
    }

    [Fact]
    public void ScanningWithTablesDoesNotAllocate()
    {
        using var lexer = new CompiledLexer(Words, true);
        var input = string.Concat(Enumerable.Repeat("caf\u00e9 \u4e2d\u6587 \U00020000 42 ?x ! ", 200));
        lexer.Measure(input, out _);

        Assert.Equal(0, lexer.Measure(input, out int tokens));
        Assert.True(tokens > 1000);
        Assert.Contains("InClass0(", lexer.Source);
    }
}
