using System;
using System.IO;
using RelicEngine.Execution;
using RelicEngine.Memory;
using RelicEngine.Storage;

namespace RelicEngine.Library;

public sealed class Environment : Namespace
{
    static readonly Signature.Parameter flag = new(new OperandType(PrimitiveType.Modular, 2));
    static readonly Signature.Parameter integer = Signature.Parameter.Integer;

    public static Environment Instance { get; } = new();

    private Environment() : base("env")
    {
        // save(), save(loaded), loaded is 1 when resumed by a load
        Add("save", [new([], false), new([flag], false)], Save);
        // load(), resumes at the save
        Add("load", [new([], false)], Load);
        // video(fps, width, height), video(fps, width, height, aspectX, aspectY)
        Add("video", [new([integer, integer, integer], false), new([integer, integer, integer, integer, integer], false)], Video);
        // update(), stops once closed
        Add("update", [new([], false)], Update);
        // audio(sampleRate)
        Add("audio", [new([integer], false)], Audio);
    }

    private static int? ReadPositive(Executor executor, LogicalAddress address)
    {
        return executor.Memory.ReadNumber(address, PrimitiveType.Integer) is { Sign: > 0 } value && value <= Int32.MaxValue ? (int)value : null;
    }

    private static void Video(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        if(executor.GraphicsSystem is not { } graphics)
        {
            return;
        }
        Span<int> values = stackalloc int[5];
        for(int i = 0; i < arguments.Length; i++)
        {
            if(ReadPositive(executor, arguments[i]) is not { } value)
            {
                return;
            }
            values[i] = value;
        }
        if(arguments.Length < 5)
        {
            // Square pixels
            values[3] = values[1];
            values[4] = values[2];
        }
        if(graphics.Initialize(values[0], values[1], values[2], values[3], values[4]))
        {
            executor.Memory.RefreshSize();
        }
    }

    private static void Update(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        if(executor.GraphicsSystem is { } graphics && !graphics.Present())
        {
            executor.Interrupt();
            return;
        }
        if(executor.Network is { } network && (executor is not Fiber fiber || !network.Synchronize(fiber)))
        {
            executor.Interrupt();
        }
    }

    private static void Audio(ReadOnlySpan<LogicalAddress> arguments, int overload, Executor executor)
    {
        if(executor.AudioSystem is { } audio && ReadPositive(executor, arguments[0]) is { } sampleRate && audio.Initialize(sampleRate))
        {
            executor.Memory.RefreshSize();
        }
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
