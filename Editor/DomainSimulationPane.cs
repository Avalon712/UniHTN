using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// 左栏「Simulate」：在当前世界状态下调用 Planner，展示计划队列并高亮 GraphView 链路。
    /// </summary>
    public sealed class DomainSimulationPane
    {
        private const float MinRegionH = 80f;
        private const float SplitterH = 5f;
        private const string WorldHPrefsKey = "UniHTN.Domain.Sim.WorldH";
        private const string PlanHPrefsKey = "UniHTN.Domain.Sim.PlanH";

        private readonly WorldState _world = new WorldState();
        private readonly List<PrimitiveTask> _plan = new List<PrimitiveTask>();
        private readonly List<MethodPlanStep> _methods = new List<MethodPlanStep>();

        private float _worldRegionH = 220f;
        private float _planRegionH = 180f;
        private Vector2 _paneScroll;
        private Vector2 _worldScroll;
        private Vector2 _planScroll;
        private int _draggingSplit = -1;
        private string _lastPlanMessage = "No plan.";

        public void OnEnable()
        {
            _worldRegionH = EditorPrefs.GetFloat(WorldHPrefsKey, 220f);
            _planRegionH = EditorPrefs.GetFloat(PlanHPrefsKey, 180f);
        }

        public void Draw(Domain domain, DomainGraphView graphView, Action<string> setStatus)
        {
            Event e = Event.current;
            HandleSplitterDrag(e);

            // 与 Inspector 左栏一致：外层可滚动，各区域高度独立
            _paneScroll = EditorGUILayout.BeginScrollView(_paneScroll, GUILayout.ExpandHeight(true));
            EditorGUILayout.BeginVertical();

            DrawWorldRegion(domain, graphView, setStatus);
            DrawSplitter(0);
            DrawPlanRegion(domain, graphView, setStatus);
            DrawSplitter(1);

            EditorGUILayout.Space(4);
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndScrollView();
        }

        private void DrawWorldRegion(Domain domain, DomainGraphView graphView, Action<string> setStatus)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Height(_worldRegionH));
            EditorGUILayout.LabelField("World State", EditorStyles.boldLabel);

            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginDisabledGroup(domain?.root == null);
            if (GUILayout.Button(ToolbarIcon(" Plan", "PlayButton"), GUILayout.Height(22)))
            {
                RunPlan(domain, graphView, setStatus);
            }

            if (GUILayout.Button(ToolbarIcon(" Reset", "TreeEditor.Refresh"), GUILayout.Height(22)))
            {
                ResetWorld(domain);
                setStatus?.Invoke("Simulation world reset.");
            }

            EditorGUI.EndDisabledGroup();
            EditorGUILayout.EndHorizontal();

            _worldScroll = EditorGUILayout.BeginScrollView(_worldScroll, GUILayout.ExpandHeight(true));
            List<WorldKeyLookup.WorldKeyOption> keys = WorldKeyLookup.GetAllOptions();
            if (keys.Count == 0)
            {
                EditorGUILayout.HelpBox("No WorldKeys defined.", MessageType.Info);
            }
            else
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    DrawWorldKeyRow(keys[i]);
                }
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawWorldKeyRow(WorldKeyLookup.WorldKeyOption option)
        {
            var key = new WorldKey(option.Packed);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(option.DisplayName, GUILayout.MinWidth(100f), GUILayout.MaxWidth(160f));
            EditorGUILayout.LabelField(option.DataType.ToString(), EditorStyles.miniLabel, GUILayout.Width(48f));

            _world.TryRawGet(key, out int raw);
            EditorGUI.BeginChangeCheck();
            int next = DrawRawEditor(option.DataType, raw);
            if (EditorGUI.EndChangeCheck())
            {
                _world.RawSet(key, next);
            }

            EditorGUILayout.EndHorizontal();
        }

        private static int DrawRawEditor(EDataType type, int raw)
        {
            switch (type)
            {
                case EDataType.Bool:
                    bool b = EditorGUILayout.Toggle(raw != 0, GUILayout.Width(40f));
                    return b ? 1 : 0;
                case EDataType.Float:
                {
                    float f = BitConverter.Int32BitsToSingle(raw);
                    f = EditorGUILayout.FloatField(f, GUILayout.MinWidth(60f));
                    return BitConverter.SingleToInt32Bits(f);
                }
                case EDataType.UInt:
                {
                    long u = (uint)raw;
                    u = EditorGUILayout.LongField(u, GUILayout.MinWidth(60f));
                    if (u < 0) u = 0;
                    if (u > uint.MaxValue) u = uint.MaxValue;
                    return (int)(uint)u;
                }
                case EDataType.Short:
                {
                    int s = EditorGUILayout.IntField((short)raw, GUILayout.MinWidth(60f));
                    return (short)Mathf.Clamp(s, short.MinValue, short.MaxValue);
                }
                case EDataType.UShort:
                {
                    int us = EditorGUILayout.IntField((ushort)raw, GUILayout.MinWidth(60f));
                    return (ushort)Mathf.Clamp(us, 0, ushort.MaxValue);
                }
                case EDataType.Byte:
                {
                    int by = EditorGUILayout.IntField((byte)raw, GUILayout.MinWidth(60f));
                    return (byte)Mathf.Clamp(by, 0, 255);
                }
                default:
                    return EditorGUILayout.IntField(raw, GUILayout.MinWidth(60f));
            }
        }

        private void DrawPlanRegion(Domain domain, DomainGraphView graphView, Action<string> setStatus)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Height(_planRegionH));
            EditorGUILayout.LabelField("Plan Queue", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(_lastPlanMessage, EditorStyles.miniLabel);

            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginDisabledGroup(_plan.Count == 0);
            if (GUILayout.Button(ToolbarIcon(" Execute Plan", "PlayButton"), GUILayout.Height(22)))
            {
                ExecutePlan(graphView, setStatus);
            }

            if (GUILayout.Button(ToolbarIcon(" Clear", "TreeEditor.Trash"), GUILayout.Height(22)))
            {
                ClearPlan(graphView, setStatus);
            }

            EditorGUI.EndDisabledGroup();
            EditorGUILayout.EndHorizontal();

            _planScroll = EditorGUILayout.BeginScrollView(_planScroll, GUILayout.ExpandHeight(true));
            if (_plan.Count == 0)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.miniLabel);
            }
            else
            {
                for (int i = 0; i < _plan.Count; i++)
                {
                    PrimitiveTask task = _plan[i];
                    string name = task != null ? task.name : "(null)";
                    EditorGUILayout.LabelField($"{i}. {name}", EditorStyles.miniLabel);
                }
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        /// <summary>分割条只调节其上方区域高度，互不影响。</summary>
        private void DrawSplitter(int index)
        {
            Rect rect = GUILayoutUtility.GetRect(1f, SplitterH, GUILayout.ExpandWidth(true));
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.ResizeVertical);
            if (Event.current.type == EventType.Repaint)
            {
                float y = rect.y + rect.height * 0.5f;
                EditorGUI.DrawRect(
                    new Rect(rect.x + 8f, y, Mathf.Max(0f, rect.width - 16f), 1f),
                    EditorGUIUtility.isProSkin
                        ? new Color(0f, 0f, 0f, 0.45f)
                        : new Color(0f, 0f, 0f, 0.2f));
            }

            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                _draggingSplit = index;
                e.Use();
            }
        }

        private void HandleSplitterDrag(Event e)
        {
            if (_draggingSplit < 0)
            {
                return;
            }

            if (e.type == EventType.MouseDrag)
            {
                float dy = e.delta.y;
                switch (_draggingSplit)
                {
                    case 0:
                        _worldRegionH = Mathf.Max(MinRegionH, _worldRegionH + dy);
                        break;
                    case 1:
                        _planRegionH = Mathf.Max(MinRegionH, _planRegionH + dy);
                        break;
                }

                e.Use();
            }
            else if (e.type == EventType.MouseUp)
            {
                _draggingSplit = -1;
                EditorPrefs.SetFloat(WorldHPrefsKey, _worldRegionH);
                EditorPrefs.SetFloat(PlanHPrefsKey, _planRegionH);
                e.Use();
            }
        }

        private void RunPlan(Domain domain, DomainGraphView graphView, Action<string> setStatus)
        {
            _plan.Clear();
            _methods.Clear();
            if (domain?.root == null)
            {
                _lastPlanMessage = "No domain root.";
                graphView?.ClearPlanHighlight();
                setStatus?.Invoke("Simulation: no root.");
                return;
            }

            bool ok = Planner.TryPlan(_world, domain, _plan, _methods);
            if (!ok)
            {
                _lastPlanMessage = "Planning failed (no plan).";
                graphView?.ClearPlanHighlight();
                setStatus?.Invoke("Simulation: planning failed.");
                return;
            }

            _lastPlanMessage = _plan.Count == 0
                ? "Planning succeeded — empty plan."
                : $"Planning succeeded — {_plan.Count} task(s).";
            graphView?.SetPlanHighlight(_plan, _methods);
            setStatus?.Invoke($"Simulation: plan ready ({_plan.Count}).");
        }

        private void ExecutePlan(DomainGraphView graphView, Action<string> setStatus)
        {
            if (_plan.Count == 0)
            {
                return;
            }

            // 模拟执行：只写 Effect，不调用真正的 OnExecute
            for (int i = 0; i < _plan.Count; i++)
            {
                PrimitiveTask task = _plan[i];
                if (task?.effects == null)
                {
                    continue;
                }

                for (int e = 0; e < task.effects.Count; e++)
                {
                    Effect effect = task.effects[e];
                    if (effect == null || effect.type == EEffectType.Custom)
                    {
                        continue;
                    }

                    _world.ApplyEffect(effect);
                }
            }

            int n = _plan.Count;
            ClearPlanInternal(graphView);
            setStatus?.Invoke($"Simulation: executed {n} task(s), world updated, plan cleared.");
        }

        private void ClearPlan(DomainGraphView graphView, Action<string> setStatus)
        {
            ClearPlanInternal(graphView);
            setStatus?.Invoke("Simulation: plan cleared.");
        }

        private void ClearPlanInternal(DomainGraphView graphView)
        {
            _plan.Clear();
            _methods.Clear();
            _lastPlanMessage = "Plan cleared.";
            graphView?.ClearPlanHighlight();
        }

        private void ResetWorld(Domain domain)
        {
            _world.Clear();
            List<WorldKeyLookup.WorldKeyOption> keys = WorldKeyLookup.GetAllOptions();
            for (int i = 0; i < keys.Count; i++)
            {
                _world.RawSet(new WorldKey(keys[i].Packed), 0);
            }
        }

        private static GUIContent ToolbarIcon(string text, string builtinIcon)
        {
            Texture icon = null;
            if (!string.IsNullOrEmpty(builtinIcon))
            {
                GUIContent c = EditorGUIUtility.IconContent(builtinIcon);
                icon = c != null ? c.image : null;
            }

            return new GUIContent(text, icon);
        }
    }
}
