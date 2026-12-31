using System;
using System.Collections.Generic;
using System.IO;
using Sample.Code;

const string DefaultSource = """"
    #nullable enable
    /// <summary>Operators that share prefixes.</summary>
    var ok = a <= b == c >= d != !e; x ??= y?.z ?? w; n >>>= 2;
    foreach (var i in items[1..^2]) total += i * 0x_FF + 0b1010 + 1_000UL + 6.02e+23 + .5f;
    var path = @"C:\temp\""quoted""";  var c = '\u0041';  /* a ** comment */
    var raw = """
        "No escapes" here \n
        """;
    var s = $"Total: {total,8:N2} {{literal}} {(ok ? $"yes {items[0]}" : "no")}!\n";
    var broken = "no closing quote
    """";
var path = args.Length > 0 ? args[0] : "<input>";
// Pass a file to tokenize it instead of the built-in program.
var source = args.Length > 0 ? File.ReadAllText(args[0]) : DefaultSource;


var lexer = new CodeLexer(source);

while (lexer.TryRead(out var token))
{
    var value = source.AsSpan(token.Start, token.Length).EscapeControlCharacters();

    Console.WriteLine($"{path}{($"({lexer.Line},{lexer.Column})"),-8} {token.Start,4} {token.Length,3}  {token.Kind,-20} {value}");
}



static class SpanExtensions
{
    public static string EscapeControlCharacters(this ReadOnlySpan<char> span)
    {
        return string.Create(span.Length, span, static (destination, source) =>
        {
            source.CopyTo(destination);
            for (var i = 0; i < source.Length; i++)
            {
                if (source[i] <= 32) { destination[i] = source[i].AsControlPicture(); }
            }
        });
    }

    public static char AsControlPicture(this char c) => c <= 32 ? (char)(c + 0x2400) : c;
}
