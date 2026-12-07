using System.Collections.Generic;
using UniHTN.Attributes;
using UnityEngine;

namespace UniHTN
{
    public abstract class PrimitiveTask : BaseTask
    {
        [SerializeField, ListCondition]
        internal List<ulong> preconditions = new List<ulong>();
        
        [SerializeField]
        internal List<Effect> effects = new List<Effect>();
        
        internal ETaskExecuteStatus Execute(PlanAgent agent)
        {
            ETaskExecuteStatus status = OnExecute(agent);
            
            if (status == ETaskExecuteStatus.Failed)
            {
                OnFail(agent);
            }

            if (status == ETaskExecuteStatus.Succeeded)
            {
                OnSuccess(agent);
                WriteEffects(agent.world);
            }
            
            return status;
        }

        internal void FailIfUnsatisfyTaskPrecondition(PlanAgent agent)
        {
            OnFail(agent);
        }
        
        private void WriteEffects(WorldState world)
        {
            foreach (Effect effect in effects)
            {
                world.ApplyEffect(effect);
            }
        }
        
        protected virtual void OnFail(PlanAgent agent)
        {
        }

        protected virtual void OnSuccess(PlanAgent agent)
        {
        }
        
        protected abstract ETaskExecuteStatus OnExecute(PlanAgent agent);
    }
}