using System;

namespace UniHTN
{
    [Serializable]
    internal sealed class Effect
    {
        public uint worldKey;
        public EEffectType type;
        public int effect;

        public void Apply(WorldState world)
        {
            if (type == EEffectType.Custom) return;

            WorldKey key = worldKey;

            if (type == EEffectType.Set || type == EEffectType.Unsatisfy)
            {
                world.RawSet(key, effect);
                return;
            }

            world.TryRawGet(key, out int old);

            if (type == EEffectType.Invert)
            {
                world.RawSet(key, old != 0 ? 0 : 1);
                return;
            }

            if (!TryApply(key.Type, old, effect, type, out int next))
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
