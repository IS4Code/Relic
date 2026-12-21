using RelicEngine.Memory;
using System.Numerics;
using System;
using System.Globalization;

namespace RelicEngine.Resources;

public class KeyboardResource : Resource
{
    public const int DefaultLength = 512;

    bool[] state;
    public int Length => state.Length;

    public KeyboardResource(int length = DefaultLength)
    {
        state = new bool[length];
        Source = PageSource.Empty with {
            Modular = new KeySource(this)
        };
    }

    public override Typed<PageSource> Source { get; }

    public void Update(ReadOnlySpan<bool> keyState)
    {
        if(keyState.Length > state.Length)
        {
            Array.Resize(ref state, keyState.Length);
        }

        keyState.CopyTo(state);
    }

    public void Update(KeyboardResource other)
    {
        Array.Resize(ref state, other.state.Length);
        other.state.CopyTo(state, 0);
    }

    public void Read(Span<bool> keyState)
    {
        state.AsSpan().Slice(0, Math.Min(keyState.Length, Length)).CopyTo(keyState);
    }

    public void Switch<TNumber>(ReadOnlySpan<TNumber> keyIndices) where TNumber : IBinaryInteger<TNumber>, IMinMaxValue<TNumber>, IConvertible
    {
        TNumber maximum = TNumber.Zero;
        foreach(var key in keyIndices)
        {
            maximum = TNumber.Max(maximum, key);
        }

        int length = maximum.ToInt32(CultureInfo.InvariantCulture) + 1;
        if(length > state.Length)
        {
            Array.Resize(ref state, length);
        }

        foreach(var key in keyIndices)
        {
            state[key.ToInt32(CultureInfo.InvariantCulture)] ^= true;
        }
    }

    public int GetSwitched<TNumber>(ReadOnlySpan<bool> keyState, Span<TNumber> keyIndices) where TNumber : IBinaryInteger<TNumber>
    {
        int numChanged = 0;

        for(int i = 0; i < keyState.Length; i++)
        {
            bool previousState = i < Length ? state[i] : false;
            if(keyState[i] != previousState)
            {
                keyIndices[numChanged++] = TNumber.CreateChecked(i);
            }
        }
        return numChanged;
    }

    public int GetSwitched<TNumber>(KeyboardResource other, Span<TNumber> keyIndices) where TNumber : IBinaryInteger<TNumber>
    {
        return GetSwitched(other.state, keyIndices);
    }

    public int FindDiffersAt(ReadOnlySpan<bool> keys, int startAt = 0)
    {
        for(int i = startAt; i < keys.Length && i < state.Length; i++)
        {
            if(keys[i] != state[i])
            {
                return i;
            }
        }
        return -1;
    }

    sealed class KeySource(KeyboardResource keyboard) : PageSource<BigInteger>
    {
        public override BigInteger Extent => keyboard.state.Length;

        public override void Sync(Anchor anchor, BigInteger pageId, BigInteger[] page, int start, int length)
        {
            long first = (long)pageId * PageSize + start;
            for(int i = 0; i < length; i++)
            {
                long index = first + i;
                page[start + i] = index < keyboard.state.Length && keyboard.state[index] ? BigInteger.One : BigInteger.Zero;
            }
        }
    }
}
