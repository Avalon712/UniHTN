using System;
using System.Collections.Generic;

namespace UniHTN
{
    /// <summary>
    /// 规划时选用的 Method 步骤（供编辑器模拟高亮链路）。
    /// </summary>
    internal readonly struct MethodPlanStep
    {
        public readonly CompoundTask Compound;
        public readonly int MethodIndex;

        public MethodPlanStep(CompoundTask compound, int methodIndex)
        {
            Compound = compound;
            MethodIndex = methodIndex;
        }
    }

    /// <summary>
    /// SHOP 规划器：Method 子任务按列表顺序展开，agenda 始终处理队头任务。
    /// 使用撤销栈与对象池，避免回溯时的状态整表拷贝。假定主线程串行调用。
    /// </summary>
    internal static class Planner
    {
        private static readonly WorldState PlanningWorld = new WorldState();
        private static readonly List<BaseTask> Agenda = new List<BaseTask>(32);
        private static int _agendaHead;
        private static readonly List<PrimitiveTask> Result = new List<PrimitiveTask>(32);
        private static readonly List<UndoOp> Undo = new List<UndoOp>(128);
        private static readonly List<MethodPlanStep> MethodTrace = new List<MethodPlanStep>(16);
#if UNITY_EDITOR
        private static readonly List<PrimitiveTask> EditorTasks = new List<PrimitiveTask>(32);
        private static readonly List<MethodPlanStep> EditorMethods = new List<MethodPlanStep>(16);
#endif

