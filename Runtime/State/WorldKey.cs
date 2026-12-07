using System;
using System.Runtime.CompilerServices;
using Unity.Collections.LowLevel.Unsafe;

namespace UniHTN
{
    /// <summary>
    /// | Tag(6b) | Index(10b) | DataType(8b) |
    /// </summary>
    public readonly struct WorldKey : IEquatable<WorldKey>
    {
        public readonly uint key;

        public int Tag
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (int)((key >> 18) & 0x3F);
        }

        public int Index
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (int)((key >> 8) & 0x3FF);
        }

        public EDataType Type
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (EDataType)(key & 0xFF);
        }

        /// <summary>
        /// 仅高 3B 有效。
        /// </summary>
        public WorldKey(ulong condition)
        {
            key = (uint)(condition >> 40);
        }

        /// <summary>
        /// 仅低 3B 有效。
        /// </summary>
        public WorldKey(uint key)
        {
            this.key = key & 0xFFFFFFu;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static implicit operator WorldKey(uint key) => new WorldKey(key);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static implicit operator WorldKey(ulong condition) => new WorldKey(condition);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static implicit operator WorldKey(Enum value) => FromEnum(value);
        
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static WorldKey FromEnum<TEnum>(TEnum value) where TEnum : Enum
        {
            if (Enum.GetUnderlyingType(typeof(TEnum)) != typeof(uint))
            {
                throw new ArgumentException($"Enum {typeof(TEnum).Name} underlying type must be uint.");
            }

            return new WorldKey(UnsafeUtility.As<TEnum, uint>(ref value));
        }

        public bool Equals(WorldKey other)
        {
            return key == other.key;
        }

        public override bool Equals(object obj)
        {
            return obj is WorldKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            return (int)key;
        }
    }
}
