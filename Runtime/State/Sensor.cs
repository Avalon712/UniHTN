using System.Collections.Generic;
using UniHTN.Attributes;
using UnityEngine;

namespace UniHTN
{
    public abstract class Sensor : ScriptableObject
    {
        [SerializeField, ListWorldKey]
        internal List<uint> worldKeys = new List<uint>();
        
        internal void UpdateWorldState(PlanAgent agent)
        {
            OnUpdateWorldState(new SensorAgent(agent, worldKeys));
        }
        
        protected abstract void OnUpdateWorldState(in SensorAgent agent);
        
    }
}