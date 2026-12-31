using System;
using System.Collections.Generic;
using System.Linq;

namespace Re2cs.Compiler
{
    /// <summary>An inclusive range of UTF-16 code units.</summary>
    public readonly struct CharRange : IEquatable<CharRange>
    {
        public CharRange(char low, char high)
        {
            if (high < low) throw new ArgumentException("A range must not be inverted.", nameof(high));
            Low = low;
            High = high;
        }

        public char Low { get; }

        public char High { get; }

        public bool Equals(CharRange other) => Low == other.Low && High == other.High;

        public override bool Equals(object? obj) => obj is CharRange other && Equals(other);

        public override int GetHashCode() => (Low << 16) | High;

        public override string ToString() => $"[{(int)Low:X4}-{(int)High:X4}]";
    }

    /// <summary>An immutable set of code units, stored as sorted, disjoint, non-adjacent ranges.</summary>
    public sealed class CharSet : IEquatable<CharSet>
    {
        private readonly CharRange[] _ranges;

        private CharSet(CharRange[] ranges) => _ranges = ranges;

        public static CharSet Empty { get; } = new CharSet(new CharRange[0]);

        public static CharSet All { get; } = new CharSet(new[] { new CharRange('\0', '\uffff') });

        public IReadOnlyList<CharRange> Ranges => _ranges;

        public bool IsEmpty => _ranges.Length == 0;

        public bool IsAll => _ranges.Length == 1 && _ranges[0].Low == '\0' && _ranges[0].High == '\uffff';

        public int Count => _ranges.Sum(r => r.High - r.Low + 1);

        public static CharSet Of(char value) => new CharSet(new[] { new CharRange(value, value) });

        public static CharSet Range(char low, char high) => new CharSet(new[] { new CharRange(low, high) });

        /// <summary>Sorts the ranges and merges those that overlap or touch.</summary>
        public static CharSet FromRanges(IEnumerable<CharRange> ranges)
        {
            var merged = new List<CharRange>();
            foreach (var range in ranges.OrderBy(r => r.Low).ThenBy(r => r.High))
            {
                if (merged.Count > 0 && range.Low <= merged[merged.Count - 1].High + 1)
                {
                    var last = merged[merged.Count - 1];
                    if (range.High > last.High) merged[merged.Count - 1] = new CharRange(last.Low, range.High);
                }
                else
                {
                    merged.Add(range);
                }
            }

            return new CharSet(merged.ToArray());
        }

        public CharSet Complement()
        {
            var result = new List<CharRange>();
            int next = 0;
            foreach (var range in _ranges)
            {
                if (range.Low > next) result.Add(new CharRange((char)next, (char)(range.Low - 1)));
                next = range.High + 1;
            }

            if (next <= 0xffff) result.Add(new CharRange((char)next, '\uffff'));
            return new CharSet(result.ToArray());
        }

        public bool Contains(char value)
        {
            int low = 0;
            int high = _ranges.Length - 1;
            while (low <= high)
            {
                int middle = (low + high) / 2;
                if (value < _ranges[middle].Low) high = middle - 1;
                else if (value > _ranges[middle].High) low = middle + 1;
                else return true;
            }

            return false;
        }

        public IEnumerable<char> Enumerate()
        {
            foreach (var range in _ranges)
            {
                for (int c = range.Low; c <= range.High; c++) yield return (char)c;
            }
        }

        public bool Equals(CharSet? other) => other != null && _ranges.SequenceEqual(other._ranges);

        public override bool Equals(object? obj) => Equals(obj as CharSet);

        public override int GetHashCode() => _ranges.Aggregate(17, (hash, r) => unchecked(hash * 31 + r.GetHashCode()));

        public override string ToString() => string.Concat(_ranges.Select(r => r.ToString()));
    }
}
