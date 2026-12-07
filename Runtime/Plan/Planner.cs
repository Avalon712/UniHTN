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
        private static readonly List<PrimitiveTask> Result = new List<PrimitiveTask>(32);
        private static readonly List<UndoOp> Undo = new List<UndoOp>(128);
        private static readonly List<MethodPlanStep> MethodTrace = new List<MethodPlanStep>(16);

        public static void Plan(PlanAgent agent)
        {
            agent.plan.Clear();
            DoPlan(agent.world, agent.domain, agent.plan, null);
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
            Agenda.Add(domain.root);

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
            Agenda.Clear();
            Result.Clear();
            Undo.Clear();
            MethodTrace.Clear();
            PlanningWorld.Clear();
        }

        /// <summary>SHOP：始终分解 / 执行 agenda 队头。</summary>
        private static bool Search()
        {
            if (Agenda.Count == 0)
            {
                return true;
            }

            BaseTask head = Agenda[0];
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

        private static void RemoveHeadWithUndo()
        {
            if (Agenda.Count == 0)
            {
                return;
            }

            BaseTask removed = Agenda[0];
            Agenda.RemoveAt(0);
            Undo.Add(new UndoOp
            {
                Type = UndoType.AgendaRemoveHead,
                Task = removed
            });
        }

        private static void InsertHeadWithUndo(BaseTask task)
        {
            Agenda.Insert(0, task);
            Undo.Add(new UndoOp
            {
                Type = UndoType.AgendaInsertHead,
                Task = task
            });
        }

        private static void ApplyEffectsWithUndo(PrimitiveTask primitive)
        {
            List<Effect> effects = primitive.effects;
            if (effects == null)
            {
                return;
            }

            for (int i = 0; i < effects.Count; i++)
            {
                Effect effect = effects[i];
                if (effect == null || effect.type == EEffectType.Custom)
                {
                    continue;
                }

                WorldKey key = effect.worldKey;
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
                    Agenda.Insert(0, op.Task);
                    break;

                case UndoType.AgendaInsertHead:
                    if (Agenda.Count > 0 && ReferenceEquals(Agenda[0], op.Task))
                    {
                        Agenda.RemoveAt(0);
                    }
                    else
                    {
                        Agenda.Remove(op.Task);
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
