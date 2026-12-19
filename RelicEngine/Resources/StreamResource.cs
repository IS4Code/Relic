using System;
using System.IO;

namespace RelicEngine.Resources;

public abstract class StreamResource(Func<Stream> factory) : DataResource
{
    Stream? stream;

    long length;
    public override long Length => length;

    protected Stream Stream => stream ?? throw new InvalidOperationException("The resource is not open.");

    protected override void Acquire()
    {
        stream = factory();
        length = stream.Length;
    }

    protected override void Release()
    {
        stream?.Dispose();
        stream = null;
    }

    protected internal override int Read(long offset, Span<byte> buffer)
    {
        var stream = Stream;
        stream.Position = offset;

        int total = 0;
        while(total < buffer.Length)
        {
            int read = stream.Read(buffer.Slice(total));
            if(read == 0)
            {
                // End of file
                break;
            }
            total += read;
        }
        return total;
    }
}
