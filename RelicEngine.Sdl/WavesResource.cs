using System;
using System.Collections.Generic;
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

    readonly WaveSynthesizer synthesizer = new();
    readonly AudioStreamCallback callback;
    readonly float[] buffer = new float[1024];
    IntPtr stream;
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

    protected override void Acquire()
    {
        if(!InitSubSystem(InitFlags.Audio))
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

    protected override void Release()
    {
        Dispose();
    }

    public void Dispose()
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
