using System.Linq;
using CsCheck;

namespace Re2cs.Tests;

internal static class RandomLexers
{
    private static readonly Gen<string> Leaf = Gen.OneOf(
        "'a'", "'b'", "'c'", "' '", "[ab]", "[a-c]", "[^a]", "[^ab\\n]", ".", "\"ab\"", "[x-z0-9]", "[^x-z]", "[aeiou0-3_]");

    private static readonly Gen<string> Pattern = Gen.Recursive<string>((depth, self) => depth >= 3
        ? Leaf
        : Gen.OneOf(
            Leaf,
            Gen.Select(self, self, (a, b) => $"({a} {b})"),
            Gen.Select(self, self, (a, b) => $"({a} | {b})"),
            self.Select(a => $"({a})*"),
            self.Select(a => $"({a})+"),
            self.Select(a => $"({a})?")));

    // A leading leaf keeps every rule from matching the empty string.
    private static readonly Gen<string> Rule = Gen.Select(Leaf, Pattern, Gen.OneOf("A", "B", "C", "skip"),
        (first, rest, action) => $"  {first} {rest} => {action};\n");

    // One side of the '/' has a fixed length, as the compiler requires.
    private static readonly Gen<string> Fixed = Gen.OneOf(Leaf, Gen.Select(Leaf, Leaf, (a, b) => $"{a} {b}"));

    private static readonly Gen<string> ContextRule = Gen.Select(Fixed, Leaf, Pattern, Gen.Bool, Gen.OneOf("A", "B", "C", "skip"),
        (fixedSide, first, other, fixedHead, action) => fixedHead
            ? $"  {fixedSide} / {first} {other} => {action};\n"
            : $"  {first} {other} / {fixedSide} => {action};\n");

    public static readonly Gen<string> Definition = Gen.Select(Gen.OneOf(Rule, Rule, ContextRule).Array[1, 5], Gen.OneOf("", "  * => Bad;\n", "  * => skip;\n"),
        (rules, catchAll) => "lexer Random;\n" + string.Concat(rules) + catchAll);

    private static readonly Gen<string> ModalRule = Gen.Select(Leaf, Pattern,
        Gen.OneOf("A", "B", "skip"), Gen.OneOf("", "", ", push M0", ", push M1", ", pop"),
        (first, rest, action, operation) => $"  {first} {rest} => {action}{operation};\n");

    // Two modes that share a third, each with rules and perhaps a fallback of its own.
    public static readonly Gen<string> ModalDefinition = Gen.Select(
        ModalRule.Array[1, 3], ModalRule.Array[1, 3], ModalRule.Array[1, 2], Gen.OneOf("", "  * => Bad;\n", "  * => skip;\n"),
        (first, second, shared, catchAll) => "lexer Random;\nmode M0 includes S;\n" + string.Concat(first)
            + "mode M1 includes S;\n" + string.Concat(second) + catchAll + "mode S;\n" + string.Concat(shared));

    public static readonly Gen<string> Input =
        Gen.OneOf('a', 'b', 'c', 'x', 'y', '0', '9', 'e', '_', ' ', '\n', '"', '\\', '\u00e9', '\uffff', '\0')
            .Array[0, 60]
            .Select(chars => new string(chars));
}
