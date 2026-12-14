using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace UniHTN
{
    /// <summary>
    /// string key，object value。值类型首次写入时装箱；同一 key 再次写入相同值类型时，直接改已有装箱对象里的值。
    /// </summary>
    public sealed class Blackboard : IEnumerable<KeyValuePair<string, object>>
    {
        private readonly Dictionary<string, object> _data = new Dictionary<string, object>(4);

        public int Count => _data.Count;

        public bool ContainsKey(string key)
        {
            return _data.ContainsKey(key);
        }

        public bool TryGet<T>(string key, out T value) where T : struct
        {
            if (_data.TryGetValue(key, out object stored) && stored is T typed)
            {
                value = typed;
                return true;
            }

            value = default;
            return false;
        }

        public bool TryGet(string key, out object value)
        {
            return _data.TryGetValue(key, out value);
        }

        public void Set<T>(string key, T value) where T : struct
        {
            if (_data.TryGetValue(key, out object stored)
                && stored != null
                && stored.GetType() == typeof(T))
            {
                Unsafe.Unbox<T>(stored) = value;
                return;
            }

            _data[key] = value;
        }

        public void Set(string key, object value)
        {
            _data[key] = value;
        }

        public bool TryAdd<T>(string key, T value) where T : struct
        {
            if (_data.ContainsKey(key))
            {
                return false;
            }

            _data.Add(key, value);
            return true;
        }

        public bool TryAdd(string key, object value)
        {
            return _data.TryAdd(key, value);
        }

        public void Add<T>(string key, T value) where T : struct
        {
            if (_data.ContainsKey(key))
            {
                throw new ArgumentException($"An item with the same key has already been added. Key: {key}.", nameof(key));
            }

            _data.Add(key, value);
        }

        public void Add(string key, object value)
        {
            _data.Add(key, value);
        }

        public bool Remove(string key)
        {
            return _data.Remove(key);
        }

        public void Clear()
        {
            _data.Clear();
        }

        public Dictionary<string, object>.Enumerator GetEnumerator()
        {
            return _data.GetEnumerator();
        }

        IEnumerator<KeyValuePair<string, object>> IEnumerable<KeyValuePair<string, object>>.GetEnumerator()
        {
            return GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}
