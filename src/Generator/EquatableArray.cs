using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;

namespace Generator
{
    public struct EquatableArray<T>(ImmutableArray<T> array)
    : IEquatable<EquatableArray<T>>, IEnumerable<T> 
    where T: IEquatable<T>{
        private readonly ImmutableArray<T> _array = array;
        
        public int Count => _array.IsDefault ? 0 : _array.Length;
        public T this[int index] => _array[index];
        public bool Contains(T item) => !_array.IsDefault && _array.Contains(item);

        public bool Equals(EquatableArray<T> other)
        {
            if(_array.IsDefault && other._array.IsDefault) return true;
            if(_array.IsDefault || other._array.IsDefault) return false;
            return _array.AsSpan().SequenceEqual(other._array.AsSpan());
        }

        public override int GetHashCode()
        {
            if(_array.IsDefault) return 0;
            unchecked
            {
                int hash = 17;
                foreach(var item in _array)
                {
                    hash = (hash * 31) + (item?.GetHashCode() ?? 0);
                }
                return hash;
            }
        }

        public ImmutableArray<T>.Enumerator GetEnumerator() =>
            (_array.IsDefault ? ImmutableArray<T>.Empty : _array).GetEnumerator();

        IEnumerator<T> IEnumerable<T>.GetEnumerator() =>
            ((IEnumerable<T>)(_array.IsDefault ? ImmutableArray<T>.Empty : _array)).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() =>
            ((IEnumerable)(_array.IsDefault ? ImmutableArray<T>.Empty : _array)).GetEnumerator();
        
    }
}