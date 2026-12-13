using System;
using RelicEngine.Memory;

namespace RelicEngine.Execution;

public abstract class SystemFunction
{
    public abstract string Name { get; }

    public virtual ReadOnlySpan<Signature> Signatures => Signature.Any;

    public abstract void Invoke(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor);

    public static SystemFunction Create(Handler handler)
    {
        return new DelegateFunction(null, null, handler);
    }

    public static SystemFunction Create(ReadOnlySpan<Signature> signatures, Handler handler)
    {
        return new DelegateFunction(null, signatures.ToArray(), handler);
    }

    public static SystemFunction Create(string name, Handler handler)
    {
        return new DelegateFunction(name, null, handler);
    }

    public static SystemFunction Create(string name, ReadOnlySpan<Signature> signatures, Handler handler)
    {
        return new DelegateFunction(name, signatures.ToArray(), handler);
    }

    public delegate void Handler(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor);

    sealed class DelegateFunction(string name, Signature[]? signatures, Handler handler) : SystemFunction
    {
        public override string Name => name;

        public override ReadOnlySpan<Signature> Signatures => signatures is null ? Signature.Any : signatures;

        public override void Invoke(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
        {
            handler(arguments, overload, executor);
        }
    }
}
