using System;
using UnityEngine;

namespace UniHTN.Attributes
{
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public sealed class ListConditionAttribute : PropertyAttribute
    {
    }
}
