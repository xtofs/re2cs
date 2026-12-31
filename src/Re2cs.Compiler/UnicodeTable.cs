using System;
using System.Collections.Generic;

namespace Re2cs.Compiler
{
    /// <summary>General categories of a fixed Unicode version, independent of the runtime.</summary>
    internal static partial class UnicodeTable
    {
        // In the order of System.Globalization.UnicodeCategory, which the table's values follow.
        private static readonly string[] s_names =
        {
            "Lu", "Ll", "Lt", "Lm", "Lo", "Mn", "Mc", "Me", "Nd", "Nl", "No", "Zs", "Zl", "Zp", "Cc", "Cf", "Cs", "Co",
            "Pc", "Pd", "Ps", "Pe", "Pi", "Pf", "Po", "Sm", "Sc", "Sk", "So", "Cn",
        };

        /// <summary>
        /// The code point ranges of a category such as <c>Lu</c> or a group such as <c>L</c>.
        /// Returns <c>null</c> for an unknown name.
        /// </summary>
        public static List<(int Low, int High)>? Ranges(string name)
        {
            var wanted = new bool[s_names.Length];
            bool known = false;
            for (int i = 0; i < s_names.Length; i++)
            {
                // Surrogates are halves of UTF-16 encodings, not characters, so no name selects them.
                if (s_names[i] != "Cs" && (s_names[i] == name || (name.Length == 1 && s_names[i][0] == name[0])))
                {
                    wanted[i] = known = true;
                }
            }

            if (!known) return null;

            var result = new List<(int Low, int High)>();
            for (int i = 0; i < s_runs.Length; i++)
            {
                if (!wanted[s_runs[i] & 31]) continue;
                int low = s_runs[i] >> 5;
                int high = i + 1 < s_runs.Length ? (s_runs[i + 1] >> 5) - 1 : 0x10FFFF;
                if (result.Count > 0 && result[result.Count - 1].High + 1 == low) result[result.Count - 1] = (result[result.Count - 1].Low, high);
                else result.Add((low, high));
            }

            return result;
        }
    }
}
