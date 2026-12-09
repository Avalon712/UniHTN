using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;

namespace UniHTN
{
    public static class HtnSystem
    {
        private static Dictionary<int, PlanAgent> _agents;
        private static List<int> _destroyAgents;
        private static List<PlanAgent> _appendingAgents;
        private static bool _disposed;
        
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            _disposed = false;
            _agents = new Dictionary<int, PlanAgent>(128);
            _destroyAgents = new List<int>(4);
            _appendingAgents = new List<PlanAgent>(4);
            
            InstallTick();
            
#if UNITY_EDITOR
            Application.quitting -= Dispose;
            Application.quitting += Dispose;
#endif
        }

        private static void Dispose()
        {
            if(_disposed) return;
            _disposed = true;
            _agents.Clear();
            _destroyAgents.Clear();
            _agents = null;
            _destroyAgents = null;
            
            RemoveTick();
            
#if UNITY_EDITOR
            Application.quitting -= Dispose;
#endif
        }
        
        /// <summary>
        /// 根节点的 updateDelegate 不会被引擎调用。必须插入某个子系统，并 SetPlayerLoop 写回。
        /// GetDefaultPlayerLoop 是默认循环的副本，改它也不会影响当前循环。
        /// </summary>
        private static void InstallTick()
        {
            PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();
            if (ContainsSystem(loop, typeof(HtnSystem)))
            {
                return;
            }

            var tick = new PlayerLoopSystem
            {
                type = typeof(HtnSystem),
                updateDelegate = Tick
            };

            bool inserted = InsertAfter(ref loop, typeof(UnityEngine.PlayerLoop.Update.ScriptRunBehaviourUpdate), tick)
                || AppendTo(ref loop, typeof(UnityEngine.PlayerLoop.Update), tick);
            if (!inserted)
            {
                Debug.LogError("UniHTN 未能把 Tick 插入 PlayerLoop。");
                return;
            }

            PlayerLoop.SetPlayerLoop(loop);
        }

        private static void RemoveTick()
        {
            PlayerLoopSystem loop = PlayerLoop.GetCurrentPlayerLoop();
            if (!RemoveSystem(ref loop, typeof(HtnSystem)))
            {
                return;
            }

            PlayerLoop.SetPlayerLoop(loop);
        }

