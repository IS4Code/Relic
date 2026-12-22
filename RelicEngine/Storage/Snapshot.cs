using System;
using System.IO;
using System.Text;
using RelicEngine.Execution;

namespace RelicEngine.Storage;

public enum RecordType : byte
{
    Frame = 0,
    Peer = 1,
    Environment = 2,
    Symbols = 3,
    Memory = 4,
    Resources = 5,
    Fiber = 6
}

public static class Snapshot
{
    public static void Write(Stream stream, Fiber fiber)
    {
        using var writer = stream.CreateWriter(true);
        new SnapshotEncoder(fiber).Write(writer);
    }

    public static void Read(Stream stream, Fiber fiber)
    {
        var decoder = new SnapshotDecoder(fiber);
        Parse(stream, decoder);
        decoder.Commit();
    }

    private static void Parse(Stream stream, SnapshotDecoder decoder)
    {
        using var reader = stream.CreateReader(true);
        try
        {
            decoder.Read(reader);
        }
        catch(Exception e) when(e is EndOfStreamException or FormatException or DecoderFallbackException)
        {
            throw new InvalidDataException("The snapshot is not valid.", e);
        }
    }

    internal static void WriteRecord(this BinaryWriter output, RecordType type, Action<BinaryWriter> write)
    {
        var buffer = new MemoryStream();
        using(var writer = buffer.CreateWriter(true))
        {
            write(writer);
        }
        output.Write((byte)type);
        output.Write7BitEncodedInt((int)buffer.Length);
        output.Write(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    }
}
