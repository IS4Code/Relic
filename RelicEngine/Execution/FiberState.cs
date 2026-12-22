using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;
using RelicEngine.Memory;

namespace RelicEngine.Execution;

internal sealed record FiberState(Anchor EntryPoint, FrameState Frame, ImmutableArray<FrameState> CallStack, bool Completing);

[StructLayout(LayoutKind.Auto)]
internal readonly record struct FrameState(Anchor? Code, Typed<BigInteger> CodeIndex, ArgumentsState? Arguments, bool Returning, RepetitionState? Repetition);

internal sealed record ArgumentsState(Anchor Stack, Typed<BigInteger> PushedSize, ImmutableArray<ArgumentState> Values);

[StructLayout(LayoutKind.Auto)]
internal readonly record struct ArgumentState(PhysicalAddress? Source, PhysicalAddress Slot);

internal sealed record RepetitionState(Symbol Target, BigInteger Count, BigInteger Index, ImmutableArray<LogicalAddress> Operands, RepetitionState? Outer);
