using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace UniHTN
{
    public readonly ref struct SensorAgent
    {
        public GameObject go => _agent.go;
        public Transform transform => _agent.transform;

        public Blackboard blackboard => _agent.blackboard;
        
        private readonly List<uint> _worldKeys;
        private readonly PlanAgent _agent;

        internal SensorAgent(PlanAgent agent, List<uint> worldKeys)
        {
            _agent = agent;
            _worldKeys = worldKeys;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryGet<T>(WorldKey key, out T value) where T : unmanaged
        {
            return _agent.world.TryGet(key, out value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TrySet(WorldKey key, int value)
        {
            return IsInterested(key) && _agent.world.TrySet(key, value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TrySet(WorldKey key, bool value)
        {
            return IsInterested(key) && _agent.world.TrySet(key, value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TrySet(WorldKey key, uint value)
        {
            return IsInterested(key) && _agent.world.TrySet(key, value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TrySet(WorldKey key, float value)
        {
            return IsInterested(key) && _agent.world.TrySet(key, value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TrySet(WorldKey key, short value)
        {
            return IsInterested(key) && _agent.world.TrySet(key, value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TrySet(WorldKey key, ushort value)
        {
            return IsInterested(key) && _agent.world.TrySet(key, value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TrySet(WorldKey key, byte value)
        {
            return IsInterested(key) && _agent.world.TrySet(key, value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IsInterested(WorldKey key) => _worldKeys != null && _worldKeys.Contains(key.key);
    }
}
