namespace UniHTN
{
    internal static class PlanRunner
    {
        public static void Run(PlanAgent agent)
        {
            if (agent.plan.IsEmpty) return;
            PrimitiveTask task = agent.plan.Peek();
            
            //检测前置条件
            if (task.preconditions != null)
            {
                foreach (ulong precondition in task.preconditions)
                {
                    if (agent.world.Satisfy(new Condition(precondition))) continue;
                    task.FailIfUnsatisfyTaskPrecondition(agent);
#if UNITY_EDITOR
                    EditorPlanSink.Report(agent, task != null ? task.name : "(null)", 1);
#endif
                    agent.plan.Clear(); //本次计划失败，需要重新规划
                    return;
                }
            }

            ETaskExecuteStatus status = task.Execute(agent);
            
            if (status == ETaskExecuteStatus.Failed)
            {
#if UNITY_EDITOR
                EditorPlanSink.Report(agent, task != null ? task.name : "(null)", 2);
#endif
                agent.plan.Clear(); //本次计划失败，需要重新规划
            } 
            else if (status == ETaskExecuteStatus.Succeeded)
            {
                agent.plan.Dequeue();
#if UNITY_EDITOR
                if (agent.plan.IsEmpty)
                {
                    EditorPlanSink.Report(agent, null, 0);
                }
#endif
            }
            
        }
    }
}