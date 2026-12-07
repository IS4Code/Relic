using System;
using RelicEngine.Memory;

namespace RelicEngine.Execution;

public delegate void SystemFunction(ReadOnlySpan<LogicalAddress> arguments, Executor executor);
