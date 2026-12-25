using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using RelicEngine.Memory;
using static SDL3.SDL;

namespace RelicEngine.Sdl;

internal sealed class WavesResource : MediaResource, IDisposable
{
    static readonly AudioFormat format =
        BitConverter.IsLittleEndian
        ? AudioFormat.AudioF32LE
        : AudioFormat.AudioF32BE;

    public const int MaxSampleRate = 384000;

    WaveSynthesizer synthesizer = new(size: 0);
    int sampleRate;
    readonly AudioStreamCallback callback;
    readonly float[] buffer = new float[1024];
    IntPtr stream;
    bool acquired;
    float volume = 1;

    protected override long Length => synthesizer.Size;

    public WavesResource()
    {
        callback = Fill;
        Source = PageSource.Empty with {
            Fractional = new AmplitudeSource(this)
        };
    }

    public override Typed<PageSource> Source { get; }

    public float Volume {
        get => volume;
        set {
            if(value is not (>= 0 and <= 1))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The volume must be between 0 and 1.");
            }
            volume = value;
            if(stream != IntPtr.Zero)
            {
                SetAudioStreamGain(stream, volume);
            }
        }
    }

    public bool Initialize(int sampleRate)
    {
        if(sampleRate < 2 || sampleRate > MaxSampleRate)
        {
            return false;
        }
        CloseStream();
        this.sampleRate = sampleRate;
        var previous = synthesizer;
        synthesizer = new(sampleRate, sampleRate / 2);
        int kept = Math.Min(previous.Size, synthesizer.Size);
        previous.Amplitudes.Slice(0, kept).CopyTo(synthesizer.Amplitudes);
        if(acquired)
        {
            OpenStream();
        }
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

    protected override void Acquire()
    {
        acquired = true;
        OpenStream();
    }

    protected override void Release()
    {
        acquired = false;
        CloseStream();
    }

    private void OpenStream()
    {
        if(synthesizer.Size == 0 || !InitSubSystem(InitFlags.Audio))
        {
            // Silent without audio
            return;
        }
        var spec = new AudioSpec {
            Format = format,
            Channels = 1,
            Freq = synthesizer.SampleRate
        };
        // Keep callback alive
        stream = OpenAudioDeviceStream(AudioDeviceDefaultPlayback, in spec, callback, IntPtr.Zero);
        if(stream == IntPtr.Zero)
        {
            QuitSubSystem(InitFlags.Audio);
            return;
        }
        SetAudioStreamGain(stream, volume);
        ResumeAudioStreamDevice(stream);
    }

    public void Dispose()
    {
        CloseStream();
    }

    private void CloseStream()
    {
        if(stream != IntPtr.Zero)
        {
            DestroyAudioStream(stream);
            stream = IntPtr.Zero;
            QuitSubSystem(InitFlags.Audio);
        }
    }

    private void Fill(IntPtr userdata, IntPtr audioStream, int additionalAmount, int totalAmount)
    {
        int samples = additionalAmount / sizeof(float);
        while(samples > 0)
        {
            var span = buffer.AsSpan(0, Math.Min(samples, buffer.Length));
            synthesizer.Render(span);
            var bytes = MemoryMarshal.AsBytes(span);
            PutAudioStreamData(audioStream, bytes, bytes.Length);
            samples -= span.Length;
        }
    }

    sealed class AmplitudeSource(WavesResource waves) : PageSource<Fractional>
    {
        WaveSynthesizer synthesizer => waves.synthesizer;
        public override BigInteger Extent => waves.Length;

        public override IEnumerable<BigInteger> GetModifiedPages() => waves.GetActivePages();

        public override void Sync(Anchor anchor, BigInteger pageId, Fractional[] page, int start, int length)
        {
            int first = (int)pageId * PageSize + start;
            length = Math.Clamp(synthesizer.Size - first, 0, length);
            synthesizer.Amplitudes.Slice(first, length).CopyTo(page.AsSpan(start, length));
        }

        public override void Flush(Anchor anchor, BigInteger pageId, Fractional[] page, int start, int length)
        {
            int first = (int)pageId * PageSize + start;
            length = Math.Clamp(synthesizer.Size - first, 0, length);
            page.AsSpan(start, length).CopyTo(synthesizer.Amplitudes.Slice(first, length));
        }
    }
}
