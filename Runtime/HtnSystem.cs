using System.Collections.Generic;
using UnityEngine;

namespace UniHTN
{
    public static class HtnSystem
    {
        private static Dictionary<int, AIAgent> _agents;
        private static List<int> _destroyAgents;
        private static List<AIAgent> _appendingAgents;
        private static Ticker _ticker;
        private static bool _disposed;
        
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            _disposed = false;
            _agents = new Dictionary<int, AIAgent>(128);
            _destroyAgents = new List<int>(4);
            _appendingAgents = new List<AIAgent>(4);
            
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
        
        private static void InstallTick()
        {
            if (_ticker != null)
            {
                return;
            }

            var go = new GameObject(nameof(HtnSystem))
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            UnityEngine.Object.DontDestroyOnLoad(go);
            _ticker = go.AddComponent<Ticker>();
            _ticker.hideFlags = HideFlags.HideAndDontSave;
        }

        private static void RemoveTick()
        {
            if (_ticker == null)
            {
                return;
            }

            UnityEngine.Object.Destroy(_ticker.gameObject);
            _ticker = null;
        }

        /// <summary>
        /// 驱动 Tick。不进层级，不进场景，切场景不销毁。
        /// </summary>
        private sealed class Ticker : MonoBehaviour
        {
            private void LateUpdate()
            {
                Tick();
            }
        }

        private static void Tick()
        {
            if(_disposed) return;

            foreach (AIAgent agent in _appendingAgents)
            {
                _agents.Add(KeyOf(agent.go), agent);
            }
            _appendingAgents.Clear();
            
            foreach (KeyValuePair<int, AIAgent> pair in _agents)
            {
                AIAgent agent = pair.Value;

                if (agent.disposed)
                {
                    _destroyAgents.Add(pair.Key);
                    continue;
                }
                
                //更新状态 - 传感器总是运行
                List<Sensor> sensors = agent.domain.sensors;
                if (sensors != null)
                {
                    for (int i = 0; i < sensors.Count; i++)
                    {
                        Sensor sensor = sensors[i];
                        if (sensor == null)
                        {
                            continue;
                        }

                        sensor.UpdateWorldState(agent);
                    }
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
        
        private static int KeyOf(GameObject go) => go.GetInstanceID();

        public static void CreateAgent<T>(Domain domain, GameObject go) where T : AIAgent, new()
        {
            if (go == null || domain == null || _agents == null) return;
            if (_agents.ContainsKey(KeyOf(go))) return;
            foreach (AIAgent agent in _appendingAgents)
            {
                if (agent.go == go) return;
            }

            T planAgent = new T();
            planAgent.CreateInternal(domain, go);
            planAgent.enabled = true;
            _appendingAgents.Add(planAgent);
        }

        public static void DestroyAgent(GameObject go)
        {
            if(go == null || _agents == null) return;
            if(_agents.TryGetValue(KeyOf(go), out AIAgent agent))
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
            if(go == null || _agents == null) return;
            if (_agents.TryGetValue(KeyOf(go), out AIAgent agent))
            {
                agent.enabled = false;
            }
            else
            {
                foreach (AIAgent append in _appendingAgents)
                {
                    if (append.go != go) continue;
                    append.enabled = false;
                    break;
                }
            }
        }

        public static void EnableAgent(GameObject go)
        {
            if(go == null || _agents == null) return;
            if (_agents.TryGetValue(KeyOf(go), out AIAgent agent))
            {
                agent.enabled = true;
            }
            else
            {
                foreach (AIAgent append in _appendingAgents)
                {
                    if (append.go != go) continue;
                    append.enabled = true;
                    break;
                }
            }
        }

        /// <summary>编辑器调试：收集当前全部 Agent（含待加入队列）。</summary>
        internal static void CollectAgents(List<AIAgent> results)
        {
            results?.Clear();
            if (_disposed || results == null)
            {
                return;
            }

            if (_agents != null)
            {
                foreach (KeyValuePair<int, AIAgent> pair in _agents)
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
                AIAgent agent = _appendingAgents[i];
                if (agent != null && !agent.disposed)
                {
                    results.Add(agent);
                }
            }
        }
    }
}