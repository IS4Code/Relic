using System;
using System.IO;
using System.Numerics;
using Microsoft.Win32.SafeHandles;
using RelicEngine.Memory;
using RelicEngine.Resources.Sources;

namespace RelicEngine.Resources;

public abstract class FileResource(string path) : DataResource
{
    SafeFileHandle? handle;

    public string FilePath => path;

    long length;
    public override long Length => length;

    protected SafeFileHandle Handle => handle ?? throw new InvalidOperationException("The resource is not open.");

    protected override void Acquire()
    {
        handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.RandomAccess);
        length = RandomAccess.GetLength(handle);
    }

    protected override void Release()
    {
        handle?.Dispose();
        handle = null;
    }

    protected internal override int Read(long offset, Span<byte> buffer)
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

public class FileResource<TInteger, TModular, TFractional, TSymbolic> : FileResource
    where TInteger : IResourceSource<BigInteger, DataResource>
    where TModular : IResourceSource<BigInteger, DataResource>
    where TFractional : IResourceSource<Fractional, DataResource>
    where TSymbolic : IResourceSource<Symbol, DataResource>
{
    public override Typed<PageSource> Source { get; }

    public FileResource(string path) : base(path)
    {
        Source = new(
            TInteger.Create(this),
            TModular.Create(this),
            TFractional.Create(this),
            TSymbolic.Create(this)
        );
    }
}
