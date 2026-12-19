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

        public bool Has(string key)
        {
            CheckKey(key);
            return _data.ContainsKey(key);
        }

        public bool TryGet<T>(string key, out T value) where T : struct
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                value = default;
                return false;
            }

            if (_data.TryGetValue(key, out object stored) && stored is T typed)
            {
                value = typed;
                return true;
            }
            value = default;
            return false;
        }
        
        
        /// <summary>
        /// 如果当前不存在这个对象则直接将目标值先写入字典中，然后返回内部对象的结构体的引用；如果已经存在，则会检查类型，类型一致时返回内部
        /// 对象的引用，不一致会抛出异常。这种方式性能更高，对结构的的修改会直接内部的数据
        /// </summary>
        /// <param name="key"></param>
        /// <param name="value"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public ref T Get<T>(string key, ref T value) where T : struct
        {
            CheckKey(key);
            if (!_data.TryGetValue(key, out object stored))
            {
                _data[key] = value;
                stored = _data[key];
            }
            else if (stored is not T)
            {
                throw new TypeAccessException($"stored type is {Describe(stored)}, but required type is {typeof(T).FullName}");
            }

            return ref Unsafe.Unbox<T>(stored);
        }
        
        /// <summary>
        /// 如果当前不存在这个对象则直接将默认值先写入字典中，然后返回内部对象的结构体的引用；已经有对象则会判断类型，类型不一致会抛出异常。这种方式性能更高，
        /// 对结构的的修改会直接内部的数据
        /// </summary>
        /// <param name="key"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public ref T Get<T>(string key) where T : struct
        {
            CheckKey(key);
            if (!_data.TryGetValue(key, out object stored))
            {
                _data[key] = default(T);
                stored = _data[key];
            }
            else if (stored is not T)
            {
                throw new TypeAccessException($"stored type is {Describe(stored)}, but required type is {typeof(T).FullName}");
            }

            return ref Unsafe.Unbox<T>(stored);
        }
        
        
        /// <summary>
        /// 如果当前不存在这个对象则直接将目标值先写入字典中，如果已经存在时，如果类型一致则会在不装箱的情况下更新值，类型不一致抛出异常。这种方式性能更高，
        /// </summary>
        /// <param name="key"></param>
        /// <param name="value"></param>
        /// <typeparam name="T"></typeparam>
        public void Set<T>(string key, T value) where T : struct
        {
            CheckKey(key);
            if (!_data.TryGetValue(key, out object stored))
            {
                _data[key] = value;
            }
            else if (stored is T)
            {
                Unsafe.Unbox<T>(stored) = value;
            }
            else
            {
                throw new TypeAccessException($"stored type is {Describe(stored)}, but required type is {typeof(T).FullName}");
            }
        }
        
        
        public bool TryGetRef<T>(string key, out T value) where T : class
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                value = null;
                return false;
            }

            if (_data.TryGetValue(key, out object stored) && stored is T typed)
            {
                value = typed;
                return true;
            }
            value = null;
            return false;
        }

        /// <summary>
        /// 更新内部引用，如果当前已经存在一个值，则会判断类型，如果类型一致则允许更新，不一致则
        /// 不会更新。如果不存在也会直接更新。
        /// </summary>
        /// <param name="key"></param>
        /// <param name="value"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public bool TrySetRef<T>(string key, T value) where T : class
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return false;
            }

            if (!_data.TryGetValue(key, out object stored))
            {
                _data[key] = value;
                return true;
            }

            if (stored is T)
            {
                _data[key] = value;
                return true;
            }
            
            return false;
        }
        
        /// <summary>
        /// 不进行任何类型检查直接添加（不推荐）
        /// </summary>
        /// <param name="key"></param>
        /// <param name="value"></param>
        /// <typeparam name="T"></typeparam>
        public void SetRef<T>(string key, T value) where T : class
        {
            CheckKey(key);
            _data[key] = value;
        }
        

        public bool Delete(string key)
        {
            CheckKey(key);
            return _data.Remove(key);
        }

        private static void CheckKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException("Key cannot be null, empty, or whitespace.", nameof(key));
            }
        }

        private static string Describe(object stored)
        {
            return stored == null ? "null" : stored.GetType().FullName;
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
