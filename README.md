# re2cs

A re2c-inspired lexer generator for C#. It reads `.re2cs` files at build time and emits
direct-coded, allocation-free scanners over `ReadOnlySpan<char>`. The generated code has no
runtime dependency and uses no regex engine.

## Quick start

| A project that uses the generator needs | Minimum |
|---|---|
| Build tools | .NET 8 SDK or Visual Studio 17.8 |
| Target framework for vectorized scanners | `net8.0`; older targets get scalar loops |

Building this repository itself needs the .NET 10 SDK.

To use a packed version (`dotnet pack src/Re2cs.Generator -c Release`; none is published to NuGet):

```xml
<ItemGroup>
  <AdditionalFiles Include="**/*.re2cs" />
  <PackageReference Include="Re2cs" Version="0.1.0" PrivateAssets="all" />
</ItemGroup>
```

To use the source instead:

```xml
<ItemGroup>
  <AdditionalFiles Include="**/*.re2cs" />
  <ProjectReference Include="path/to/src/Re2cs.Generator/Re2cs.Generator.csproj"
                    OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
</ItemGroup>
```

```
lexer ExampleLexer;

digit = [0-9];
letter = [a-zA-Z_];
identifier = letter (letter | digit)*;

identifier  => Identifier;
digit+      => Number;
[ \t\r\n]+  => skip;
*           => Error;
```

```csharp
var lexer = new ExampleLexer(input);

while (lexer.TryRead(out var token))
{
    ReadOnlySpan<char> value = input.AsSpan(token.Start, token.Length);
}
```

Run the sample:

```bash
dotnet run --project samples/Re2cs.Sample
```

The generated code needs C# 10 or later. `dotnet pack src/Re2cs.Generator -c Release` produces a
`Re2cs` NuGet package.

## Definition files

For syntax highlighting in VS Code or Rider, see [editors/vscode](editors/vscode/README.md).

A file declares one lexer. It starts with an optional `namespace A.B;`, then `lexer Name;`, and
everything after that belongs to the lexer. `//` and `/* */` are comments.

