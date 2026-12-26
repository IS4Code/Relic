using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Numerics;
using RelicEngine.Assembler;
using RelicEngine.Execution;
using RelicEngine.Memory;
using RelicEngine.Resources;
using Resource = RelicEngine.Resources.Resource;

namespace RelicEngine.Storage;

internal class SnapshotDecoder(Fiber fiber)
{
    readonly LogicalMemory memory = fiber.Memory;

    // Append-only
    readonly List<Symbol> names = new();

    // Current snapshot
    bool snapshot;
    ulong seed;
    Anchor[] anchors = [];

    BigInteger commonModulus;

    readonly List<(ResourcePath[] Paths, Anchor[] Anchors, byte[] State)> resources = new();
    // Pages read after binding
    byte[] resourcePayload = [];
    int resourcePagesStart;

    FiberState? state;

    protected Fiber Fiber => fiber;

    public void Read(BinaryReader input)
    {
        while(true)
        {
            var type = (RecordType)input.ReadByte();
            var payload = input.ReadExactly(input.ReadCount());
            if(type == RecordType.Frame)
            {
                // Snapshot finished
                break;
            }
            using var reader = new MemoryStream(payload, false).CreateReader();
            switch(type)
            {
                case RecordType.Environment:
                    ReadEnvironment(reader);
                    break;
                case RecordType.Symbols:
                    ReadSymbols(reader);
                    break;
                case RecordType.Memory:
                    ReadMemory(reader);
                    break;
                case RecordType.Resources:
                    ReadResources(reader, payload);
                    break;
                case RecordType.Fiber:
                    ReadFiber(reader);
                    break;
                default:
                    if(!ReadRecord(type, reader))
                    {
                        throw new InvalidDataException($"The record type {(byte)type} is not recognized.");
                    }
                    break;
            }
        }
        if(snapshot)
        {
            Commit();
        }
        Updated();
    }

    protected virtual bool ReadRecord(RecordType type, BinaryReader reader)
    {
        return false;
    }

    // After the snapshot is committed
    protected virtual void Updated()
    {

    }

    private void ReadEnvironment(BinaryReader reader)
    {
        seed = reader.ReadUInt64();
        if(reader.ReadCount() != Typed<byte>.Length || reader.ReadCount() != PageSource.PageSize || reader.ReadCount() != Fractional.Size)
        {
            throw new InvalidDataException("The snapshot was made with a different memory layout.");
        }
    }

    private void ReadSymbols(BinaryReader reader)
    {
        int count = reader.ReadCount();
        for(int i = 0; i < count; i++)
        {
            names.Add(SymbolFormatter.Parse(reader.ReadString()));
        }
    }

    private void ReadMemory(BinaryReader reader)
    {
        snapshot = true;
        commonModulus = reader.ReadVarInt();
        anchors = new Anchor[reader.ReadCount()];
        for(int i = 0; i < anchors.Length; i++)
        {
            anchors[i] = new Anchor(memory);
        }

        foreach(var anchor in anchors)
        {
            foreach(var (type, _) in default(Typed<byte>))
            {
                var extent = reader.ReadVarInt();
                int pageCount = reader.ReadCount();
                if(extent.IsZero && pageCount == 0)
                {
                    continue;
                }
                var block = anchor[type];
                block.Resize(extent);
                ReadPages(reader, block, pageCount);
            }
        }
    }

    private void ReadResources(BinaryReader reader, byte[] payload)
    {
        int count = reader.ReadCount();
        for(int i = 0; i < count; i++)
        {
            var paths = new ResourcePath[reader.ReadCount()];
            for(int j = 0; j < paths.Length; j++)
            {
                paths[j] = (ResourcePath)ReadSymbol(reader).Value!;
            }
            var bound = new Anchor[reader.ReadCount()];
            for(int j = 0; j < bound.Length; j++)
            {
                bound[j] = anchors[reader.ReadCount()];
            }
            resources.Add((paths, bound, reader.ReadExactly(reader.ReadCount())));
        }
        resourcePayload = payload;
        resourcePagesStart = (int)reader.BaseStream.Position;
    }

    private void ReadPages(BinaryReader reader, Block block, int pageCount)
    {
        switch(block)
        {
            case Block<BigInteger> numbers:
                ReadPages(reader, numbers, pageCount, static reader => reader.ReadVarInt());
                break;
            case Block<Fractional> fractionals:
                ReadPages(reader, fractionals, pageCount, static reader => reader.ReadFractional());
                break;
            case Block<Symbol> symbolic:
                ReadPages(reader, symbolic, pageCount, ReadSymbol);
                break;
        }
    }

    private static void ReadPages<T>(BinaryReader reader, Block<T> block, int pageCount, Func<BinaryReader, T> read) where T : struct, IEquatable<T>
    {
        var physical = (PhysicalMemory<T>)block.Memory;
        // Copied by restoring
        var page = new T[PageSource.PageSize];
        for(int i = 0; i < pageCount; i++)
        {
            var pageId = reader.ReadVarInt();
            for(int j = 0; j < page.Length; j++)
            {
                page[j] = read(reader);
            }
            physical.RestorePage(pageId, page);
        }
    }

    private Symbol ReadSymbol(BinaryReader reader)
    {
        int id = reader.ReadCount();
        // Odd for anchors, even for names
        return id == 0 ? Symbol.Null : id % 2 == 1 ? new(anchors[id / 2]) : names[id / 2 - 1];
    }

    private Anchor? ReadAnchor(BinaryReader reader)
    {
        return ReadSymbol(reader).Value as Anchor;
    }

