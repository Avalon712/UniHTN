using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// 运行时调试：查看全部 PlanAgent 的世界状态、Blackboard 与计划队列。
    /// </summary>
    public sealed class RuntimeDebugWindow : EditorWindow
    {
        private readonly List<PlanAgent> _agents = new List<PlanAgent>();
        private readonly List<KeyValuePair<WorldKey, int>> _worldEntries = new List<KeyValuePair<WorldKey, int>>();
        private readonly List<PrimitiveTask> _planTasks = new List<PrimitiveTask>();
        private readonly Dictionary<PlanAgent, BlackboardViewState> _blackboardViews = new Dictionary<PlanAgent, BlackboardViewState>();
        private readonly List<PlanAgent> _blackboardViewPrune = new List<PlanAgent>();

        private PlanAgent _selected;
        private PrimitiveTask _selectedTask;
        private Vector2 _leftScroll;
        private Vector2 _rightScroll;
        private Vector2 _planScroll;
        private Vector2 _detailScroll;
        private float _leftWidth = 220f;
        private bool _draggingSplit;
        private string _status = "Enter Play Mode to inspect agents.";

        [MenuItem("UniHTN/Runtime Debugger")]
        public static void Open()
        {
            var window = GetWindow<RuntimeDebugWindow>();
            window.titleContent = new GUIContent("HTN Runtime Debugger", EditorGUIUtility.IconContent("DebuggerAttached").image);
            window.minSize = new Vector2(720f, 420f);
            window.Show();
        }

        private void OnEnable()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.update += OnEditorUpdate;
        }

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.update -= OnEditorUpdate;
        }

        private void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode)
            {
                _selected = null;
                _selectedTask = null;
                _agents.Clear();
                _blackboardViews.Clear();
                _status = "Enter Play Mode to inspect agents.";
            }

            Repaint();
        }

        private void OnEditorUpdate()
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused)
            {
                return;
            }

            // 播放中持续刷新
            Repaint();
        }

        private void OnGUI()
        {
            DrawToolbar();
            RefreshAgents();

            Rect body = EditorGUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            DrawLeftPane();
            DrawVerticalSplitter();
            DrawRightPane();
            EditorGUILayout.EndHorizontal();

            DrawStatusBar();
            HandleSplitterDrag(body);
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            if (GUILayout.Button("Refresh", EditorStyles.toolbarButton, GUILayout.Width(70)))
            {
                RefreshAgents();
            }

            GUILayout.FlexibleSpace();
            GUILayout.Label(
                EditorApplication.isPlaying ? "Play Mode" : "Edit Mode",
                EditorStyles.toolbarButton);
            EditorGUILayout.EndHorizontal();
        }

        private void RefreshAgents()
        {
            if (!EditorApplication.isPlaying)
            {
                _agents.Clear();
                return;
            }

            HtnSystem.CollectAgents(_agents);

            if (_selected != null && (!_agents.Contains(_selected) || _selected.disposed))
            {
                _selected = null;
                _selectedTask = null;
            }

            PruneBlackboardViews();
        }

        private void PruneBlackboardViews()
        {
            _blackboardViewPrune.Clear();
            foreach (KeyValuePair<PlanAgent, BlackboardViewState> pair in _blackboardViews)
            {
                if (pair.Key == null || pair.Key.disposed || !_agents.Contains(pair.Key))
                {
                    _blackboardViewPrune.Add(pair.Key);
                }
            }

            for (int i = 0; i < _blackboardViewPrune.Count; i++)
            {
                _blackboardViews.Remove(_blackboardViewPrune[i]);
            }
        }

        private void DrawLeftPane()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(_leftWidth), GUILayout.ExpandHeight(true));
            EditorGUILayout.LabelField($"Agents ({_agents.Count})", EditorStyles.boldLabel);
            _leftScroll = EditorGUILayout.BeginScrollView(_leftScroll);

            if (!EditorApplication.isPlaying)
            {
                EditorGUILayout.HelpBox("Start Play Mode to list PlanAgents.", MessageType.Info);
            }
            else if (_agents.Count == 0)
            {
                EditorGUILayout.HelpBox("No active PlanAgent.", MessageType.Info);
            }
            else
            {
                for (int i = 0; i < _agents.Count; i++)
                {
                    PlanAgent agent = _agents[i];
                    if (agent == null)
                    {
                        continue;
                    }

                    string label = agent.go != null ? agent.go.name : "(missing GameObject)";
                    string flags = agent.enabled ? "" : " [disabled]";
                    bool selected = agent == _selected;
                    Rect row = GUILayoutUtility.GetRect(1f, 20f, GUILayout.ExpandWidth(true));
                    if (selected)
                    {
                        EditorGUI.DrawRect(row, new Color(0.24f, 0.48f, 0.9f, 0.35f));
                    }

                    if (GUI.Button(row, $"{label}{flags}", EditorStyles.label))
                    {
                        _selected = agent;
                        _selectedTask = null;
                    }
                }
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawVerticalSplitter()
        {
            Rect rect = GUILayoutUtility.GetRect(4f, 1f, GUILayout.ExpandHeight(true), GUILayout.Width(4f));
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.ResizeHorizontal);
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, EditorGUIUtility.isProSkin
                    ? new Color(0f, 0f, 0f, 0.4f)
                    : new Color(0f, 0f, 0f, 0.15f));
            }

            if (Event.current.type == EventType.MouseDown
                && Event.current.button == 0
                && rect.Contains(Event.current.mousePosition))
            {
                _draggingSplit = true;
                Event.current.Use();
            }
        }

        private void HandleSplitterDrag(Rect _)
        {
            if (!_draggingSplit)
            {
                return;
            }

            if (Event.current.type == EventType.MouseDrag)
            {
                _leftWidth = Mathf.Clamp(_leftWidth + Event.current.delta.x, 140f, position.width - 280f);
                Event.current.Use();
                Repaint();
            }
            else if (Event.current.type == EventType.MouseUp)
            {
                _draggingSplit = false;
                Event.current.Use();
            }
        }

        private void DrawRightPane()
        {
            EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (_selected == null)
            {
                EditorGUILayout.HelpBox("Select an Agent on the left.", MessageType.Info);
                EditorGUILayout.EndVertical();
                return;
            }

            _rightScroll = EditorGUILayout.BeginScrollView(_rightScroll);

            DrawAgentHeader(_selected);
            EditorGUILayout.Space(6);
            DrawWorldState(_selected);
            EditorGUILayout.Space(6);
            DrawBlackboard(_selected);
            EditorGUILayout.Space(6);
            DrawPlan(_selected);
            if (_selectedTask != null)
            {
                EditorGUILayout.Space(6);
                DrawTaskDetail(_selectedTask);
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawAgentHeader(PlanAgent agent)
        {
            EditorGUILayout.LabelField("Agent", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.ObjectField("Domain", agent.domain, typeof(Domain), false);
            }

            EditorGUILayout.LabelField("Enabled", agent.enabled ? "Yes" : "No");
            EditorGUILayout.LabelField("Disposed", agent.disposed ? "Yes" : "No");

            Rect goRect = EditorGUILayout.GetControlRect();
            EditorGUI.ObjectField(goRect, "GameObject", agent.go, typeof(GameObject), true);
            // 双击 ObjectField 在场景中定位
            if (Event.current.type == EventType.MouseDown
                && Event.current.clickCount == 2
                && goRect.Contains(Event.current.mousePosition)
                && agent.go != null)
            {
                FocusAgentGameObject(agent.go);
                Event.current.Use();
            }

            if (GUILayout.Button("Focus GameObject in Scene", GUILayout.Width(200)) && agent.go != null)
            {
                FocusAgentGameObject(agent.go);
            }
        }

        private void FocusAgentGameObject(GameObject go)
        {
            Selection.activeGameObject = go;
            EditorGUIUtility.PingObject(go);
            SceneView.lastActiveSceneView?.FrameSelected();
            _status = $"Focused {go.name}";
        }

        private void DrawWorldState(PlanAgent agent)
        {
            EditorGUILayout.LabelField("World State", EditorStyles.boldLabel);
            agent.world.CopyTo(_worldEntries);
            if (_worldEntries.Count == 0)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.miniLabel);
                return;
            }

            _worldEntries.Sort((a, b) =>
                string.CompareOrdinal(
                    WorldKeyLookup.GetDisplayName(a.Key.key),
                    WorldKeyLookup.GetDisplayName(b.Key.key)));

            for (int i = 0; i < _worldEntries.Count; i++)
            {
                WorldKey key = _worldEntries[i].Key;
                int raw = _worldEntries[i].Value;
                string name = WorldKeyLookup.GetDisplayName(key.key);
                string value = FormatRaw(key.Type, raw);
                EditorGUILayout.LabelField($"{name}  [{key.Type}]  =  {value}", EditorStyles.miniLabel);
            }
        }

        private void DrawBlackboard(PlanAgent agent)
        {
            Blackboard blackboard = agent.existingBlackboard;
            int count = blackboard != null ? blackboard.Count : 0;
            EditorGUILayout.LabelField($"Blackboard ({count})", EditorStyles.boldLabel);
            if (blackboard == null || count == 0)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.miniLabel);
                return;
            }

            if (!_blackboardViews.TryGetValue(agent, out BlackboardViewState state))
            {
                state = new BlackboardViewState();
                _blackboardViews.Add(agent, state);
            }

            float width = Mathf.Max(80f, position.width - _leftWidth - 48f);
            BlackboardValueGUI.Draw(blackboard, state, width);
        }

        private void DrawPlan(PlanAgent agent)
        {
            EditorGUILayout.LabelField("Plan Queue", EditorStyles.boldLabel);
            agent.plan.CopyTo(_planTasks);
            EditorGUILayout.LabelField($"Count: {_planTasks.Count}", EditorStyles.miniLabel);

            _planScroll = EditorGUILayout.BeginScrollView(_planScroll, GUILayout.MinHeight(80f), GUILayout.MaxHeight(180f));
            if (_planTasks.Count == 0)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.miniLabel);
            }
            else
            {
                for (int i = 0; i < _planTasks.Count; i++)
                {
                    PrimitiveTask task = _planTasks[i];
                    string name = task != null ? task.name : "(null)";
                    bool selected = task != null && task == _selectedTask;
                    Rect row = GUILayoutUtility.GetRect(1f, 18f, GUILayout.ExpandWidth(true));
                    if (selected)
                    {
                        EditorGUI.DrawRect(row, new Color(1f, 0.55f, 0.15f, 0.35f));
                    }

                    if (GUI.Button(row, $"{i}. {name}", EditorStyles.miniLabel) && task != null)
                    {
                        _selectedTask = task;
                    }
                }
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawTaskDetail(PrimitiveTask task)
        {
            EditorGUILayout.LabelField("Task Detail", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.ObjectField("Asset", task, typeof(PrimitiveTask), false);
            }

            _detailScroll = EditorGUILayout.BeginScrollView(_detailScroll, GUILayout.MinHeight(100f));

            EditorGUILayout.LabelField("Preconditions", EditorStyles.miniBoldLabel);
            if (task.preconditions == null || task.preconditions.Count == 0)
            {
                EditorGUILayout.LabelField("(none)", EditorStyles.miniLabel);
            }
            else
            {
                for (int i = 0; i < task.preconditions.Count; i++)
                {
                    Condition c = task.preconditions[i];
                    string key = WorldKeyLookup.GetDisplayName(c.WorldKey);
                    EditorGUILayout.LabelField(
                        $"{key} {Condition.OperatorSymbol(c.Operator)} {c.FormatData()}",
                        EditorStyles.miniLabel);
                }
            }

            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("Effects", EditorStyles.miniBoldLabel);
            if (task.effects == null || task.effects.Count == 0)
            {
                EditorGUILayout.LabelField("(none)", EditorStyles.miniLabel);
            }
            else
            {
                for (int i = 0; i < task.effects.Count; i++)
                {
                    string brief = EffectListDrawer.FormatBrief(task.effects[i]);
                    if (!string.IsNullOrEmpty(brief))
                    {
                        EditorGUILayout.LabelField(brief, EditorStyles.miniLabel);
                    }
                }
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawStatusBar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label(_status);
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        private static string FormatRaw(EDataType type, int raw)
        {
            switch (type)
            {
                case EDataType.Bool:
                    return raw != 0 ? "true" : "false";
                case EDataType.Float:
                    return BitConverter.Int32BitsToSingle(raw).ToString("G");
                case EDataType.UInt:
                    return ((uint)raw).ToString();
                case EDataType.Short:
                    return ((short)raw).ToString();
                case EDataType.UShort:
                    return ((ushort)raw).ToString();
                case EDataType.Byte:
                    return ((byte)raw).ToString();
                default:
                    return raw.ToString();
            }
        }
    }
}