        private static bool ContainsSystem(PlayerLoopSystem system, Type target)
        {
            PlayerLoopSystem[] list = system.subSystemList;
            if (list == null)
            {
                return false;
            }

            for (int i = 0; i < list.Length; i++)
            {
                if (list[i].type == target || ContainsSystem(list[i], target))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool InsertAfter(ref PlayerLoopSystem system, Type target, PlayerLoopSystem tick)
        {
            PlayerLoopSystem[] list = system.subSystemList;
            if (list == null)
            {
                return false;
            }

            for (int i = 0; i < list.Length; i++)
            {
                if (list[i].type != target)
                {
                    continue;
                }

                var next = new PlayerLoopSystem[list.Length + 1];
                for (int j = 0, w = 0; j < list.Length; j++)
                {
                    next[w++] = list[j];
                    if (j == i)
                    {
                        next[w++] = tick;
                    }
                }

                system.subSystemList = next;
                return true;
            }

            for (int i = 0; i < list.Length; i++)
            {
                if (InsertAfter(ref list[i], target, tick))
                {
                    system.subSystemList = list;
                    return true;
                }
            }

            return false;
        }

        private static bool AppendTo(ref PlayerLoopSystem system, Type target, PlayerLoopSystem tick)
        {
            PlayerLoopSystem[] list = system.subSystemList;
            if (list == null)
            {
                return false;
            }

            for (int i = 0; i < list.Length; i++)
            {
                if (list[i].type == target)
                {
                    PlayerLoopSystem[] children = list[i].subSystemList;
                    int count = children == null ? 0 : children.Length;
                    var next = new PlayerLoopSystem[count + 1];
                    for (int j = 0; j < count; j++)
                    {
                        next[j] = children[j];
                    }

                    next[count] = tick;
                    list[i].subSystemList = next;
                    system.subSystemList = list;
                    return true;
                }
            }

            for (int i = 0; i < list.Length; i++)
            {
                if (AppendTo(ref list[i], target, tick))
                {
                    system.subSystemList = list;
                    return true;
                }
            }

            return false;
        }

        private static bool RemoveSystem(ref PlayerLoopSystem system, Type target)
        {
            PlayerLoopSystem[] list = system.subSystemList;
            if (list == null)
            {
                return false;
            }

            for (int i = 0; i < list.Length; i++)
            {
                if (list[i].type != target)
                {
                    continue;
                }

                var next = new PlayerLoopSystem[list.Length - 1];
                for (int j = 0, w = 0; j < list.Length; j++)
                {
                    if (j == i)
                    {
                        continue;
                    }

                    next[w++] = list[j];
                }

                system.subSystemList = next;
                return true;
            }

            for (int i = 0; i < list.Length; i++)
            {
                if (RemoveSystem(ref list[i], target))
                {
                    system.subSystemList = list;
                    return true;
                }
            }

            return false;
        }

        private static void Tick()
        {
            if(_disposed) return;

            foreach (PlanAgent agent in _appendingAgents)
            {
                _agents.Add(agent.GetHashCode(), agent);
            }
            _appendingAgents.Clear();
            
            foreach (KeyValuePair<int, PlanAgent> pair in _agents)
            {
                PlanAgent agent = pair.Value;

                if (agent.disposed)
                {
                    _destroyAgents.Add(pair.Key);
                    continue;
                }
                
                //更新状态 - 传感器总是运行
                foreach (Sensor sensor in agent.domain.sensors)
                {
                    sensor.UpdateWorldState(agent);
                }
                
                if(!agent.enabled) continue;
                
                //规划任务
                if (agent.plan.IsEmpty)
                    Planner.Plan(agent);
                
                //执行任务
                if(agent.plan.IsEmpty) continue;
                PlanRunner.Run(agent);
            }

            foreach (int hashcode in _destroyAgents)
            {
                _agents.Remove(hashcode);
            }
            _destroyAgents.Clear();
        }
        
        public static void CreateAgent(Domain domain, GameObject go)
        {
            if (go is null || domain is null) return;
            if (_agents.ContainsKey(go.GetHashCode())) return;
            foreach (PlanAgent agent in _appendingAgents)
            {
                if (agent.go == go) return;
            }
            _appendingAgents.Add(new PlanAgent(domain, go));
        }

        public static void DestroyAgent(GameObject go)
        {
            if(go is null) return;
            if(_agents.TryGetValue(go.GetHashCode(), out PlanAgent agent))
            {
                agent.disposed = true;
            }
            else
            {
                int index = -1;
                for (int i = 0; i < _appendingAgents.Count; i++)
                {
                    if (_appendingAgents[i].go == go)
                    {
                        index = i;
                        break;
                    }
                }
                if (index >= 0)
                {
                    _appendingAgents.RemoveAt(index);
                }
            }
        }
        
        public static void DisableAgent(GameObject go)
        {
            if(go is null) return;
            if (_agents.TryGetValue(go.GetHashCode(), out PlanAgent agent))
            {
                agent.enabled = false;
            }
            else
            {
                foreach (PlanAgent append in _appendingAgents)
                {
                    if (append.go != go) continue;
                    append.enabled = false;
                    break;
                }
            }
        }

        public static void EnableAgent(GameObject go)
        {
            if(go is null) return;
            if (_agents.TryGetValue(go.GetHashCode(), out PlanAgent agent))
            {
                agent.enabled = true;
            }
            else
            {
                foreach (PlanAgent append in _appendingAgents)
                {
                    if (append.go != go) continue;
                    append.enabled = true;
                    break;
                }
            }
        }

        /// <summary>编辑器调试：收集当前全部 Agent（含待加入队列）。</summary>
        internal static void CollectAgents(List<PlanAgent> results)
        {
            results?.Clear();
            if (_disposed || results == null)
            {
                return;
            }

            if (_agents != null)
            {
                foreach (KeyValuePair<int, PlanAgent> pair in _agents)
                {
                    if (pair.Value != null && !pair.Value.disposed)
                    {
                        results.Add(pair.Value);
                    }
                }
            }

            if (_appendingAgents == null)
            {
                return;
            }

            for (int i = 0; i < _appendingAgents.Count; i++)
            {
                PlanAgent agent = _appendingAgents[i];
                if (agent != null && !agent.disposed)
                {
                    results.Add(agent);
                }
            }
        }
    }
}