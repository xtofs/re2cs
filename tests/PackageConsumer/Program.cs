using System;
using Sample.Code;

var lexer = new CodeLexer("var s = $\"a {x:N2}\";\nx++;");
var count = 0;
while (lexer.TryRead(out var token))
{
    if (token.Kind == TokenKind.Error) throw new Exception($"Unexpected input at {lexer.Line}:{lexer.Column}.");
    count++;
}

if (count != 14 || lexer.Line != 2) throw new Exception($"Read {count} tokens up to line {lexer.Line}.");
Console.WriteLine($"Read {count} tokens on .NET {Environment.Version}.");
