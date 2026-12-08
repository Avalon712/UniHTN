using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// Method 成立性静态检测：沿 tasks 顺序维护抽象约束，发现与后续 precondition 矛盾的死锁。
    /// 纯数据入出，可在后台线程运行（勿在工作线程碰 Unity API）。
    /// </summary>
    public static class MethodValidityAnalyzer
    {
        private const double Eps = 1e-12;

        public sealed class Issue
        {
            public string CompoundName;
            public string MethodName;
            public int MethodIndex;
            public string TaskName;
            public int TaskIndex;
            public string Message;
        }

        public sealed class Snapshot
        {
            public readonly List<CompoundSnap> Compounds = new List<CompoundSnap>();
        }

        public sealed class CompoundSnap
        {
            public string Name;
            public readonly List<MethodSnap> Methods = new List<MethodSnap>();
        }

        public sealed class MethodSnap
        {
            public string Name;
            public int Index;
            public readonly List<CondSnap> Preconditions = new List<CondSnap>();
            public readonly List<TaskSnap> Tasks = new List<TaskSnap>();
        }

        public sealed class TaskSnap
        {
            public string Name;
            public bool IsCompound;
            /// <summary>指向 <see cref="Snapshot.Compounds"/> 下标；仅 <see cref="IsCompound"/> 时有效。</summary>
            public int CompoundIndex = -1;
            public readonly List<CondSnap> Preconditions = new List<CondSnap>();
            public readonly List<EffectSnap> Effects = new List<EffectSnap>();
        }

        public sealed class CondSnap
        {
            public uint WorldKey;
            public string KeyDisplay;
            public EDataType DataType;
            public EOperator Operator;
            public double NumericValue;
            public bool BoolValue;
            public string Brief;
        }

        public sealed class EffectSnap
        {
            public uint WorldKey;
            public string KeyDisplay;
            public EDataType DataType;
            public EEffectType Type;
            public double NumericOperand;
            public bool BoolOperand;
        }

        /// <summary>主线程调用：从 Domain 收集可跨线程分析的快照。</summary>
        public static Snapshot Capture(Domain domain)
        {
            var snap = new Snapshot();
            if (domain == null)
            {
                return snap;
            }

            List<BaseTask> tasks = DomainAssetService.CollectTasks(domain);
            var compoundIndex = new Dictionary<CompoundTask, int>();

            for (int i = 0; i < tasks.Count; i++)
            {
                if (tasks[i] is not CompoundTask compound || compound.methods == null)
                {
                    continue;
                }

                compoundIndex[compound] = snap.Compounds.Count;
                snap.Compounds.Add(new CompoundSnap { Name = compound.name });
            }

            foreach (KeyValuePair<CompoundTask, int> kv in compoundIndex)
            {
                CompoundTask compound = kv.Key;
                CompoundSnap cSnap = snap.Compounds[kv.Value];
                for (int m = 0; m < compound.methods.Count; m++)
                {
                    ExecuteMethod method = compound.methods[m];
                    if (method == null)
                    {
                        continue;
                    }

                    var mSnap = new MethodSnap
                    {
                        Name = string.IsNullOrEmpty(method.name) ? $"Method{m}" : method.name,
                        Index = m
                    };
                    AddConditions(method.preconditions, mSnap.Preconditions);

                    if (method.tasks != null)
                    {
                        for (int t = 0; t < method.tasks.Count; t++)
                        {
                            BaseTask sub = method.tasks[t];
                            if (sub == null)
                            {
                                continue;
                            }

                            if (sub is PrimitiveTask primitive)
                            {
                                var tSnap = new TaskSnap { Name = primitive.name };
                                AddConditions(primitive.preconditions, tSnap.Preconditions);
                                AddEffects(primitive.effects, tSnap.Effects);
                                mSnap.Tasks.Add(tSnap);
                                continue;
                            }

                            if (sub is CompoundTask nested &&
                                compoundIndex.TryGetValue(nested, out int nestedIndex))
                            {
                                mSnap.Tasks.Add(new TaskSnap
                                {
                                    Name = nested.name,
                                    IsCompound = true,
                                    CompoundIndex = nestedIndex
                                });
                                continue;
                            }

                            mSnap.Tasks.Add(new TaskSnap { Name = sub.name + " (unsupported)" });
                        }
                    }

                    cSnap.Methods.Add(mSnap);
                }
            }

            return snap;
        }

        public static List<Issue> Analyze(Snapshot snapshot)
        {
            var issues = new List<Issue>();
            if (snapshot?.Compounds == null)
            {
                return issues;
            }

            for (int c = 0; c < snapshot.Compounds.Count; c++)
            {
                CompoundSnap compound = snapshot.Compounds[c];
                for (int m = 0; m < compound.Methods.Count; m++)
                {
                    AnalyzeMethod(snapshot, compound.Name, compound.Methods[m], issues);
                }
            }

            return issues;
        }

        private static void AnalyzeMethod(
            Snapshot snapshot,
            string compoundName,
            MethodSnap method,
            List<Issue> issues)
        {
            if (method.Tasks == null || method.Tasks.Count == 0)
            {
                issues.Add(new Issue
                {
                    CompoundName = compoundName,
                    MethodName = method.Name,
                    MethodIndex = method.Index,
                    TaskName = null,
                    TaskIndex = -1,
                    Message = "Method has no tasks."
                });
                return;
            }

            var state = new AbstractState();
            if (!state.TryApplyConditions(method.Preconditions, out string methodConflict))
            {
                issues.Add(new Issue
                {
                    CompoundName = compoundName,
                    MethodName = method.Name,
                    MethodIndex = method.Index,
                    TaskName = null,
                    TaskIndex = -1,
                    Message = "Method preconditions are self-contradictory: " + methodConflict
                });
                return;
            }

            var expanding = new HashSet<int>();
            SimulateTasks(
                snapshot,
                method.Tasks,
                ref state,
                expanding,
                reportIssues: true,
                compoundName,
                method,
                issues);
        }

        /// <summary>
        /// 沿任务序列推进抽象状态。任一步确定失败则返回 false；
        /// <paramref name="reportIssues"/> 为真时写入 issues，并在首个失败处停止（避免级联噪声）。
        /// </summary>
        private static bool SimulateTasks(
            Snapshot snapshot,
            List<TaskSnap> tasks,
            ref AbstractState state,
            HashSet<int> expandingCompounds,
            bool reportIssues,
            string compoundName,
            MethodSnap method,
            List<Issue> issues)
        {
            if (tasks == null)
            {
                return true;
            }

            for (int t = 0; t < tasks.Count; t++)
            {
                TaskSnap task = tasks[t];
                if (task.IsCompound)
                {
                    if (!TryExpandCompound(
                            snapshot,
                            task.CompoundIndex,
                            state,
                            expandingCompounds,
                            out AbstractState joined,
                            out string expandFail))
                    {
                        if (reportIssues && issues != null)
                        {
                            issues.Add(new Issue
                            {
                                CompoundName = compoundName,
                                MethodName = method?.Name,
                                MethodIndex = method?.Index ?? -1,
                                TaskName = task.Name,
                                TaskIndex = t,
                                Message = expandFail
                                    ?? $"Compound '{task.Name}' can never be decomposed under prior method state."
                            });
                        }

                        return false;
                    }

                    state = joined;
                    continue;
                }

                if (task.Preconditions != null && task.Preconditions.Count > 0)
                {
                    var probe = state.Clone();
                    if (!probe.TryApplyConditions(task.Preconditions, out string conflict))
                    {
                        if (reportIssues && issues != null)
                        {
                            issues.Add(new Issue
                            {
                                CompoundName = compoundName,
                                MethodName = method?.Name,
                                MethodIndex = method?.Index ?? -1,
                                TaskName = task.Name,
                                TaskIndex = t,
                                Message =
                                    $"Task preconditions can never hold under prior method state: {conflict}"
                            });
                        }

                        return false;
                    }

                    state = probe;
                }

                state.ApplyEffects(task.Effects);
            }

            return true;
        }

        /// <summary>
        /// 对嵌套 Compound：尝试其所有 Method，成功路径的结束后状态做 Join（上近似，避免误报）。
        /// 全部 Method 不可行则失败。
        /// </summary>
        private static bool TryExpandCompound(
            Snapshot snapshot,
            int compoundIndex,
            AbstractState incoming,
            HashSet<int> expandingCompounds,
            out AbstractState joined,
            out string failReason)
        {
            joined = null;
            failReason = null;

            if (snapshot?.Compounds == null
                || compoundIndex < 0
                || compoundIndex >= snapshot.Compounds.Count)
            {
                failReason = "Compound reference is missing from snapshot.";
                return false;
            }

            if (!expandingCompounds.Add(compoundIndex))
            {
                failReason =
                    $"Compound '{snapshot.Compounds[compoundIndex].Name}' expansion is cyclic.";
                return false;
            }

            try
            {
                CompoundSnap compound = snapshot.Compounds[compoundIndex];
                if (compound.Methods == null || compound.Methods.Count == 0)
                {
                    failReason = $"Compound '{compound.Name}' has no methods.";
                    return false;
                }

                var successes = new List<AbstractState>();
                for (int m = 0; m < compound.Methods.Count; m++)
                {
                    MethodSnap method = compound.Methods[m];
                    AbstractState probe = incoming.Clone();
                    if (!probe.TryApplyConditions(method.Preconditions, out _))
                    {
                        continue;
                    }

                    if (method.Tasks == null || method.Tasks.Count == 0)
                    {
                        continue;
                    }

                    if (!SimulateTasks(
                            snapshot,
                            method.Tasks,
                            ref probe,
                            expandingCompounds,
                            reportIssues: false,
                            compound.Name,
                            method,
                            issues: null))
                    {
                        continue;
                    }

                    successes.Add(probe);
                }

                if (successes.Count == 0)
                {
                    failReason =
                        $"Compound '{compound.Name}' can never be decomposed under prior method state.";
                    return false;
                }

                joined = AbstractState.Join(successes);
                return true;
            }
            finally
            {
                expandingCompounds.Remove(compoundIndex);
            }
        }

        private static void AddConditions(List<ulong> packed, List<CondSnap> dst)
        {
            if (packed == null)
            {
                return;
            }

            for (int i = 0; i < packed.Count; i++)
            {
                Condition c = packed[i];
                uint key = c.WorldKey;
                EDataType type = c.Type;
                var snap = new CondSnap
                {
                    WorldKey = key,
                    KeyDisplay = WorldKeyLookup.GetDisplayName(key),
                    DataType = type,
                    Operator = c.Operator,
                    Brief = $"{WorldKeyLookup.GetDisplayName(key)} {Condition.OperatorSymbol(c.Operator)} {c.FormatData()}"
                };

                if (type == EDataType.Bool)
                {
                    snap.BoolValue = (c.RawData & 0xFFu) != 0;
                }
                else if (type == EDataType.Float)
                {
                    snap.NumericValue = BitConverter.Int32BitsToSingle((int)c.RawData);
                }
                else if (type == EDataType.UInt)
                {
                    snap.NumericValue = c.RawData;
                }
                else if (type == EDataType.UShort)
                {
                    snap.NumericValue = (ushort)c.RawData;
                }
                else if (type == EDataType.Byte)
                {
                    snap.NumericValue = (byte)c.RawData;
                }
                else if (type == EDataType.Short)
                {
                    snap.NumericValue = (short)c.RawData;
                }
                else
                {
                    snap.NumericValue = (int)c.RawData;
                }

                dst.Add(snap);
            }
        }

        private static void AddEffects(List<Effect> effects, List<EffectSnap> dst)
        {
            if (effects == null)
            {
                return;
            }

            for (int i = 0; i < effects.Count; i++)
            {
                Effect e = effects[i];
                if (e == null)
                {
                    continue;
                }

                uint key = e.worldKey;
                WorldKeyLookup.TryResolve(key, out _, out EDataType dataType);
                var snap = new EffectSnap
                {
                    WorldKey = key,
                    KeyDisplay = WorldKeyLookup.GetDisplayName(key),
                    DataType = dataType,
                    Type = e.type
                };

                if (dataType == EDataType.Bool)
                {
                    snap.BoolOperand = e.effect != 0;
                }
                else if (dataType == EDataType.Float)
                {
                    snap.NumericOperand = BitConverter.Int32BitsToSingle(e.effect);
                }
                else if (dataType == EDataType.UInt)
                {
                    snap.NumericOperand = unchecked((uint)e.effect);
                }
                else
                {
                    snap.NumericOperand = e.effect;
                }

                dst.Add(snap);
            }
        }

        private sealed class AbstractState
        {
            private readonly Dictionary<uint, KeyBound> _bounds = new Dictionary<uint, KeyBound>();

            public AbstractState Clone()
            {
                var copy = new AbstractState();
                foreach (KeyValuePair<uint, KeyBound> kv in _bounds)
                {
                    copy._bounds[kv.Key] = kv.Value.Clone();
                }

                return copy;
            }

            public static AbstractState Join(List<AbstractState> states)
            {
                if (states == null || states.Count == 0)
                {
                    return new AbstractState();
                }

                if (states.Count == 1)
                {
                    return states[0].Clone();
                }

                var keys = new HashSet<uint>();
                for (int i = 0; i < states.Count; i++)
                {
                    foreach (uint key in states[i]._bounds.Keys)
                    {
                        keys.Add(key);
                    }
                }

                var joined = new AbstractState();
                foreach (uint key in keys)
                {
                    KeyBound acc = null;
                    for (int i = 0; i < states.Count; i++)
                    {
                        if (!states[i]._bounds.TryGetValue(key, out KeyBound bound))
                        {
                            // 某路径未约束该 key → Join 为无约束
                            acc = null;
                            break;
                        }

                        acc = acc == null ? bound.Clone() : KeyBound.Join(acc, bound);
                    }

                    if (acc != null)
                    {
                        joined._bounds[key] = acc;
                    }
                }

                return joined;
            }

            public bool TryApplyConditions(List<CondSnap> conditions, out string conflict)
            {
                conflict = null;
                if (conditions == null)
                {
                    return true;
                }

                for (int i = 0; i < conditions.Count; i++)
                {
                    CondSnap cond = conditions[i];
                    if (!_bounds.TryGetValue(cond.WorldKey, out KeyBound bound))
                    {
                        bound = KeyBound.Unconstrained(cond.DataType);
                        _bounds[cond.WorldKey] = bound;
                    }

                    if (!bound.TryIntersect(cond, out string reason))
                    {
                        conflict = reason ?? cond.Brief;
                        return false;
                    }
                }

                return true;
            }

            public void ApplyEffects(List<EffectSnap> effects)
            {
                if (effects == null)
                {
                    return;
                }

                for (int i = 0; i < effects.Count; i++)
                {
                    EffectSnap fx = effects[i];
                    if (!_bounds.TryGetValue(fx.WorldKey, out KeyBound bound))
                    {
                        bound = KeyBound.Unconstrained(fx.DataType);
                        _bounds[fx.WorldKey] = bound;
                    }

                    bound.ApplyEffect(fx);
                }
            }
        }

        private sealed class KeyBound
        {
            public EDataType DataType;
            public bool Unknown;

            // numeric interval over double; exclusive endpoints when true
            public double Lo = double.NegativeInfinity;
            public double Hi = double.PositiveInfinity;
            public bool LoExclusive;
            public bool HiExclusive;

            // bool: -1 unknown, 0 false, 1 true (only when !Unknown and DataType Bool with equality-like info)
            public int BoolKnown = -1;

            public static KeyBound Unconstrained(EDataType type) => new KeyBound { DataType = type };

            public KeyBound Clone() => new KeyBound
            {
                DataType = DataType,
                Unknown = Unknown,
                Lo = Lo,
                Hi = Hi,
                LoExclusive = LoExclusive,
                HiExclusive = HiExclusive,
                BoolKnown = BoolKnown
            };

            public static KeyBound Join(KeyBound a, KeyBound b)
            {
                if (a == null)
                {
                    return b?.Clone();
                }

                if (b == null)
                {
                    return a.Clone();
                }

                var r = new KeyBound { DataType = a.DataType };
                if (a.Unknown || b.Unknown)
                {
                    r.Unknown = true;
                    r.BoolKnown = -1;
                    return r;
                }

                if (a.DataType == EDataType.Bool || b.DataType == EDataType.Bool)
                {
                    r.DataType = EDataType.Bool;
                    if (a.BoolKnown >= 0 && a.BoolKnown == b.BoolKnown)
                    {
                        r.BoolKnown = a.BoolKnown;
                        r.Lo = r.Hi = a.BoolKnown;
                    }
                    else
                    {
                        r.BoolKnown = -1;
                    }

                    return r;
                }

                // 区间并：凸包
                bool aLoNeg = double.IsNegativeInfinity(a.Lo);
                bool bLoNeg = double.IsNegativeInfinity(b.Lo);
                if (aLoNeg || bLoNeg)
                {
                    r.Lo = double.NegativeInfinity;
                    r.LoExclusive = false;
                }
                else if (a.Lo < b.Lo - Eps)
                {
                    r.Lo = a.Lo;
                    r.LoExclusive = a.LoExclusive;
                }
                else if (b.Lo < a.Lo - Eps)
                {
                    r.Lo = b.Lo;
                    r.LoExclusive = b.LoExclusive;
                }
                else
                {
                    r.Lo = a.Lo;
                    r.LoExclusive = a.LoExclusive && b.LoExclusive;
                }

                bool aHiPos = double.IsPositiveInfinity(a.Hi);
                bool bHiPos = double.IsPositiveInfinity(b.Hi);
                if (aHiPos || bHiPos)
                {
                    r.Hi = double.PositiveInfinity;
                    r.HiExclusive = false;
                }
                else if (a.Hi > b.Hi + Eps)
                {
                    r.Hi = a.Hi;
                    r.HiExclusive = a.HiExclusive;
                }
                else if (b.Hi > a.Hi + Eps)
                {
                    r.Hi = b.Hi;
                    r.HiExclusive = b.HiExclusive;
                }
                else
                {
                    r.Hi = a.Hi;
                    r.HiExclusive = a.HiExclusive && b.HiExclusive;
                }

                return r;
            }

            public bool TryIntersect(CondSnap cond, out string reason)
            {
                reason = null;

                // 假定条件成立：从 Unknown 收窄为该条件（可继续与同批后续条件求交）
                if (Unknown)
                {
                    Unknown = false;
                    BoolKnown = -1;
                    Lo = double.NegativeInfinity;
                    Hi = double.PositiveInfinity;
                    LoExclusive = HiExclusive = false;
                    DataType = cond.DataType;
                }

                if (cond.DataType == EDataType.Bool)
                {
                    DataType = EDataType.Bool;
                    return TryIntersectBool(cond, out reason);
                }

                DataType = cond.DataType;
                double v = cond.NumericValue;

                if (cond.Operator == EOperator.NotEqual)
                {
                    if (TryGetSingleton(out double known) && NumericallyEqual(known, v, cond.DataType))
                    {
                        reason = FormatConflict(cond);
                        return false;
                    }

                    // 非单点时不打孔，避免把可满足区间误判为空
                    return true;
                }

                switch (cond.Operator)
                {
                    case EOperator.Equal:
                        if (!ContainsPoint(v))
                        {
                            reason = FormatConflict(cond);
                            return false;
                        }

                        Lo = Hi = v;
                        LoExclusive = HiExclusive = false;
                        if (!IsIntervalNonEmpty())
                        {
                            reason = FormatConflict(cond);
                            return false;
                        }

                        return true;
                    case EOperator.Greater:
                        return TightenLower(v, exclusive: true, cond, out reason);
                    case EOperator.GreaterOrEqual:
                        return TightenLower(v, exclusive: false, cond, out reason);
                    case EOperator.Less:
                        return TightenUpper(v, exclusive: true, cond, out reason);
                    case EOperator.LessOrEqual:
                        return TightenUpper(v, exclusive: false, cond, out reason);
                    default:
                        return true;
                }
            }

            private bool TryIntersectBool(CondSnap cond, out string reason)
            {
                reason = null;
                bool expected = cond.BoolValue;
                switch (cond.Operator)
                {
                    case EOperator.Equal:
                        if (BoolKnown >= 0 && BoolKnown != (expected ? 1 : 0))
                        {
                            reason = FormatConflict(cond);
                            return false;
                        }

                        BoolKnown = expected ? 1 : 0;
                        Lo = Hi = BoolKnown;
                        LoExclusive = HiExclusive = false;
                        return true;
                    case EOperator.NotEqual:
                        if (BoolKnown >= 0 && BoolKnown == (expected ? 1 : 0))
                        {
                            reason = FormatConflict(cond);
                            return false;
                        }

                        if (BoolKnown < 0)
                        {
                            BoolKnown = expected ? 0 : 1;
                            Lo = Hi = BoolKnown;
                            LoExclusive = HiExclusive = false;
                        }

                        return true;
                    default:
                        // 对 bool 的 </> 不常见，视为未知不报错
                        Unknown = true;
                        BoolKnown = -1;
                        return true;
                }
            }

            private bool TightenLower(double v, bool exclusive, CondSnap cond, out string reason)
            {
                reason = null;
                if (v > Lo || (Approximately(v, Lo) && exclusive && !LoExclusive))
                {
                    Lo = v;
                    LoExclusive = exclusive;
                }
                else if (Approximately(v, Lo) && exclusive)
                {
                    LoExclusive = true;
                }

                if (!IsIntervalNonEmpty())
                {
                    reason = FormatConflict(cond);
                    return false;
                }

                return true;
            }

            private bool TightenUpper(double v, bool exclusive, CondSnap cond, out string reason)
            {
                reason = null;
                if (v < Hi || (Approximately(v, Hi) && exclusive && !HiExclusive))
                {
                    Hi = v;
                    HiExclusive = exclusive;
                }
                else if (Approximately(v, Hi) && exclusive)
                {
                    HiExclusive = true;
                }

                if (!IsIntervalNonEmpty())
                {
                    reason = FormatConflict(cond);
                    return false;
                }

                return true;
            }

            private bool ContainsPoint(double v)
            {
                if (v < Lo || v > Hi)
                {
                    return false;
                }

                if (Approximately(v, Lo) && LoExclusive)
                {
                    return false;
                }

                if (Approximately(v, Hi) && HiExclusive)
                {
                    return false;
                }

                return true;
            }

            private bool TryGetSingleton(out double value)
            {
                value = Lo;
                if (Unknown || DataType == EDataType.Bool)
                {
                    return false;
                }

                if (!Approximately(Lo, Hi) || LoExclusive || HiExclusive)
                {
                    return false;
                }

                if (IsDiscreteIntegral(DataType))
                {
                    long lo = DiscreteLowerInclusive();
                    long hi = DiscreteUpperInclusive();
                    if (lo != hi || lo == long.MinValue || hi == long.MaxValue)
                    {
                        return false;
                    }

                    value = lo;
                    return true;
                }

                return true;
            }

            private bool IsIntervalNonEmpty()
            {
                if (Lo > Hi)
                {
                    return false;
                }

                if (Approximately(Lo, Hi) && (LoExclusive || HiExclusive))
                {
                    return false;
                }

                if (IsDiscreteIntegral(DataType))
                {
                    long lo = DiscreteLowerInclusive();
                    long hi = DiscreteUpperInclusive();
                    if (lo == long.MinValue && double.IsNegativeInfinity(Lo) &&
                        hi == long.MaxValue && double.IsPositiveInfinity(Hi))
                    {
                        return true;
                    }

                    return lo <= hi;
                }

                return true;
            }

            private long DiscreteLowerInclusive()
            {
                if (double.IsNegativeInfinity(Lo))
                {
                    return long.MinValue;
                }

                // n > Lo → n >= floor(Lo)+1；n >= Lo → n >= ceil(Lo)
                return LoExclusive
                    ? (long)Math.Floor(Lo) + 1
                    : (long)Math.Ceiling(Lo);
            }

            private long DiscreteUpperInclusive()
            {
                if (double.IsPositiveInfinity(Hi))
                {
                    return long.MaxValue;
                }

                // n < Hi → n <= ceil(Hi)-1；n <= Hi → n <= floor(Hi)
                return HiExclusive
                    ? (long)Math.Ceiling(Hi) - 1
                    : (long)Math.Floor(Hi);
            }

            private static bool IsDiscreteIntegral(EDataType type)
            {
                return type == EDataType.Int
                       || type == EDataType.UInt
                       || type == EDataType.Short
                       || type == EDataType.UShort
                       || type == EDataType.Byte;
            }

            private static bool Approximately(double a, double b) => Math.Abs(a - b) < Eps;

            /// <summary>Float 对齐运行时 Mathf.Approximately 量级；其余用精确 eps。</summary>
            private static bool NumericallyEqual(double a, double b, EDataType type)
            {
                if (type == EDataType.Float)
                {
                    float fa = (float)a;
                    float fb = (float)b;
                    return Mathf.Approximately(fa, fb);
                }

                return Approximately(a, b);
            }

            private string FormatConflict(CondSnap cond)
            {
                var sb = new StringBuilder();
                sb.Append(cond.Brief);
                sb.Append(" conflicts with known state ");
                sb.Append(Describe());
                return sb.ToString();
            }

            private string Describe()
            {
                if (Unknown)
                {
                    return "unknown";
                }

                if (DataType == EDataType.Bool)
                {
                    return BoolKnown < 0 ? "bool?" : (BoolKnown != 0 ? "true" : "false");
                }

                string lo = double.IsNegativeInfinity(Lo) ? "-∞" : Lo.ToString("G");
                string hi = double.IsPositiveInfinity(Hi) ? "+∞" : Hi.ToString("G");
                string left = LoExclusive ? "(" : "[";
                string right = HiExclusive ? ")" : "]";
                return left + lo + ", " + hi + right;
            }

            public void ApplyEffect(EffectSnap fx)
            {
                switch (fx.Type)
                {
                    case EEffectType.Set:
                    case EEffectType.Unsatisfy:
                        // 运行时 Unsatisfy 与 Set 同为 RawSet(effect)
                        ApplySet(fx);
                        return;
                    case EEffectType.Add:
                        if (Unknown || fx.DataType == EDataType.Bool)
                        {
                            MarkUnknown();
                            return;
                        }

                        Shift(fx.NumericOperand);
                        return;
                    case EEffectType.Subtract:
                        if (Unknown || fx.DataType == EDataType.Bool)
                        {
                            MarkUnknown();
                            return;
                        }

                        Shift(-fx.NumericOperand);
                        return;
                    case EEffectType.Invert:
                        if (fx.DataType == EDataType.Bool && !Unknown && BoolKnown >= 0)
                        {
                            BoolKnown = BoolKnown == 0 ? 1 : 0;
                            Lo = Hi = BoolKnown;
                            LoExclusive = HiExclusive = false;
                            return;
                        }

                        MarkUnknown();
                        return;
                    default:
                        // Custom / Mul / Div / Mod → 未知
                        MarkUnknown();
                        return;
                }
            }

            private void ApplySet(EffectSnap fx)
            {
                Unknown = false;
                DataType = fx.DataType;
                if (fx.DataType == EDataType.Bool)
                {
                    BoolKnown = fx.BoolOperand ? 1 : 0;
                    Lo = Hi = BoolKnown;
                    LoExclusive = HiExclusive = false;
                }
                else
                {
                    BoolKnown = -1;
                    Lo = Hi = fx.NumericOperand;
                    LoExclusive = HiExclusive = false;
                }
            }

            private void MarkUnknown()
            {
                Unknown = true;
                BoolKnown = -1;
                Lo = double.NegativeInfinity;
                Hi = double.PositiveInfinity;
                LoExclusive = HiExclusive = false;
            }

            private void Shift(double delta)
            {
                if (!double.IsNegativeInfinity(Lo))
                {
                    Lo += delta;
                }

                if (!double.IsPositiveInfinity(Hi))
                {
                    Hi += delta;
                }
            }
        }
    }
}
