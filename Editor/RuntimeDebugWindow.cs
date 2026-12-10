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
        private static readonly string[] AgentTabs = { "Alive", "Dead" };
        private static readonly string[] RightTabs = { "All", "World State", "Blackboard", "Plan", "Stats" };

        private readonly List<PlanAgent> _agents = new List<PlanAgent>();
        private readonly List<PlanAgent> _dead = new List<PlanAgent>();
        private readonly List<PlanAgent> _previousAlive = new List<PlanAgent>();
        private readonly Dictionary<PlanAgent, string> _agentNames = new Dictionary<PlanAgent, string>();
        private readonly List<KeyValuePair<WorldKey, int>> _worldEntries = new List<KeyValuePair<WorldKey, int>>();
        private readonly List<PrimitiveTask> _planTasks = new List<PrimitiveTask>();
        private readonly Dictionary<PlanAgent, BlackboardViewState> _blackboardViews = new Dictionary<PlanAgent, BlackboardViewState>();
        private readonly List<PlanAgent> _blackboardViewPrune = new List<PlanAgent>();

        private readonly List<WorldTagGroup> _worldGroups = new List<WorldTagGroup>();
        private readonly HashSet<int> _collapsedWorldTags = new HashSet<int>();

        private PlanAgent _selected;
        private Vector2 _leftScroll;
        private Vector2 _rightScroll;
        private Vector2 _statsScroll;
        private Vector2 _detailScroll;
        private float _leftWidth = 220f;
        private float _statsListWidth = 280f;
        private bool _draggingStatsSplit;
        private bool _draggingSplit;
        private string _agentSearch = string.Empty;
        private string _worldSearch = string.Empty;
        private string _dumpName = string.Empty;
        private double _nextLiveRepaint;
        private int _worldGroupCount;
        private int _agentTab;
        private int _rightTab;
        private int _statsIndex = -1;
        private PlanAgent _statsAgent;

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
            wantsMouseMove = true;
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
                _agents.Clear();
                _dead.Clear();
                _previousAlive.Clear();
                _agentNames.Clear();
                _blackboardViews.Clear();
                _statsAgent = null;
                _statsIndex = -1;
                _dumpName = string.Empty;
                PlanStatsRecorder.Clear();
            }

            Repaint();
        }

        private void OnEditorUpdate()
        {
            if (!EditorApplication.isPlaying)
            {
                return;
            }

            // 正在输入或拖动数值时不刷新，避免把半截内容冲掉
            if (GUIUtility.keyboardControl != 0 || GUIUtility.hotControl != 0)
            {
                return;
            }

            double now = EditorApplication.timeSinceStartup;
            if (now < _nextLiveRepaint)
            {
                return;
            }

            _nextLiveRepaint = now + 0.1d;
            Repaint();
        }

        private void OnGUI()
        {
            ReleaseFocusOnBlankClick();
            DrawToolbar();
            RefreshAgents();

            Rect body = EditorGUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            DrawLeftPane();
            DrawVerticalSplitter();
            DrawRightPane();
            EditorGUILayout.EndHorizontal();

            HandleSplitterDrag(body);
        }

        /// <summary>
        /// 标签和空白区域不会抢走键盘焦点。先清掉，点中的输入框会在本次点击里重新拿到焦点。
        /// </summary>
        private void ReleaseFocusOnBlankClick()
        {
            Event e = Event.current;
            if (e.type != EventType.MouseDown || e.button != 0)
            {
                return;
            }

            if (GUIUtility.keyboardControl == 0 && !EditorGUIUtility.editingTextField)
            {
                return;
            }

            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.editingTextField = false;
            Repaint();
        }

        private void DrawToolbar()
        {
            const float refreshWidth = 70f;
            const float disableWidth = 80f;
            const float enableWidth = 78f;
            const float iconWidth = 28f;
            float height = EditorStyles.toolbar.fixedHeight;
            if (height < 1f)
            {
                height = 21f;
            }

            Rect bar = GUILayoutUtility.GetRect(0f, height, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                EditorStyles.toolbar.Draw(bar, GUIContent.none, false, false, false, false);
            }

            float x = bar.x;
            if (GUI.Button(new Rect(x, bar.y, refreshWidth, height), "Refresh", EditorStyles.toolbarButton))
            {
                RefreshAgents();
            }

            x += refreshWidth;
            bool canToggleAgents = EditorApplication.isPlaying && _agents.Count > 0;
            using (new EditorGUI.DisabledScope(!canToggleAgents))
            {
                if (GUI.Button(
                        new Rect(x, bar.y, disableWidth, height),
                        new GUIContent("Disable All", "Disable all agents"),
                        EditorStyles.toolbarButton))
                {
                    SetAllAgentsEnabled(false);
                }

                x += disableWidth;
                if (GUI.Button(
                        new Rect(x, bar.y, enableWidth, height),
                        new GUIContent("Enable All", "Enable all agents"),
                        EditorStyles.toolbarButton))
                {
                    SetAllAgentsEnabled(true);
                }
            }

            const float playbackWidth = iconWidth * 3f;
            float leftEnd = bar.x + refreshWidth + disableWidth + enableWidth;
            float centerX = bar.x + (bar.width - playbackWidth) * 0.5f;
            if (centerX < leftEnd)
            {
                centerX = leftEnd;
            }

            DrawPlaybackButtons(new Rect(centerX, bar.y, playbackWidth, height), iconWidth);
        }

        private static void DrawPlaybackButtons(Rect area, float width)
        {
            bool playing = EditorApplication.isPlaying;
            float x = area.x;
            if (ToolbarToggle(new Rect(x, area.y, width, area.height), "PlayButton", "Play", playing) != playing)
            {
                EditorApplication.isPlaying = !playing;
            }

            x += width;
            using (new EditorGUI.DisabledScope(!playing))
            {
                bool paused = playing && EditorApplication.isPaused;
                if (ToolbarToggle(new Rect(x, area.y, width, area.height), "PauseButton", "Pause", paused) != paused)
                {
                    EditorApplication.isPaused = !EditorApplication.isPaused;
                }

                x += width;
                if (ToolbarButton(new Rect(x, area.y, width, area.height), "StepButton", "Step"))
                {
                    // Step 会立刻重入 OnGUI，把当前布局栈清掉。等这次绘制结束再走一帧。
                    EditorApplication.delayCall += EditorApplication.Step;
                }
            }
        }

        private static bool ToolbarToggle(Rect rect, string iconName, string tooltip, bool on)
        {
            GUIContent source = EditorGUIUtility.IconContent(iconName);
            var content = new GUIContent(source != null ? source.image : null, tooltip);
            bool next = GUI.Toggle(rect, on, content, EditorStyles.toolbarButton);
            if (on && Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, PlaybackOnColor(rect));
                DrawCenteredIcon(rect, content.image);
            }

            return next;
        }

        private static void DrawCenteredIcon(Rect rect, Texture image)
        {
            if (image == null)
            {
                return;
            }

            const float side = 16f;
            var icon = new Rect(
                rect.x + (rect.width - side) * 0.5f,
                rect.y + (rect.height - side) * 0.5f,
                side,
                side);
            GUI.DrawTexture(icon, image, ScaleMode.ScaleToFit, true);
        }

        private static Color PlaybackOnColor(Rect rect)
        {
            bool hover = rect.Contains(Event.current.mousePosition);
            if (EditorGUIUtility.isProSkin)
            {
                return hover ? new Color32(42, 86, 124, 255) : new Color32(32, 67, 99, 255);
            }

            return hover ? new Color32(170, 206, 236, 255) : new Color32(146, 189, 228, 255);
        }

        private static bool ToolbarButton(Rect rect, string iconName, string tooltip)
        {
            GUIContent source = EditorGUIUtility.IconContent(iconName);
            var content = new GUIContent(source != null ? source.image : null, tooltip);
            return GUI.Button(rect, content, EditorStyles.toolbarButton);
        }

        private void SetAllAgentsEnabled(bool enabled)
        {
            for (int i = 0; i < _agents.Count; i++)
            {
                PlanAgent agent = _agents[i];
                if (agent == null || agent.disposed)
                {
                    continue;
                }

                agent.enabled = enabled;
            }

            Repaint();
        }

        private void RefreshAgents()
        {
            if (!EditorApplication.isPlaying)
            {
                _agents.Clear();
                return;
            }

            HtnSystem.CollectAgents(_agents);
            for (int i = 0; i < _previousAlive.Count; i++)
            {
                PlanAgent previous = _previousAlive[i];
                if (previous == null)
                {
                    continue;
                }

                if (previous.go != null)
                {
                    _agentNames[previous] = previous.go.name;
                }

                if (previous.disposed || !_agents.Contains(previous))
                {
                    if (!_dead.Contains(previous))
                    {
                        _dead.Add(previous);
                    }
                }
            }

            _previousAlive.Clear();
            for (int i = 0; i < _agents.Count; i++)
            {
                PlanAgent agent = _agents[i];
                _previousAlive.Add(agent);
                if (agent != null && agent.go != null)
                {
                    _agentNames[agent] = agent.go.name;
                }
            }

            PruneBlackboardViews();
        }

        private bool IsDead(PlanAgent agent)
        {
            return agent != null && _dead.Contains(agent);
        }

        private void PruneBlackboardViews()
        {
            _blackboardViewPrune.Clear();
            foreach (KeyValuePair<PlanAgent, BlackboardViewState> pair in _blackboardViews)
            {
                if (pair.Key == null || (!_agents.Contains(pair.Key) && !_dead.Contains(pair.Key)))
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
            EditorGUILayout.Space(4f);
            int agentTab = _agentTab;
            int nextAgentTab = GUILayout.Toolbar(agentTab, AgentTabs, EditorStyles.toolbarButton);
            if (nextAgentTab != agentTab)
            {
                _agentTab = nextAgentTab;
                Repaint();
            }

            EditorGUILayout.Space(4f);

            List<PlanAgent> source = agentTab == 0 ? _agents : _dead;
            // 用进入本帧时的搜索词过滤。搜索框在后面才改字符串，避免和上一帧的布局行数不一致。
            string query = AgentQuery();
            int shown = 0;
            if (EditorApplication.isPlaying)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    if (AgentMatches(source[i], query))
                    {
                        shown++;
                    }
                }
            }

            string title = EditorApplication.isPlaying && query.Length > 0
                ? $"Agents ({shown}/{source.Count})"
                : $"Agents ({source.Count})";
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);

            if (EditorApplication.isPlaying)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(4f);
                _agentSearch = DrawSearchField(_agentSearch);
                GUILayout.Space(4f);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.Space(2f);
            }

            _leftScroll = EditorGUILayout.BeginScrollView(_leftScroll);

            if (!EditorApplication.isPlaying)
            {
                EditorGUILayout.HelpBox("Start Play Mode to list PlanAgents.", MessageType.Info);
            }
            else if (source.Count == 0)
            {
                EditorGUILayout.HelpBox(agentTab == 0 ? "No active PlanAgent." : "No dead PlanAgent.", MessageType.Info);
            }
            else if (shown == 0)
            {
                EditorGUILayout.HelpBox("No matching Agent.", MessageType.Info);
            }
            else
            {
                int rowIndex = 0;
                for (int i = 0; i < source.Count; i++)
                {
                    if (!AgentMatches(source[i], query))
                    {
                        continue;
                    }

                    DrawAgentRow(source[i], rowIndex);
                    rowIndex++;
                }
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private string AgentQuery()
        {
            return string.IsNullOrEmpty(_agentSearch) ? string.Empty : _agentSearch.Trim();
        }

        private string AgentLabel(PlanAgent agent)
        {
            if (agent != null && agent.go != null)
            {
                return agent.go.name;
            }

            if (agent != null && _agentNames.TryGetValue(agent, out string cached) && !string.IsNullOrEmpty(cached))
            {
                return cached;
            }

            return "(missing GameObject)";
        }

        private bool AgentMatches(PlanAgent agent, string query)
        {
            if (agent == null)
            {
                return false;
            }

            if (string.IsNullOrEmpty(query))
            {
                return true;
            }

            string name = AgentLabel(agent);
            if (name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return agent.domain != null
                && !string.IsNullOrEmpty(agent.domain.name)
                && agent.domain.name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void DrawAgentRow(PlanAgent agent, int rowIndex)
        {
            if (agent == null)
            {
                return;
            }

            string label = AgentLabel(agent);
            bool selected = agent == _selected;
            Rect row = GUILayoutUtility.GetRect(1f, 22f, GUILayout.ExpandWidth(true));
            bool hover = row.Contains(Event.current.mousePosition);
            if (Event.current.type == EventType.Repaint)
            {
                if (selected)
                {
                    EditorGUI.DrawRect(row, new Color(0.17f, 0.36f, 0.53f, 1f));
                }
                else if ((rowIndex & 1) == 1)
                {
                    EditorGUI.DrawRect(row, EditorGUIUtility.isProSkin
                        ? new Color(1f, 1f, 1f, 0.045f)
                        : new Color(0f, 0f, 0f, 0.045f));
                }

                if (!selected && hover)
                {
                    EditorGUI.DrawRect(row, new Color(1f, 1f, 1f, 0.06f));
                }
            }

            const float iconSize = 16f;
            var iconRect = new Rect(row.x + 4f, row.y + (row.height - iconSize) * 0.5f, iconSize, iconSize);
            var content = new Rect(iconRect.xMax + 4f, row.y, Mathf.Max(0f, row.xMax - iconRect.xMax - 8f), row.height);
            Color previous = GUI.color;
            if (!agent.enabled)
            {
                if (!selected && Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(row, new Color(0f, 0f, 0f, 0.35f));
                }

                GUI.color = new Color(1f, 1f, 1f, selected ? 0.5f : 0.28f);
            }

            Texture icon = DomainRowIcon(agent.domain);
            if (icon != null)
            {
                GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit);
            }

            GUI.Label(content, label, EditorStyles.label);
            GUI.color = previous;

            if (Event.current.type == EventType.MouseDown
                && Event.current.button == 0
                && row.Contains(Event.current.mousePosition))
            {
                _selected = agent;
                Event.current.Use();
                Repaint();
            }
        }

        private static Texture DomainRowIcon(Domain domain)
        {
            if (domain != null)
            {
                Texture custom = EditorGUIUtility.GetIconForObject(domain);
                if (custom != null)
                {
                    return custom;
                }
            }

            return UniHtnAssetIcons.DomainIcon;
        }

        private void DrawVerticalSplitter()
        {
            Rect rect = GUILayoutUtility.GetRect(6f, 1f, GUILayout.ExpandHeight(true), GUILayout.Width(6f));
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.ResizeHorizontal);
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(
                    new Rect(rect.center.x, rect.y, 1f, rect.height),
                    EditorGUIUtility.isProSkin
                        ? new Color(1f, 1f, 1f, 0.16f)
                        : new Color(0f, 0f, 0f, 0.28f));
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

            int rightTab = _rightTab;
            int nextRightTab = GUILayout.Toolbar(rightTab, RightTabs, EditorStyles.toolbarButton);
            if (nextRightTab != rightTab)
            {
                _rightTab = nextRightTab;
                Repaint();
            }

            bool readOnly = IsDead(_selected);
            if (rightTab == 4)
            {
                DrawAgentHeader(_selected, readOnly);
                EditorGUILayout.Space(4f);
                DrawStats(_selected);
                EditorGUILayout.EndVertical();
                return;
            }

            _rightScroll = EditorGUILayout.BeginScrollView(_rightScroll);
            DrawAgentHeader(_selected, readOnly);
            EditorGUILayout.Space(6);
            switch (rightTab)
            {
                case 1:
                    DrawWorldState(_selected, !readOnly);
                    break;
                case 2:
                    DrawBlackboard(_selected, !readOnly);
                    break;
                case 3:
                    DrawPlan(_selected);
                    break;
                default:
                    DrawWorldState(_selected, !readOnly);
                    EditorGUILayout.Space(6);
                    DrawBlackboard(_selected, !readOnly);
                    EditorGUILayout.Space(6);
                    DrawPlan(_selected);
                    break;
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawAgentHeader(PlanAgent agent, bool readOnly)
        {
            BeginSection("Agent");
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.ObjectField("Domain", agent.domain, typeof(Domain), false);
            }

            using (new EditorGUI.DisabledScope(readOnly))
            {
                EditorGUI.BeginChangeCheck();
                bool enabled = EditorGUILayout.Toggle("Enabled", agent.enabled);
                if (EditorGUI.EndChangeCheck() && !readOnly)
                {
                    agent.enabled = enabled;
                    Repaint();
                }
            }

            if (!readOnly)
            {
                Rect goRect = EditorGUILayout.GetControlRect();
                if (Event.current.type == EventType.MouseDown
                    && Event.current.clickCount == 2
                    && goRect.Contains(Event.current.mousePosition)
                    && agent.go != null)
                {
                    FocusAgentGameObject(agent.go);
                    Event.current.Use();
                }

                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUI.ObjectField(goRect, "GameObject", agent.go, typeof(GameObject), true);
                }
            }

            EndSection();
        }

        private void FocusAgentGameObject(GameObject go)
        {
            Selection.activeGameObject = go;
            EditorGUIUtility.PingObject(go);
            SceneView.lastActiveSceneView?.FrameSelected();
        }

        private void DrawWorldState(PlanAgent agent, bool editable)
        {
            agent.world.CopyTo(_worldEntries);
            _worldEntries.Sort(CompareWorldEntries);
            int shown = BuildWorldGroups();
            string title = string.IsNullOrEmpty(WorldQuery())
                ? $"World State ({_worldEntries.Count})"
                : $"World State ({shown}/{_worldEntries.Count})";
            BeginSection(title);
            _worldSearch = DrawSearchField(_worldSearch);

            if (_worldEntries.Count == 0)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.miniLabel);
                EndSection();
                return;
            }

            if (_worldGroupCount == 0)
            {
                EditorGUILayout.LabelField("(no match)", EditorStyles.miniLabel);
                EndSection();
                return;
            }

            bool searching = !string.IsNullOrEmpty(WorldQuery());
            for (int i = 0; i < _worldGroupCount; i++)
            {
                DrawWorldTagGroup(agent, _worldGroups[i], searching, editable);
            }

            EndSection();
        }

        private string WorldQuery()
        {
            return string.IsNullOrEmpty(_worldSearch) ? string.Empty : _worldSearch.Trim();
        }

        private int BuildWorldGroups()
        {
            _worldGroupCount = 0;
            string query = WorldQuery();
            int shown = 0;
            int currentTag = int.MinValue;
            WorldTagGroup group = null;
            for (int i = 0; i < _worldEntries.Count; i++)
            {
                WorldKey key = _worldEntries[i].Key;
                DescribeWorldKey(key, out string tagName, out string keyName);
                if (!WorldEntryMatches(query, tagName, keyName))
                {
                    continue;
                }

                if (group == null || key.Tag != currentTag)
                {
                    group = RentWorldGroup();
                    group.TagId = key.Tag;
                    group.Name = tagName;
                    group.Indices.Clear();
                    currentTag = key.Tag;
                }

                group.Indices.Add(i);
                shown++;
            }

            return shown;
        }

        private WorldTagGroup RentWorldGroup()
        {
            WorldTagGroup group;
            if (_worldGroupCount < _worldGroups.Count)
            {
                group = _worldGroups[_worldGroupCount];
            }
            else
            {
                group = new WorldTagGroup();
                _worldGroups.Add(group);
            }

            _worldGroupCount++;
            return group;
        }

        private static bool WorldEntryMatches(string query, string tagName, string keyName)
        {
            if (string.IsNullOrEmpty(query))
            {
                return true;
            }

            if (tagName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            if (keyName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            return (tagName + "." + keyName).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void DrawWorldTagGroup(PlanAgent agent, WorldTagGroup group, bool searching, bool editable)
        {
            bool storedOpen = !_collapsedWorldTags.Contains(group.TagId);
            bool expanded = searching || storedOpen;
            Rect header = GUILayoutUtility.GetRect(1f, 20f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(header, EditorGUIUtility.isProSkin
                    ? new Color(1f, 1f, 1f, 0.06f)
                    : new Color(0f, 0f, 0f, 0.06f));
            }

            var foldRect = new Rect(header.x + 2f, header.y, 16f, header.height);
            bool next = EditorGUI.Foldout(foldRect, expanded, GUIContent.none, true);
            if (Event.current.type == EventType.MouseDown
                && Event.current.button == 0
                && header.Contains(Event.current.mousePosition)
                && !foldRect.Contains(Event.current.mousePosition))
            {
                next = !expanded;
                Event.current.Use();
            }

            if (!searching && next != storedOpen)
            {
                if (next)
                {
                    _collapsedWorldTags.Remove(group.TagId);
                }
                else
                {
                    _collapsedWorldTags.Add(group.TagId);
                }

                expanded = next;
            }
            else if (searching)
            {
                expanded = true;
            }

            var title = new Rect(header.x + 18f, header.y, Mathf.Max(0f, header.width - 22f), header.height);
            GUI.Label(title, $"{group.Name} ({group.Indices.Count})", EditorStyles.boldLabel);

            if (!expanded)
            {
                return;
            }

            EditorGUI.indentLevel++;
            for (int i = 0; i < group.Indices.Count; i++)
            {
                int index = group.Indices[i];
                WorldKey key = _worldEntries[index].Key;
                DescribeWorldKey(key, out _, out string keyName);
                DrawWorldRow(agent, key, _worldEntries[index].Value, keyName, editable);
            }

            EditorGUI.indentLevel--;
        }

        private static int CompareWorldEntries(KeyValuePair<WorldKey, int> left, KeyValuePair<WorldKey, int> right)
        {
            DescribeWorldKey(left.Key, out string leftTag, out string leftKey);
            DescribeWorldKey(right.Key, out string rightTag, out string rightKey);
            int tag = string.CompareOrdinal(leftTag, rightTag);
            if (tag != 0)
            {
                return tag;
            }

            int id = left.Key.Tag.CompareTo(right.Key.Tag);
            if (id != 0)
            {
                return id;
            }

            return string.CompareOrdinal(leftKey, rightKey);
        }

        private static void DescribeWorldKey(WorldKey key, out string tagName, out string keyName)
        {
            WorldKeyLookup.EnsureLoaded();
            TagDefinition tag = WorldKeyLookup.Editor.FindTagById(key.Tag);
            if (tag == null)
            {
                tagName = $"Unknown ({key.Tag})";
                keyName = WorldKeyLookup.GetDisplayName(key.key);
                return;
            }

            tagName = string.IsNullOrEmpty(tag.name) ? $"Tag {tag.id}" : tag.name;
            KeyDefinition[] keys = tag.keys ?? Array.Empty<KeyDefinition>();
            for (int i = 0; i < keys.Length; i++)
            {
                KeyDefinition definition = keys[i];
                if (definition == null || definition.index != key.Index)
                {
                    continue;
                }

                keyName = string.IsNullOrEmpty(definition.name) ? $"#{key.Index}" : definition.name;
                return;
            }

            keyName = $"#{key.Index}";
        }

        private static void DrawWorldRow(PlanAgent agent, WorldKey key, int raw, string labelText, bool editable)
        {
            Rect row = EditorGUILayout.GetControlRect();
            const float typeWidth = 52f;
            float labelWidth = Mathf.Clamp(row.width * 0.42f, 96f, 200f);
            var label = new Rect(row.x, row.y, labelWidth, row.height);
            var type = new Rect(label.xMax + 4f, row.y, typeWidth, row.height);
            var field = new Rect(type.xMax + 6f, row.y, Mathf.Max(40f, row.xMax - type.xMax - 6f), row.height);

            EditorGUI.LabelField(label, labelText);
            EditorGUI.LabelField(type, key.Type.ToString(), EditorStyles.miniLabel);

            using (new EditorGUI.DisabledScope(!editable))
            {
                EditorGUI.BeginChangeCheck();
                int next = DrawWorldValue(field, key.Type, raw);
                if (EditorGUI.EndChangeCheck() && editable)
                {
                    agent.world.RawSet(key, next);
                }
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

        private void DrawBlackboard(PlanAgent agent, bool editable)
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
            using (new EditorGUI.DisabledScope(!editable))
            {
                BlackboardValueGUI.Draw(blackboard, state, width);
            }

            EndSection();
        }

        private void DrawStats(PlanAgent agent)
        {
            IReadOnlyList<PlanStatsPlanEntry> plans = PlanStatsRecorder.GetPlans(agent);
            if (_statsAgent != agent)
            {
                _statsAgent = agent;
                _statsIndex = plans.Count - 1;
                _dumpName = PlanStatsRecorder.DefaultName(agent);
            }

            if (_statsIndex >= plans.Count)
            {
                _statsIndex = plans.Count - 1;
            }

            EditorGUILayout.BeginHorizontal();
            _dumpName = EditorGUILayout.TextField(_dumpName);
            if (GUILayout.Button("Dump", GUILayout.Width(70f)))
            {
                string path = PlanStatsRecorder.Dump(agent, _dumpName);
                EditorUtility.RevealInFinder(path);
            }

            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            EditorGUILayout.BeginVertical(GUILayout.Width(_statsListWidth), GUILayout.ExpandHeight(true));
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField($"Statistics ({plans.Count}/{PlanStatsRecorder.Capacity})", EditorStyles.boldLabel);
            PlanStatsRecorder.DrawSummary(plans);
            EditorGUILayout.EndVertical();
            _statsScroll = EditorGUILayout.BeginScrollView(_statsScroll, EditorStyles.helpBox);
            if (plans.Count == 0)
            {
                EditorGUILayout.LabelField("No plans recorded yet.", EditorStyles.miniLabel);
            }
            else
            {
                int stripe = 0;
                for (int i = plans.Count - 1; i >= 0; i--)
                {
                    Rect row = GUILayoutUtility.GetRect(1f, 20f, GUILayout.ExpandWidth(true));
                    PlanStatsRecorder.PaintPlanRow(row, plans[i], stripe, i == _statsIndex);
                    stripe++;
                    if (Event.current.type == EventType.MouseDown
                        && Event.current.button == 0
                        && row.Contains(Event.current.mousePosition))
                    {
                        _statsIndex = i;
                        Event.current.Use();
                        Repaint();
                    }
                }
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.LabelField(PlanStatsRecorder.SymbolTips, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.EndVertical();
            Rect split = GUILayoutUtility.GetRect(6f, 1f, GUILayout.ExpandHeight(true), GUILayout.Width(6f));
            EditorGUIUtility.AddCursorRect(split, MouseCursor.ResizeHorizontal);
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(new Rect(split.center.x, split.y, 1f, split.height), new Color(1f, 1f, 1f, 0.16f));
            }

            if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && split.Contains(Event.current.mousePosition))
            {
                _draggingStatsSplit = true;
                Event.current.Use();
            }

            _detailScroll = EditorGUILayout.BeginScrollView(_detailScroll);
            if (_statsIndex >= 0 && _statsIndex < plans.Count)
            {
                PlanStatsRecorder.DrawDetail(plans[_statsIndex]);
            }
            else
            {
                EditorGUILayout.HelpBox("Select a plan on the left.", MessageType.Info);
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndHorizontal();
            if (_draggingStatsSplit && Event.current.type == EventType.MouseDrag)
            {
                _statsListWidth = Mathf.Clamp(_statsListWidth + Event.current.delta.x, 180f, position.width - _leftWidth - 280f);
                Event.current.Use();
                Repaint();
            }
            else if (_draggingStatsSplit && Event.current.type == EventType.MouseUp)
            {
                _draggingStatsSplit = false;
                Event.current.Use();
            }
        }

        private void DrawPlan(PlanAgent agent)
        {
            agent.plan.CopyTo(_planTasks);
            BeginSection($"Plan ({_planTasks.Count})");
            if (_planTasks.Count == 0)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.miniLabel);
                EndSection();
                return;
            }

            for (int i = 0; i < _planTasks.Count; i++)
            {
                DrawPlanTask(i, _planTasks[i]);
            }

            EndSection();
        }

        private static void DrawPlanTask(int index, PrimitiveTask task)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            string name = task != null ? task.name : "(null)";
            EditorGUILayout.LabelField($"{index}  {name}", EditorStyles.boldLabel);
            if (task == null)
            {
                EditorGUILayout.EndVertical();
                return;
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
                    Condition condition = task.preconditions[i];
                    string key = WorldKeyLookup.GetDisplayName(condition.WorldKey);
                    EditorGUILayout.LabelField(
                        $"{key} {Condition.OperatorSymbol(condition.Operator)} {condition.FormatData()}",
                        EditorStyles.miniLabel);
                }
            }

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

            EditorGUILayout.EndVertical();
        }

        private static string DrawSearchField(string value)
        {
            value ??= string.Empty;
            Rect rect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight, GUILayout.ExpandWidth(true));
            if (value.Length == 0)
            {
                return EditorGUI.TextField(rect, value, EditorStyles.toolbarSearchField) ?? string.Empty;
            }

            const float cancelWidth = 18f;
            var field = new Rect(rect.x, rect.y, Mathf.Max(0f, rect.width - cancelWidth), rect.height);
            var cancel = new Rect(field.xMax, rect.y, cancelWidth, rect.height);
            string next = EditorGUI.TextField(field, value, EditorStyles.toolbarSearchField) ?? string.Empty;
            if (GUI.Button(cancel, "×", EditorStyles.miniButton))
            {
                next = string.Empty;
                GUIUtility.keyboardControl = 0;
            }

            return next;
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

        private sealed class WorldTagGroup
        {
            public int TagId;
            public string Name = string.Empty;
            public readonly List<int> Indices = new List<int>();
        }

    }
}
