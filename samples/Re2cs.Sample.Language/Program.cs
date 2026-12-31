using System;
using System.IO;
using Sample.Code;

// Pass a file to tokenize it instead of the built-in program.
var source = args.Length > 0 ? File.ReadAllText(args[0]) : """"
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

var lexer = new CodeLexer(source);
while (lexer.TryRead(out var token))
{
    var value = source.Substring(token.Start, token.Length).Replace("\r", "\\r").Replace("\n", "\\n");
    Console.WriteLine($"{token.Start,4} {token.Length,3}  {token.Kind,-20} {value}");
}
