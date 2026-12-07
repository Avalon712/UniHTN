using System;
using System.Collections.Generic;
using UniHTN.Attributes;
using UnityEngine;

namespace UniHTN
{
    public sealed class CompoundTask : BaseTask
    {
        [SerializeField]
        internal List<ExecuteMethod> methods = new List<ExecuteMethod>();
    }

    [Serializable]
    internal sealed class ExecuteMethod
    {
        public string name;
        [ListCondition]
        public List<ulong> preconditions = new List<ulong>();

        /// <summary>SHOP：子任务按列表顺序固定执行，不再使用偏序约束。</summary>
        public List<BaseTask> tasks = new List<BaseTask>();
    }
}
