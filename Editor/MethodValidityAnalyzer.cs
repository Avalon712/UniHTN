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
            for (int i = 0; i < tasks.Count; i++)
            {
                if (tasks[i] is not CompoundTask compound || compound.methods == null)
                {
                    continue;
                }

                var cSnap = new CompoundSnap { Name = compound.name };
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
                            if (sub is not PrimitiveTask primitive)
                            {
                                if (sub != null)
                                {
                                    mSnap.Tasks.Add(new TaskSnap { Name = sub.name + " (non-primitive)" });
                                }

                                continue;
                            }

                            var tSnap = new TaskSnap { Name = primitive.name };
                            AddConditions(primitive.preconditions, tSnap.Preconditions);
                            AddEffects(primitive.effects, tSnap.Effects);
                            mSnap.Tasks.Add(tSnap);
                        }
                    }

                    cSnap.Methods.Add(mSnap);
                }

                if (cSnap.Methods.Count > 0)
                {
                    snap.Compounds.Add(cSnap);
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
                    AnalyzeMethod(compound.Name, compound.Methods[m], issues);
                }
            }

            return issues;
        }

        private static void AnalyzeMethod(string compoundName, MethodSnap method, List<Issue> issues)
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

            for (int t = 0; t < method.Tasks.Count; t++)
            {
                TaskSnap task = method.Tasks[t];
                bool canRun = true;
                if (task.Preconditions.Count > 0)
                {
                    var probe = state.Clone();
                    if (!probe.TryApplyConditions(task.Preconditions, out string conflict))
                    {
                        canRun = false;
                        issues.Add(new Issue
                        {
                            CompoundName = compoundName,
                            MethodName = method.Name,
                            MethodIndex = method.Index,
                            TaskName = task.Name,
                            TaskIndex = t,
                            Message =
                                $"Task preconditions can never hold under prior method state: {conflict}"
                        });
                    }
                    else
                    {
                        state = probe;
                    }
                }

                // 前置不可能成立则该任务不会执行，不再应用其效果
                if (canRun)
                {
                    state.ApplyEffects(task.Effects);
                }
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

            public bool TryIntersect(CondSnap cond, out string reason)
            {
                reason = null;
                if (Unknown)
                {
                    // 未知则无法证明矛盾
                    return true;
                }

                if (cond.DataType == EDataType.Bool)
                {
                    return TryIntersectBool(cond, out reason);
                }

                // != 只作弱约束：不收紧区间，避免误报
                if (cond.Operator == EOperator.NotEqual)
                {
                    return true;
                }

                double v = cond.NumericValue;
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
                        }

                        return true;
                    default:
                        // 对 bool 的 </> 不常见，视为未知不报错
                        Unknown = true;
                        return true;
                }
            }

            private bool TightenLower(double v, bool exclusive, CondSnap cond, out string reason)
            {
                reason = null;
                if (v > Lo || (Math.Abs(v - Lo) < 1e-12 && exclusive && !LoExclusive))
                {
                    Lo = v;
                    LoExclusive = exclusive;
                }
                else if (Math.Abs(v - Lo) < 1e-12 && exclusive)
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
                if (v < Hi || (Math.Abs(v - Hi) < 1e-12 && exclusive && !HiExclusive))
                {
                    Hi = v;
                    HiExclusive = exclusive;
                }
                else if (Math.Abs(v - Hi) < 1e-12 && exclusive)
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

                if (Math.Abs(v - Lo) < 1e-12 && LoExclusive)
                {
                    return false;
                }

                if (Math.Abs(v - Hi) < 1e-12 && HiExclusive)
                {
                    return false;
                }

                return true;
            }

            private bool IsIntervalNonEmpty()
            {
                if (Lo > Hi)
                {
                    return false;
                }

                if (Math.Abs(Lo - Hi) < 1e-12 && (LoExclusive || HiExclusive))
                {
                    return false;
                }

                return true;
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
                        Unknown = false;
                        if (fx.DataType == EDataType.Bool)
                        {
                            BoolKnown = fx.BoolOperand ? 1 : 0;
                            Lo = Hi = fx.BoolOperand ? 1 : 0;
                            LoExclusive = HiExclusive = false;
                        }
                        else
                        {
                            BoolKnown = -1;
                            Lo = Hi = fx.NumericOperand;
                            LoExclusive = HiExclusive = false;
                        }

                        return;
                    case EEffectType.Add:
                        if (Unknown || fx.DataType == EDataType.Bool)
                        {
                            Unknown = true;
                            return;
                        }

                        Shift(fx.NumericOperand);
                        return;
                    case EEffectType.Subtract:
                        if (Unknown || fx.DataType == EDataType.Bool)
                        {
                            Unknown = true;
                            return;
                        }

                        Shift(-fx.NumericOperand);
                        return;
                    case EEffectType.Unsatisfy:
                        // 精确值依赖条件，保守标未知
                        Unknown = true;
                        BoolKnown = -1;
                        return;
                    default:
                        // Custom / Invert / Mul / Div / Mod → 未知
                        Unknown = true;
                        BoolKnown = -1;
                        Lo = double.NegativeInfinity;
                        Hi = double.PositiveInfinity;
                        LoExclusive = HiExclusive = false;
                        return;
                }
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
