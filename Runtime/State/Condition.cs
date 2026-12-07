using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace UniHTN
{
    /// <summary>
    /// | WorldKey(3B) | Operator(1B) | Data(4B) |
    /// </summary>
    public readonly struct Condition : IEquatable<Condition>
    {
        public readonly ulong condition;

        public uint WorldKey
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (uint)(condition >> 40);
        }
        
        public EDataType Type
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (EDataType)((condition >> 40) & 0xFF);
        }

        public EOperator Operator
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (EOperator)((condition >> 32) & 0xFF);
        }

        public uint RawData
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (uint)condition;
        }

        public Condition(ulong condition)
        {
            this.condition = condition;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static implicit operator Condition(ulong condition) => new Condition(condition);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong Pack(uint worldKey, EOperator op, int rawData)
        {
            return ((ulong)(worldKey & 0xFFFFFFu) << 40) | ((ulong)(byte)op << 32) | (uint)rawData;
        }

        public static ulong PackBool(uint worldKey, EOperator op, bool value)
        {
            return Pack(worldKey, op, value ? 1 : 0);
        }

        public static ulong PackInt(uint worldKey, EOperator op, int value)
        {
            return Pack(worldKey, op, value);
        }

        public static ulong PackUInt(uint worldKey, EOperator op, uint value)
        {
            return Pack(worldKey, op, (int)value);
        }

        public static ulong PackFloat(uint worldKey, EOperator op, float value)
        {
            return Pack(worldKey, op, BitConverter.SingleToInt32Bits(value));
        }

        public static ulong PackShort(uint worldKey, EOperator op, short value)
        {
            return Pack(worldKey, op, (ushort)value);
        }

        public static ulong PackUShort(uint worldKey, EOperator op, ushort value)
        {
            return Pack(worldKey, op, value);
        }

        public static ulong PackByte(uint worldKey, EOperator op, byte value)
        {
            return Pack(worldKey, op, value);
        }

        public static string OperatorSymbol(EOperator op)
        {
            switch (op)
            {
                case EOperator.Equal: return "==";
                case EOperator.NotEqual: return "!=";
                case EOperator.Less: return "<";
                case EOperator.LessOrEqual: return "<=";
                case EOperator.Greater: return ">";
                case EOperator.GreaterOrEqual: return ">=";
                default: return op.ToString();
            }
        }

        public string FormatData()
        {
            switch (Type)
            {
                case EDataType.Bool:
                    return (RawData & 0xFFu) != 0 ? "true" : "false";
                case EDataType.Int:
                    return ((int)RawData).ToString();
                case EDataType.UInt:
                    return RawData.ToString();
                case EDataType.Float:
                    return BitConverter.Int32BitsToSingle((int)RawData).ToString("G");
                case EDataType.Short:
                    return ((short)RawData).ToString();
                case EDataType.UShort:
                    return ((ushort)RawData).ToString();
                case EDataType.Byte:
                    return ((byte)RawData).ToString();
                default:
                    return RawData.ToString();
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Satisfy(float data)
        {
            if (Type != EDataType.Float)
            {
                return false;
            }

            float expected = BitConverter.Int32BitsToSingle((int)(uint)condition);
            return Compare(data, expected, Operator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Satisfy(bool data)
        {
            if (Type != EDataType.Bool)
            {
                return false;
            }

            bool expected = ((uint)condition & 0xFFu) != 0;
            return Compare(data, expected, Operator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Satisfy(byte data)
        {
            if (Type != EDataType.Byte)
            {
                return false;
            }

            byte expected = (byte)condition;
            return Compare(data, expected, Operator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Satisfy(int data)
        {
            if (Type != EDataType.Int)
            {
                return false;
            }

            int expected = (int)(uint)condition;
            return Compare(data, expected, Operator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Satisfy(uint data)
        {
            if (Type != EDataType.UInt)
            {
                return false;
            }

            uint expected = (uint)condition;
            return Compare(data, expected, Operator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Satisfy(short data)
        {
            if (Type != EDataType.Short)
            {
                return false;
            }

            short expected = (short)condition;
            return Compare(data, expected, Operator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Satisfy(ushort data)
        {
            if (Type != EDataType.UShort)
            {
                return false;
            }

            ushort expected = (ushort)condition;
            return Compare(data, expected, Operator);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool SatisfyRaw(int data)
        {
            switch (Type)
            {
                case EDataType.Bool:
                    return Satisfy(data != 0);
                case EDataType.Int:
                    return Satisfy(data);
                case EDataType.UInt:
                    return Satisfy((uint)data);
                case EDataType.Float:
                    return Satisfy(BitConverter.Int32BitsToSingle(data));
                case EDataType.Short:
                    return Satisfy((short)data);
                case EDataType.UShort:
                    return Satisfy((ushort)data);
                case EDataType.Byte:
                    return Satisfy((byte)data);
                default:
                    return false;
            }
        }

        /// <summary>
        /// 返回一个经 SatisfyRaw 解释后不满足当前条件的 int。
        /// </summary>
        public int GetUnsatisfiedValue()
        {
            int candidate = BuildUnsatisfiedValue();
            if (!SatisfyRaw(candidate))
            {
                return candidate;
            }

            if (!SatisfyRaw(0)) return 0;
            if (!SatisfyRaw(1)) return 1;
            if (!SatisfyRaw(-1)) return -1;
            if (!SatisfyRaw(int.MaxValue)) return int.MaxValue;
            if (!SatisfyRaw(int.MinValue)) return int.MinValue;

            int nan = BitConverter.SingleToInt32Bits(float.NaN);
            if (!SatisfyRaw(nan)) return nan;

            return candidate;
        }

        private int BuildUnsatisfiedValue()
        {
            switch (Type)
            {
                case EDataType.Bool:
                    return UnsatisfiedBool();
                case EDataType.Int:
                    return UnsatisfiedInt((int)(uint)condition, Operator);
                case EDataType.UInt:
                    return (int)UnsatisfiedUInt((uint)condition, Operator);
                case EDataType.Float:
                    return BitConverter.SingleToInt32Bits(UnsatisfiedFloat(BitConverter.Int32BitsToSingle((int)(uint)condition), Operator));
                case EDataType.Short:
                    return UnsatisfiedShort((short)condition, Operator);
                case EDataType.UShort:
                    return UnsatisfiedUShort((ushort)condition, Operator);
                case EDataType.Byte:
                    return UnsatisfiedByte((byte)condition, Operator);
                default:
                    return 0;
            }
        }

        private int UnsatisfiedBool()
        {
            bool expected = ((uint)condition & 0xFFu) != 0;
            switch (Operator)
            {
                case EOperator.Equal:
                    return expected ? 0 : 1;
                case EOperator.NotEqual:
                    return expected ? 1 : 0;
                default:
                    return 0;
            }
        }

        private static int UnsatisfiedInt(int expected, EOperator op)
        {
            switch (op)
            {
                case EOperator.Equal:
                    return expected == 0 ? 1 : 0;
                case EOperator.NotEqual:
                    return expected;
                case EOperator.Less:
                    return expected;
                case EOperator.LessOrEqual:
                    return expected < int.MaxValue ? expected + 1 : expected;
                case EOperator.Greater:
                    return expected;
                case EOperator.GreaterOrEqual:
                    return expected > int.MinValue ? expected - 1 : expected;
                default:
                    return expected;
            }
        }

        private static uint UnsatisfiedUInt(uint expected, EOperator op)
        {
            switch (op)
            {
                case EOperator.Equal:
                    return expected == 0u ? 1u : 0u;
                case EOperator.NotEqual:
                    return expected;
                case EOperator.Less:
                    return expected;
                case EOperator.LessOrEqual:
                    return expected < uint.MaxValue ? expected + 1u : expected;
                case EOperator.Greater:
                    return expected;
                case EOperator.GreaterOrEqual:
                    return expected > uint.MinValue ? expected - 1u : expected;
                default:
                    return expected;
            }
        }

        private static short UnsatisfiedShort(short expected, EOperator op)
        {
            switch (op)
            {
                case EOperator.Equal:
                    return expected == 0 ? (short)1 : (short)0;
                case EOperator.NotEqual:
                    return expected;
                case EOperator.Less:
                    return expected;
                case EOperator.LessOrEqual:
                    return expected < short.MaxValue ? (short)(expected + 1) : expected;
                case EOperator.Greater:
                    return expected;
                case EOperator.GreaterOrEqual:
                    return expected > short.MinValue ? (short)(expected - 1) : expected;
                default:
                    return expected;
            }
        }

        private static ushort UnsatisfiedUShort(ushort expected, EOperator op)
        {
            switch (op)
            {
                case EOperator.Equal:
                    return expected == 0 ? (ushort)1 : (ushort)0;
                case EOperator.NotEqual:
                    return expected;
                case EOperator.Less:
                    return expected;
                case EOperator.LessOrEqual:
                    return expected < ushort.MaxValue ? (ushort)(expected + 1) : expected;
                case EOperator.Greater:
                    return expected;
                case EOperator.GreaterOrEqual:
                    return expected > ushort.MinValue ? (ushort)(expected - 1) : expected;
                default:
                    return expected;
            }
        }

        private static byte UnsatisfiedByte(byte expected, EOperator op)
        {
            switch (op)
            {
                case EOperator.Equal:
                    return expected == 0 ? (byte)1 : (byte)0;
                case EOperator.NotEqual:
                    return expected;
                case EOperator.Less:
                    return expected;
                case EOperator.LessOrEqual:
                    return expected < byte.MaxValue ? (byte)(expected + 1) : expected;
                case EOperator.Greater:
                    return expected;
                case EOperator.GreaterOrEqual:
                    return expected > byte.MinValue ? (byte)(expected - 1) : expected;
                default:
                    return expected;
            }
        }

        private static float UnsatisfiedFloat(float expected, EOperator op)
        {
            switch (op)
            {
                case EOperator.Equal:
                    return Mathf.Approximately(0f, expected) ? 1f : 0f;
                case EOperator.NotEqual:
                    return expected;
                case EOperator.Less:
                    return expected;
                case EOperator.LessOrEqual:
                    return expected < float.PositiveInfinity ? float.PositiveInfinity : float.NaN;
                case EOperator.Greater:
                    return expected;
                case EOperator.GreaterOrEqual:
                    return expected > float.NegativeInfinity ? float.NegativeInfinity : float.NaN;
                default:
                    return 0f;
            }
        }

        public bool Equals(Condition other)
        {
            return condition == other.condition;
        }

        public override bool Equals(object obj)
        {
            return obj is Condition other && Equals(other);
        }

        public override int GetHashCode()
        {
            return condition.GetHashCode();
        }

        public override string ToString()
        {
            return $"{Type} {OperatorSymbol(Operator)} {FormatData()}";
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Compare(float left, float right, EOperator op)
        {
            switch (op)
            {
                case EOperator.Equal: return Mathf.Approximately(left, right);
                case EOperator.NotEqual: return !Mathf.Approximately(left, right);
                case EOperator.Less: return left < right;
                case EOperator.LessOrEqual: return left <= right;
                case EOperator.Greater: return left > right;
                case EOperator.GreaterOrEqual: return left >= right;
                default: return false;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Compare(bool left, bool right, EOperator op)
        {
            switch (op)
            {
                case EOperator.Equal: return left == right;
                case EOperator.NotEqual: return left != right;
                default: return false;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Compare(byte left, byte right, EOperator op)
        {
            switch (op)
            {
                case EOperator.Equal: return left == right;
                case EOperator.NotEqual: return left != right;
                case EOperator.Less: return left < right;
                case EOperator.LessOrEqual: return left <= right;
                case EOperator.Greater: return left > right;
                case EOperator.GreaterOrEqual: return left >= right;
                default: return false;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Compare(int left, int right, EOperator op)
        {
            switch (op)
            {
                case EOperator.Equal: return left == right;
                case EOperator.NotEqual: return left != right;
                case EOperator.Less: return left < right;
                case EOperator.LessOrEqual: return left <= right;
                case EOperator.Greater: return left > right;
                case EOperator.GreaterOrEqual: return left >= right;
                default: return false;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Compare(uint left, uint right, EOperator op)
        {
            switch (op)
            {
                case EOperator.Equal: return left == right;
                case EOperator.NotEqual: return left != right;
                case EOperator.Less: return left < right;
                case EOperator.LessOrEqual: return left <= right;
                case EOperator.Greater: return left > right;
                case EOperator.GreaterOrEqual: return left >= right;
                default: return false;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Compare(short left, short right, EOperator op)
        {
            switch (op)
            {
                case EOperator.Equal: return left == right;
                case EOperator.NotEqual: return left != right;
                case EOperator.Less: return left < right;
                case EOperator.LessOrEqual: return left <= right;
                case EOperator.Greater: return left > right;
                case EOperator.GreaterOrEqual: return left >= right;
                default: return false;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Compare(ushort left, ushort right, EOperator op)
        {
            switch (op)
            {
                case EOperator.Equal: return left == right;
                case EOperator.NotEqual: return left != right;
                case EOperator.Less: return left < right;
                case EOperator.LessOrEqual: return left <= right;
                case EOperator.Greater: return left > right;
                case EOperator.GreaterOrEqual: return left >= right;
                default: return false;
            }
        }
    }
}
