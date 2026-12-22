using System;
using System.IO;
using RelicEngine.Execution;
using RelicEngine.Memory;
using RelicEngine.Storage;

namespace RelicEngine.Library;

public sealed class Environment : Namespace
{
    static readonly Signature.Parameter flag = new(new OperandType(PrimitiveType.Modular, 2));

    public static Environment Instance { get; } = new();

    private Environment() : base("env")
    {
        // save(), save(loaded), loaded is 1 when resumed by a load
        Add("save", [new([], false), new([flag], false)], Save);
        // load(), resumes at the save
        Add("load", [new([], false)], Load);
    }

    private static void Save(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        var loaded = arguments.Length > 0 ? arguments[0] : LogicalAddress.Null;
        if(executor is not Fiber fiber || executor.StorageSystem is not { } storage)
        {
            executor.WriteNumber(loaded, 0);
            return;
        }
        // Snapshot resumes with 1
        executor.WriteNumber(loaded, 1);
        var buffer = new MemoryStream();
        bool saved;
        try
        {
            Savegame.Save(buffer, fiber);
            saved = true;
        }
        catch(InvalidOperationException)
        {
            // State cannot be saved
            saved = false;
        }
        executor.WriteNumber(loaded, 0);
        if(saved && storage.CreateSave() is { } stream)
        {
            using(stream)
            {
                buffer.Position = 0;
                buffer.CopyTo(stream);
            }
        }
    }

    private static void Load(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        if(executor is not Fiber fiber || executor.StorageSystem is not { } storage || storage.OpenSave() is not { } stream)
        {
            return;
        }
        using(stream)
        {
            try
            {
                Savegame.Load(stream, fiber);
            }
            catch(InvalidDataException)
            {
                // Not loadable, continues
            }
        }
    }
}
