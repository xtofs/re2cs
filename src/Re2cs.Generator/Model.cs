using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.Text;
using Re2cs.Compiler;

namespace System.Runtime.CompilerServices
{
    /// <summary>Required by records on netstandard2.0.</summary>
    internal static class IsExternalInit
    {
    }
}

namespace Re2cs.Generator
{
    internal sealed record Input(string Path, string Text, bool Vectorize);

    internal sealed record Position(string Path, TextSpan Span, LinePositionSpan Lines);

    internal sealed record Report(DiagnosticCode Code, string Message, Position Position);

    internal sealed record LexerOutput(string FullName, string Namespace, string Source, Position Position);

    internal sealed record FileOutput(string Path, LexerOutput? Lexer, EquatableArray<Report> Reports);

    /// <summary>An array that compares by content, as incremental caching needs.</summary>
    internal readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>, IEnumerable<T>
    {
        private readonly T[]? _items;

        public EquatableArray(T[] items) => _items = items;

        private T[] Items => _items ?? Array.Empty<T>();

        public bool Equals(EquatableArray<T> other) => Items.SequenceEqual(other.Items);

        public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

        public override int GetHashCode() => Items.Aggregate(17, (hash, item) => unchecked(hash * 31 + (item?.GetHashCode() ?? 0)));

        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)Items).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
