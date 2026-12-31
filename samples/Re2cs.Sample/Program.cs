using System;

var input = args.Length > 0 ? string.Join(' ', args) : "alpha 42 _beta9\t# 7x";
var lexer = new ExampleLexer(input.AsSpan());

while (lexer.TryRead(out var token))
{
    ReadOnlySpan<char> value = input.AsSpan(token.Start, token.Length);
    Console.WriteLine($"{token.Start,3} {token.Length,2} {token.Kind,-10} {value}");
}
