using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using RelicEngine.Assembler;
using RelicEngine.Execution;

namespace RelicEngine;

public static class SymbolCache
{
    public static readonly Table<Rune> Runes = new(static v => v);
    public static readonly Table<OpCode> OpCodes = new(static v => v);
    public static readonly Table<string> ByAddress = new(static addr => SymbolParser.ParseObject(addr));

    public sealed class Table<T> where T : notnull
    {
        readonly ConditionalWeakTable<object, Box> boxes = new();
        readonly ConcurrentDictionary<T, GCHandle> cache;

        readonly Func<T, object> factory;
        readonly Func<T, GCHandle> cacheAdd;
        readonly Func<T, GCHandle, GCHandle> cacheUpdate;

        internal Table(Func<T, object> factory, IEqualityComparer<T>? comparer = null)
        {
            this.factory = factory;
            cache = new(comparer);

            cacheAdd = value => {
                // Not boxed before
                object instance = this.factory(value);
                createdInstance = instance;
                boxes.Add(instance, new(value, cache));
                var handle = GCHandle.Alloc(instance, GCHandleType.WeakTrackResurrection);
                return handle;
            };

            cacheUpdate = (value, previousHandle) => {
                if(previousHandle.Target is { } instance)
                {
                    // Live object
                    createdInstance = instance;
                    return previousHandle;
                }
                // Allocated to an object that is now dead
                previousHandle.Free();
                return cacheAdd(value);
            };
        }

        [ThreadStatic]
        static object? createdInstance;

        public Symbol this[T value] {
            get {
                createdInstance = null;
                cache.AddOrUpdate(value, cacheAdd, cacheUpdate);
                try
                {
                    return new(createdInstance);
                }
                finally
                {
                    createdInstance = null;
                }
            }
        }

        sealed class Box(T value, ConcurrentDictionary<T, GCHandle> cache)
        {
            ~Box()
            {
                if(cache.TryRemove(value, out var handle))
                {
                    handle.Free();
                }
            }
        }
    }
}
