using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using RelicEngine.Memory;
using RelicEngine.Resources.Sources;

namespace RelicEngine.Sdl;

public sealed class HeadlessWavesResource : MediaResource
{
    readonly AmplitudeSource source;
    int sampleRate;
    bool active = true;

    public HeadlessWavesResource()
    {
        source = new(this);
        Source = PageSource.Empty with {
            Fractional = source
        };
    }

    public override Typed<PageSource> Source { get; }

    protected override long Length => active ? sampleRate / 2 : 0;

    public bool Active {
        get => active;
        set {
            active = value;
            source.Clear();
        }
    }

    public bool Initialize(int sampleRate)
    {
        if(sampleRate < 2 || sampleRate > WavesResource.MaxSampleRate)
        {
            return false;
        }
        this.sampleRate = sampleRate;
        source.Clear(sampleRate / 2);
        return true;
    }

    protected override void Save(BinaryWriter writer)
    {
        writer.Write7BitEncodedInt(sampleRate);
    }

    protected override void Load(BinaryReader reader)
    {
        if(reader.Read7BitEncodedInt() != sampleRate)
        {
            throw new InvalidDataException("The audio has a different sample rate.");
        }
    }

    sealed class AmplitudeSource(HeadlessWavesResource waves) : SharedPageSource<Fractional>
    {
        public override BigInteger Extent => waves.Length;

        public override IEnumerable<BigInteger> GetModifiedPages() => waves.GetActivePages();

        public new void Clear(BigInteger? start = null) => base.Clear(start);

        protected override void Load(BigInteger pageId, Span<Fractional> page)
        {

        }
    }
}