| Statement | Meaning |
|---|---|
| `name = regex;` | Named definition. It can be used before or after it is declared. |
| `regex => Kind;` | Rule producing `TokenKind.Kind`. |
| `regex => skip;` | Rule whose match produces no token. |
| `regex / context => Kind;` | Trailing context: match only if `context` follows, and leave it unread. |
| `* => Kind;` or `* => skip;` | Fallback for characters that no rule matches. Without it, their kind is `Error`. |
| `$ => Kind;` | Names the token at the end of input. Without it, the kind is `End`. |
| `mode Name;`, `, push Name`, `, pop` | See [Modes](#modes). |

| Pattern | Meaning |
|---|---|
| `"text"`, `'text'` | Literal, case-sensitive |
| `[a-z_]`, `[^"\n]` | Character class, negated class |
| `.` | Any code unit except `\n` |
| `\p{L}`, `\p{Nd}` | A Unicode general category or group, alone or inside a class |
| `\P{L}` | Its complement |
| `a b` | Concatenation |
| `a \| b` | Alternation |
| `a*`, `a+`, `a?` | Greedy repetition |
| `(a)` | Grouping |

Escapes: `\n \r \t \f \v \0 \xHH \uHHHH`, and a backslash before any ASCII punctuation.

## Matching

- The longest match wins. Between matches of equal length, the earlier rule wins.
- The position of `*` and `$` in the list does not matter.
- Consecutive characters that no rule matches form one token, which ends at the first position
  where a rule matches, or at the end of input. `abc$%#def` is an identifier, one error of
  length 3 and an identifier.
- `TryRead` returns `false` at the end of input. The token then has the end kind, `Start` equal
  to the input length and `Length` zero.
- A rule that can match the empty string is an error.
- A rule with trailing context competes with its whole length, context included, but its token
  ends before the context. `"?" / "." [0-9]` therefore beats `"?."` on `?.5`. The pattern or the
  context must have a fixed length, such as `"if"` or `"." [0-9]`.
- Characters are UTF-16 code units, except in `\p{..}`, `\P{..}` and classes that contain them.
  Those match one code point, taking two code units above U+FFFF, and never half a surrogate pair.
  Token offsets and lengths always count code units.
- Categories come from a table of Unicode 16.0 built into the compiler, so the output does not
  depend on the runtime that runs the generator. `tools/UnicodeTable.cs` rebuilds it.
- Maximal munch can read past the token it returns and then back up. For rule sets such as
  `'a'` and `'a'* 'b'`, scanning a long run of `a` takes quadratic time.
- The scanner is a `ref struct`; a copy of it has its own cursor.
- A lexer with a few hundred states, such as the C#-like sample, produces a `TryRead` too large
  for the .NET JIT to optimize: it compiles the method with optimizations off. Small lexers are
  not affected.

Every lexer declares `TokenKind` and `Token` in its namespace, so **two lexers need two
namespaces**.

## Reading the generated code

Each state in `TryRead` has a comment with a shortest input that reaches it and the rules it
accepts, with their file and line. Each `SearchValues` field names its character class and the
states that use it. To write the generated files to `obj/`, set `EmitCompilerGeneratedFiles` to
`true`.

## Line and column

`lexer.Line` and `lexer.Column` give the position where the last token starts, both counting from 1.
Columns count UTF-16 code units, and only `\n` ends a line.

```csharp
while (lexer.TryRead(out var token))
{
    if (token.Kind == TokenKind.Error) Console.WriteLine($"({lexer.Line},{lexer.Column}): unexpected input");
}
```

Line breaks are counted when a property is read, including those in skipped text, so a consumer that
never reads them pays one field write per token. They describe only the last token; keep the values
if you need them later.

## Modes

Modes give a lexer several rule sets and a stack of where to return to. They handle constructs
that nest, such as strings with holes that contain code, which one rule set cannot describe.

```
lexer L;

mode Code includes Common;
"}"      => Close, pop;

mode Text;
[a-z ]+  => Text;
"{"      => Open, push Code;
"'"      => Quote, pop;

mode Common;
[a-z]+   => Name;
"'"      => Quote, push Text;
```

- `mode Name;` starts the rules of a mode. The first mode declared is the initial one. A lexer with
  modes has no rules before its first mode. Definitions are shared by all modes.
- `mode Name includes A, B;` adds the rules of other modes. A mode's own rules come first in
  priority, then those of `A`, then `B`. A mode that is only included adds no code of its own.
- `=> Kind, push Name;` enters a mode after the match, and `=> Kind, pop;` returns. Both work with
  `skip`. A `pop` with nothing to return to does nothing.
- Each mode may have its own `*` rule. `*` and `$` cannot push or pop.
- The stack is created by the first `push`, which allocates. Lexers that never push have no stack
  and do not allocate. A copy of the scanner shares the stack with the original.

`samples/Re2cs.Sample.Language` uses modes for interpolated strings:

```bash
dotnet run --project samples/Re2cs.Sample.Language
```

## Vectorization

A state that repeats on a character class tests characters one by one. On targets that have
`SearchValues<char>` (.NET 8 and later), a run longer than 8 characters is finished with a span
search. To emit only scalar loops for one file:

```xml
<AdditionalFiles Include="Hot.re2cs" Re2csVectorize="false" />
```

The NuGet package registers that metadata itself. With a project reference, also import
`src/Re2cs.Generator/build/Re2cs.props`.

## Diagnostics

| Id | Meaning |
|---|---|
| RE2CS001 | Syntax error |
| RE2CS002 | Undefined name |
| RE2CS003 | Duplicate definition |
| RE2CS004 | Cyclic definition |
| RE2CS005 | Rule matches the empty string |
| RE2CS007 | Lexer has no rules |
| RE2CS008 | Rule can never match (warning) |
| RE2CS009 | Too complex (over 50,000 NFA or 5,000 DFA states, or nested too deeply) |
| RE2CS010 | Reserved name |
| RE2CS011 | More than one `*` or `$` rule |
| RE2CS012 | Two lexers would declare the same types |
| RE2CS013 | Neither side of `/` has a fixed length |
| RE2CS014 | Undefined mode |
| RE2CS015 | Duplicate mode |
| RE2CS016 | Mode includes itself |

## Benchmarks

Time to scan about 64 K characters, on an Apple M4 with .NET 10. No variant allocates. "Code" has
short tokens; "long runs" has long identifiers, strings, comments and indentation.

| Scanner | Code | Long runs |
|---|---:|---:|
| Generated, default | 103 µs | 17 µs |
| Generated, `Re2csVectorize="false"` | 95 µs | 31 µs |
| Same DFA driven by tables | 108 µs | 130 µs |
| `[GeneratedRegex]` | 453 µs | 150 µs |

The table and regex rows come from an earlier run of the same benchmark on the same machine.
The first version searched as soon as a run started and took 289 µs on "Code", which is why
loops now begin with a scalar prefix.

The benchmark lexer (6 rules) generates 250 lines (8.5 KB) by default and 199 lines (6 KB) with
scalar loops.

```bash
dotnet run -c Release --project benchmarks/Re2cs.Benchmarks -- --filter '*'
```

## Layout

| Path | Contents |
|---|---|
| `src/Re2cs.Compiler` | Parser, NFA, DFA, minimizer, emitter. No Roslyn dependency. |
| `src/Re2cs.Generator` | `IIncrementalGenerator` |
| `tests/Re2cs.Tests` | Unit, property-based, golden-file, generator-driver and allocation tests |
| `benchmarks/Re2cs.Benchmarks` | Throughput and allocation comparisons |
| `samples/Re2cs.Sample` | The example above |
| `samples/Re2cs.Sample.Language` | A C#-like language: overlapping operators, every string form, nested interpolation |

```bash
dotnet test tests/Re2cs.Tests
```

After an intended change to the emitter, set `RE2CS_UPDATE_GOLDEN` to the path of
`tests/Re2cs.Tests/Golden/ExampleLexer.g.cs.txt` and run the tests once.

## Not implemented

Ordered by priority within each group.

### Needed for a first release

| Item | Context |
|---|---|
| NuGet package | `dotnet pack` works, but nothing is published. The repository has no license, and the package has no license or author metadata. |
| Continuous integration | Nothing builds or tests changes automatically. A job with the .NET 8 SDK that uses the packed generator would protect the minimum stated under [Quick start](#quick-start). |

### Should have

| Item | Context | Until then |
|---|---|---|
| Counted repetition, `x{n}` and `x{n,m}` | Common in lexical grammars, such as `\u` followed by four hex digits. It only needs the parser to expand it, within the existing state limits. | Write the repetitions out: `hex hex hex hex`. |
| Optimized code for large lexers | The JIT does not optimize a very large `TryRead` (see [Matching](#matching)). Splitting the method or using tables for large automata might help; neither has been tried. | Keep lexers small where speed matters. |
| Unicode scalar semantics everywhere | `.`, ranges and negated classes match one UTF-16 code unit unless a class contains `\p{..}`, so a single `.` matches half of a character above U+FFFF. Changing this affects what existing patterns match. | Repeat the class, as in `[^"]*`, which takes both halves. |

### Nice to have

| Item | Context | Until then |
|---|---|---|
| UTF-8 scanners over `ReadOnlySpan<byte>` | Would lex files and network data without decoding to UTF-16 first. Affects the alphabet of the automaton, the Unicode tables and columns. | Decode to a string first. |
| Segmented and incremental input (`ReadOnlySequence<char>`) | The scanner needs the whole input in one span. Supporting pieces means saving the automaton state across a boundary. | Read the whole input into memory. |
| Captures | A token is a kind, a start and a length. Positions of parts inside it, such as the digits of `0xFF`, need a tagged automaton. | Slice or re-scan the token text. |

### Not planned

| Item | Context |
|---|---|
| C# action blocks | A rule names a token kind or `skip`, optionally with `push` or `pop`. Other logic belongs in the code that reads the tokens, which keeps `.re2cs` files independent of C# syntax. |
