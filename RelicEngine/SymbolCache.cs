using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using RelicEngine.Execution;
using RelicEngine.Resources;

namespace RelicEngine;

public static class SymbolCache
{
    public static readonly Table<Rune> Runes = new(static v => v);
    public static readonly Table<OpCode> OpCodes = new(static v => v);
    public static readonly Table<Instruction> Instructions = new(static v => v with { });
    public static readonly Table<string> Paths = new(static v => new ResourcePath(v), StringComparer.OrdinalIgnoreCase);

    public sealed class Table<T> where T : notnull
    {
        readonly ConditionalWeakTable<object, Box> boxes = new();
        readonly ConcurrentDictionary<T, WeakReference<object>> cache;

        readonly Func<T, object> factory;

        internal Table(Func<T, object> factory, IEqualityComparer<T>? comparer = null)
        {
            this.factory = factory;
            cache = new(comparer);
        }

        private object Create(T value, out WeakReference<object> reference)
        {
            var instance = factory(value);
            reference = new(instance);
            boxes.TryAdd(instance, new(value, reference, cache));
            return instance;
        }

        public Symbol this[T value] {
            get {
                while(true)
                {
                    if(cache.TryGetValue(value, out var reference))
                    {
                        if(reference.TryGetTarget(out var instance))
                        {
                            return new(instance);
                        }
                        // Dead, replace
                        var replacement = Create(value, out var replacementReference);
                        if(cache.TryUpdate(value, replacementReference, reference))
                        {
                            return new(replacement);
                        }
                        continue;
                    }
                    var created = Create(value, out var createdReference);
                    if(cache.TryAdd(value, createdReference))
                    {
                        return new(created);
                    }
                }
            }
        }

        sealed class Box(T value, WeakReference<object> reference, ConcurrentDictionary<T, WeakReference<object>> cache)
        {
            ~Box()
            {
                if(!reference.TryGetTarget(out _))
                {
                    // Only this entry, if it was not replaced
                    cache.TryRemove(new KeyValuePair<T, WeakReference<object>>(value, reference));
                }
            }
        }
    }
}
