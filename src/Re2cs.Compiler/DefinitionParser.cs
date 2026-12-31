using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Re2cs.Compiler
{
    /// <summary>Recursive-descent parser for <c>.re2cs</c> files.</summary>
    public sealed class DefinitionParser
    {
        private const int MaxNesting = 200;
        private const int MaxCount = 1000;

        private readonly string _text;
        private readonly List<LexerDiagnostic> _diagnostics;
        private int _position;
        private int _nesting;

        private DefinitionParser(string text, List<LexerDiagnostic> diagnostics)
        {
            _text = text;
            _diagnostics = diagnostics;
        }

        private bool AtEnd => _position >= _text.Length;

        private char Current => AtEnd ? '\0' : _text[_position];

        /// <summary>A file holds at most one lexer. Returns <c>null</c> if none could be read.</summary>
        public static LexerSpec? Parse(string text, List<LexerDiagnostic> diagnostics) =>
            new DefinitionParser(text, diagnostics).ParseFile();

        private LexerSpec? ParseFile()
        {
            string @namespace = string.Empty;
            try
            {
                SkipTrivia();
                if (AtEnd) return null;

                int keywordStart = _position;
                var keyword = TryReadName();
                if (keyword == "namespace")
                {
                    @namespace = ParseNamespace();
                    SkipTrivia();
                    if (AtEnd) return null;
                    keywordStart = _position;
                    keyword = TryReadName();
                }

                if (keyword == "lexer") return ParseLexer(@namespace);

                _position = keywordStart;
                throw Error(@namespace.Length == 0 ? "Expected 'lexer' or 'namespace'." : "Expected 'lexer'.");
            }
            catch (ParseException e)
            {
                // Outside the lexer's statements there is nothing sensible to resynchronize on.
                _diagnostics.Add(e.Diagnostic);
                return null;
            }
        }

        private string ParseNamespace()
        {
            var builder = new StringBuilder();
            while (true)
            {
                SkipTrivia();
                builder.Append(ReadName("a namespace name"));
                SkipTrivia();
                if (!TryConsume('.')) break;
                builder.Append('.');
            }

            Expect(';');
            return builder.ToString();
        }

        private LexerSpec ParseLexer(string @namespace)
        {
            SkipTrivia();
            int nameStart = _position;
            var name = ReadName("a lexer name");
            var nameSpan = new SourceSpan(nameStart, _position - nameStart);
            SkipTrivia();
            Expect(';');

            var definitions = new List<DefinitionSpec>();
            var rules = new List<RuleSpec>();
            var modes = new List<ModeSpec>();
            bool failed = false;
            while (true)
            {
                SkipTrivia();
                if (AtEnd) break;

                if (AtDeclaration())
                {
                    _diagnostics.Add(new LexerDiagnostic(
                        DiagnosticCode.Syntax,
                        "A file declares one lexer. Put another lexer in its own file.",
                        new SourceSpan(_position, 1)));
                    failed = true;
                    _position = _text.Length;
                    break;
                }

                int statementStart = _position;
                try
                {
                    if (AtModeHeader())
                    {
                        modes.Add(ParseModeHeader());
                    }
                    else
                    {
                        int known = rules.Count;
                        ParseStatement(definitions, rules);
                        if (rules.Count != known && modes.Count != 0) rules[known].Mode = modes[modes.Count - 1].Name;
                    }
                }
                catch (ParseException e)
                {
                    _diagnostics.Add(e.Diagnostic);
                    failed = true;
                    _nesting = 0;
                    _position = statementStart;
                    SkipStatement();
                }
            }

            return new LexerSpec(@namespace, name, nameSpan, definitions, rules, failed, modes);
        }

        /// <summary>Whether 'mode Name;' or 'mode Name includes' starts here. Consumes nothing.</summary>
        private bool AtModeHeader()
        {
            int start = _position;
            bool result = false;
            if (TryReadName() == "mode")
            {
                SkipTrivia();
                if (TryReadName() != null)
                {
                    SkipTrivia();

                    // No rule continues like this, so 'mode' remains usable as a definition name.
                    result = Current == ';' || TryReadName() == "includes";
                }
            }

            _position = start;
            return result;
        }

        private ModeSpec ParseModeHeader()
        {
            TryReadName();
            SkipTrivia();
            var (name, nameSpan) = ReadSpannedName("a mode name");
            var includes = new List<(string Name, SourceSpan Span)>();
            SkipTrivia();
            if (TryReadName() == "includes")
            {
                do
                {
                    SkipTrivia();
                    includes.Add(ReadSpannedName("a mode name"));
                    SkipTrivia();
                }
                while (TryConsume(','));
            }

            Expect(';');
            return new ModeSpec(name, nameSpan, includes);
        }

        private (string Name, SourceSpan Span) ReadSpannedName(string what)
        {
            int start = _position;
            var name = ReadName(what);
            return (name, new SourceSpan(start, _position - start));
        }

        /// <summary>Whether a 'lexer' or 'namespace' declaration starts here. Consumes nothing.</summary>
        private bool AtDeclaration()
        {
            int start = _position;
            var keyword = TryReadName();
            bool result = false;
            if (keyword == "lexer" || keyword == "namespace")
            {
                SkipTrivia();
                if (TryReadName() != null)
                {
                    SkipTrivia();

                    // No statement continues like this: 'lexer digit => T;' is a rule.
                    result = Current == ';' || Current == '{' || (keyword == "namespace" && Current == '.');
                }
            }

            _position = start;
            return result;
        }

        private void ParseStatement(List<DefinitionSpec> definitions, List<RuleSpec> rules)
        {
            int start = _position;
            if (TryConsume('*'))
            {
                SkipTrivia();
                ExpectArrow();
                var fallback = ParseAction(null, start);
                if (fallback.PushMode != null || fallback.Pops) throw Error("'*' cannot push or pop a mode.", start);
                rules.Add(fallback);
                return;
            }

            if (TryConsume('$'))
            {
                SkipTrivia();
                ExpectArrow();
                var rule = ParseAction(null, start);
                if (rule.IsSkip) throw Error("The end of input cannot be skipped.", start);
                if (rule.PushMode != null || rule.Pops) throw Error("'$' cannot push or pop a mode.", start);
                rules.Add(new RuleSpec(null, rule.TokenName, rule.Span, rule.ActionSpan, isEndOfInput: true));
                return;
            }

            var name = TryReadName();
            if (name != null)
            {
                var nameSpan = new SourceSpan(start, _position - start);
                SkipTrivia();
                if (Current == '=' && Peek(1) != '>')
                {
                    _position++;
                    var body = ParseAlternation();
                    SkipTrivia();
                    Expect(';');
                    definitions.Add(new DefinitionSpec(name, body, nameSpan));
                    return;
                }

                _position = start;
            }

            var pattern = ParseAlternation();
            SkipTrivia();
            RegexNode? context = null;
            if (TryConsume('/'))
            {
                context = ParseAlternation();
                SkipTrivia();
            }

            ExpectArrow();
            var parsed = ParseAction(pattern, start);
            rules.Add(context == null
                ? parsed
                : new RuleSpec(pattern, parsed.TokenName, parsed.Span, parsed.ActionSpan, context: context)
                {
                    PushMode = parsed.PushMode,
                    PushSpan = parsed.PushSpan,
                    Pops = parsed.Pops,
                });
        }

        private RuleSpec ParseAction(RegexNode? pattern, int ruleStart)
        {
            SkipTrivia();
            int actionStart = _position;
            var action = ReadName("a token name or 'skip'");
            var actionSpan = new SourceSpan(actionStart, _position - actionStart);
            SkipTrivia();
            (string Name, SourceSpan Span)? push = null;
            bool pops = false;
            if (TryConsume(','))
            {
                SkipTrivia();
                int operationStart = _position;
                var operation = TryReadName();
                if (operation == "push")
                {
                    SkipTrivia();
                    push = ReadSpannedName("a mode name");
                }
                else if (operation == "pop")
                {
                    pops = true;
                }
                else
                {
                    throw Error("Expected 'push' or 'pop'.", operationStart);
                }

                SkipTrivia();
            }

            Expect(';');
            return new RuleSpec(pattern, action == "skip" ? null : action, new SourceSpan(ruleStart, _position - ruleStart), actionSpan)
            {
                PushMode = push?.Name,
                PushSpan = push?.Span ?? default,
                Pops = pops,
            };
        }

        private RegexNode ParseAlternation()
        {
            SkipTrivia();
            int start = _position;
            var first = ParseConcatenation();
            SkipTrivia();
            if (Current != '|') return first;

            var options = new List<RegexNode> { first };
            while (TryConsume('|'))
            {
                options.Add(ParseConcatenation());
                SkipTrivia();
            }

            return new AlternationNode(options, SpanFrom(start));
        }

        private RegexNode ParseConcatenation()
        {
            SkipTrivia();
            int start = _position;
            var parts = new List<RegexNode> { ParsePostfix() };
            while (true)
            {
                SkipTrivia();
                if (!(IsNameStart(Current) || Current == '"' || Current == '\'' || Current == '[' || Current == '(' || Current == '.' || AtCategory)) break;
                parts.Add(ParsePostfix());
            }

            return parts.Count == 1 ? parts[0] : new ConcatNode(parts, SpanFrom(start));
        }

        private RegexNode ParsePostfix()
        {
            SkipTrivia();
            int start = _position;
            var node = ParsePrimary();
            int operators = 0;
            while (true)
            {
                SkipTrivia();
                RepeatKind kind;
                if (Current == '{')
                {
                    if (++operators > MaxNesting) throw Error("Too many repetition operators.");
                    node = ParseCount(node, start);
                    continue;
                }

                if (Current == '*') kind = RepeatKind.ZeroOrMore;
                else if (Current == '+') kind = RepeatKind.OneOrMore;
                else if (Current == '?') kind = RepeatKind.Optional;
                else return node;

                if (++operators > MaxNesting) throw Error("Too many repetition operators.");
                _position++;
                node = new RepeatNode(node, kind, SpanFrom(start));
            }
        }

        /// <summary>Parses <c>{n}</c>, <c>{n,}</c> or <c>{n,m}</c> after a pattern.</summary>
        private RegexNode ParseCount(RegexNode inner, int start)
        {
            int brace = _position;
            _position++;
            int min = ReadCount();
            int max = min;
            SkipTrivia();
            if (TryConsume(','))
            {
                SkipTrivia();
                max = Current == '}' ? -1 : ReadCount();
                SkipTrivia();
            }

            if (!TryConsume('}')) throw Error("Expected '}' to end the repetition count.", brace);
            if (max == 0) throw Error("A repetition count of at most zero matches nothing.", brace);
            if (max >= 0 && max < min) throw Error("The first repetition count is larger than the second.", brace);
            return new CountedNode(inner, min, max, SpanFrom(start));
        }

        private int ReadCount()
        {
            SkipTrivia();
            int start = _position;
            int count = 0;
            while (Current >= '0' && Current <= '9')
            {
                count = count * 10 + (Current - '0');
                _position++;
                if (count > MaxCount) throw Error($"A repetition count can be at most {MaxCount}.", start);
            }

            if (_position == start) throw Error("Expected a repetition count.");
            return count;
        }

        private RegexNode ParsePrimary()
        {
            int start = _position;
            switch (Current)
            {
                case '(':
                {
                    if (++_nesting > MaxNesting) throw Error("Parentheses are nested too deeply.");
                    _position++;
                    var inner = ParseAlternation();
                    SkipTrivia();
                    Expect(')');
                    _nesting--;
                    return inner;
                }

                case '[':
                    return ParseClass();

                case '\\' when AtCategory:
                    var ranges = ReadCategory();
                    return CodePoints.ToPattern(ranges, SpanFrom(start));

                case '"':
                case '\'':
                    return ParseLiteral();

                case '.':
                    _position++;
                    return new CharsNode(CharSet.Of('\n').Complement(), SpanFrom(start));

                default:
                    var name = TryReadName();
                    if (name != null) return new ReferenceNode(name, SpanFrom(start));
                    throw Error("Expected a pattern.");
            }
        }

        private RegexNode ParseLiteral()
        {
            int start = _position;
            char quote = _text[_position++];
            var parts = new List<RegexNode>();
            while (true)
            {
                if (AtEnd || Current == '\n' || Current == '\r') throw Error("Unterminated literal.", start);
                if (TryConsume(quote)) break;
                int charStart = _position;
                char value = ReadCharacter();
                parts.Add(new CharsNode(CharSet.Of(value), SpanFrom(charStart)));
            }

            // An empty literal is an empty concatenation; validation rejects a rule that can match it.
            return parts.Count == 1 ? parts[0] : new ConcatNode(parts, SpanFrom(start));
        }

        private RegexNode ParseClass()
        {
            int start = _position++;
            bool negated = TryConsume('^');
            var ranges = new List<CharRange>();

            // Set if the class names a category, which makes the whole class one of code points.
            List<(int Low, int High)>? categories = null;
            while (true)
            {
                if (AtEnd || Current == '\n' || Current == '\r') throw Error("Unterminated character class.", start);
                if (TryConsume(']')) break;
                if (AtCategory)
                {
                    (categories ??= new List<(int Low, int High)>()).AddRange(ReadCategory());
                    continue;
                }

                int rangeStart = _position;
                char low = ReadCharacter();
                char high = low;

                // A '-' directly before ']' is an ordinary character.
                if (Current == '-' && Peek(1) != ']')
                {
                    _position++;
                    if (AtEnd || Current == '\n' || Current == '\r') throw Error("Unterminated character class.", start);
                    high = ReadCharacter();
                    if (high < low) throw Error("The range is out of order.", rangeStart);
                }

                ranges.Add(new CharRange(low, high));
            }

            if (categories != null)
            {
                categories.AddRange(ranges.Select(r => ((int)r.Low, (int)r.High)));
                return CodePoints.ToPattern(negated ? CodePoints.Complement(categories) : categories, SpanFrom(start));
            }

            var set = CharSet.FromRanges(ranges);
            return new CharsNode(negated ? set.Complement() : set, SpanFrom(start));
        }

        private bool AtCategory => Current == '\\' && (Peek(1) == 'p' || Peek(1) == 'P');

        /// <summary>Reads <c>\p{Name}</c> or its negation <c>\P{Name}</c>.</summary>
        private List<(int Low, int High)> ReadCategory()
        {
            int start = _position;
            bool negated = Peek(1) == 'P';
            _position += 2;
            if (!TryConsume('{')) throw Error("Expected '{' after '\\p'.", start);
            var name = TryReadName() ?? string.Empty;
            if (!TryConsume('}')) throw Error("Expected '}' after the category name.", start);
            var ranges = UnicodeTable.Ranges(name) ?? throw Error($"'{name}' is not a Unicode category.", start);
            return negated ? CodePoints.Complement(ranges) : ranges;
        }

        private char ReadCharacter()
        {
            int start = _position;
            char c = _text[_position++];
            if (c != '\\') return c;
            if (AtEnd) throw Error("Incomplete escape sequence.", start);

            char escape = _text[_position++];
            switch (escape)
            {
                case 'n': return '\n';
                case 'r': return '\r';
                case 't': return '\t';
                case 'f': return '\f';
                case 'v': return '\v';
                case '0': return '\0';
                case 'x': return ReadHex(2, start);
                case 'u': return ReadHex(4, start);
                default:
                    if (escape < 128 && (char.IsPunctuation(escape) || char.IsSymbol(escape) || escape == ' ')) return escape;
                    throw Error($"Unknown escape sequence '\\{escape}'.", start);
            }
        }

        private char ReadHex(int digits, int escapeStart)
        {
            if (_position + digits > _text.Length
                || !int.TryParse(_text.Substring(_position, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int value))
            {
                throw Error($"Expected {digits} hexadecimal digits.", escapeStart);
            }

            _position += digits;
            return (char)value;
        }

        /// <summary>Moves past the next ';'.</summary>
        private void SkipStatement()
        {
            while (!AtEnd)
            {
                SkipTrivia();
                if (AtEnd) return;
                char c = _text[_position++];
                if (c == ';') return;
                if (c == '"' || c == '\'' || c == '[')
                {
                    char close = c == '[' ? ']' : c;
                    while (!AtEnd && Current != close && Current != '\n')
                    {
                        if (Current == '\\') _position++;
                        _position++;
                    }

                    if (Current == close) _position++;
                }
            }
        }

        private void SkipTrivia()
        {
            while (!AtEnd)
            {
                if (char.IsWhiteSpace(Current) || Current == '\ufeff')
                {
                    _position++;
                }
                else if (Current == '/' && Peek(1) == '/')
                {
                    while (!AtEnd && Current != '\n') _position++;
                }
                else if (Current == '/' && Peek(1) == '*')
                {
                    int end = _text.IndexOf("*/", _position + 2, StringComparison.Ordinal);
                    if (end < 0)
                    {
                        int start = _position;
                        _position = _text.Length;
                        throw Error("Unterminated comment.", start);
                    }

                    _position = end + 2;
                }
                else
                {
                    return;
                }
            }
        }

        private static bool IsNameStart(char c) => c == '_' || char.IsLetter(c);

        private string? TryReadName()
        {
            if (!IsNameStart(Current)) return null;
            int start = _position;
            while (!AtEnd && (Current == '_' || char.IsLetterOrDigit(Current))) _position++;
            return _text.Substring(start, _position - start);
        }

        private string ReadName(string what) => TryReadName() ?? throw Error($"Expected {what}.");

        private char Peek(int offset) => _position + offset < _text.Length ? _text[_position + offset] : '\0';

        private bool TryConsume(char c)
        {
            if (AtEnd || Current != c) return false;
            _position++;
            return true;
        }

        private void Expect(char c)
        {
            if (!TryConsume(c)) throw Error($"Expected '{c}'.");
        }

        private void ExpectArrow()
        {
            if (Current != '=' || Peek(1) != '>') throw Error("Expected '=>'.");
            _position += 2;
        }

        private SourceSpan SpanFrom(int start)
        {
            int end = _position;
            while (end > start && char.IsWhiteSpace(_text[end - 1])) end--;
            return new SourceSpan(start, end - start);
        }

        private ParseException Error(string message) =>
            new ParseException(new LexerDiagnostic(DiagnosticCode.Syntax, message, new SourceSpan(_position, AtEnd ? 0 : 1)));

        private ParseException Error(string message, int start) =>
            new ParseException(new LexerDiagnostic(DiagnosticCode.Syntax, message, new SourceSpan(start, Math.Max(0, _position - start))));

        private sealed class ParseException(LexerDiagnostic diagnostic) : Exception(diagnostic.Message)
        {
            public LexerDiagnostic Diagnostic { get; } = diagnostic;
        }
    }
}
