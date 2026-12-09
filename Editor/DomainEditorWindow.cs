using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace UniHTN.Editor
{
    public sealed class DomainEditorWindow : EditorWindow
    {
        private const float LeftPaneWidth = 280f;
        private const float RegionSplitterH = 5f;
        private const float MinRegionH = 80f;
        private const int ValidityIntervalSec = 10;

        private enum TaskTab
        {
            All = 0,
            Primitive = 1,
            Compound = 2
        }

        private enum DomainTab
        {
            Current = 0,
            All = 1
        }

        private enum LeftPaneTab
        {
            Inspector = 0,
            WorldKeys = 1,
            Simulate = 2
        }

        private Domain _domain;
        private DomainGraphView _graphView;
        private readonly DomainNodeInspector _inspector = new DomainNodeInspector();
        private bool _inspectorVisible = true;
        private Color _graphBackgroundColor = DomainGraphView.DefaultBackgroundColor;
        private string _status = "就绪";
        private TwoPaneSplitView _split;
        private IMGUIContainer _statusContainer;

        private bool _validityAuto;
        private double _nextValidityTime;
        private int _validityGeneration;
        private bool _validityRunning;
        private List<MethodValidityAnalyzer.Issue> _validityIssues = new List<MethodValidityAnalyzer.Issue>();
        private Vector2 _validityScroll;

        private Object _leftSelection;
        private TaskTab _taskTab = TaskTab.All;
        private DomainTab _domainTab = DomainTab.Current;
        private LeftPaneTab _leftPaneTab = LeftPaneTab.Inspector;
        private readonly DomainWorldKeysPane _worldKeysPane = new DomainWorldKeysPane();
        private readonly DomainSimulationPane _simulationPane = new DomainSimulationPane();
        private Vector2 _leftPaneScroll;
        private Vector2 _taskScroll;
        private Vector2 _sensorScroll;
        private Vector2 _domainKeysScroll;
        private Vector2 _domainAllScroll;
        private Domain _allListSelection;
        private float _domainRegionH = 160f;
        private float _taskRegionH = 200f;
        private float _sensorRegionH = 120f;
        private int _draggingSplit = -1;
        private bool _ignoreGraphSelection;
        private bool _consumedClick;

        private Object _renameTarget;
        private string _renameBuffer = string.Empty;
        private double _renameFocusUntil;
        private Rect _renameFieldRect;
        private const string InlineRenameControl = "UniHTN.InlineRename";

        [MenuItem("UniHTN/Domain Editor")]
        public static void Open() => Open(null);

        /// <summary>打开 Domain Editor；若传入 domain 则加载该资产。</summary>
        public static void Open(Domain domain)
        {
            var window = GetWindow<DomainEditorWindow>();
            window.titleContent = new GUIContent("Domain Editor", UniHtnAssetIcons.DomainIcon);
            window.minSize = new Vector2(960f, 560f);
            window.Show();
            if (domain != null)
            {
                window.LoadDomain(domain);
            }
        }

        private void OnEnable()
        {
            HtnEditorSettings.Data settings = HtnEditorSettings.Current;
            string last = settings.lastDomainPath;
            if (!string.IsNullOrEmpty(last))
            {
                _domain = AssetDatabase.LoadAssetAtPath<Domain>(last);
            }

            _taskTab = (TaskTab)settings.taskTab;
            _domainTab = (DomainTab)settings.domainTab;
            _leftPaneTab = (LeftPaneTab)settings.leftPaneTab;
            _domainRegionH = settings.domainRegionH;
            _taskRegionH = settings.taskRegionH;
            _sensorRegionH = settings.sensorRegionH;
            _graphBackgroundColor = LoadGraphBackgroundColor();
            _inspectorVisible = settings.inspectorVisible;
            _validityAuto = settings.validityAuto;

            _worldKeysPane.OnEnable();
            _simulationPane.OnEnable();
            Undo.undoRedoPerformed += OnUndoRedoPerformed;
            EditorApplication.update += OnEditorUpdate;
            rootVisualElement.Clear();
            BuildUi();
            ReloadGraph();
            if (_validityAuto)
            {
                _nextValidityTime = EditorApplication.timeSinceStartup + 1.0;
            }
        }

        public void RequestReloadGraph() => ReloadGraph();

        public void UpdateCompoundMethodPortLabel(CompoundTask owner, int methodIndex, string methodName)
        {
            _graphView?.UpdateCompoundMethodPortLabel(owner, methodIndex, methodName);
        }

        public void RefreshFloatingInspectorTitle() => RefreshInspectorTitle();

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnUndoRedoPerformed;
            EditorApplication.update -= OnEditorUpdate;
            _validityGeneration++;
            _validityRunning = false;
            _graphView?.SaveLayoutNow();
            if (_domain != null)
            {
                HtnEditorSettings.Current.lastDomainPath = AssetDatabase.GetAssetPath(_domain);
                HtnEditorSettings.Save();
            }

            _inspector.Dispose();
        }

        private void OnEditorUpdate()
        {
            if (!_validityAuto || _domain == null || _validityRunning)
            {
                return;
            }

            if (EditorApplication.timeSinceStartup < _nextValidityTime)
            {
                return;
            }

            _nextValidityTime = EditorApplication.timeSinceStartup + ValidityIntervalSec;
            StartValidityCheck();
        }

        private void OnUndoRedoPerformed()
        {
            if (_domain != null)
            {
                string path = AssetDatabase.GetAssetPath(_domain);
                if (string.IsNullOrEmpty(path))
                {
                    _domain = null;
                    _leftSelection = null;
                    _allListSelection = null;
                    _inspector.Clear();
                }
            }

            // 先刷新 Inspector 缓存，再 Rebuild；避免 SerializedObject 把 Undo 结果写回去
            _inspector.OnUndoRedo();
            ReloadGraph();
            RefreshInspectorTitle();
            Repaint();
        }

        private void BuildUi()
        {
            var root = rootVisualElement;
            root.style.flexDirection = FlexDirection.Column;

            var toolbar = new IMGUIContainer(DrawToolbar)
            {
                style = { height = 22, flexShrink = 0 }
            };
            root.Add(toolbar);

            _split = new TwoPaneSplitView(0, LeftPaneWidth, TwoPaneSplitViewOrientation.Horizontal);
            root.Add(_split);

            var left = new VisualElement
            {
                style =
                {
                    minWidth = 200,
                    // 拖动分栏时裁剪 IMGUI，避免 DrawRect 泄漏到 GraphView
                    overflow = Overflow.Hidden
                }
            };
            left.Add(new IMGUIContainer(DrawLeftPane)
            {
                style = { flexGrow = 1, overflow = Overflow.Hidden }
            });
            _split.Add(left);

            var right = new VisualElement
            {
                style =
                {
                    flexGrow = 1,
                    flexDirection = FlexDirection.Column,
                    overflow = Overflow.Hidden
                }
            };
            _graphView = new DomainGraphView();
            _graphView.SetHostWindow(this);
            _graphView.SetBackgroundColor(_graphBackgroundColor);
            _graphView.NodeSelected += OnNodeSelected;
            _graphView.TaskCreated += OnGraphTaskCreated;
            _graphView.DomainStructureChanged += () =>
            {
                _status = "图结构已更新";
                Repaint();
            };
            _inspectorVisible = HtnEditorSettings.Current.inspectorVisible;
            _graphView.AttachFloatingInspector(_inspector);
            _graphView.SetFloatingInspectorVisible(_inspectorVisible);
            right.Add(_graphView);
            right.RegisterCallback<GeometryChangedEvent>(evt =>
            {
                if (evt.target == right)
                {
                    _graphView.ScheduleEdgeRepaint();
                }
            });
            _split.Add(right);
            _split.schedule.Execute(HookSplitDragline).StartingIn(0);

            _statusContainer = new IMGUIContainer(DrawStatus)
            {
                style = { height = 20, flexShrink = 0 }
            };
            root.Add(_statusContainer);
            RefreshStatusPanelHeight();
        }

        private void HookSplitDragline()
        {
            if (_split == null || _graphView == null)
            {
                return;
            }

            VisualElement dragline = _split.Q(className: "unity-two-pane-split-view__dragline");
            if (dragline == null)
            {
                dragline = _split.Q("unity-dragline");
            }

            if (dragline == null)
            {
                return;
            }

            dragline.RegisterCallback<PointerUpEvent>(_ => _graphView.ScheduleEdgeRepaint());
            dragline.RegisterCallback<MouseUpEvent>(_ => _graphView.ScheduleEdgeRepaint());
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            if (GUILayout.Button(
                    ToolbarItem("New Domain", null, "Toolbar Plus", "Create Domain"),
                    EditorStyles.toolbarButton,
                    GUILayout.Width(108)))
            {
                CreateDomain("NewDomain");
            }

            if (GUILayout.Button(
                    ToolbarItem("Open", null, "FolderOpened Icon", "Open Domain"),
                    EditorStyles.toolbarButton,
                    GUILayout.Width(58)))
            {
                string path = EditorUtility.OpenFilePanel("Open Domain", DomainAssetService.AssetRoot, "asset");
                if (!string.IsNullOrEmpty(path))
                {
                    string project = System.IO.Directory.GetParent(Application.dataPath)!.FullName.Replace('\\', '/');
                    path = path.Replace('\\', '/');
                    if (path.StartsWith(project, StringComparison.OrdinalIgnoreCase))
                    {
                        string rel = path.Substring(project.Length + 1);
                        LoadDomain(AssetDatabase.LoadAssetAtPath<Domain>(rel));
                    }
                }
            }

            if (GUILayout.Button(
                    ToolbarItem("Save", null, "SaveAs", "Save assets"),
                    EditorStyles.toolbarButton,
                    GUILayout.Width(58)))
            {
                AssetDatabase.SaveAssets();
                _status = "Saved";
            }

            if (GUILayout.Button(
                    ToolbarItem("Import HTN", null, "Import", "Create a Domain from HTN/*.htn.json"),
                    EditorStyles.toolbarButton,
                    GUILayout.Width(96)))
            {
                ImportHtn();
            }

            if (GUILayout.Button(
                    ToolbarItem("Export HTN", null, "SaveAs", "Write the open Domain to HTN/*.htn.json"),
                    EditorStyles.toolbarButton,
                    GUILayout.Width(96)))
            {
                ExportHtn();
            }

            if (GUILayout.Button(
                    ToolbarItem("Refresh Graph", null, "Refresh", "Rebuild graph"),
                    EditorStyles.toolbarButton,
                    GUILayout.Width(108)))
            {
                ReloadGraph();
            }

            if (GUILayout.Button(
                    ToolbarItem("Auto Layout", null, "GridLayoutGroup Icon", "Left-to-right auto layout"),
                    EditorStyles.toolbarButton,
                    GUILayout.Width(100)))
            {
                _graphView?.RunAutoLayout();
                _status = "已自动布局";
            }

            EditorGUI.BeginChangeCheck();
            _inspectorVisible = GUILayout.Toggle(
                _inspectorVisible,
                ToolbarItem("Inspector", null, "UnityEditor.InspectorWindow", "Show / hide floating Inspector"),
                EditorStyles.toolbarButton,
                GUILayout.Width(88));
            if (EditorGUI.EndChangeCheck())
            {
                HtnEditorSettings.Current.inspectorVisible = _inspectorVisible;
                HtnEditorSettings.Save();
                _graphView?.SetFloatingInspectorVisible(_inspectorVisible);
            }

            GUILayout.Space(6);
            // 与 Auto Layout / Inspector 同一套：toolbarButton + ToolbarItem
            GUILayout.Button(
                ToolbarItem("Background", null, "ColorPicker.ColorCycle", "GraphView background color"),
                EditorStyles.toolbarButton,
                GUILayout.Width(96));
            EditorGUI.BeginChangeCheck();
            Color nextBg = EditorGUILayout.ColorField(
                GUIContent.none,
                _graphBackgroundColor,
                true,
                false,
                false,
                GUILayout.Width(44),
                GUILayout.Height(18));
            if (EditorGUI.EndChangeCheck())
            {
                nextBg.a = 1f;
                _graphBackgroundColor = nextBg;
                SaveGraphBackgroundColor(_graphBackgroundColor);
                _graphView?.SetBackgroundColor(_graphBackgroundColor);
            }

            if (GUILayout.Button(
                    ToolbarItem(string.Empty, null, "TreeEditor.Refresh", "Reset background color"),
                    EditorStyles.toolbarButton,
                    GUILayout.Width(24)))
            {
                _graphBackgroundColor = DomainGraphView.DefaultBackgroundColor;
                SaveGraphBackgroundColor(_graphBackgroundColor);
                _graphView?.SetBackgroundColor(_graphBackgroundColor);
            }

            GUILayout.Space(6);
            if (GUILayout.Button(
                    ToolbarItem("Validate", null, "TestPassed", "Check method validity (static)"),
                    EditorStyles.toolbarButton,
                    GUILayout.Width(84)))
            {
                StartValidityCheck();
            }

            EditorGUI.BeginChangeCheck();
            _validityAuto = GUILayout.Toggle(
                _validityAuto,
                ToolbarItem("Auto", null, "PlayButton", "Auto validity check in background"),
                EditorStyles.toolbarButton,
                GUILayout.Width(56));
            if (EditorGUI.EndChangeCheck())
            {
                HtnEditorSettings.Current.validityAuto = _validityAuto;
                HtnEditorSettings.Save();
                if (_validityAuto)
                {
                    _nextValidityTime = EditorApplication.timeSinceStartup + 0.5;
                    StartValidityCheck();
                }
            }

            GUILayout.FlexibleSpace();
            GUILayout.Label(
                ToolbarItem("Asset Folder", null, "Folder Icon", "Domain asset folder"),
                EditorStyles.toolbarButton,
                GUILayout.Width(96));
            EditorGUILayout.SelectableLabel(DomainAssetService.AssetRoot, EditorStyles.toolbarTextField, GUILayout.MinWidth(160), GUILayout.Height(18));
            if (GUILayout.Button(
                    ToolbarItem("Set Path", null, "Settings", "Choose asset folder"),
                    EditorStyles.toolbarButton,
                    GUILayout.Width(76)))
            {
                DomainAssetService.BrowseAssetRoot();
                _status = "Asset folder: " + DomainAssetService.AssetRoot;
            }

            EditorGUILayout.EndHorizontal();
        }

        private static GUIContent ToolbarItem(string text, Texture preferredIcon, string builtinIconName, string tooltip)
        {
            Texture icon = preferredIcon;
            if (icon == null && !string.IsNullOrEmpty(builtinIconName))
            {
                GUIContent builtin = EditorGUIUtility.IconContent(builtinIconName);
                icon = builtin != null ? builtin.image : null;
            }

            return new GUIContent(" " + text, icon, tooltip);
        }

        private static Color LoadGraphBackgroundColor()
        {
            string html = HtnEditorSettings.Current.graphBgColor;
            if (!string.IsNullOrEmpty(html) && ColorUtility.TryParseHtmlString(html, out Color color))
            {
                color.a = 1f;
                return color;
            }

            return DomainGraphView.DefaultBackgroundColor;
        }

        private static void SaveGraphBackgroundColor(Color color)
        {
            HtnEditorSettings.Current.graphBgColor = "#" + ColorUtility.ToHtmlStringRGB(color);
            HtnEditorSettings.Save();
        }

        private void DrawStatus()
        {
            EditorGUILayout.BeginVertical();
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label(_status);
            if (_validityRunning)
            {
                GUILayout.Label("…", EditorStyles.miniLabel, GUILayout.Width(16));
            }

            GUILayout.FlexibleSpace();
            if (_domain != null)
            {
                GUILayout.Label(AssetDatabase.GetAssetPath(_domain));
            }

            EditorGUILayout.EndHorizontal();

            if (_validityIssues != null && _validityIssues.Count > 0)
            {
                _validityScroll = EditorGUILayout.BeginScrollView(
                    _validityScroll,
                    GUILayout.Height(Mathf.Min(18f + _validityIssues.Count * 16f, 96f)));
                for (int i = 0; i < _validityIssues.Count; i++)
                {
                    MethodValidityAnalyzer.Issue issue = _validityIssues[i];
                    string where = string.IsNullOrEmpty(issue.TaskName)
                        ? $"{issue.CompoundName}.{issue.MethodName}"
                        : $"{issue.CompoundName}.{issue.MethodName} → {issue.TaskName}";
                    EditorGUILayout.LabelField(
                        $"• [{where}] {issue.Message}",
                        EditorStyles.miniLabel);
                }

                EditorGUILayout.EndScrollView();
            }

            EditorGUILayout.EndVertical();
        }

        private void RefreshStatusPanelHeight()
        {
            if (_statusContainer == null)
            {
                return;
            }

            float h = 20f;
            if (_validityIssues != null && _validityIssues.Count > 0)
            {
                h += Mathf.Min(18f + _validityIssues.Count * 16f, 96f);
            }

            _statusContainer.style.height = h;
        }

        private void StartValidityCheck()
        {
            if (_domain == null)
            {
                _status = "Validity: no Domain";
                _validityIssues = new List<MethodValidityAnalyzer.Issue>();
                RefreshStatusPanelHeight();
                Repaint();
                return;
            }

            int generation = ++_validityGeneration;
            MethodValidityAnalyzer.Snapshot snapshot = MethodValidityAnalyzer.Capture(_domain);
            _validityRunning = true;
            _status = "Validity: checking…";
            Repaint();

            Task.Run(() => MethodValidityAnalyzer.Analyze(snapshot))
                .ContinueWith(task =>
                {
                    List<MethodValidityAnalyzer.Issue> issues;
                    try
                    {
                        issues = task.Status == TaskStatus.RanToCompletion && task.Result != null
                            ? task.Result
                            : new List<MethodValidityAnalyzer.Issue>();
                        if (task.IsFaulted && task.Exception != null)
                        {
                            Debug.LogException(task.Exception.Flatten());
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.LogException(ex);
                        issues = new List<MethodValidityAnalyzer.Issue>();
                    }

                    EditorApplication.delayCall += () =>
                    {
                        if (this == null || generation != _validityGeneration)
                        {
                            return;
                        }

                        _validityRunning = false;
                        _validityIssues = issues;
                        _status = issues.Count == 0
                            ? "Validity: OK"
                            : $"Validity: {issues.Count} issue(s)";
                        RefreshStatusPanelHeight();
                        Repaint();
                    };
                });
        }

        private void DrawLeftPane()
        {
            _consumedClick = false;
            Event e = Event.current;

            // Enter/Esc 必须在 TextField 之前处理，否则会被输入框吞掉
            HandleInlineRenameKeyboard();

            DrawLeftPaneTabs();

            if (_leftPaneTab == LeftPaneTab.WorldKeys)
            {
                _worldKeysPane.Draw(msg => _status = msg);
                return;
            }

            if (_leftPaneTab == LeftPaneTab.Simulate)
            {
                _simulationPane.Draw(_domain, _graphView, msg =>
                {
                    if (!string.IsNullOrEmpty(msg))
                    {
                        _status = msg;
                    }
                });
                return;
            }

            HandleRegionSplitterDrag(e);

            // 整体超出可视高度时出现滚动条
            _leftPaneScroll = EditorGUILayout.BeginScrollView(_leftPaneScroll, GUILayout.ExpandHeight(true));
            EditorGUILayout.BeginVertical();

            // 每个分割条只调节其上方区域高度，互不影响
            DrawDomainRegion();
            DrawRegionSplitter(0);
            DrawTaskRegion();
            DrawRegionSplitter(1);
            DrawSensorRegion();
            DrawRegionSplitter(2);

            EditorGUILayout.Space(4);
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndScrollView();

            Rect paneRect = GUILayoutUtility.GetLastRect();
            HandleLeftPaneEvents(paneRect, e);
        }

        private void DrawLeftPaneTabs()
        {
            const float tabH = 22f;
            const float accentH = 2f;
            // 分栏拖动时 GetRect 高度可能异常放大，绘制强制锁死 tabH，防止泄漏到右栏
            Rect layout = EditorGUILayout.GetControlRect(false, tabH, GUILayout.ExpandWidth(true));
            if (layout.width < 1f)
            {
                return;
            }

            Rect bar = new Rect(layout.x, layout.y, layout.width, tabH);
            EditorGUI.DrawRect(bar, EditorGUIUtility.isProSkin
                ? new Color(0.16f, 0.16f, 0.16f, 1f)
                : new Color(0.78f, 0.78f, 0.78f, 1f));

            string[] labels = { "Inspector", "World Keys", "Simulate" };
            float tabW = bar.width / labels.Length;
            Event e = Event.current;

            for (int i = 0; i < labels.Length; i++)
            {
                Rect tab = new Rect(bar.x + tabW * i, bar.y, tabW, tabH);
                bool selected = (int)_leftPaneTab == i;

                if (selected)
                {
                    // 仅底部一条高亮，不再铺满整格
                    EditorGUI.DrawRect(
                        new Rect(tab.x, tab.yMax - accentH, tab.width, accentH),
                        EditorGUIUtility.isProSkin ? Color.white : new Color(0.15f, 0.15f, 0.15f, 1f));
                }
                else if (tab.Contains(e.mousePosition))
                {
                    EditorGUI.DrawRect(tab, EditorGUIUtility.isProSkin
                        ? new Color(1f, 1f, 1f, 0.06f)
                        : new Color(0f, 0f, 0f, 0.06f));
                }

                if (i > 0)
                {
                    EditorGUI.DrawRect(new Rect(tab.x, tab.y + 4f, 1f, tabH - 8f), EditorGUIUtility.isProSkin
                        ? new Color(1f, 1f, 1f, 0.08f)
                        : new Color(0f, 0f, 0f, 0.12f));
                }

                var style = new GUIStyle(EditorStyles.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = selected ? FontStyle.Bold : FontStyle.Normal,
                    fontSize = 11,
                    padding = new RectOffset(0, 0, 0, (int)accentH)
                };
                style.normal.textColor = selected
                    ? (EditorGUIUtility.isProSkin ? Color.white : Color.black)
                    : (EditorGUIUtility.isProSkin ? new Color(0.72f, 0.72f, 0.72f) : new Color(0.35f, 0.35f, 0.35f));
                GUI.Label(tab, labels[i], style);

                if (e.type == EventType.MouseDown && e.button == 0 && tab.Contains(e.mousePosition))
                {
                    var next = (LeftPaneTab)i;
                    if (_leftPaneTab != next)
                    {
                        _leftPaneTab = next;
                        HtnEditorSettings.Current.leftPaneTab = (int)_leftPaneTab;
                        HtnEditorSettings.Save();
                        if (_leftPaneTab == LeftPaneTab.WorldKeys)
                        {
                            _worldKeysPane.OnEnterTab();
                        }

                        if (_leftPaneTab != LeftPaneTab.Simulate)
                        {
                            _graphView?.ClearPlanHighlight();
                        }
                    }

                    _consumedClick = true;
                    e.Use();
                    Repaint();
                }
            }
        }

        private void HandleLeftPaneEvents(Rect paneRect, Event e)
        {
            if (_draggingSplit >= 0)
            {
                return;
            }

            if (_renameTarget != null && e.type == EventType.MouseDown && e.button == 0
                && paneRect.Contains(e.mousePosition) && !_renameFieldRect.Contains(e.mousePosition))
            {
                ApplyRename();
                _consumedClick = true;
                e.Use();
                Repaint();
                return;
            }

            if (e.type == EventType.ContextClick && paneRect.Contains(e.mousePosition))
            {
                ShowLeftContextMenu();
                e.Use();
                return;
            }

            if (e.type == EventType.MouseDown && e.button == 0 && paneRect.Contains(e.mousePosition) && !_consumedClick)
            {
                ClearLeftSelection();
                e.Use();
                Repaint();
            }
        }

        private void DrawRegionSplitter(int index)
        {
            Rect rect = GUILayoutUtility.GetRect(1f, RegionSplitterH, GUILayout.ExpandWidth(true));
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.ResizeVertical);

            if (Event.current.type == EventType.Repaint)
            {
                float y = rect.y + rect.height * 0.5f;
                EditorGUI.DrawRect(new Rect(rect.x + 8f, y, Mathf.Max(0f, rect.width - 16f), 1f),
                    EditorGUIUtility.isProSkin
                        ? new Color(0f, 0f, 0f, 0.45f)
                        : new Color(0f, 0f, 0f, 0.2f));
            }

            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                _draggingSplit = index;
                _consumedClick = true;
                e.Use();
            }
        }

        private void HandleRegionSplitterDrag(Event e)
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
                        _domainRegionH = Mathf.Max(MinRegionH, _domainRegionH + dy);
                        break;
                    case 1:
                        _taskRegionH = Mathf.Max(MinRegionH, _taskRegionH + dy);
                        break;
                    case 2:
                        _sensorRegionH = Mathf.Max(MinRegionH, _sensorRegionH + dy);
                        break;
                }

                _consumedClick = true;
                e.Use();
                Repaint();
            }
            else if (e.type == EventType.MouseUp)
            {
                _draggingSplit = -1;
                SaveRegionHeights();
                _consumedClick = true;
                e.Use();
            }
        }

        private void SaveRegionHeights()
        {
            HtnEditorSettings.Data settings = HtnEditorSettings.Current;
            settings.domainRegionH = _domainRegionH;
            settings.taskRegionH = _taskRegionH;
            settings.sensorRegionH = _sensorRegionH;
            HtnEditorSettings.Save();
        }

        private void DrawDomainRegion()
        {
            DrawRegionHeader("Domain");
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Height(_domainRegionH));

            EditorGUI.BeginChangeCheck();
            _domainTab = (DomainTab)GUILayout.Toolbar((int)_domainTab, new[] { "Current", "All" });
            if (EditorGUI.EndChangeCheck())
            {
                HtnEditorSettings.Current.domainTab = (int)_domainTab;
                HtnEditorSettings.Save();
                _consumedClick = true;
            }

            if (_domainTab == DomainTab.Current)
            {
                DrawDomainCurrentTab();
            }
            else
            {
                DrawDomainAllTab();
            }

            EditorGUILayout.EndVertical();
        }

        private void DrawDomainCurrentTab()
        {
            Domain next = (Domain)EditorGUILayout.ObjectField("Asset", _domain, typeof(Domain), false);
            if (next != _domain)
            {
                LoadDomain(next);
            }

            if (_domain == null)
            {
                EditorGUILayout.HelpBox("Create or open a Domain. Right-click: Create Domain.", MessageType.Info);
                return;
            }

            bool domainSelected = _leftSelection == _domain;
            Rect nameRect = EditorGUILayout.GetControlRect();
            if (domainSelected || _renameTarget == _domain)
            {
                EditorGUI.DrawRect(nameRect, new Color(0.24f, 0.48f, 0.90f, 0.35f));
            }

            if (_renameTarget == _domain)
            {
                float labelW = EditorGUIUtility.labelWidth;
                Rect fieldRect = new Rect(nameRect.x + labelW, nameRect.y, nameRect.width - labelW, nameRect.height);
                EditorGUI.PrefixLabel(nameRect, new GUIContent("Name"));
                DrawInlineRenameField(fieldRect);
            }
            else
            {
                EditorGUI.BeginChangeCheck();
                string name = EditorGUI.TextField(nameRect, "Name", _domain.name);
                if (EditorGUI.EndChangeCheck())
                {
                    DomainAssetService.RenameObject(_domain, name);
                    _status = "已重命名 Domain";
                }

                if (Event.current.type == EventType.MouseDown && nameRect.Contains(Event.current.mousePosition))
                {
                    SelectLeft(_domain, syncGraph: false);
                    _consumedClick = true;
                }
            }

            EditorGUI.BeginDisabledGroup(true);
            EditorGUILayout.ObjectField("Root", _domain.root, typeof(BaseTask), false);
            EditorGUI.EndDisabledGroup();

            EditorGUILayout.LabelField("Watched WorldKey", EditorStyles.miniBoldLabel);
            List<uint> keys = DomainAssetService.CollectWatchedWorldKeys(_domain);
            _domainKeysScroll = EditorGUILayout.BeginScrollView(_domainKeysScroll, GUILayout.ExpandHeight(true));
            if (keys.Count == 0)
            {
                EditorGUILayout.LabelField("(none)", EditorStyles.miniLabel);
            }
            else
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    Rect keyRow = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
                    DrawRowBackground(keyRow, selected: false, rowIndex: i);
                    GUI.Label(keyRow, WorldKeyLookup.GetDisplayName(keys[i]), EditorStyles.miniLabel);
                }
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawDomainAllTab()
        {
            List<Domain> domains = DomainAssetService.FindAllDomains();
            _domainAllScroll = EditorGUILayout.BeginScrollView(_domainAllScroll, GUILayout.ExpandHeight(true));
            if (domains.Count == 0)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.centeredGreyMiniLabel);
            }
            else
            {
                for (int i = 0; i < domains.Count; i++)
                {
                    Domain domain = domains[i];
                    if (domain == null)
                    {
                        continue;
                    }

                    bool isEditing = domain == _domain;
                    string title = isEditing ? $"{domain.name}  ●" : domain.name;
                    DrawDomainAllRow(domain, title, i);
                }
            }

            EditorGUILayout.EndScrollView();

            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            EditorGUI.BeginDisabledGroup(_allListSelection == null);
            if (GUILayout.Button("Edit", GUILayout.Width(64), GUILayout.Height(22)))
            {
                EditSelectedDomainFromAll();
            }

            EditorGUI.EndDisabledGroup();
            EditorGUILayout.EndHorizontal();
        }

        private void DrawDomainAllRow(Domain domain, string title, int rowIndex)
        {
            Rect row = EditorGUILayout.GetControlRect(false, 20f);
            bool renaming = _renameTarget == domain;
            bool selected = renaming || _allListSelection == domain || _leftSelection == domain;
            DrawRowBackground(row, selected, rowIndex);

            Texture icon = UniHtnAssetIcons.DomainIcon;
            const float iconSize = 16f;
            if (icon != null)
            {
                GUI.DrawTexture(
                    new Rect(row.x + 4f, row.y + (row.height - iconSize) * 0.5f, iconSize, iconSize),
                    icon,
                    ScaleMode.ScaleToFit);
            }

            Rect titleRect = new Rect(row.x + 24f, row.y, row.width - 28f, row.height);
            if (renaming)
            {
                DrawInlineRenameField(titleRect);
                return;
            }

            GUI.Label(titleRect, title, EditorStyles.label);

            if (Event.current.type == EventType.MouseDown && row.Contains(Event.current.mousePosition))
            {
                if (Event.current.button == 0)
                {
                    _allListSelection = domain;
                    SelectLeft(domain, syncGraph: false);
                    _consumedClick = true;
                    if (Event.current.clickCount >= 2)
                    {
                        EditSelectedDomainFromAll();
                    }

                    Event.current.Use();
                }
                else if (Event.current.button == 1)
                {
                    _allListSelection = domain;
                    SelectLeft(domain, syncGraph: false);
                    _consumedClick = true;
                }
            }
        }

        private void EditSelectedDomainFromAll()
        {
            if (_allListSelection == null)
            {
                return;
            }

            LoadDomain(_allListSelection);
            _domainTab = DomainTab.Current;
            HtnEditorSettings.Current.domainTab = (int)_domainTab;
            HtnEditorSettings.Save();
            _status = $"正在编辑：{_allListSelection.name}";
            _consumedClick = true;
        }

        private void DrawTaskRegion()
        {
            DrawRegionHeader("Task");
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Height(_taskRegionH));

            EditorGUI.BeginChangeCheck();
            _taskTab = (TaskTab)GUILayout.Toolbar((int)_taskTab, new[] { "All", "Primitive", "Compound" });
            if (EditorGUI.EndChangeCheck())
            {
                HtnEditorSettings.Current.taskTab = (int)_taskTab;
                HtnEditorSettings.Save();
                _consumedClick = true;
            }

            if (_domain == null)
            {
                EditorGUILayout.HelpBox("Open a Domain first.", MessageType.None);
                EditorGUILayout.EndVertical();
                return;
            }

            List<BaseTask> tasks = DomainAssetService.CollectTasks(_domain);
            _taskScroll = EditorGUILayout.BeginScrollView(_taskScroll, GUILayout.ExpandHeight(true));
            bool any = false;
            int rowIndex = 0;
            for (int i = 0; i < tasks.Count; i++)
            {
                BaseTask task = tasks[i];
                if (task == null)
                {
                    continue;
                }

                if (_taskTab == TaskTab.Primitive && task is not PrimitiveTask)
                {
                    continue;
                }

                if (_taskTab == TaskTab.Compound && task is not CompoundTask)
                {
                    continue;
                }

                any = true;
                Texture2D icon = task is PrimitiveTask
                    ? UniHtnAssetIcons.PrimitiveIcon
                    : UniHtnAssetIcons.CompoundIcon;
                DrawSelectableRow(task, icon, task.name, rowIndex++, () => SelectLeft(task, syncGraph: true));
            }

            if (!any)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.centeredGreyMiniLabel);
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawSensorRegion()
        {
            DrawRegionHeader("Sensor");
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Height(_sensorRegionH));

            if (_domain == null)
            {
                EditorGUILayout.HelpBox("Open a Domain first.", MessageType.None);
                EditorGUILayout.EndVertical();
                return;
            }

            _sensorScroll = EditorGUILayout.BeginScrollView(_sensorScroll, GUILayout.ExpandHeight(true));
            bool any = false;
            int rowIndex = 0;
            if (_domain.sensors != null)
            {
                for (int i = 0; i < _domain.sensors.Count; i++)
                {
                    Sensor sensor = _domain.sensors[i];
                    if (sensor == null)
                    {
                        continue;
                    }

                    any = true;
                    DrawSelectableRow(
                        sensor,
                        UniHtnAssetIcons.SensorIcon,
                        sensor.name,
                        rowIndex++,
                        () => SelectLeft(sensor, syncGraph: false));
                }
            }

            if (!any)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.centeredGreyMiniLabel);
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private static void DrawRowBackground(Rect row, bool selected, int rowIndex)
        {
            if (selected)
            {
                EditorGUI.DrawRect(row, new Color(0.24f, 0.48f, 0.90f, 0.35f));
                return;
            }

            if (rowIndex % 2 == 1)
            {
                EditorGUI.DrawRect(row, EditorGUIUtility.isProSkin
                    ? new Color(1f, 1f, 1f, 0.04f)
                    : new Color(0f, 0f, 0f, 0.04f));
            }

            if (row.Contains(Event.current.mousePosition))
            {
                EditorGUI.DrawRect(row, new Color(1f, 1f, 1f, 0.06f));
            }
        }

        private void DrawSelectableRow(Object target, Texture icon, string title, int rowIndex, Action onSelect)
        {
            Rect row = EditorGUILayout.GetControlRect(false, 20f);
            bool renaming = _renameTarget == target;
            bool selected = renaming || _leftSelection == target;
            DrawRowBackground(row, selected, rowIndex);

            const float iconSize = 16f;
            Rect iconRect = new Rect(row.x + 4, row.y + (row.height - iconSize) * 0.5f, iconSize, iconSize);
            if (icon != null)
            {
                GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit);
            }

            Rect titleRect = new Rect(row.x + 24, row.y, row.width - 28, row.height);
            if (renaming)
            {
                DrawInlineRenameField(titleRect);
                return;
            }

            GUI.Label(titleRect, title, EditorStyles.label);

            if (Event.current.type == EventType.MouseDown && row.Contains(Event.current.mousePosition))
            {
                if (Event.current.button == 0)
                {
                    onSelect?.Invoke();
                    _consumedClick = true;
                    Event.current.Use();
                }
                else if (Event.current.button == 1)
                {
                    onSelect?.Invoke();
                    _consumedClick = true;
                }
            }
        }

        private void DrawInlineRenameField(Rect rect)
        {
            _renameFieldRect = rect;
            _consumedClick = true;
            GUI.SetNextControlName(InlineRenameControl);
            _renameBuffer = EditorGUI.TextField(rect, _renameBuffer);

            if (EditorApplication.timeSinceStartup <= _renameFocusUntil)
            {
                EditorGUI.FocusTextInControl(InlineRenameControl);
                GUI.FocusControl(InlineRenameControl);
                Repaint();
            }
        }

        /// <summary>
        /// Enter 确认重命名并清除选中；Esc 取消并清除选中。
        /// 须在 TextField 绘制前调用。
        /// </summary>
        private void HandleInlineRenameKeyboard()
        {
            if (_renameTarget == null)
            {
                return;
            }

            Event e = Event.current;
            if (e.type != EventType.KeyDown)
            {
                return;
            }

            bool isConfirm = e.keyCode == KeyCode.Return
                             || e.keyCode == KeyCode.KeypadEnter
                             || e.character == '\n'
                             || e.character == '\r';
            bool isCancel = e.keyCode == KeyCode.Escape;
            if (!isConfirm && !isCancel)
            {
                return;
            }

            if (isConfirm)
            {
                ApplyRename();
            }
            else
            {
                CancelRename();
            }

            ClearLeftSelection();
            e.Use();
            GUIUtility.keyboardControl = 0;
            GUI.FocusControl(null);
            Repaint();
        }

        private static void DrawRegionHeader(string title)
        {
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        }

        private void ShowLeftContextMenu()
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Create Domain"), false, () => CreateDomain("NewDomain"));

            bool hasSelection = _leftSelection != null;
            bool canMutateSelection = hasSelection && (_leftSelection is Domain || _leftSelection is BaseTask || _leftSelection is Sensor);
            bool isProtectedRoot = DomainAssetService.IsRootTask(_domain, _leftSelection);

            if (canMutateSelection)
            {
                if (isProtectedRoot)
                {
                    menu.AddDisabledItem(new GUIContent("Delete"));
                }
                else
                {
                    menu.AddItem(new GUIContent("Delete"), false, ContextDelete);
                }

                menu.AddItem(new GUIContent("Rename"), false, ContextRename);
                if (isProtectedRoot)
                {
                    menu.AddDisabledItem(new GUIContent("Duplicate"));
                }
                else
                {
                    menu.AddItem(new GUIContent("Duplicate"), false, ContextDuplicate);
                }
            }
            else
            {
                menu.AddDisabledItem(new GUIContent("Delete"));
                menu.AddDisabledItem(new GUIContent("Rename"));
                menu.AddDisabledItem(new GUIContent("Duplicate"));
            }

            if (_domain != null)
            {
                menu.AddItem(new GUIContent("Create Task/Compound Task"), false, () =>
                {
                    CompoundTask task = DomainAssetService.CreateCompoundTask(_domain, "CompoundTask");
                    ReloadGraph();
                    SelectLeft(task, syncGraph: true);
                    _status = $"已创建复合任务：{task.name}";
                });

                List<Type> primitiveTypes = DomainAssetService.GetConcretePrimitiveTaskTypes();
                if (primitiveTypes.Count == 0)
                {
                    menu.AddDisabledItem(new GUIContent("Create Task/Primitive Task/(无可用类型)"));
                }
                else
                {
                    for (int i = 0; i < primitiveTypes.Count; i++)
                    {
                        Type type = primitiveTypes[i];
                        string label = $"Create Task/Primitive Task/{TypeMenuLabel(type)}";
                        menu.AddItem(new GUIContent(label), false, () =>
                        {
                            PrimitiveTask task = DomainAssetService.CreatePrimitiveTask(_domain, type.Name, type);
                            ReloadGraph();
                            SelectLeft(task, syncGraph: true);
                            _status = $"已创建原子任务：{task.name}";
                        });
                    }
                }

                List<Type> sensorTypes = DomainAssetService.GetConcreteSensorTypes();
                if (sensorTypes.Count == 0)
                {
                    menu.AddDisabledItem(new GUIContent("Create Sensor/(无可用类型)"));
                }
                else
                {
                    for (int i = 0; i < sensorTypes.Count; i++)
                    {
                        Type type = sensorTypes[i];
                        string label = $"Create Sensor/{TypeMenuLabel(type)}";
                        menu.AddItem(new GUIContent(label), false, () =>
                        {
                            Sensor sensor = DomainAssetService.CreateSensor(_domain, type.Name, type);
                            SelectLeft(sensor, syncGraph: false);
                            _status = $"已创建 Sensor：{sensor.name}";
                        });
                    }
                }
            }
            else
            {
                menu.AddDisabledItem(new GUIContent("Create Task/Compound Task"));
                menu.AddDisabledItem(new GUIContent("Create Task/Primitive Task"));
                menu.AddDisabledItem(new GUIContent("Create Sensor"));
            }

            menu.ShowAsContext();
        }

        private void ContextDelete()
        {
            if (_leftSelection == null)
            {
                return;
            }

            Object target = _leftSelection;
            string name = target.name;
            if (!EditorUtility.DisplayDialog("Delete", $"删除 \"{name}\"？", "删除", "取消"))
            {
                return;
            }

            if (target is Domain domain)
            {
                DomainAssetService.DeleteDomain(domain);
                if (_domain == domain)
                {
                    _domain = null;
                }

                ClearLeftSelection();
                ReloadGraph();
                _status = $"已删除 Domain：{name}";
                return;
            }

            if (_domain == null)
            {
                return;
            }

            if (target is BaseTask task)
            {
                if (DomainAssetService.IsRootTask(_domain, task))
                {
                    EditorUtility.DisplayDialog("Delete", "Root Task 不可单独删除，请删除整个 Domain。", "确定");
                    return;
                }

                DomainAssetService.DestroySubAsset(_domain, task);
                ClearLeftSelection();
                ReloadGraph();
                _status = $"已删除 Task：{name}";
                return;
            }

            if (target is Sensor sensor)
            {
                DomainAssetService.RemoveSensor(_domain, sensor);
                ClearLeftSelection();
                _status = $"已删除 Sensor：{name}";
            }
        }

        private void ContextRename()
        {
            if (_leftSelection == null)
            {
                return;
            }

            BeginInlineRename(_leftSelection);
        }

        private void BeginInlineRename(Object target)
        {
            if (target == null)
            {
                return;
            }

            _renameTarget = target;
            _renameBuffer = target.name;
            _renameFocusUntil = EditorApplication.timeSinceStartup + 0.2;
            Repaint();
        }

        private void CancelRename()
        {
            _renameTarget = null;
            _renameBuffer = string.Empty;
            _renameFocusUntil = 0;
        }

        private void ApplyRename()
        {
            if (_renameTarget == null)
            {
                return;
            }

            Object target = _renameTarget;
            string name = _renameBuffer;
            CancelRename();

            if (string.IsNullOrWhiteSpace(name) || name == target.name)
            {
                return;
            }

            DomainAssetService.RenameObject(target, name);
            if (target is BaseTask)
            {
                ReloadGraph();
            }

            RefreshInspectorTitle();
            _status = $"Renamed: {name}";
        }

        private void ContextDuplicate()
        {
            if (_leftSelection == null)
            {
                return;
            }

            if (_leftSelection is Domain domain)
            {
                Domain copy = DomainAssetService.DuplicateDomain(domain);
                if (copy != null)
                {
                    LoadDomain(copy);
                    SelectLeft(copy, syncGraph: false);
                    _status = $"已复制 Domain：{copy.name}";
                }

                return;
            }

            if (_domain == null)
            {
                return;
            }

            if (_leftSelection is BaseTask task)
            {
                BaseTask copy = DomainAssetService.DuplicateTask(_domain, task);
                if (copy != null)
                {
                    ReloadGraph();
                    SelectLeft(copy, syncGraph: true);
                    _status = $"已复制 Task：{copy.name}";
                }

                return;
            }

            if (_leftSelection is Sensor sensor)
            {
                Sensor copy = DomainAssetService.DuplicateSensor(_domain, sensor);
                if (copy != null)
                {
                    SelectLeft(copy, syncGraph: false);
                    _status = $"已复制 Sensor：{copy.name}";
                }
            }
        }

        private void SelectLeft(Object target, bool syncGraph)
        {
            _leftSelection = target;

            _ignoreGraphSelection = true;
            if (syncGraph && target is BaseTask task)
            {
                _graphView?.TrySelectTask(task);
            }
            else
            {
                _graphView?.ClearSelection();
            }

            _ignoreGraphSelection = false;

            _inspector.SetAsset(target);
            RefreshInspectorTitle();
            Repaint();
        }

        private void ClearLeftSelection()
        {
            _leftSelection = null;
            _inspector.Clear();
            _ignoreGraphSelection = true;
            _graphView?.ClearSelection();
            _ignoreGraphSelection = false;
            RefreshInspectorTitle();
        }

        private void OnGraphTaskCreated(BaseTask task)
        {
            if (task == null)
            {
                return;
            }

            SelectLeft(task, syncGraph: true);
            _status = $"已创建 Task：{task.name}";
        }

        private void OnNodeSelected(HtnGraphNode node)
        {
            if (_ignoreGraphSelection)
            {
                return;
            }

            if (node == null)
            {
                // 仅清空图选中时：若左栏仍有资产选中，保持 Inspector 与左栏高亮
                if (_leftSelection != null)
                {
                    _inspector.SetAsset(_leftSelection);
                    RefreshInspectorTitle();
                    Repaint();
                    return;
                }

                _inspector.Clear();
                RefreshInspectorTitle();
                Repaint();
                return;
            }

            _leftSelection = node switch
            {
                PrimitiveTaskNode p => p.Task,
                CompoundTaskNode c => c.Task,
                _ => null
            };
            _inspector.SetNode(node);
            RefreshInspectorTitle();
            Repaint();
        }

        private void RefreshInspectorTitle()
        {
            _graphView?.RefreshFloatingInspector(_inspector.Title);
        }

        private void CreateDomain(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                name = "NewDomain";
            }

            Domain domain = DomainAssetService.CreateDomain(name);
            LoadDomain(domain);
            SelectLeft(domain, syncGraph: false);
            EditorGUIUtility.PingObject(domain);
            _status = "已创建 Domain：" + AssetDatabase.GetAssetPath(domain);
        }

        private void ImportHtn()
        {
            string path = EditorUtility.OpenFilePanel("Import HTN", HtnPaths.Folder, "json");
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            if (!HtnDomainTransfer.TryImport(path, out Domain domain, out string error))
            {
                Debug.LogError(error);
                _status = "Import HTN failed";
                EditorUtility.DisplayDialog("Import HTN 失败", TrimDialog(error), "OK");
                return;
            }

            LoadDomain(domain);
            _status = "已导入 " + AssetDatabase.GetAssetPath(domain);
        }

        private void ExportHtn()
        {
            if (_domain == null)
            {
                _status = "没有打开的 Domain";
                return;
            }

            string path = EditorUtility.SaveFilePanel(
                "Export HTN",
                HtnPaths.Folder,
                _domain.name + ".htn",
                "json");
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            if (!HtnDomainTransfer.TryExport(_domain, path, out string error))
            {
                Debug.LogError(error);
                _status = "Export HTN failed";
                EditorUtility.DisplayDialog("Export HTN 失败", TrimDialog(error), "OK");
                return;
            }

            _status = "已导出 " + HtnPaths.ToDisplayPath(path);
        }

        private static string TrimDialog(string message)
        {
            if (string.IsNullOrEmpty(message) || message.Length <= 1800)
            {
                return message ?? string.Empty;
            }

            return message.Substring(0, 1800) + "\n…完整列表见 Console。";
        }

        private void LoadDomain(Domain domain)
        {
            _domain = domain;
            _allListSelection = domain;
            _leftSelection = null;
            _inspector.Clear();
            if (_domain != null)
            {
                DomainAssetService.EnsureDefaultRoot(_domain);
                HtnEditorSettings.Current.lastDomainPath = AssetDatabase.GetAssetPath(_domain);
                HtnEditorSettings.Save();
                UniHtnAssetIcons.ApplyIcon(_domain);
                if (_domain.root != null)
                {
                    UniHtnAssetIcons.ApplyIcon(_domain.root);
                }

                foreach (BaseTask t in DomainAssetService.CollectTasks(_domain))
                {
                    UniHtnAssetIcons.ApplyIcon(t);
                }

                if (_domain.sensors != null)
                {
                    for (int i = 0; i < _domain.sensors.Count; i++)
                    {
                        UniHtnAssetIcons.ApplyIcon(_domain.sensors[i]);
                    }
                }
            }

            ReloadGraph();
        }

        private void ReloadGraph()
        {
            _graphView?.SetDomain(_domain);
            if (_leftSelection == null)
            {
                _inspector.Clear();
            }
            else
            {
                _inspector.SetAsset(_leftSelection);
            }

            RefreshInspectorTitle();
            Repaint();
        }

        private static string TypeMenuLabel(Type type)
        {
            return string.IsNullOrEmpty(type.Namespace) ? type.Name : $"{type.Name} ({type.Namespace})";
        }
    }
}