        public static void Plan(PlanAgent agent)
        {
            agent.plan.Clear();
#if UNITY_EDITOR
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            bool ok = TryPlan(agent.world, agent.domain, EditorTasks, EditorMethods);
            double elapsedMs = (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0
                / System.Diagnostics.Stopwatch.Frequency;
            for (int i = 0; i < EditorTasks.Count; i++)
            {
                agent.plan.Enqueue(EditorTasks[i]);
            }

            EditorPlanSink.Record(agent, ok, elapsedMs, EditorTasks, EditorMethods);
#else
            DoPlan(agent.world, agent.domain, agent.plan, null);
#endif
        }

        /// <summary>
        /// 编辑器模拟：在给定世界状态下规划，写出原子任务队列与 Method 选用轨迹。
        /// </summary>
        public static bool TryPlan(
            WorldState world,
            Domain domain,
            List<PrimitiveTask> planOut,
            List<MethodPlanStep> methodsOut)
        {
            planOut?.Clear();
            methodsOut?.Clear();
            if (world == null || domain?.root == null)
            {
                return false;
            }

            var plan = new Plan();
            bool ok = DoPlan(world, domain, plan, methodsOut);
            if (planOut != null)
            {
                while (!plan.IsEmpty)
                {
                    planOut.Add(plan.Dequeue());
                }
            }

            return ok;
        }

        private static bool DoPlan(
            WorldState world,
            Domain domain,
            Plan plan,
            List<MethodPlanStep> methodsOut)
        {
            if (domain == null || domain.root == null)
            {
                return false;
            }

            ResetScratch();
            world.CopyTo(PlanningWorld);
            AgendaPush(domain.root);

            bool ok = Search();
            if (ok)
            {
                for (int i = 0; i < Result.Count; i++)
                {
                    plan.Enqueue(Result[i]);
                }

                if (methodsOut != null)
                {
                    // MethodTrace 为后序（子先于父），反转为根→叶便于展示
                    for (int i = MethodTrace.Count - 1; i >= 0; i--)
                    {
                        methodsOut.Add(MethodTrace[i]);
                    }
                }
            }

            Undo.Clear();
            return ok;
        }

        private static void ResetScratch()
        {
            AgendaClear();
            Result.Clear();
            Undo.Clear();
            MethodTrace.Clear();
            PlanningWorld.Clear();
        }

        /// <summary>SHOP：始终分解 / 执行 agenda 队头。</summary>
        private static bool Search()
        {
            if (AgendaCount == 0)
            {
                return true;
            }

            BaseTask head = AgendaHead;
            if (head == null)
            {
                return false;
            }

            if (head is PrimitiveTask primitive)
            {
                return TryPrimitive(primitive);
            }

            if (head is CompoundTask compound)
            {
                return TryCompound(compound);
            }

            return false;
        }

        private static bool TryPrimitive(PrimitiveTask primitive)
        {
            if (!SatisfyAll(primitive.preconditions))
            {
                return false;
            }

            int mark = Undo.Count;
            ApplyEffectsWithUndo(primitive);
            PushResultWithUndo(primitive);
            RemoveHeadWithUndo();

            if (Search())
            {
                return true;
            }

            UndoTo(mark);
            return false;
        }

        private static bool TryCompound(CompoundTask compound)
        {
            List<ExecuteMethod> methods = compound.methods;
            if (methods == null || methods.Count == 0)
            {
                return false;
            }

            for (int m = 0; m < methods.Count; m++)
            {
                ExecuteMethod method = methods[m];
                if (method == null || !SatisfyAll(method.preconditions))
                {
                    continue;
                }

                int mark = Undo.Count;
                int traceMark = MethodTrace.Count;
                DecomposeHeadWithUndo(method);

                if (Search())
                {
                    MethodTrace.Add(new MethodPlanStep(compound, m));
                    return true;
                }

                if (MethodTrace.Count > traceMark)
                {
                    MethodTrace.RemoveRange(traceMark, MethodTrace.Count - traceMark);
                }

                UndoTo(mark);
            }

            return false;
        }

        /// <summary>用 method.tasks（按列表顺序）替换 agenda 队头。</summary>
        private static void DecomposeHeadWithUndo(ExecuteMethod method)
        {
            RemoveHeadWithUndo();

            List<BaseTask> tasks = method.tasks;
            if (tasks == null || tasks.Count == 0)
            {
                return;
            }

            // 倒序插入队头，使最终顺序与 tasks[0..n) 一致
            for (int i = tasks.Count - 1; i >= 0; i--)
            {
                BaseTask task = tasks[i];
                if (task == null)
                {
                    continue;
                }

                InsertHeadWithUndo(task);
            }
        }

        private static int AgendaCount => Agenda.Count - _agendaHead;

        private static BaseTask AgendaHead => Agenda[_agendaHead];

        private static void AgendaClear()
        {
            Agenda.Clear();
            _agendaHead = 0;
        }

        private static void AgendaPush(BaseTask task)
        {
            Agenda.Add(task);
        }

        /// <summary>队头前移，不搬动后面的任务。撤销时再写回这个空位。</summary>
        private static void AgendaDropHead()
        {
            if (AgendaCount == 0)
            {
                return;
            }

            _agendaHead++;
        }

        private static void AgendaPutHead(BaseTask task)
        {
            if (_agendaHead > 0)
            {
                _agendaHead--;
                Agenda[_agendaHead] = task;
                return;
            }

            Agenda.Insert(0, task);
        }

        private static void AgendaRemove(BaseTask task)
        {
            for (int i = _agendaHead; i < Agenda.Count; i++)
            {
                if (!ReferenceEquals(Agenda[i], task))
                {
                    continue;
                }

                Agenda.RemoveAt(i);
                return;
            }
        }

        private static void RemoveHeadWithUndo()
        {
            if (AgendaCount == 0)
            {
                return;
            }

            BaseTask removed = AgendaHead;
            AgendaDropHead();
            Undo.Add(new UndoOp
            {
                Type = UndoType.AgendaRemoveHead,
                Task = removed
            });
        }

        private static void InsertHeadWithUndo(BaseTask task)
        {
            AgendaPutHead(task);
            Undo.Add(new UndoOp
            {
                Type = UndoType.AgendaInsertHead,
                Task = task
            });
        }

        private static void ApplyEffectsWithUndo(PrimitiveTask primitive)
        {
            List<ulong> effects = primitive.effects;
            if (effects == null)
            {
                return;
            }

            for (int i = 0; i < effects.Count; i++)
            {
                Effect effect = effects[i];
                if (effect.Type == EEffectType.Custom)
                {
                    continue;
                }

                WorldKey key = effect.WorldKey;
                bool hadValue = PlanningWorld.TryRawGet(key, out int oldValue);
                Undo.Add(new UndoOp
                {
                    Type = UndoType.StateSet,
                    WorldKey = key,
                    IntA = oldValue,
                    Flag = hadValue
                });
                PlanningWorld.ApplyEffect(effect);
            }
        }

        private static void PushResultWithUndo(PrimitiveTask primitive)
        {
            Result.Add(primitive);
            Undo.Add(new UndoOp
            {
                Type = UndoType.ResultPush
            });
        }

        private static void UndoTo(int mark)
        {
            for (int i = Undo.Count - 1; i >= mark; i--)
            {
                ApplyUndo(Undo[i]);
            }

            if (Undo.Count > mark)
            {
                Undo.RemoveRange(mark, Undo.Count - mark);
            }
        }

        private static void ApplyUndo(UndoOp op)
        {
            switch (op.Type)
            {
                case UndoType.AgendaRemoveHead:
                    AgendaPutHead(op.Task);
                    break;

                case UndoType.AgendaInsertHead:
                    if (AgendaCount > 0 && ReferenceEquals(AgendaHead, op.Task))
                    {
                        AgendaDropHead();
                    }
                    else
                    {
                        AgendaRemove(op.Task);
                    }
                    break;

                case UndoType.StateSet:
                    if (op.Flag)
                    {
                        PlanningWorld.RawSet(op.WorldKey, op.IntA);
                    }
                    else
                    {
                        PlanningWorld.Remove(op.WorldKey);
                    }
                    break;

                case UndoType.ResultPush:
                    if (Result.Count > 0)
                    {
                        Result.RemoveAt(Result.Count - 1);
                    }
                    break;
            }
        }

        private static bool SatisfyAll(List<ulong> conditions)
        {
            if (conditions == null)
            {
                return true;
            }

            for (int i = 0; i < conditions.Count; i++)
            {
                if (!PlanningWorld.Satisfy(conditions[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private enum UndoType : byte
        {
            AgendaRemoveHead,
            AgendaInsertHead,
            StateSet,
            ResultPush
        }

        private struct UndoOp : IEquatable<UndoOp>
        {
            public UndoType Type;
            public BaseTask Task;
            public int IntA;
            public WorldKey WorldKey;
            public bool Flag;

            public bool Equals(UndoOp other)
            {
                return Type == other.Type
                       && ReferenceEquals(Task, other.Task)
                       && IntA == other.IntA
                       && WorldKey.Equals(other.WorldKey)
                       && Flag == other.Flag;
            }

            public override bool Equals(object obj)
            {
                return obj is UndoOp other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = (int)Type;
                    hash = (hash * 397) ^ (Task != null ? Task.GetHashCode() : 0);
                    hash = (hash * 397) ^ IntA;
                    hash = (hash * 397) ^ WorldKey.GetHashCode();
                    hash = (hash * 397) ^ Flag.GetHashCode();
                    return hash;
                }
            }

            public static bool operator ==(UndoOp left, UndoOp right) => left.Equals(right);

            public static bool operator !=(UndoOp left, UndoOp right) => !left.Equals(right);
        }
    }
}
