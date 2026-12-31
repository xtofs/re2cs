using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;

namespace Re2cs.Compiler
{
    /// <summary>Removes dead states and merges equivalent ones by partition refinement.</summary>
    public static class DfaMinimizer
    {
        /// <param name="dfa">The automaton to reduce.</param>
        /// <param name="actionOfRule">
        /// Maps a rule to what it does. States whose rules do the same thing may be merged.
        /// </param>
        /// <param name="cancellation">Cancels the refinement.</param>
        public static Dfa Minimize(Dfa dfa, Func<int, int> actionOfRule, CancellationToken cancellation = default)
        {
            int count = dfa.States.Count;
            var live = FindLiveStates(dfa);

            var block = new int[count];
            var initial = new Dictionary<(bool Accepts, int Action), int>();
            for (int s = 0; s < count; s++)
            {
                int rule = dfa.States[s].AcceptRule;
                var key = rule < 0 ? (false, 0) : (true, actionOfRule(rule));
                if (!initial.TryGetValue(key, out int id)) initial.Add(key, id = initial.Count);
                block[s] = id;
            }

            int blocks = initial.Count;
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                var signatures = new Dictionary<string, int>(StringComparer.Ordinal);
                var next = new int[count];
                var signature = new StringBuilder();
                for (int s = 0; s < count; s++)
                {
                    signature.Clear();
                    signature.Append(block[s]);
                    foreach (var t in Map(dfa.States[s], block, live))
                    {
                        signature.Append(';').Append((int)t.Range.Low).Append(',').Append((int)t.Range.High).Append(',').Append(t.Target);
                    }

                    var key = signature.ToString();
                    if (!signatures.TryGetValue(key, out int id)) signatures.Add(key, id = signatures.Count);
                    next[s] = id;
                }

                block = next;

                // Refinement only splits blocks, so an unchanged count means a fixed point.
                if (signatures.Count == blocks) break;
                blocks = signatures.Count;
            }

            // Renumber breadth-first from the start state, which also drops unreachable blocks.
            var representative = new int[blocks];
            var accept = Enumerable.Repeat(-1, blocks).ToArray();
            for (int s = count - 1; s >= 0; s--)
            {
                representative[block[s]] = s;
                int rule = dfa.States[s].AcceptRule;
                if (rule >= 0 && (accept[block[s]] < 0 || rule < accept[block[s]])) accept[block[s]] = rule;
            }

            var order = new List<int>();
            var number = new Dictionary<int, int>();
            var starts = new List<int>();
            foreach (int start in dfa.Starts)
            {
                if (!number.TryGetValue(block[start], out int known))
                {
                    number.Add(block[start], known = order.Count);
                    order.Add(block[start]);
                }

                starts.Add(known);
            }

            var states = new List<DfaState>();
            for (int i = 0; i < order.Count; i++)
            {
                var transitions = new List<Transition>();
                foreach (var t in Map(dfa.States[representative[order[i]]], block, live))
                {
                    if (!number.TryGetValue(t.Target, out int target))
                    {
                        number.Add(t.Target, target = order.Count);
                        order.Add(t.Target);
                    }

                    transitions.Add(new Transition(t.Range, target));
                }

                var merged = Enumerable.Range(0, count)
                    .Where(s => block[s] == order[i] && dfa.States[s].AcceptRule >= 0)
                    .Select(s => dfa.States[s].AcceptRule)
                    .Distinct()
                    .OrderBy(rule => rule)
                    .ToArray();
                states.Add(new DfaState(accept[order[i]], transitions, merged));
            }

            return new Dfa(states, starts);
        }

        private static List<Transition> Map(DfaState state, int[] block, bool[] live)
        {
            var result = new List<Transition>(state.Transitions.Count);
            foreach (var t in state.Transitions)
            {
                if (live[t.Target]) Dfa.Append(result, t.Range, block[t.Target]);
            }

            return result;
        }

        /// <summary>A state is live if some path from it reaches an accepting state.</summary>
        private static bool[] FindLiveStates(Dfa dfa)
        {
            int count = dfa.States.Count;
            var incoming = new List<int>[count];
            for (int s = 0; s < count; s++) incoming[s] = new List<int>();
            for (int s = 0; s < count; s++)
            {
                foreach (var t in dfa.States[s].Transitions) incoming[t.Target].Add(s);
            }

            var live = new bool[count];
            var pending = new Stack<int>();
            for (int s = 0; s < count; s++)
            {
                if (dfa.States[s].AcceptRule >= 0)
                {
                    live[s] = true;
                    pending.Push(s);
                }
            }

            while (pending.Count > 0)
            {
                foreach (int source in incoming[pending.Pop()])
                {
                    if (!live[source])
                    {
                        live[source] = true;
                        pending.Push(source);
                    }
                }
            }

            return live;
        }
    }
}
