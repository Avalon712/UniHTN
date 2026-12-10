#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace UniHTN
{
    /// <summary>
    /// 把规划快照交给编辑器。运行时不引用 UniHTN.Editor。
    /// </summary>
    internal static class EditorPlanSink
    {
        private static bool _resolved;
        private static bool _warned;
        private static MethodInfo _record;
        private static MethodInfo _report;

        public static void Record(
            PlanAgent agent,
            bool success,
            double elapsedMs,
            List<PrimitiveTask> tasks,
            List<MethodPlanStep> methods)
        {
            Resolve();
            if (_record == null)
            {
                if (!_warned)
                {
                    _warned = true;
                    Debug.LogWarning("UniHTN.Editor.PlanStatsRecorder was not found. Plan stats will not be recorded.");
                }

                return;
            }

            try
            {
                _record.Invoke(null, new object[] { agent, success, elapsedMs, tasks, methods });
            }
            catch (TargetInvocationException ex)
            {
                Debug.LogException(ex.InnerException ?? ex);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        public static void Report(PlanAgent agent, string taskName, int reason)
        {
            Resolve();
            if (_report == null)
            {
                return;
            }

            try
            {
                _report.Invoke(null, new object[] { agent, taskName, reason });
            }
            catch (TargetInvocationException ex)
            {
                Debug.LogException(ex.InnerException ?? ex);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
            }
        }

        private static void Resolve()
        {
            if (_resolved)
            {
                return;
            }

            _resolved = true;
            Type type = Type.GetType("UniHTN.Editor.PlanStatsRecorder, UniHTN.Editor");
            if (type == null)
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    if (assemblies[i].GetName().Name != "UniHTN.Editor")
                    {
                        continue;
                    }

                    type = assemblies[i].GetType("UniHTN.Editor.PlanStatsRecorder");
                    break;
                }
            }

            _record = type?.GetMethod("Record", BindingFlags.Static | BindingFlags.NonPublic);
            _report = type?.GetMethod("Report", BindingFlags.Static | BindingFlags.NonPublic);
        }
    }
}
#endif