    private static Typed<BigInteger> ReadTyped(BinaryReader reader)
    {
        Typed<BigInteger> values = default;
        foreach(var (type, _) in default(Typed<byte>))
        {
            values[type] = reader.ReadVarInt();
        }
        return values;
    }

    private void ReadFiber(BinaryReader reader)
    {
        var entryPoint = ReadAnchor(reader)!;
        bool completing = reader.ReadBoolean();
        var frame = ReadFrame(reader);
        int count = reader.ReadCount();
        var calls = ImmutableArray.CreateBuilder<FrameState>();
        for(int i = 0; i < count; i++)
        {
            calls.Add(ReadFrame(reader));
        }
        state = new(entryPoint, frame, calls.ToImmutable(), completing);
    }

    private FrameState ReadFrame(BinaryReader reader)
    {
        var code = ReadAnchor(reader);
        var codeIndex = ReadTyped(reader);
        bool returning = reader.ReadBoolean();
        ArgumentsState? arguments = null;
        if(reader.ReadBoolean())
        {
            var stack = ReadAnchor(reader)!;
            var pushed = ReadTyped(reader);
            int count = reader.ReadCount();
            var values = ImmutableArray.CreateBuilder<ArgumentState>();
            for(int i = 0; i < count; i++)
            {
                PhysicalAddress? source = reader.ReadBoolean() ? ReadPhysical(reader) : null;
                values.Add(new(source, ReadPhysical(reader)));
            }
            arguments = new(stack, pushed, values.ToImmutable());
        }

        int links = reader.ReadCount();
        var repetitions = new List<RepetitionState>();
        for(int i = 0; i < links; i++)
        {
            var target = ReadSymbol(reader);
            var repetitionCount = reader.ReadVarInt();
            var index = reader.ReadVarInt();
            int operandCount = reader.ReadCount();
            var operands = ImmutableArray.CreateBuilder<LogicalAddress>();
            for(int j = 0; j < operandCount; j++)
            {
                var anchor = ReadAnchor(reader);
                var type = (PrimitiveType)reader.ReadByte();
                var size = reader.ReadVarInt();
                operands.Add(new(anchor, new OperandType(type, size), reader.ReadVarInt()));
            }
            repetitions.Add(new(target, repetitionCount, index, operands.ToImmutable(), null));
        }
        RepetitionState? repetition = null;
        // Innermost first
        for(int i = repetitions.Count - 1; i >= 0; i--)
        {
            repetition = repetitions[i] with { Outer = repetition };
        }
        return new(code, codeIndex, arguments, returning, repetition);
    }

    private PhysicalAddress ReadPhysical(BinaryReader reader)
    {
        var anchor = ReadAnchor(reader)!;
        var type = (PrimitiveType)reader.ReadByte();
        return new(anchor[type], reader.ReadVarInt());
    }

    private void Commit()
    {
        var opened = OpenResources();

        // Old bindings closed after the new ones opened
        memory.Clear();
        memory.CommonModulus = commonModulus;
        foreach(var anchor in anchors)
        {
            memory.Link(anchor);
        }
        // Creation order, then binding order
        for(int i = 0; i < opened.Length; i++)
        {
            foreach(var anchor in resources[i].Anchors)
            {
                memory.Bind(anchor, resources[i].Paths[0].Path, opened[i].Open());
            }
        }
        var holder = new Anchor(memory);
        using var reader = new MemoryStream(resourcePayload, resourcePagesStart, resourcePayload.Length - resourcePagesStart, false).CreateReader();
        for(int i = 0; i < opened.Length; i++)
        {
            var (paths, bound, _) = resources[i];
            foreach(var (type, source) in opened[i].Source)
            {
                int pageCount = reader.ReadCount();
                if(pageCount == 0)
                {
                    continue;
                }
                if(bound.Length > 0)
                {
                    // Through the first bound anchor
                    ReadPages(reader, bound[0][type], pageCount);
                    continue;
                }
                // Paged in as if bound, then dropped
                var block = holder[type];
                block.Bind(source);
                ReadPages(reader, block, pageCount);
                block.Bind(null);
            }
            // Aliases, kept while unbound
            foreach(var path in paths)
            {
                memory.AddResourcePath(path.Path, opened[i]);
            }
            // Bindings hold their own references
            opened[i].Close();
        }
        fiber.RandomSeed = seed;
        fiber.Restore(state!);

        snapshot = false;
        resources.Clear();
        state = null;
    }

    private Resource[] OpenResources()
    {
        var opened = new Resource[resources.Count];
        try
        {
            for(int i = 0; i < opened.Length; i++)
            {
                var paths = resources[i].Paths;
                if(fiber.ResourceSystem is not { } system || !system.TryOpen(paths[0], out var resource))
                {
                    throw new InvalidDataException($"The resource '{paths[0].Path}' cannot be opened.");
                }
                opened[i] = resource;
                // Aliases give the same resource
                for(int j = 1; j < paths.Length; j++)
                {
                    if(!system.TryOpen(paths[j], out var other))
                    {
                        throw new InvalidDataException($"The resource '{paths[j].Path}' cannot be opened.");
                    }
                    other.Close();
                    if(other != resource)
                    {
                        throw new InvalidDataException($"The resource '{paths[j].Path}' is not the same as '{paths[0].Path}'.");
                    }
                }
                // State before the pages
                using var reader = new MemoryStream(resources[i].State, false).CreateReader();
                resource.Load(reader);
            }
        }
        catch
        {
            foreach(var resource in opened)
            {
                resource?.Close();
            }
            throw;
        }
        return opened;
    }
}
