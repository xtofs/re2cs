using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Re2cs.Compiler;

namespace Re2cs.Generator
{
    [Generator(LanguageNames.CSharp)]
    public sealed class Re2csGenerator : IIncrementalGenerator
    {
        /// <summary>The tracking name of the step that compiles one file.</summary>
        public const string CompileStep = "Re2csCompile";

        private static readonly ImmutableDictionary<DiagnosticCode, DiagnosticDescriptor> s_descriptors = CreateDescriptors();

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            // Everything that leaves a step compares by value, so unchanged input stops the pipeline early.
            var inputs = context.AdditionalTextsProvider
                .Where(static file => file.Path.EndsWith(".re2cs", StringComparison.OrdinalIgnoreCase))
                .Combine(context.AnalyzerConfigOptionsProvider)
                .Select(static (pair, cancellation) =>
                {
                    var (file, options) = pair;
                    options.GetOptions(file).TryGetValue("build_metadata.AdditionalFiles.Re2csVectorize", out var vectorize);
                    return new Input(
                        file.Path,
                        file.GetText(cancellation)?.ToString() ?? string.Empty,
                        !string.Equals(vectorize, "false", StringComparison.OrdinalIgnoreCase));
                });

            var hasSearchValues = context.CompilationProvider
                .Select(static (compilation, _) => compilation.GetTypeByMetadataName("System.Buffers.SearchValues`1") != null);

            var outputs = inputs
                .Combine(hasSearchValues)
                .Select(static (pair, cancellation) => Compile(pair.Left, pair.Right, cancellation))
                .WithTrackingName(CompileStep);

            context.RegisterSourceOutput(outputs.Collect(), static (production, files) => Publish(production, files));
        }

        private static FileOutput Compile(Input input, bool hasSearchValues, CancellationToken cancellation)
        {
            var result = LexerCompiler.Compile(input.Text, cancellation);
            var text = SourceText.From(input.Text);
            var options = new EmitOptions
            {
                Vectorize = input.Vectorize && hasSearchValues,
                SourceName = System.IO.Path.GetFileName(input.Path),
            };

            Position Locate(SourceSpan span)
            {
                var textSpan = TextSpan.FromBounds(Math.Min(span.Start, text.Length), Math.Min(span.End, text.Length));
                return new Position(input.Path, textSpan, text.Lines.GetLinePositionSpan(textSpan));
            }

            var model = result.Lexer;
            var lexer = model == null
                ? null
                : new LexerOutput(model.FullName, model.Namespace, CSharpEmitter.Emit(model, options), Locate(model.NameSpan));
            var reports = result.Diagnostics
                .Select(d => new Report(d.Code, d.Message, Locate(d.Span)))
                .ToArray();
            return new FileOutput(input.Path, lexer, new EquatableArray<Report>(reports));
        }

        private static void Publish(SourceProductionContext context, ImmutableArray<FileOutput> files)
        {
            var namespaces = new Dictionary<string, string>(StringComparer.Ordinal);
            var hints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files.OrderBy(f => f.Path, StringComparer.Ordinal))
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                foreach (var report in file.Reports)
                {
                    context.ReportDiagnostic(Create(report.Code, report.Message, report.Position));
                }

                if (file.Lexer is not { } lexer) continue;

                // Every lexer declares TokenKind and Token, so a namespace holds only one.
                if (namespaces.TryGetValue(lexer.Namespace, out var other))
                {
                    context.ReportDiagnostic(Create(
                        DiagnosticCode.TypeNameConflict,
                        $"'{lexer.FullName}' and '{other}' both declare TokenKind and Token; put them in different namespaces.",
                        lexer.Position));
                    continue;
                }

                namespaces.Add(lexer.Namespace, lexer.FullName);
                var hint = lexer.FullName + ".g.cs";

                // Hint names are case-insensitive, C# names are not.
                for (int i = 2; !hints.Add(hint); i++) hint = $"{lexer.FullName}_{i}.g.cs";
                context.AddSource(hint, SourceText.From(lexer.Source, Encoding.UTF8));
            }
        }

        private static Diagnostic Create(DiagnosticCode code, string message, Position position) =>
            Diagnostic.Create(s_descriptors[code], Location.Create(position.Path, position.Span, position.Lines), message);

        private static ImmutableDictionary<DiagnosticCode, DiagnosticDescriptor> CreateDescriptors()
        {
            DiagnosticDescriptor Error(string id, string title) =>
                new DiagnosticDescriptor(id, title, "{0}", "Re2cs", DiagnosticSeverity.Error, true);

            return new Dictionary<DiagnosticCode, DiagnosticDescriptor>
            {
                [DiagnosticCode.Syntax] = Error("RE2CS001", "Syntax error"),
                [DiagnosticCode.UndefinedName] = Error("RE2CS002", "Undefined name"),
                [DiagnosticCode.DuplicateDefinition] = Error("RE2CS003", "Duplicate definition"),
                [DiagnosticCode.CyclicDefinition] = Error("RE2CS004", "Cyclic definition"),
                [DiagnosticCode.EmptyMatch] = Error("RE2CS005", "Rule matches the empty string"),
                [DiagnosticCode.NoRules] = Error("RE2CS007", "Lexer has no rules"),
                [DiagnosticCode.UnreachableRule] = new DiagnosticDescriptor(
                    "RE2CS008", "Unreachable rule", "{0}", "Re2cs", DiagnosticSeverity.Warning, true),
                [DiagnosticCode.TooComplex] = Error("RE2CS009", "Lexer too complex"),
                [DiagnosticCode.ReservedName] = Error("RE2CS010", "Reserved name"),
                [DiagnosticCode.DuplicateCatchAll] = Error("RE2CS011", "Duplicate '*' or '$' rule"),
                [DiagnosticCode.TypeNameConflict] = Error("RE2CS012", "Generated type names collide"),
                [DiagnosticCode.VariableContext] = Error("RE2CS013", "Trailing context of variable length"),
                [DiagnosticCode.UndefinedMode] = Error("RE2CS014", "Undefined mode"),
                [DiagnosticCode.DuplicateMode] = Error("RE2CS015", "Duplicate mode"),
                [DiagnosticCode.CyclicInclude] = Error("RE2CS016", "Cyclic mode inclusion"),
            }.ToImmutableDictionary();
        }
    }
}
