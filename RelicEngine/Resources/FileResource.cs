using System;
using System.IO;
using Microsoft.Win32.SafeHandles;

namespace RelicEngine.Resources;

public abstract class FileResource(string path) : Resource
{
    SafeFileHandle? handle;

    public string Path => path;

    public long Length { get; private set; }

    protected SafeFileHandle Handle => handle ?? throw new InvalidOperationException("The resource is not open.");

    protected override void Acquire()
    {
        handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
        Length = RandomAccess.GetLength(handle);
    }

    protected override void Release()
    {
        handle?.Dispose();
        handle = null;
    }

    protected int Read(long offset, Span<byte> buffer)
    {
        int total = 0;
        while(total < buffer.Length)
        {
            int read = RandomAccess.Read(Handle, buffer.Slice(total), offset + total);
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
