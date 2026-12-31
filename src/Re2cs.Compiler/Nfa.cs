using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Re2cs.Compiler
{
    public sealed class NfaState
    {
        public List<int> Epsilon { get; } = new List<int>(2);

        /// <summary>The set consumed to reach <see cref="Next"/>, or <c>null</c> if there is no such edge.</summary>
        public CharSet? On { get; set; }

        public int Next { get; set; } = -1;

        /// <summary>The rule this state accepts, or -1.</summary>
        public int AcceptRule { get; set; } = -1;
    }

    /// <summary>Thompson construction over a combined start state.</summary>
    public sealed class Nfa
    {
        public const int MaxStates = 50_000;

        private readonly List<NfaState> _states = new List<NfaState>();
        private readonly CancellationToken _cancellation;

        private Nfa(CancellationToken cancellation) => _cancellation = cancellation;

        public IReadOnlyList<NfaState> States => _states;

        /// <summary>One start state per mode.</summary>
        public IReadOnlyList<int> Starts { get; private set; } = [0];

        public int Start => Starts[0];

        /// <summary>Builds one automaton in which rule <c>i</c> is <c>patterns[i]</c>. Patterns must be resolved.</summary>
        public static Nfa Build(IReadOnlyList<RegexNode> patterns, CancellationToken cancellation = default) =>
            Build([patterns], cancellation);

        /// <summary>
        /// Builds one automaton with a start state per mode. Rules are numbered consecutively through
        /// the modes, so a lower number still means a higher priority within each mode.
        /// </summary>
        public static Nfa Build(IReadOnlyList<IReadOnlyList<RegexNode>> modes, CancellationToken cancellation = default)
        {
            var nfa = new Nfa(cancellation);
            nfa.Starts = modes.Select(_ => nfa.Add()).ToArray();
            int rule = 0;
            for (int mode = 0; mode < modes.Count; mode++)
            {
                foreach (var pattern in modes[mode])
                {
                    var (start, end) = nfa.Construct(pattern);
                    nfa._states[nfa.Starts[mode]].Epsilon.Add(start);
                    nfa._states[end].AcceptRule = rule++;
                }
            }

            return nfa;
        }

        private int Add()
        {
            if (_states.Count >= MaxStates) throw new ComplexityException($"The rules need more than {MaxStates} NFA states.");
            if ((_states.Count & 1023) == 0) _cancellation.ThrowIfCancellationRequested();
            _states.Add(new NfaState());
            return _states.Count - 1;
        }

        private (int Start, int End) Construct(RegexNode node)
        {
            switch (node)
            {
                case CharsNode chars:
                {
                    int start = Add();
                    int end = Add();
                    _states[start].On = chars.Set;
                    _states[start].Next = end;
                    return (start, end);
                }

                case ConcatNode concat:
                {
                    int start = Add();
                    int end = start;
                    foreach (var part in concat.Parts)
                    {
                        var fragment = Construct(part);
                        _states[end].Epsilon.Add(fragment.Start);
                        end = fragment.End;
                    }

                    return (start, end);
                }

                case AlternationNode alternation:
                {
                    int start = Add();
                    int end = Add();
                    foreach (var option in alternation.Options)
                    {
                        var fragment = Construct(option);
                        _states[start].Epsilon.Add(fragment.Start);
                        _states[fragment.End].Epsilon.Add(end);
                    }

                    return (start, end);
                }

                // The repeated pattern is built once per count; the state limit bounds nested counts.
                case CountedNode counted:
                {
                    int start = Add();
                    int exit = Add();
                    int end = start;
                    for (int i = 0; i < counted.Min; i++)
                    {
                        var fragment = Construct(counted.Inner);
                        _states[end].Epsilon.Add(fragment.Start);
                        end = fragment.End;
                    }

                    if (counted.Max < 0)
                    {
                        var fragment = Construct(counted.Inner);
                        _states[end].Epsilon.Add(fragment.Start);
                        _states[fragment.End].Epsilon.Add(fragment.Start);
                        _states[fragment.End].Epsilon.Add(exit);
                    }
                    else
                    {
                        // Each optional copy can only follow the previous one, which keeps the closures small.
                        for (int i = counted.Min; i < counted.Max; i++)
                        {
                            var fragment = Construct(counted.Inner);
                            _states[end].Epsilon.Add(fragment.Start);
                            _states[end].Epsilon.Add(exit);
                            end = fragment.End;
                        }
                    }

                    _states[end].Epsilon.Add(exit);
                    return (start, exit);
                }

                case RepeatNode repeat:
                {
                    int start = Add();
                    var inner = Construct(repeat.Inner);
                    int end = Add();
                    _states[start].Epsilon.Add(inner.Start);
                    _states[inner.End].Epsilon.Add(end);
                    if (repeat.Kind != RepeatKind.OneOrMore) _states[start].Epsilon.Add(end);
                    if (repeat.Kind != RepeatKind.Optional) _states[inner.End].Epsilon.Add(inner.Start);
                    return (start, end);
                }

                default:
                    throw new InvalidOperationException("References must be resolved before NFA construction.");
            }
        }
    }

    /// <summary>The rules are too large to compile.</summary>
    public sealed class ComplexityException(string message) : Exception(message)
    {
    }
}
