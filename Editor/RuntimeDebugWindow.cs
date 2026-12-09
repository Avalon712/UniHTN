using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// 运行时调试：查看并修改 PlanAgent 的世界状态与 Blackboard，计划队列只读。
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

            // 正在输入或拖动数值时不刷新，避免把半截内容冲掉
            if (GUIUtility.keyboardControl != 0 || GUIUtility.hotControl != 0)
            {
                return;
            }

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
            if (EditorApplication.isPlaying)
            {
                GUILayout.Label(_agents.Count + " agents", EditorStyles.miniLabel);
                GUILayout.Space(8f);
            }

            GUILayout.Label(
                EditorApplication.isPlaying
                    ? (EditorApplication.isPaused ? "Paused" : "Playing")
                    : "Edit Mode",
                EditorStyles.miniLabel);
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
            BeginSection("Agent");
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.ObjectField("Domain", agent.domain, typeof(Domain), false);
                EditorGUILayout.Toggle("Enabled", agent.enabled);
                EditorGUILayout.Toggle("Disposed", agent.disposed);
            }

            Rect row = EditorGUILayout.GetControlRect();
            const float buttonWidth = 64f;
            var field = new Rect(row.x, row.y, Mathf.Max(40f, row.width - buttonWidth - 6f), row.height);
            var button = new Rect(field.xMax + 6f, row.y, buttonWidth, row.height);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUI.ObjectField(field, "GameObject", agent.go, typeof(GameObject), true);
            }

            using (new EditorGUI.DisabledScope(agent.go == null))
            {
                if (GUI.Button(button, "Focus"))
                {
                    FocusAgentGameObject(agent.go);
                }
            }

            EndSection();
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
            BeginSection("World State");
            agent.world.CopyTo(_worldEntries);
            if (_worldEntries.Count == 0)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.miniLabel);
                EndSection();
                return;
            }

            _worldEntries.Sort((a, b) =>
                string.CompareOrdinal(
                    WorldKeyLookup.GetDisplayName(a.Key.key),
                    WorldKeyLookup.GetDisplayName(b.Key.key)));

            for (int i = 0; i < _worldEntries.Count; i++)
            {
                DrawWorldRow(agent, _worldEntries[i].Key, _worldEntries[i].Value);
            }

            EndSection();
        }

        private static void DrawWorldRow(PlanAgent agent, WorldKey key, int raw)
        {
            Rect row = EditorGUILayout.GetControlRect();
            const float typeWidth = 52f;
            float labelWidth = Mathf.Clamp(row.width * 0.42f, 96f, 200f);
            var label = new Rect(row.x, row.y, labelWidth, row.height);
            var type = new Rect(label.xMax + 4f, row.y, typeWidth, row.height);
            var field = new Rect(type.xMax + 6f, row.y, Mathf.Max(40f, row.xMax - type.xMax - 6f), row.height);

            EditorGUI.LabelField(label, WorldKeyLookup.GetDisplayName(key.key));
            EditorGUI.LabelField(type, key.Type.ToString(), EditorStyles.miniLabel);

            EditorGUI.BeginChangeCheck();
            int next = DrawWorldValue(field, key.Type, raw);
            if (EditorGUI.EndChangeCheck())
            {
                agent.world.RawSet(key, next);
            }
        }

        private static int DrawWorldValue(Rect rect, EDataType type, int raw)
        {
            switch (type)
            {
                case EDataType.Bool:
                    return EditorGUI.Toggle(rect, raw != 0) ? 1 : 0;
                case EDataType.Float:
                    return BitConverter.SingleToInt32Bits(EditorGUI.FloatField(rect, BitConverter.Int32BitsToSingle(raw)));
                case EDataType.UInt:
                {
                    long value = EditorGUI.LongField(rect, (uint)raw);
                    if (value < 0) value = 0;
                    if (value > uint.MaxValue) value = uint.MaxValue;
                    return (int)(uint)value;
                }
                case EDataType.Short:
                    return (short)Mathf.Clamp(EditorGUI.IntField(rect, (short)raw), short.MinValue, short.MaxValue);
                case EDataType.UShort:
                    return (ushort)Mathf.Clamp(EditorGUI.IntField(rect, (ushort)raw), 0, ushort.MaxValue);
                case EDataType.Byte:
                    return (byte)Mathf.Clamp(EditorGUI.IntField(rect, (byte)raw), 0, byte.MaxValue);
                default:
                    return EditorGUI.IntField(rect, raw);
            }
        }

        private void DrawBlackboard(PlanAgent agent)
        {
            Blackboard blackboard = agent.existingBlackboard;
            int count = blackboard != null ? blackboard.Count : 0;
            BeginSection($"Blackboard ({count})");
            if (blackboard == null || count == 0)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.miniLabel);
                EndSection();
                return;
            }

            if (!_blackboardViews.TryGetValue(agent, out BlackboardViewState state))
            {
                state = new BlackboardViewState();
                _blackboardViews.Add(agent, state);
            }

            float width = Mathf.Max(80f, position.width - _leftWidth - 48f);
            BlackboardValueGUI.Draw(blackboard, state, width);
            EndSection();
        }

        private void DrawPlan(PlanAgent agent)
        {
            BeginSection("Plan");
            agent.plan.CopyTo(_planTasks);
            if (_planTasks.Count == 0)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.miniLabel);
                EndSection();
                return;
            }

            for (int i = 0; i < _planTasks.Count; i++)
            {
                PrimitiveTask task = _planTasks[i];
                string name = task != null ? task.name : "(null)";
                bool selected = task != null && task == _selectedTask;
                Rect row = GUILayoutUtility.GetRect(1f, EditorGUIUtility.singleLineHeight, GUILayout.ExpandWidth(true));
                if (selected && Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(row, new Color(0.24f, 0.48f, 0.9f, 0.35f));
                }

                if (GUI.Button(row, $"{i}   {name}", EditorStyles.label) && task != null)
                {
                    _selectedTask = task;
                }
            }

            EndSection();
        }

        private void DrawTaskDetail(PrimitiveTask task)
        {
            BeginSection(task != null ? task.name : "Task");
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.ObjectField("Asset", task, typeof(PrimitiveTask), false);
            }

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

            EndSection();
        }

        private static void BeginSection(string title)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        }

        private static void EndSection()
        {
            EditorGUILayout.EndVertical();
        }

        private void DrawStatusBar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label(_status);
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

    }
}
