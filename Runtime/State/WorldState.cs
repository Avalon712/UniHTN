using System;
using System.Collections.Generic;
using Unity.Collections.LowLevel.Unsafe;

namespace UniHTN
{
    public sealed class WorldState
    {
        private readonly Dictionary<WorldKey, int> _states = new();

        public bool TryGet<T>(WorldKey key, out T value) where T : unmanaged
        {
            static EDataType TypeOf()
            {
                if (typeof(T) == typeof(bool)) return EDataType.Bool;
                if (typeof(T) == typeof(int)) return EDataType.Int;
                if (typeof(T) == typeof(uint)) return EDataType.UInt;
                if (typeof(T) == typeof(float)) return EDataType.Float;
                if (typeof(T) == typeof(short)) return EDataType.Short;
                if (typeof(T) == typeof(ushort)) return EDataType.UShort;
                if (typeof(T) == typeof(byte)) return EDataType.Byte;
                return (EDataType)byte.MaxValue;
            }
            
            value = default;
            EDataType requireType = TypeOf();
            if (requireType != key.Type || !_states.TryGetValue(key, out int raw))
            {
                return false;
            }

            switch (requireType)
            {
                case EDataType.Bool:
                {
                    bool v = raw != 0;
                    value = UnsafeUtility.As<bool, T>(ref v);
                    break;
                }
                case EDataType.Float:
                {
                    float v = BitConverter.Int32BitsToSingle(raw);
                    value = UnsafeUtility.As<float, T>(ref v);
                    break;
                }
                case EDataType.Int:
                case EDataType.UInt:
                case EDataType.Short:
                case EDataType.UShort:
                case EDataType.Byte:
                    value = UnsafeUtility.As<int, T>(ref raw);
                    break;
                default:
                    return false;
            }
            return true;
        }
        
        public bool TrySet(WorldKey key, int value)
        {
            if (key.Type != EDataType.Int) return false;
            _states[key] = value;
            return true;
        }

        public bool TrySet(WorldKey key, bool value)
        {
            if (key.Type != EDataType.Bool) return false;
            _states[key] = value ? 1 : 0;
            return true;
        }

        public bool TrySet(WorldKey key, uint value)
        {
            if (key.Type != EDataType.UInt) return false;
            _states[key] = (int)value;
            return true;
        }

        public bool TrySet(WorldKey key, float value)
        {
            if (key.Type != EDataType.Float) return false;
            _states[key] = BitConverter.SingleToInt32Bits(value);
            return true;
        }

        public bool TrySet(WorldKey key, short value)
        {
            if (key.Type != EDataType.Short) return false;
            _states[key] = value;
            return true;
        }

        public bool TrySet(WorldKey key, ushort value)
        {
            if (key.Type != EDataType.UShort) return false;
            _states[key] = value;
            return true;
        }

        public bool TrySet(WorldKey key, byte value)
        {
            if (key.Type != EDataType.Byte) return false;
            _states[key] = value;
            return true;
        }

        public bool GetState(Condition condition)
        {
            if (!_states.TryGetValue(new WorldKey(condition.condition), out int value)) return false;
            return condition.SatisfyRaw(value);
        }

        public bool Satisfy(Condition condition)
        {
            return _states.TryGetValue(new WorldKey(condition.condition), out int value) && condition.SatisfyRaw(value);
        }

        internal bool TryRawGet(WorldKey key, out int value)
        {
            return _states.TryGetValue(key, out value);
        }

        internal void RawSet(WorldKey key, int value)
        {
            _states[key] = value;
        }

        internal bool Remove(WorldKey key)
        {
            return _states.Remove(key);
        }

        internal void Clear()
        {
            _states.Clear();
        }

        /// <summary>编辑器调试：枚举当前全部原始状态项。</summary>
        internal void CopyTo(List<KeyValuePair<WorldKey, int>> dst)
        {
            dst?.Clear();
            if (dst == null)
            {
                return;
            }

            foreach (KeyValuePair<WorldKey, int> pair in _states)
            {
                dst.Add(pair);
            }
        }

        internal void ApplyEffect(Effect effect)
        {
            effect.Apply(this);
        }

        /// <summary>
        /// 将当前状态拷贝到目标状态中
        /// </summary>
        public void CopyTo(WorldState target)
        {
            target._states.Clear();
            foreach (KeyValuePair<WorldKey, int> pair in _states)
            {
                target._states.Add(pair.Key, pair.Value);
            }
        }
    }
}
