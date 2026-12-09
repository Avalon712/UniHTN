using System;
using System.Runtime.CompilerServices;

namespace UniHTN
{
    /// <summary>
    /// | WorldKey(3B) | Type(1B) | Effect(4B) |
    /// 只在栈上使用；序列化形态是 <c>List&lt;ulong&gt;</c>。
    /// </summary>
    public readonly ref struct Effect
    {
        public readonly ulong value;

        public uint WorldKey
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (uint)(value >> 40);
        }

        public EEffectType Type
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (EEffectType)(byte)(value >> 32);
        }

        /// <summary>Effect 操作数，4 字节原样保存。</summary>
        public int Raw
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (int)value;
        }

        public Effect(ulong value)
        {
            this.value = value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static implicit operator Effect(ulong value) => new Effect(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static implicit operator ulong(Effect effect) => effect.value;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong Pack(uint worldKey, EEffectType type, int raw)
        {
            return ((ulong)(worldKey & 0xFFFFFFu) << 40) | ((ulong)(byte)type << 32) | (uint)raw;
        }

        public void Apply(WorldState world)
        {
            if (Type == EEffectType.Custom)
            {
                return;
            }

            WorldKey key = WorldKey;

            if (Type == EEffectType.Set || Type == EEffectType.Unsatisfy)
            {
                world.RawSet(key, Raw);
                return;
            }

            world.TryRawGet(key, out int old);

            if (Type == EEffectType.Invert)
            {
                world.RawSet(key, old != 0 ? 0 : 1);
                return;
            }

            if (!TryApply(key.Type, old, Raw, Type, out int next))
            {
                return;
            }

            world.RawSet(key, next);
        }

        private static bool TryApply(EDataType dataType, int old, int operand, EEffectType type, out int next)
        {
            next = old;
            switch (dataType)
            {
                case EDataType.Bool:
                    return TryApplyInt(old != 0 ? 1 : 0, operand != 0 ? 1 : 0, type, out next);
                case EDataType.Int:
                    return TryApplyInt(old, operand, type, out next);
                case EDataType.UInt:
                    return TryApplyUInt((uint)old, (uint)operand, type, out next);
                case EDataType.Float:
                    return TryApplyFloat(
                        BitConverter.Int32BitsToSingle(old),
                        BitConverter.Int32BitsToSingle(operand),
                        type,
                        out next);
                case EDataType.Short:
                    return TryApplyInt((short)old, (short)operand, type, out next);
                case EDataType.UShort:
                    return TryApplyUInt((ushort)old, (ushort)operand, type, out next);
                case EDataType.Byte:
                    return TryApplyUInt((byte)old, (byte)operand, type, out next);
                default:
                    return false;
            }
        }

        private static bool TryApplyInt(int old, int operand, EEffectType type, out int next)
        {
            next = old;
            switch (type)
            {
                case EEffectType.Add:
                    next = old + operand;
                    return true;
                case EEffectType.Subtract:
                    next = old - operand;
                    return true;
                case EEffectType.Multiply:
                    next = old * operand;
                    return true;
                case EEffectType.Divide:
                    if (operand == 0) return false;
                    next = old / operand;
                    return true;
                case EEffectType.Modulo:
                    if (operand == 0) return false;
                    next = old % operand;
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryApplyUInt(uint old, uint operand, EEffectType type, out int next)
        {
            next = (int)old;
            switch (type)
            {
                case EEffectType.Add:
                    next = (int)(old + operand);
                    return true;
                case EEffectType.Subtract:
                    next = (int)(old - operand);
                    return true;
                case EEffectType.Multiply:
                    next = (int)(old * operand);
                    return true;
                case EEffectType.Divide:
                    if (operand == 0) return false;
                    next = (int)(old / operand);
                    return true;
                case EEffectType.Modulo:
                    if (operand == 0) return false;
                    next = (int)(old % operand);
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryApplyFloat(float old, float operand, EEffectType type, out int next)
        {
            next = BitConverter.SingleToInt32Bits(old);
            float result;
            switch (type)
            {
                case EEffectType.Add:
                    result = old + operand;
                    break;
                case EEffectType.Subtract:
                    result = old - operand;
                    break;
                case EEffectType.Multiply:
                    result = old * operand;
                    break;
                case EEffectType.Divide:
                    if (operand == 0f) return false;
                    result = old / operand;
                    break;
                case EEffectType.Modulo:
                    if (operand == 0f) return false;
                    result = old % operand;
                    break;
                default:
                    return false;
            }

            next = BitConverter.SingleToInt32Bits(result);
            return true;
        }
    }
}
