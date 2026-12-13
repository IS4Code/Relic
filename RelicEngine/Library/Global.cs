using System;
using System.Globalization;
using System.Numerics;
using RelicEngine.Execution;
using RelicEngine.Memory;

namespace RelicEngine.Library;

public sealed class Global : Namespace
{
    public static Global Instance { get; } = new();

    private Global() : base("")
    {
        // print(x...), without a newline
        Add("print", Print);
    }

    private static void Print(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        var memory = executor.Memory;
        var output = executor.Output;
        foreach(var argument in arguments)
        {
            switch(argument.PrimitiveType)
            {
                case PrimitiveType.Symbolic:
                    output.Write(memory.ReadTextOrName(argument));
                    break;
                case PrimitiveType.Integer or PrimitiveType.Modular:
                    if(memory.Read<BigInteger>(argument) is { } number)
                    {
                        output.Write(number.ToString(CultureInfo.InvariantCulture));
                    }
                    break;
                case PrimitiveType.Fractional:
                    if(memory.Read<Fractional>(argument) is { } fraction)
                    {
                        output.Write(fraction.ToString(null, CultureInfo.InvariantCulture));
                    }
                    break;
            }
        }
    }
}
