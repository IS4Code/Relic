using System;
using System.Numerics;

namespace RelicEngine.Execution;

public enum Resource
{
    Cycles,
    Memory,
    Calls,
    IntegerBits
}

public enum LimitAction
{
    Permit,
    Ignore,
    Abort
}

public delegate void LimitHandler(Environment environment, Resource resource, BigInteger required, ref LimitAction action);

internal sealed class InstructionAbortedException() : Exception("The instruction was aborted by a resource limit.");
