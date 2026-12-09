using System;
using UnityEngine;

namespace UniHTN.Attributes
{
    /// <summary>标记 <c>List&lt;ulong&gt;</c>，元素按 Effect 的 8 字节布局解释。</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public sealed class ListEffectAttribute : PropertyAttribute
    {
    }
}
