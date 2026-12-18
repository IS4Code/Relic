using System;
using RelicEngine.Execution;
using RelicEngine.Memory;

namespace RelicEngine.Library;

public sealed class Graphics : Namespace
{
    static readonly Signature.Parameter integer = Signature.Parameter.Integer;

    public static Graphics Instance { get; } = new();

    private Graphics() : base("gr")
    {
        // init(width, height)
        Add("init", [new([integer, integer], false)], Init);
        // present(), stops once closed
        Add("present", [new([], false)], Present);
    }

    private static void Init(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        var memory = executor.Memory;
        if(
            executor.GraphicsSystem is not { } graphics ||
            memory.ReadNumber(arguments[0], PrimitiveType.Integer) is not { Sign: > 0 } width || width > Int32.MaxValue ||
            memory.ReadNumber(arguments[1], PrimitiveType.Integer) is not { Sign: > 0 } height || height > Int32.MaxValue
        )
        {
            return;
        }
        graphics.Initialize((int)width, (int)height);
    }

    private static void Present(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        if(executor.GraphicsSystem is { } graphics && !graphics.Present())
        {
            executor.Interrupt();
        }
    }
}
