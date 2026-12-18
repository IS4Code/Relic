using System;
using System.Numerics;
using RelicEngine.Memory;
using RelicEngine.Resources;
using static SDL3.SDL;

namespace RelicEngine.Sdl;

internal sealed class KeyboardResource : Resource
{
    readonly bool[] state = new bool[(int)Scancode.Count];

    public KeyboardResource()
    {
        Source = PageSource.Empty with {
            Modular = new KeySource(this)
        };
    }

    public override Typed<PageSource> Source { get; }

    public void Update(ReadOnlySpan<bool> keys)
    {
        keys.Slice(0, Math.Min(keys.Length, state.Length)).CopyTo(state);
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
