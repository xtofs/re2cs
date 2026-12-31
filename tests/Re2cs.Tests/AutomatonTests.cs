using System.Collections.Generic;
using System.Linq;
using CsCheck;
using Re2cs.Compiler;
using Xunit;

namespace Re2cs.Tests;

public class AutomatonTests
{
    [Fact]
    public void DfaAndMinimizedDfaAgreeWithTheNfa()
    {
        Gen.Select(RandomLexers.Definition, RandomLexers.Input.Array[10]).Sample(
            (definition, inputs) =>
            {
                var spec = DefinitionParser.Parse(definition, new List<LexerDiagnostic>())!;
                var resolver = new Resolver(spec.Definitions, new List<LexerDiagnostic>());
                var patterns = spec.Rules.Where(r => r.Pattern != null).Select(r => resolver.Resolve(r.Pattern!)!.Value.Node).ToList();
                var nfa = Nfa.Build(patterns);
                var dfa = Dfa.FromNfa(nfa);

                // With every rule a distinct action, minimization must preserve the winning rule exactly.
                var minimized = DfaMinimizer.Minimize(dfa, rule => rule);
                Assert.True(minimized.States.Count <= dfa.States.Count);

                foreach (var input in inputs)
                {
                    for (int start = 0; start < input.Length; start++)
                    {
                        var expected = Support.LongestMatch(nfa, input, start);
                        Assert.Equal(expected, Support.LongestMatch(dfa, input, start));
                        Assert.Equal(expected, Support.LongestMatch(minimized, input, start));
                    }
                }
            },
            iter: 500);
    }

    [Theory]
    [InlineData("('a' | 'b')* 'abb'", 4)]
    [InlineData("'a' 'x' | 'b' 'x'", 3)]
    [InlineData("[a-m]+ | [n-z] [a-z]*", 3)]
    public void Minimizes(string pattern, int states) =>
        Assert.InRange(Support.Model($"lexer L; {pattern} => A;").Dfa.States.Count, 2, states);

    [Fact]
    public void MergesStatesOfRulesWithTheSameAction()
    {
        var same = Support.Model("lexer L; 'a' => A; 'b' => A;").Dfa;
        var different = Support.Model("lexer L; 'a' => A; 'b' => B;").Dfa;

        Assert.Equal(2, same.States.Count);
        Assert.Equal(3, different.States.Count);
    }

    [Fact]
    public void RepresentsTransitionsAsMergedIntervals()
    {
        var dfa = Support.Model("lexer L; [a-f] | [g-m] | 'n' | [o-z] => A;").Dfa;

        var transition = Assert.Single(dfa.States[0].Transitions);
        Assert.Equal(new CharRange('a', 'z'), transition.Range);
    }

    [Fact]
    public void ComplementIsExact()
    {
        var gen = Gen.Select(Gen.Int[0, 0xffff], Gen.Int[0, 0xffff], (a, b) => new CharRange((char)System.Math.Min(a, b), (char)System.Math.Max(a, b)));
        gen.Array[0, 8].Sample(ranges =>
        {
            var set = CharSet.FromRanges(ranges);
            var complement = set.Complement();
            Assert.Equal(0x10000, set.Count + complement.Count);
            Assert.Equal(set, complement.Complement());
        });
    }
}
