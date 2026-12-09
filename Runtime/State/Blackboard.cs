using System;
using System.Collections;
using System.Collections.Generic;

namespace UniHTN
{
    /// <summary>
    /// string key，object value。值类型写入时装箱，读取时按 T 拆箱。
    /// </summary>
    public sealed class Blackboard : IEnumerable<KeyValuePair<string, object>>
    {
        private readonly Dictionary<string, object> _data = new Dictionary<string, object>(4);

        public int Count => _data.Count;

        public bool ContainsKey(string key)
        {
            return _data.ContainsKey(key);
        }

        public bool TryGet<T>(string key, out T value)
        {
            if (!_data.TryGetValue(key, out object stored))
            {
                value = default;
                return false;
            }

            if (stored is null)
            {
                value = default;
                return default(T) is null;
            }

            if (stored is T typed)
            {
                value = typed;
                return true;
            }

            value = default;
            return false;
        }

        public void Set<T>(string key, T value)
        {
            _data[key] = value;
        }

        public bool TryAdd<T>(string key, T value)
        {
            return _data.TryAdd(key, value);
        }

        public void Add<T>(string key, T value)
        {
            if (!_data.TryAdd(key, value))
            {
                throw new ArgumentException($"An item with the same key has already been added. Key: {key}.", nameof(key));
            }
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
