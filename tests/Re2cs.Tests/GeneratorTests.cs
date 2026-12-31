using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Re2cs.Generator;
using Xunit;

namespace Re2cs.Tests;

public class GeneratorTests
{
    private const string Simple = "lexer Simple; [a-z]+ => Word; ' ' => skip;";

    private sealed class Definition(string path, string text) : AdditionalText
    {
        public override string Path => path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private static CSharpCompilation Compilation(string code = "") => CSharpCompilation.Create(
        "Test",
        new[] { CSharpSyntaxTree.ParseText(code) },
        Support.References,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private static GeneratorDriver Driver(params Definition[] files) => CSharpGeneratorDriver.Create(
        new[] { new Re2csGenerator().AsSourceGenerator() },
        files,
        driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

    private static (GeneratorDriverRunResult Result, Compilation Output) Run(params Definition[] files)
    {
        var driver = Driver(files).RunGeneratorsAndUpdateCompilation(Compilation(), out var output, out _);
        return (driver.GetRunResult(), output);
    }

    private static IEnumerable<string> HintNames(GeneratorDriverRunResult result) =>
        result.Results.Single().GeneratedSources.Select(s => s.HintName);

    [Fact]
    public void GeneratesOneCompilableSourcePerFile()
    {
        var (result, output) = Run(
            new Definition("a.re2cs", "namespace A; lexer One; 'a' => A;"),
            new Definition("c.re2cs", "namespace B; lexer Two; 'b' => B;"),
            new Definition("b.re2cs", Simple),
            new Definition("ignored.txt", "nonsense"));

        Assert.Empty(result.Diagnostics);
        Assert.Equal(new[] { "A.One.g.cs", "B.Two.g.cs", "Simple.g.cs" }, HintNames(result).OrderBy(n => n));
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity >= DiagnosticSeverity.Warning);
    }

    [Fact]
    public void ReportsDiagnosticsWithLocationsAndKeepsGoodLexers()
    {
        var (result, _) = Run(
            new Definition("bad.re2cs", "lexer Bad;\n\n    nope => A;\n"),
            new Definition("good.re2cs", Simple));

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("RE2CS002", diagnostic.Id);
        var location = diagnostic.Location.GetLineSpan();
        Assert.Equal("bad.re2cs", location.Path);
        Assert.Equal(new LinePosition(2, 4), location.StartLinePosition);
        Assert.Equal(new LinePosition(2, 8), location.EndLinePosition);
        Assert.Equal(new[] { "Simple.g.cs" }, HintNames(result));
    }

    [Fact]
    public void ReportsLexersThatWouldDeclareTheSameTypes()
    {
        var (result, output) = Run(
            new Definition("a.re2cs", "lexer One; 'a' => A;"),
            new Definition("b.re2cs", "lexer Two; 'b' => B;"));

        Assert.Equal("RE2CS012", Assert.Single(result.Diagnostics).Id);
        Assert.Equal(new[] { "One.g.cs" }, HintNames(result));
        Assert.DoesNotContain(output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void OutputDoesNotDependOnFileOrder()
    {
        var a = new Definition("a.re2cs", "namespace A; lexer L; [a-z]+ | [0-9]+ => T;");
        var b = new Definition("b.re2cs", Simple);
        string Sources(params Definition[] files) => string.Concat(
            Run(files).Result.Results.Single().GeneratedSources.OrderBy(s => s.HintName).Select(s => s.SourceText.ToString()));

        Assert.Equal(Sources(a, b), Sources(b, a));
    }

    [Fact]
    public void CommentsNameTheDefinitionFileWithoutItsDirectory()
    {
        var (result, _) = Run(new Definition(System.IO.Path.Combine("some", "where", "a.re2cs"), Simple));
        var source = result.Results.Single().GeneratedSources.Single().SourceText.ToString();

        Assert.Contains("(a.re2cs:1)", source);
        Assert.DoesNotContain("where", source);
    }

    [Fact]
    public void EditingUnrelatedCodeDoesNotRecompileLexers()
    {
        var driver = Driver(new Definition("a.re2cs", Simple)).RunGenerators(Compilation("class A { }"));
        driver = driver.RunGenerators(Compilation("class B { }"));

        var steps = driver.GetRunResult().Results.Single();
        Assert.All(
            steps.TrackedSteps[Re2csGenerator.CompileStep].SelectMany(s => s.Outputs),
            o => Assert.True(o.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, o.Reason.ToString()));
        Assert.All(
            steps.TrackedOutputSteps.SelectMany(s => s.Value).SelectMany(s => s.Outputs),
            o => Assert.Equal(IncrementalStepRunReason.Cached, o.Reason));
    }
}
