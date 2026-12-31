using System;
using System.IO;
using System.Linq;
using CsCheck;
using Re2cs.Compiler;
using Xunit;

namespace Re2cs.Tests;

public class ScannerTests
{
    private static string ExampleDefinition => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Golden", "Example.re2cs"));

    // Every loop shape the emitter specializes, plus a keyword set that needs backtracking.
    private const string Shapes = """
        lexer Shapes;

            '//' [^\n]*                      => LineComment;
            '"' ([^"\\\n] | '\\' .)* '"'     => String;
            [a-z]+                           => Word;
            [A-Z_a-z] [A-Z_a-z0-9]*          => Identifier;
            [0-9]+ ('.' [0-9]+)?             => Number;
            [aeiou0-3_]+ '!'                 => Vowels;
            'x'+ '?'                         => Xs;
            [^\x00-\x7f]+                    => NonAscii;
            [ \t\r\n]+                       => skip;
            '/*' ([^*] | '*'+ [^*/])* '*'+ '/' => skip;
            'abcde' => Long;
            'if' => If;
        """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TokenizesTheExample(bool vectorize)
    {
        using var lexer = new CompiledLexer(ExampleDefinition, vectorize);

        Assert.Equal(
            new Lexeme[] { new("Identifier", 0, 3), new("Number", 4, 2), new("Error", 6, 1), new("Identifier", 7, 2) },
            lexer.Run("foo 42$x1\r\n"));
        Assert.Empty(lexer.Run(""));
        Assert.Empty(lexer.Run(" \t\n"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BacktracksToTheLastAcceptingPosition(bool vectorize)
    {
        using var lexer = new CompiledLexer("lexer L; 'a' => A; 'abcd' => Abcd; 'b' => B; * => Bad;", vectorize);

        Assert.Equal(
            new Lexeme[] { new("A", 0, 1), new("B", 1, 1), new("Bad", 2, 1), new("Abcd", 3, 4) },
            lexer.Run("abcabcd"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MergesUnmatchedCharactersIntoOneError(bool vectorize)
    {
        using var lexer = new CompiledLexer("lexer L; [a-z]+ => Id; '<=' => Le; ' ' => skip; '!' => Error;", vectorize);

        Assert.Equal(new Lexeme[] { new("Id", 0, 3), new("Error", 3, 3), new("Id", 6, 3) }, lexer.Run("abc$%#def"));

        // A run ends at a skipped match and at the end of input.
        Assert.Equal(new Lexeme[] { new("Error", 0, 2), new("Error", 3, 2) }, lexer.Run("$$ $$"));

        // '<' can start a token but matches nothing alone; "<=" does match.
        Assert.Equal(new Lexeme[] { new("Error", 0, 2), new("Le", 2, 2) }, lexer.Run("<$<="));

        // A rule that produces Error itself is a match, so it is not merged.
        Assert.Equal(new Lexeme[] { new("Error", 0, 1), new("Error", 1, 1), new("Error", 2, 1) }, lexer.Run("$!$"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LeavesTrailingContextUnread(bool vectorize)
    {
        // A fixed context, then a fixed head, then a context that happens to be empty.
        using var lexer = new CompiledLexer(
            "lexer L; [a-z]+ / '(' => Call; [a-z]+ => Name; '?' / '.' [0-9] => Question; '?.' => Dot; "
            + "'@' / ' '* '!' => At; '#' / \"\" => Hash; [()!. ] => Punct; [0-9] => Digit;",
            vectorize);

        Assert.Equal(new[] { "Call", "Punct", "Name", "Punct" }, lexer.Run("abcdefghijklm(x)").Select(t => t.Kind));
        Assert.Equal(new[] { "Question", "Punct", "Digit" }, lexer.Run("?.5").Select(t => t.Kind));
        Assert.Equal(new[] { "Dot", "Name" }, lexer.Run("?.x").Select(t => t.Kind));
        Assert.Equal(new Lexeme("At", 0, 1), lexer.Run("@            !")[0]);
        Assert.Equal(new Lexeme[] { new("Hash", 0, 1) }, lexer.Run("#"));
    }

    [Fact]
    public void EarlierRuleWinsTies()
    {
        using var lexer = new CompiledLexer("lexer L; 'if' => If; [a-z]+ => Id; ' ' => skip;", true);

        Assert.Equal(new[] { "If", "Id", "Id" }, lexer.Run("if iff i").Select(t => t.Kind));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SpecializedLoopsMatchTheReference(bool vectorize)
    {
        using var lexer = new CompiledLexer(Shapes, vectorize);
        var fragment = Gen.OneOf(
            "//", "/*", "*/", "*", "\"", "\\", "\n", " ", "abc", "abcde", "abcdefghijklmnopqrstuvwxyz0123456789", "if",
            "ABC_", "12", ".", "aeiou012_!", "xxxxxxxxxxxxxxxxxxxx", "?", "\u00e9\u4e2d\ud83d\ude00", "$", "\t\t\t\t\t\t\t\t\t", "\0");
        // Runs on both sides of the length at which a loop switches to a span search.
        var run = Gen.Select(Gen.OneOf('a', 'Z', '7', 'x', 'e', ' ', '*', '\u00e9'), Gen.Int[1, 24], (c, length) => new string(c, length));
        Gen.OneOf(fragment, run).Array[0, 25].Select(string.Concat).Sample(
            input => Assert.Equal(Support.Reference(Shapes, input), lexer.Run(input)),
            iter: 3000);
    }

    [Fact]
    public void GeneratedScannersMatchTheReference()
    {
        Gen.Select(RandomLexers.Definition, Gen.Bool, RandomLexers.Input.Array[20]).Sample(
            (definition, vectorize, inputs) =>
            {
                if (LexerCompiler.Compile(definition).Lexer == null) return;
                using var lexer = new CompiledLexer(definition, vectorize);
                foreach (var input in inputs)
                {
                    var tokens = lexer.Run(input);
                    Assert.Equal(Support.Reference(definition, input), tokens);

                    // Tokens lie inside the input, in order, without overlapping.
                    int end = 0;
                    foreach (var token in tokens)
                    {
                        Assert.True(token.Start >= end && token.Length > 0 && token.Start + token.Length <= input.Length);
                        end = token.Start + token.Length;
                    }
                }
            },
            iter: 200);
    }

    [Fact]
    public void EveryCharacterIsAccountedForExactlyOnce()
    {
        // The same rules with skipping turned into tokens must cover the input without gaps.
        using var visible = new CompiledLexer(Shapes.Replace("=> skip", "=> Trivia"), true);
        using var skipping = new CompiledLexer(Shapes, true);
        Gen.Char.Array[0, 200].Select(chars => new string(chars)).Sample(input =>
        {
            var all = visible.Run(input);
            Assert.Equal(input, string.Concat(all.Select(t => input.Substring(t.Start, t.Length))));
            Assert.Equal(all.Where(t => t.Kind != "Trivia").Select(t => (t.Start, t.Length)), skipping.Run(input).Select(t => (t.Start, t.Length)));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ScanningDoesNotAllocate(bool vectorize)
    {
        using var lexer = new CompiledLexer(Shapes, vectorize);
        var input = string.Concat(Enumerable.Repeat("abc ABC 12.5 \"s\" // c\n aei! xx? $ \u00e9 ", 500));

        // The first pass pays for JIT compilation and static SearchValues fields.
        lexer.Measure(input, out _);
        long allocated = lexer.Measure(input, out int tokens);

        Assert.True(tokens > 4000);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void EmptyRuleSetsAndKeywordNamesCompile()
    {
        using var onlyCatchAll = new CompiledLexer("lexer L; * => @if;".Replace("@", ""), true);
        Assert.Equal(new Lexeme[] { new("if", 0, 2) }, onlyCatchAll.Run("ab"));

        using var emptyClass = new CompiledLexer("lexer @L; [^\\0-\\uffff] => never; [^\\0-\\uffff]* 'a' => int;".Replace("@", ""), true);
        Assert.Equal(new[] { "int", "Error" }, emptyClass.Run("ab").Select(t => t.Kind));

        using var everything = new CompiledLexer("lexer L; 'a' [^\\0-\\uffff]? [\\0-\\uffff]* => A;", true);
        Assert.Equal(new Lexeme[] { new("A", 0, 3) }, everything.Run("abc"));
    }

    [Fact]
    public void ExhaustiveSwitchCompilesWithoutWarnings()
    {
        // The start state has three targets that together cover every character.
        using var lexer = new CompiledLexer("lexer L; 'a' 'x' => A; 'b' 'y' => B; [^ab] 'z' => C;", true);

        Assert.Equal(new[] { "A", "B", "C" }, lexer.Run("axbyqz").Select(t => t.Kind));
    }

    [Fact]
    public void ScannerThatNeverInspectsACharacterCompilesWithoutWarnings()
    {
        using var lexer = new CompiledLexer("lexer L; [\\0-\\uffff] [\\0-\\uffff] => Pair;", true);

        Assert.Equal(new[] { "Pair", "Error" }, lexer.Run("abc").Select(t => t.Kind));
    }

    [Fact]
    public void EndOfInputRuleNamesTheFinalToken()
    {
        const string definition = "lexer L; 'a' => A; 'end' => End; $ => Eof;";
        using var lexer = new CompiledLexer(definition, true);

        // The driver checks that the final token is member 0, at the end of input.
        Assert.Equal(new[] { "A", "End" }, lexer.Run("aend").Select(t => t.Kind));
        Assert.Contains("token = new Token(TokenKind.Eof, start, 0);", lexer.Source);
        Assert.Equal("Eof", Support.Model(definition).TokenNames[0]);
    }

    [Fact]
    public void CommentsNameEveryRuleOfAMergedState()
    {
        // Both rules end in states that do the same thing, so minimization merges them.
        using var lexer = new CompiledLexer("lexer L; 'a' => A;\n ('b') => A;", true);

        Assert.Contains("//     accepts 'a' => A   (line 1)", lexer.Source);
        Assert.Contains("//     accepts ('b') => A   (line 2)", lexer.Source);
    }

    [Fact]
    public void RuleTextCannotBreakOutOfItsComment()
    {
        using var lexer = new CompiledLexer("lexer L; \"a\u2028b\"\r\n /* x\n y */ => A;", true);

        Assert.Equal(new[] { "A" }, lexer.Run("a\u2028b").Select(t => t.Kind));
    }

    [Fact]
    public void EmittedCodeMatchesTheGoldenFile()
    {
        var actual = CSharpEmitter.Emit(Support.Model(ExampleDefinition), new EmitOptions { SourceName = "Example.re2cs" });
        var path = Path.Combine(AppContext.BaseDirectory, "Golden", "ExampleLexer.g.cs.txt");

        if (Environment.GetEnvironmentVariable("RE2CS_UPDATE_GOLDEN") is { Length: > 0 } target)
        {
            File.WriteAllText(target, actual);
            return;
        }

        Assert.Equal(File.ReadAllText(path).ReplaceLineEndings("\n"), actual);
    }
}
