using UnityEngine;

namespace UniHTN
{
    /// <summary>
    /// 计划执行代理
    /// </summary>
    public sealed class PlanAgent
    {
        private Blackboard _blackboard;
        
        public readonly WorldState world;
        
        internal readonly Plan plan;
        
        internal readonly Domain domain;
        
        public readonly GameObject go;
        
        public readonly Transform transform;

        public Blackboard blackboard
        {
            get
            {
                if (_blackboard == null)
                    _blackboard = new Blackboard();
                return _blackboard;
            }
        }

        internal Blackboard existingBlackboard => _blackboard;
        
        public bool enabled { get; internal set; }
        
        public bool disposed { get; internal set; }
        
        private PlanAgent(){}

        internal PlanAgent(Domain domain, GameObject go)
        {
            this.domain = domain;
            this.go = go;
            transform = go.transform;
            world = new WorldState();
            plan = new Plan();
        }
    }
}