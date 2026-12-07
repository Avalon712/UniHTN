using System.Collections.Generic;
using UnityEngine;

namespace UniHTN
{
    /// <summary>请通过 Domain Editor（UniHTN/Domain Editor）创建，勿在 Project 菜单直接新建。</summary>
    public sealed class Domain : ScriptableObject
    {
        [SerializeField] internal BaseTask root;

        [SerializeField] internal List<Sensor> sensors = new List<Sensor>();
    }
}