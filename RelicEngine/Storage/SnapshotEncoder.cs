using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using RelicEngine.Assembler;
using RelicEngine.Execution;
using RelicEngine.Memory;
using Resource = RelicEngine.Resources.Resource;

namespace RelicEngine.Storage;

internal class SnapshotEncoder
{
    // Current snapshot
    Fiber fiber = null!;
    LogicalMemory memory = null!;

    // Ring order
    readonly List<Anchor> anchors = new();
    readonly Dictionary<Anchor, int> anchorIndices = new();

    // Append-only, numbered while writing
    readonly List<string> names = new();
    readonly Dictionary<Symbol, int> symbolIds = new();
    int sentNames;
    // Bound first, in order of first binding, with their anchors in binding order
    readonly List<(Resource Resource, List<Anchor> Anchors)> resources = new();
    readonly Dictionary<Resource, int> resourceIndices = new(ReferenceEqualityComparer.Instance);

    private void Prepare(Fiber fiber)
    {
        this.fiber = fiber;
        memory = fiber.Memory;
        anchors.Clear();
        anchorIndices.Clear();
        resources.Clear();
        resourceIndices.Clear();
        for(var anchor = memory.Origin.Right; anchor != memory.Origin; anchor = anchor.Right)
        {
            anchorIndices[anchor] = anchors.Count;
            anchors.Add(anchor);
        }
        foreach(var anchor in memory.BoundAnchors)
        {
            var resource = anchor.Resource!;
            if(resourceIndices.TryAdd(resource, resources.Count))
            {
                resources.Add((resource, new()));
            }
            resources[resourceIndices[resource]].Anchors.Add(anchor);
        }
        // Sorted only for determinism
        foreach(var resource in memory.RegisteredResources.OrderBy(resource => memory.GetResourcePaths(resource).Min(StringComparer.Ordinal), StringComparer.Ordinal))
        {
            if(resourceIndices.TryAdd(resource, resources.Count))
            {
                resources.Add((resource, new()));
            }
        }
    }

    public void Write(BinaryWriter output, Fiber? snapshot)
    {
        // Symbols numbered before their record is written
        var records = new MemoryStream();
        using(var writer = records.CreateWriter(true))
        {
            if(snapshot is not null)
            {
                Prepare(snapshot);
                writer.WriteRecord(RecordType.Memory, WriteMemory);
                writer.WriteRecord(RecordType.Resources, WriteResources);
                writer.WriteRecord(RecordType.Fiber, WriteFiber);
            }
            WriteUpdate(writer);
        }
        if(snapshot is not null)
        {
            output.WriteRecord(RecordType.Environment, WriteEnvironment);
        }
        if(sentNames < names.Count)
        {
            output.WriteRecord(RecordType.Symbols, WriteSymbols);
        }
        output.Write(records.GetBuffer().AsSpan(0, (int)records.Length));
        // Complete
        output.WriteRecord(RecordType.Frame, _ => { });
    }

    protected virtual void WriteUpdate(BinaryWriter writer)
    {

    }

    private int GetId(Symbol symbol)
    {
        if(symbol == Symbol.Null)
        {
            return 0;
        }
        if(symbol.Value is Anchor anchor)
        {
            // Odd for anchors
            return anchorIndices.TryGetValue(anchor, out int index) ? 2 * index + 1 : throw new InvalidOperationException("An anchor outside the memory cannot be saved.");
        }
        if(!symbolIds.TryGetValue(symbol, out int id))
        {
            var name = SymbolFormatter.ToString(symbol) ?? throw new InvalidOperationException($"The symbol '{symbol}' has no name and cannot be saved.");
            if(!name.CanBeEncoded())
            {
                throw new InvalidOperationException($"The name of the symbol '{symbol}' is not valid text and cannot be saved.");
            }
            // Even for names
            names.Add(name);
            symbolIds[symbol] = id = 2 * names.Count;
        }
        return id;
    }

    private int GetId(Anchor? anchor)
    {
        return anchor is null ? 0 : GetId(new Symbol(anchor));
    }

    private void WriteEnvironment(BinaryWriter writer)
    {
        writer.Write(fiber.RandomSeed);
        writer.Write7BitEncodedInt(Typed<byte>.Length);
        writer.Write7BitEncodedInt(PageSource.PageSize);
        writer.Write7BitEncodedInt(Fractional.Size);
    }

    private void WriteSymbols(BinaryWriter writer)
    {
        // Added since the last write
        writer.Write7BitEncodedInt(names.Count - sentNames);
        for(int i = sentNames; i < names.Count; i++)
        {
            writer.Write(names[i]);
        }
        sentNames = names.Count;
    }

    private void WriteMemory(BinaryWriter writer)
    {
        writer.WriteVarInt(memory.CommonModulus);
        writer.Write7BitEncodedInt(anchors.Count);
        foreach(var anchor in anchors)
        {
            foreach(var (_, block) in anchor.Blocks)
            {
                if(block is null)
                {
                    // Never used
                    writer.WriteVarInt(0);
                    writer.Write7BitEncodedInt(0);
                    continue;
                }
                writer.WriteVarInt(block.Extent);
                if(anchor.Resource is not null)
                {
                    // Saved with the resource
                    writer.Write7BitEncodedInt(0);
                    continue;
                }
                WritePages(writer, block, null);
            }
        }
    }

