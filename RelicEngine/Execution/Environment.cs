using System;
using System.IO;
using System.Numerics;
using RelicEngine.Media;
using RelicEngine.Memory;
using RelicEngine.Networking;
using RelicEngine.Resources;

namespace RelicEngine.Execution;

public abstract class Environment(LogicalMemory memory)
{
    public LogicalMemory Memory => memory;

    public TextWriter Output { get; set; } = Console.Out;

    public ResourceSystem? ResourceSystem { get; set; }
    public IGraphicsSystem? GraphicsSystem { get; set; }
    public IInputSystem? InputSystem { get; set; }
    public IAudioSystem? AudioSystem { get; set; }
    public IStorageSystem? StorageSystem { get; set; }
    public IApplication? Application { get; set; }

    public NetworkSession? Network { get; set; }

    public BigInteger? CyclesLimit { get; set; }
    public BigInteger? MemoryLimit { get; set; }
    public BigInteger? CallsLimit { get; set; }
    public BigInteger? IntegerLimit { get; set; }

    public BigInteger Cycles { get; private set; }

    public LimitAction DefaultLimitAction { get; set; } = LimitAction.Ignore;

    public ulong RandomSeed { get; set; } = unchecked((ulong)Random.Shared.NextInt64(Int64.MinValue, Int64.MaxValue));

    public Guid AppId { get; set; }

    public event LimitHandler? LimitExceeded;

    public void ResetCycles()
    {
        Cycles = BigInteger.Zero;
    }

    public BigInteger? GetLimit(Resource resource)
    {
        return resource switch {
            Resource.Cycles => CyclesLimit,
            Resource.Memory => MemoryLimit,
            Resource.Calls => CallsLimit,
            Resource.IntegerBits => IntegerLimit,
            _ => null
        };
    }

    protected abstract void Defer(Exception exception);

    protected bool Acquire(Resource resource, BigInteger required)
    {
        if(GetLimit(resource) is not { } limit || required <= limit)
        {
            return true;
        }
        var action = DefaultLimitAction;
        try
        {
            LimitExceeded?.Invoke(this, resource, required, ref action);
        }
        catch(Exception e)
        {
            if(action == LimitAction.Abort)
            {
                throw;
            }
            Defer(e);
        }
        return action switch {
            LimitAction.Permit => true,
            LimitAction.Ignore => false,
            _ => throw new InstructionAbortedException()
        };
    }

    protected bool NextCycle()
    {
        if(!Acquire(Resource.Cycles, Cycles + 1))
        {
            return false;
        }
        Cycles++;
        return true;
    }

    protected bool ResizeBlock(LogicalAddress address, bool relative)
    {
        if(address.Anchor is not { } anchor || anchor.Memory != Memory || anchor.Resource is not null)
        {
            return false;
        }
        var block = anchor.GetBlock(address);
        BigInteger extent;
        try
        {
            extent = relative ? block.Extent + address.Index : address.Index;
        }
        catch(OverflowException)
        {
            return false;
        }
        var growth = BigInteger.Abs(extent) - block.Length;
        if(growth.Sign >= 0 && !Acquire(Resource.IntegerBits, extent.GetBitLength()))
        {
            return false;
        }
        if(growth.Sign > 0)
        {
            var size = BigInteger.Zero;
            foreach(var (type, length) in Memory.Size)
            {
                // Bound blocks are not managed
                size += length - Memory.BoundSize[type];
            }
            if(!Acquire(Resource.Memory, size + growth))
            {
                return false;
            }
        }
        return Memory.Resize(address with { Index = extent });
    }

    public void WriteNumber(LogicalAddress address, BigInteger value)
    {
        if(address.PrimitiveType == PrimitiveType.Integer && IntegerLimit is { } limit)
        {
            var bits = value.GetBitLength();
            if(bits > limit && Memory.Resolve(address) is not null && !Acquire(Resource.IntegerBits, bits))
            {
                return;
            }
        }
        Memory.WriteNumber(address, value);
    }
}
