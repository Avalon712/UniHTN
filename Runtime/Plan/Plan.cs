using System.Collections.Generic;

namespace UniHTN
{
    internal sealed class Plan
    {
        private readonly Queue<PrimitiveTask> _queue = new Queue<PrimitiveTask>(16);

        public int Count => _queue.Count;

        public bool IsEmpty => _queue.Count <= 0;

        public void Clear()
        {
            _queue.Clear();
        }

        public void Enqueue(PrimitiveTask task)
        {
            _queue.Enqueue(task);
        }

        public PrimitiveTask Dequeue()
        {
            return _queue.Dequeue();
        }

        public PrimitiveTask Peek()
        {
            return _queue.Peek();
        }

        /// <summary>编辑器调试：按执行顺序复制当前计划（不消费队列）。</summary>
        public void CopyTo(List<PrimitiveTask> dst)
        {
            dst?.Clear();
            if (dst == null || _queue.Count == 0)
            {
                return;
            }

            foreach (PrimitiveTask task in _queue)
            {
                dst.Add(task);
            }
        }
    }
}