using UnityEngine;

namespace UniHTN
{
    /// <summary>
    /// 计划执行代理
    /// </summary>
    public abstract class AIAgent
    {
        private bool _enabled;
        private bool _disposed;
        
        private Blackboard _blackboard;
        
        public readonly WorldState world = new();
        
        internal readonly Plan plan = new();
        
        internal Domain domain { get; private set; }

        public GameObject go { get; private set; }

        public Transform transform { get; private set; }

        public Blackboard blackboard
        {
            get
            {
                if (_blackboard == null)
                    _blackboard = new Blackboard();
                return _blackboard;
            }
        }

        public bool enabled
        {
            get => _enabled;
            set
            {
                if (_enabled == value) return;
                _enabled = value;
                if (_enabled)
                    OnEnable();
                else
                    OnDisable();
            }
        }

        public bool disposed
        {
            get => _disposed;
            internal set
            {
                if (_disposed || _disposed == value) return;
                _disposed = value;
                if (value)
                {
                    OnDisable();
                    OnDestroy();
                }
            }
        }

        internal void CreateInternal(Domain domain, GameObject go)
        {
            this.domain = domain;
            this.go = go;
            transform = go.transform;
            OnCreate();
        }
        
        protected virtual void OnCreate()
        {
            
        }

        protected virtual void OnEnable()
        {
            
        }

        protected virtual void OnDisable()
        {
            
        }

        protected virtual void OnDestroy()
        {
            
        }
    }
}