using System;
using System.Collections.Generic;
using System.Linq;

namespace Re2cs.Compiler
{
    /// <summary>Turns a set of code points into a pattern over UTF-16 code units.</summary>
    internal static class CodePoints
    {
        private const int Max = 0x10FFFF;

        public static List<(int Low, int High)> Normalize(IEnumerable<(int Low, int High)> ranges)
        {
            var result = new List<(int Low, int High)>();
            foreach (var (low, high) in ranges.OrderBy(r => r.Low))
            {
                if (result.Count > 0 && low <= result[result.Count - 1].High + 1)
                {
                    result[result.Count - 1] = (result[result.Count - 1].Low, Math.Max(high, result[result.Count - 1].High));
                }
                else
                {
                    result.Add((low, high));
                }
            }

            return result;
        }

        public static List<(int Low, int High)> Complement(IEnumerable<(int Low, int High)> ranges)
        {
            var result = new List<(int Low, int High)>();
            int next = 0;
            foreach (var (low, high) in Normalize(ranges))
            {
                if (low > next) result.Add((next, low - 1));
                next = high + 1;
            }

            if (next <= Max) result.Add((next, Max));
            return result;
        }

        /// <summary>
        /// Matches one code point of the set: one code unit up to U+FFFF, a surrogate pair above.
        /// Surrogates on their own are never matched.
        /// </summary>
        public static RegexNode ToPattern(IEnumerable<(int Low, int High)> ranges, SourceSpan span)
        {
            var units = new List<CharRange>();

            // For each set of low surrogates, the high surrogates that are followed by exactly that set.
            var lows = new Dictionary<char, List<CharRange>>();
            foreach (var (low, high) in Normalize(ranges))
            {
                if (low <= 0xD7FF) units.Add(new CharRange((char)low, (char)Math.Min(high, 0xD7FF)));
                if (high >= 0xE000 && low <= 0xFFFF) units.Add(new CharRange((char)Math.Max(low, 0xE000), (char)Math.Min(high, 0xFFFF)));

                for (int start = Math.Max(low, 0x10000); start <= high;)
                {
                    // One block of 1024 code points shares a high surrogate.
                    int end = Math.Min(high, start | 0x3FF);
                    char lead = (char)(0xD800 + ((start - 0x10000) >> 10));
                    if (!lows.TryGetValue(lead, out var trail)) lows.Add(lead, trail = new List<CharRange>());
                    trail.Add(new CharRange((char)(0xDC00 + (start & 0x3FF)), (char)(0xDC00 + (end & 0x3FF))));
                    start = end + 1;
                }
            }

            var groups = new List<(CharSet Trail, List<CharRange> Leads)>();
            var index = new Dictionary<CharSet, int>();
            foreach (var pair in lows.OrderBy(p => p.Key))
            {
                var trail = CharSet.FromRanges(pair.Value);
                if (!index.TryGetValue(trail, out int group))
                {
                    index.Add(trail, group = groups.Count);
                    groups.Add((trail, new List<CharRange>()));
                }

                groups[group].Leads.Add(new CharRange(pair.Key, pair.Key));
            }

            var options = new List<RegexNode>();
            if (units.Count != 0 || groups.Count == 0) options.Add(new CharsNode(CharSet.FromRanges(units), span));
            foreach (var (trail, leads) in groups)
            {
                var parts = new RegexNode[] { new CharsNode(CharSet.FromRanges(leads), span), new CharsNode(trail, span) };
                options.Add(new ConcatNode(parts, span));
            }

            return options.Count == 1 ? options[0] : new AlternationNode(options, span);
        }
    }
}
