using System;
using System.IO;
using System.IO.Compression;
using RelicEngine.Execution;

namespace RelicEngine.Storage;

public static class Savegame
{
    public const string Extension = "rsv";
    const int Version = 1;

    static ReadOnlySpan<byte> Magic => "RSAV"u8;

    public static void Save(Stream stream, Fiber fiber)
    {
        using(var writer = stream.CreateWriter(true))
        {
            writer.Write(Magic);
            writer.Write7BitEncodedInt(Version);
            writer.Write(fiber.AppId);
        }
        using var compressed = new BrotliStream(stream, CompressionLevel.Optimal, true);
        Snapshot.Write(compressed, fiber);
    }

    public static void Load(Stream stream, Fiber fiber)
    {
        using(var reader = stream.CreateReader(true))
        {
            try
            {
                if(!reader.ReadExactly(Magic.Length).AsSpan().SequenceEqual(Magic))
                {
                    throw new InvalidDataException("The file is not a savegame.");
                }
                if(reader.Read7BitEncodedInt() != Version)
                {
                    throw new InvalidDataException("The savegame version is not supported.");
                }
                if(reader.ReadGuid() != fiber.AppId)
                {
                    throw new InvalidDataException("The savegame belongs to a different application.");
                }
            }
            catch(Exception e) when(e is EndOfStreamException or FormatException)
            {
                throw new InvalidDataException("The file is not a savegame.", e);
            }
        }
        var data = new MemoryStream();
        try
        {
            using var compressed = new BrotliStream(stream, CompressionMode.Decompress, true);
            compressed.CopyTo(data);
        }
        catch(InvalidOperationException e)
        {
            throw new InvalidDataException("The savegame is corrupted.", e);
        }
        data.Position = 0;
        Snapshot.Read(data, fiber);
    }
}