    private void WriteResources(BinaryWriter writer)
    {
        writer.Write7BitEncodedInt(resources.Count);
        foreach(var (resource, bound) in resources)
        {
            var paths = memory.GetResourcePaths(resource).Order(StringComparer.Ordinal).ToList();
            writer.Write7BitEncodedInt(paths.Count);
            foreach(var path in paths)
            {
                writer.Write7BitEncodedInt(GetId(SymbolCache.Paths[path]));
            }
            writer.Write7BitEncodedInt(bound.Count);
            foreach(var anchor in bound)
            {
                writer.Write7BitEncodedInt(anchorIndices[anchor]);
            }
            var buffer = new MemoryStream();
            using(var state = buffer.CreateWriter(true))
            {
                resource.Save(state);
            }
            writer.Write7BitEncodedInt((int)buffer.Length);
            writer.Write(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        }
        // Pages after every resource is known
        foreach(var (resource, _) in resources)
        {
            WriteResourcePages(writer, resource);
        }
    }

    private void WriteResourcePages(BinaryWriter writer, Resource resource)
    {
        resource.Open();
        try
        {
            var holder = new Anchor(memory);
            foreach(var (type, source) in resource.Source)
            {
                // Paged in as if bound
                var block = holder[type];
                block.Bind(source);
                try
                {
                    WritePages(writer, block, source.GetModifiedPages());
                }
                finally
                {
                    block.Bind(null);
                }
            }
        }
        finally
        {
            resource.Close();
        }
    }

    // Null for the block's own pages
    private void WritePages(BinaryWriter writer, Block block, IEnumerable<BigInteger>? pageIds)
    {
        switch(block)
        {
            case Block<BigInteger> numbers:
                WritePages(writer, numbers, pageIds, static (writer, value) => writer.WriteVarInt(value));
                break;
            case Block<Fractional> fractionals:
                WritePages(writer, fractionals, pageIds, static (writer, value) => writer.Write(value));
                break;
            case Block<Symbol> symbols:
                WritePages(writer, symbols, pageIds, (writer, value) => writer.Write7BitEncodedInt(GetId(value)));
                break;
        }
    }

    private static void WritePages<T>(BinaryWriter writer, Block<T> block, IEnumerable<BigInteger>? pageIds, Action<BinaryWriter, T> write) where T : struct, IEquatable<T>
    {
        var physical = (PhysicalMemory<T>)block.Memory;
        // Ordered for a deterministic output
        var ordered = (pageIds ?? physical.GetPages().Select(page => page.Key)).Distinct().Order().ToList();
        writer.Write7BitEncodedInt(ordered.Count);
        foreach(var pageId in ordered)
        {
            writer.WriteVarInt(pageId);
            foreach(var value in physical.ReadPage(pageId))
            {
                write(writer, value);
            }
        }
    }

    private void WriteFiber(BinaryWriter writer)
    {
        var state = fiber.Capture();
        writer.Write7BitEncodedInt(GetId(state.EntryPoint));
        writer.Write(state.Completing);
        WriteFrame(writer, state.Frame);
        writer.Write7BitEncodedInt(state.CallStack.Length);
        foreach(var frame in state.CallStack)
        {
            WriteFrame(writer, frame);
        }
    }

    private void WriteFrame(BinaryWriter writer, FrameState frame)
    {
        writer.Write7BitEncodedInt(GetId(frame.Code));
        WriteTyped(writer, frame.CodeIndex);
        writer.Write(frame.Returning);
        if(frame.Arguments is { } arguments)
        {
            writer.Write(true);
            writer.Write7BitEncodedInt(GetId(arguments.Stack));
            WriteTyped(writer, arguments.PushedSize);
            writer.Write7BitEncodedInt(arguments.Values.Length);
            foreach(var (source, slot) in arguments.Values)
            {
                if(source is { } address)
                {
                    writer.Write(true);
                    WritePhysical(writer, address);
                }
                else
                {
                    writer.Write(false);
                }
                WritePhysical(writer, slot);
            }
        }
        else
        {
            writer.Write(false);
        }

        // Innermost first
        var repetitions = new List<RepetitionState>();
        for(var repetition = frame.Repetition; repetition is not null; repetition = repetition.Outer)
        {
            repetitions.Add(repetition);
        }
        writer.Write7BitEncodedInt(repetitions.Count);
        foreach(var repetition in repetitions)
        {
            writer.Write7BitEncodedInt(GetId(repetition.Target));
            writer.WriteVarInt(repetition.Count);
            writer.WriteVarInt(repetition.Index);
            writer.Write7BitEncodedInt(repetition.Operands.Length);
            foreach(var operand in repetition.Operands)
            {
                writer.Write7BitEncodedInt(GetId(operand.Anchor));
                writer.Write((byte)operand.PrimitiveType);
                writer.WriteVarInt(operand.Type.Size);
                writer.WriteVarInt(operand.Index);
            }
        }
    }

    private static void WriteTyped(BinaryWriter writer, Typed<BigInteger> values)
    {
        foreach(var (_, value) in values)
        {
            writer.WriteVarInt(value);
        }
    }

    private void WritePhysical(BinaryWriter writer, PhysicalAddress address)
    {
        var anchor = address.Block.Anchor;
        writer.Write7BitEncodedInt(GetId(anchor));
        writer.Write((byte)GetType(address.Block));
        writer.WriteVarInt(address.Index);
    }

    private static PrimitiveType GetType(Block block)
    {
        foreach(var (type, candidate) in block.Anchor.Blocks)
        {
            if(candidate == block)
            {
                return type;
            }
        }
        throw new InvalidOperationException("The block no longer belongs to its anchor.");
    }
}
