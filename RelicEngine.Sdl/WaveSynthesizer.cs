using System;
using NWaves.Transforms;

namespace RelicEngine.Sdl;

public sealed class WaveSynthesizer
{
    // Inverse FFT synthesis, 1Hz bins

    const int FrameSize = 1024;
    const int Hop = FrameSize / 4;
    // Window lobe half-width in FFT bins
    const int LobeRadius = 4;
    const int TableResolution = 64;

    // First sample is at this time, relative to the first frame's center
    public const int Delay = FrameSize / 4;

    static readonly double[] lobeReal = new double[2 * LobeRadius * TableResolution + 1];
    static readonly double[] lobeImaginary = new double[lobeReal.Length];
    static readonly float[] synthesisWindow = new float[FrameSize / 2];

    readonly Fractional[] amplitudes;
    readonly RealFft fft = new(FrameSize);
    readonly float[] real = new float[FrameSize];
    readonly float[] imaginary = new float[FrameSize];
    readonly float[] frame = new float[FrameSize];
    // Samples within a quarter frame of the current center
    readonly float[] accumulator = new float[FrameSize / 2];
    long center;
    int ready, consumed;

    public int SampleRate { get; }
    public int Size => amplitudes.Length;
    public Span<Fractional> Amplitudes => amplitudes;

    public WaveSynthesizer(int sampleRate = 48000, int size = 24000)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(size, sampleRate / 2);
        SampleRate = sampleRate;
        amplitudes = new Fractional[size];
    }

    static WaveSynthesizer()
    {
        // Blackman-Harris, centered on 0
        static double Window(int n)
        {
            double x = 2 * Math.PI * n / FrameSize;
            return 0.35875 + 0.48829 * Math.Cos(x) + 0.14128 * Math.Cos(2 * x) + 0.01168 * Math.Cos(3 * x);
        }

        // Window's transform, offset in bins
        for(int i = 0; i < lobeReal.Length; i++)
        {
            double offset = (double)(i - LobeRadius * TableResolution) / TableResolution;
            double re = 0, im = 0;
            for(int n = -FrameSize / 2; n < FrameSize / 2; n++)
            {
                double angle = -2 * Math.PI * offset * n / FrameSize;
                double w = Window(n);
                re += w * Math.Cos(angle);
                im += w * Math.Sin(angle);
            }
            (lobeReal[i], lobeImaginary[i]) = (re, im);
        }

        // Triangle over window, samples within a quarter frame of the center
        for(int n = -FrameSize / 4; n < FrameSize / 4; n++)
        {
            synthesisWindow[n + FrameSize / 4] = (float)((1 - Math.Abs(n) / (FrameSize / 4.0)) / Window(n));
        }
    }

    private static Fractional GetPhaseOffset(int frequency)
    {
        if(frequency == 0)
        {
            return Fractional.Zero;
        }
        // SplitMix64 finalizer
        ulong x = (ulong)frequency * 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return new(x ^ (x >> 31));
    }

    public void Render(Span<float> output)
    {
        while(!output.IsEmpty)
        {
            if(consumed == ready)
            {
                NextFrame();
            }
            int count = Math.Min(output.Length, ready - consumed);
            accumulator.AsSpan(consumed, count).CopyTo(output);
            consumed += count;
            output = output.Slice(count);
        }
    }

    private void NextFrame()
    {
        if(ready > 0)
        {
            // Completed samples leave
            accumulator.AsSpan(Hop).CopyTo(accumulator);
            accumulator.AsSpan(Hop).Clear();
        }
        Array.Clear(real);
        Array.Clear(imaginary);
        long time = center % SampleRate;
        double power = 0;
        for(int frequency = 0; frequency < Size; frequency++)
        {
            var amplitude = amplitudes[frequency];
            if(amplitude.IsZero)
            {
                continue;
            }
            // Exact phase at the center, fixed offset per bin
            double cycles = (double)(frequency * time % SampleRate) / SampleRate + (double)GetPhaseOffset(frequency);
            double phase = 2 * Math.PI * cycles;
            double value = (double)amplitude;
            power += value * value;
            double half = value / 2;
            double bin = (double)frequency * FrameSize / SampleRate;
            AddLobe(bin, half * Math.Cos(phase), half * Math.Sin(phase));
        }
        if(power > 1)
        {
            // Normalize loudness
            float gain = (float)(1 / Math.Sqrt(power));
            for(int k = 0; k <= FrameSize / 2; k++)
            {
                real[k] *= gain;
                imaginary[k] *= gain;
            }
        }
        fft.InverseNorm(real, imaginary, frame);
        for(int n = -FrameSize / 4; n < FrameSize / 4; n++)
        {
            accumulator[n + FrameSize / 4] += frame[n & (FrameSize - 1)] * synthesisWindow[n + FrameSize / 4];
        }
        for(int i = 0; i < Hop; i++)
        {
            accumulator[i] = Math.Clamp(accumulator[i], -1f, 1f);
        }
        center += Hop;
        (ready, consumed) = (Hop, 0);
    }

    private void AddLobe(double bin, double re, double im)
    {
        int first = (int)Math.Ceiling(bin - LobeRadius);
        int last = (int)Math.Floor(bin + LobeRadius);
        for(int k = first; k <= last; k++)
        {
            double position = (k - bin + LobeRadius) * TableResolution;
            int index = Math.Min((int)position, lobeReal.Length - 2);
            double t = position - index;
            double wRe = lobeReal[index] + (lobeReal[index + 1] - lobeReal[index]) * t;
            double wIm = lobeImaginary[index] + (lobeImaginary[index + 1] - lobeImaginary[index]) * t;
            float valueRe = (float)(re * wRe - im * wIm);
            float valueIm = (float)(re * wIm + im * wRe);
            if(k >= 0 && k <= FrameSize / 2)
            {
                real[k] += valueRe;
                imaginary[k] += valueIm;
            }
            // Real signal: mirrored at 0 and Nyquist, conjugated
            if(k <= 0 || k >= FrameSize / 2)
            {
                int mirror = k <= 0 ? -k : FrameSize - k;
                real[mirror] += valueRe;
                imaginary[mirror] -= valueIm;
            }
        }
    }
}
