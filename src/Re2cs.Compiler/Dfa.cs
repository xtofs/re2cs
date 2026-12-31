using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Re2cs.Compiler
{
    public readonly struct Transition
    {
        public Transition(CharRange range, int target)
        {
            Range = range;
            Target = target;
        }

        public CharRange Range { get; }

        public int Target { get; }
    }

    public sealed class DfaState
    {
        public DfaState(int acceptRule, IReadOnlyList<Transition> transitions, IReadOnlyList<int>? mergedRules = null)
        {
            AcceptRule = acceptRule;
            MergedRules = mergedRules ?? (acceptRule < 0 ? new int[0] : new[] { acceptRule });
            Transitions = transitions;
        }

        /// <summary>The highest-priority (lowest-numbered) rule accepted here, or -1.</summary>
        public int AcceptRule { get; }

        /// <summary>
        /// Every rule this state accepts on behalf of. Minimization can merge states of different rules
        /// that have the same action; <see cref="AcceptRule"/> is the first of them.
        /// </summary>
        public IReadOnlyList<int> MergedRules { get; }

        /// <summary>Sorted by range, disjoint, with adjacent ranges to the same target merged.</summary>
        public IReadOnlyList<Transition> Transitions { get; }

        public int Next(char value)
        {
            int low = 0;
            int high = Transitions.Count - 1;
            while (low <= high)
            {
                int middle = (low + high) / 2;
                var range = Transitions[middle].Range;
                if (value < range.Low) high = middle - 1;
                else if (value > range.High) low = middle + 1;
                else return Transitions[middle].Target;
            }

            return -1;
        }
    }

    /// <summary>A deterministic automaton. State 0 is the first start state.</summary>
    public sealed class Dfa
    {
        public const int MaxStates = 5_000;

        public Dfa(IReadOnlyList<DfaState> states, IReadOnlyList<int>? starts = null)
        {
            States = states;
            Starts = starts ?? new[] { 0 };
        }

        /// <summary>One start state per mode.</summary>
        public IReadOnlyList<int> Starts { get; }

        public IReadOnlyList<DfaState> States { get; }

        /// <summary>Subset construction. State numbering depends only on the NFA.</summary>
        public static Dfa FromNfa(Nfa nfa, CancellationToken cancellation = default)
        {
            var sets = new List<int[]>();
            var ids = new Dictionary<int[], int>(SequenceComparer.Instance);
            var states = new List<DfaState>();

            // Most ranges lead to the same few target sets, whose closures need computing only once.
            var successors = new Dictionary<int[], int>(SequenceComparer.Instance);
            var visited = new int[nfa.States.Count];
            int generation = 0;
            long work = 0;

            int[] Closure(IEnumerable<int> seeds)
            {
                generation++;
                var result = new List<int>();
                var pending = new Stack<int>();
                foreach (int seed in seeds)
                {
                    if (visited[seed] != generation)
                    {
                        visited[seed] = generation;
                        pending.Push(seed);
                    }
                }

                while (pending.Count > 0)
                {
                    int current = pending.Pop();
                    result.Add(current);
                    foreach (int next in nfa.States[current].Epsilon)
                    {
                        if (visited[next] != generation)
                        {
                            visited[next] = generation;
                            pending.Push(next);
                        }
                    }
                }

                work += result.Count;
                if (work > 20_000_000) throw new ComplexityException("The rules take too much work to make deterministic.");
                result.Sort();
                return result.ToArray();
            }

            int Intern(int[] set)
            {
                if (ids.TryGetValue(set, out int id)) return id;
                if (sets.Count >= MaxStates) throw new ComplexityException($"The rules need more than {MaxStates} DFA states.");
                id = sets.Count;
                sets.Add(set);
                ids.Add(set, id);
                return id;
            }

            var starts = nfa.Starts.Select(start => Intern(Closure(new[] { start }))).ToArray();
            for (int current = 0; current < sets.Count; current++)
            {
                cancellation.ThrowIfCancellationRequested();

                int accept = -1;

                // Where each outgoing range starts (+1) and where it stops (-1).
                var events = new List<(int At, int Delta, int Next)>();
                foreach (int member in sets[current])
                {
                    var state = nfa.States[member];
                    if (state.AcceptRule >= 0 && (accept < 0 || state.AcceptRule < accept)) accept = state.AcceptRule;
                    if (state.On == null) continue;
                    foreach (var range in state.On.Ranges)
                    {
                        events.Add((range.Low, 1, state.Next));
                        events.Add((range.High + 1, -1, state.Next));
                    }
                }

                events.Sort((x, y) => x.At.CompareTo(y.At));

                // Sweep across the alphabet; between two events every character behaves the same.
                var active = new SortedDictionary<int, int>();
                var transitions = new List<Transition>();
                for (int i = 0; i < events.Count;)
                {
                    int low = events[i].At;
                    for (; i < events.Count && events[i].At == low; i++)
                    {
                        var (_, delta, next) = events[i];
                        active.TryGetValue(next, out int count);
                        if (count + delta == 0) active.Remove(next);
                        else active[next] = count + delta;
                    }

                    if (active.Count == 0 || i == events.Count) continue;

                    var targets = active.Keys.ToArray();
                    work += targets.Length;
                    if (!successors.TryGetValue(targets, out int successor))
                    {
                        successor = Intern(Closure(targets));
                        successors.Add(targets, successor);
                    }

                    Append(transitions, new CharRange((char)low, (char)(events[i].At - 1)), successor);
                }

                states.Add(new DfaState(accept, transitions));
            }

            return new Dfa(states, starts);
        }

        internal static void Append(List<Transition> transitions, CharRange range, int target)
        {
            if (transitions.Count > 0)
            {
                var last = transitions[transitions.Count - 1];
                if (last.Target == target && last.Range.High + 1 == range.Low)
                {
                    transitions[transitions.Count - 1] = new Transition(new CharRange(last.Range.Low, range.High), target);
                    return;
                }
            }

            transitions.Add(new Transition(range, target));
        }

        private sealed class SequenceComparer : IEqualityComparer<int[]>
        {
            public static readonly SequenceComparer Instance = new SequenceComparer();

            public bool Equals(int[]? x, int[]? y) => x != null && y != null && x.SequenceEqual(y);

            public int GetHashCode(int[] values)
            {
                int hash = 17;
                foreach (int value in values) hash = unchecked(hash * 31 + value);
                return hash;
            }
        }
    }
}
