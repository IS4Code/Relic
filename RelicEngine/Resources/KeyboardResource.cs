using RelicEngine.Memory;
using System.Numerics;
using System;
using System.Globalization;

namespace RelicEngine.Resources;

public class KeyboardResource : Resource
{
    public const int DefaultLength = 512;

    readonly bool[] state;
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
        int length = Math.Min(keyState.Length, state.Length);
        keyState.Slice(0, length).CopyTo(state);
        state.AsSpan(length).Clear();
    }

    public void Update(KeyboardResource other)
    {
        Update(other.state);
    }

    public void Read(Span<bool> keyState)
    {
        state.AsSpan().Slice(0, Math.Min(keyState.Length, Length)).CopyTo(keyState);
    }

    public void Switch<TNumber>(ReadOnlySpan<TNumber> keyIndices) where TNumber : IBinaryInteger<TNumber>, IMinMaxValue<TNumber>, IConvertible
    {
        foreach(var key in keyIndices)
        {
            if(key >= TNumber.Zero && key < TNumber.CreateSaturating(state.Length))
            {
                state[key.ToInt32(CultureInfo.InvariantCulture)] ^= true;
            }
        }
    }

    public int GetSwitched<TNumber>(ReadOnlySpan<bool> keyState, Span<TNumber> keyIndices) where TNumber : IBinaryInteger<TNumber>
    {
        int numChanged = 0;

        for(int i = 0; i < state.Length; i++)
        {
            bool newState = i < keyState.Length && keyState[i];
            if(newState != state[i])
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
        for(int i = startAt; i < state.Length; i++)
        {
            if((i < keys.Length && keys[i]) != state[i])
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
