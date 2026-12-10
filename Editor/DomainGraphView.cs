using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace UniHTN.Editor
{
    public sealed class DomainGraphView : GraphView
    {
        public event Action<HtnGraphNode> NodeSelected;
        public event Action DomainStructureChanged;
        public event Action<BaseTask> TaskCreated;

        private static StyleSheet _styleSheet;

        private Domain _domain;
        private DomainFloatingInspector _floatingInspector;
        private readonly Dictionary<string, HtnGraphNode> _nodes = new Dictionary<string, HtnGraphNode>();
        private readonly HashSet<int> _expandingTasks = new HashSet<int>();
        private IVisualElementScheduledItem _edgeRepaintSchedule;
        private IVisualElementScheduledItem _layoutSaveSchedule;
        private bool _visualRefreshQueued;
        private readonly List<Edge> _edgeBuffer = new List<Edge>(64);
        private Vector2 _lastLayoutSize;
        private bool _restoringLayout;
        private bool _isRebuilding;
        private EditorWindow _hostWindow;
        private DomainNodeSearchWindow _searchWindow;
        private readonly HtnEdgeConnectorListener _edgeListener;

        // SearchWindow 可能复制 Provider，待连接状态放 GraphView / 静态上才稳
        internal static DomainGraphView ActiveSearchGraphView { get; private set; }
        internal string PendingLinkSourceId { get; set; }
        internal PortLinkKind PendingLinkKind { get; set; }
        internal Vector2 PendingLinkGraphPosition { get; set; }

        public DomainGraphView()
        {
            _edgeListener = new HtnEdgeConnectorListener(this);
            HtnGraphNode.SharedEdgeListener = _edgeListener;

            this.AddManipulator(new ContentZoomer());
            this.AddManipulator(new ContentDragger());
            this.AddManipulator(new SelectionDragger());
            this.AddManipulator(new RectangleSelector());

            style.flexGrow = 1;
            SetBackgroundColor(DefaultBackgroundColor);
            StyleSheet sheet = GetStyleSheet();
            if (sheet != null)
            {
                styleSheets.Add(sheet);
            }

            graphViewChanged = OnGraphViewChanged;
            serializeGraphElements = OnSerialize;
            unserializeAndPaste = OnPaste;
            canPasteSerializedData = _ => false;
            viewTransformChanged = OnViewTransformChanged;

            RegisterCallback<MouseUpEvent>(OnGraphMouseUp);
            RegisterCallback<GeometryChangedEvent>(OnGraphGeometryChanged);
        }

        public static readonly Color DefaultBackgroundColor = new Color32(0x20, 0x20, 0x20, 255);

        public void SetHostWindow(EditorWindow hostWindow)
        {
            _hostWindow = hostWindow;
            EnsureSearchWindow();
        }

        public void SetBackgroundColor(Color color)
        {
            color.a = 1f;
            style.backgroundColor = color;
        }

        /// <summary>
        /// 模拟计划链路高亮：Method 选用轨迹 + 计划中的原子任务节点/相关边（橙色，区别选中青蓝）。
        /// </summary>
        internal void SetPlanHighlight(
            IReadOnlyList<PrimitiveTask> plan,
            IReadOnlyList<MethodPlanStep> methods)
        {
            ClearPlanHighlight();
            if ((plan == null || plan.Count == 0) && (methods == null || methods.Count == 0))
            {
                return;
            }

            var highlightNodes = new HashSet<HtnGraphNode>();
            if (_domain?.root is CompoundTask rootCompound)
            {
                HtnGraphNode rootNode = GetNode(AssetId(rootCompound));
                if (rootNode != null)
                {
                    highlightNodes.Add(rootNode);
                }
            }

            if (methods != null)
            {
                for (int i = 0; i < methods.Count; i++)
                {
                    MethodPlanStep step = methods[i];
                    if (step.Compound == null)
                    {
                        continue;
                    }

                    HtnGraphNode compoundNode = GetNode(AssetId(step.Compound));
                    if (compoundNode != null)
                    {
                        highlightNodes.Add(compoundNode);
                    }

                    MethodNode methodNode = GetNode(MethodNode.MethodId(step.Compound, step.MethodIndex)) as MethodNode;
                    if (methodNode != null)
                    {
                        highlightNodes.Add(methodNode);
                    }
                }
            }

            if (plan != null)
            {
                var planSet = new HashSet<PrimitiveTask>();
                for (int i = 0; i < plan.Count; i++)
                {
                    if (plan[i] != null)
                    {
                        planSet.Add(plan[i]);
                    }
                }

                foreach (HtnGraphNode node in _nodes.Values)
                {
                    if (node is PrimitiveTaskNode pn && pn.Task != null && planSet.Contains(pn.Task))
                    {
                        highlightNodes.Add(pn);
                    }
                }
            }

            foreach (HtnGraphNode node in highlightNodes)
            {
                node.PlanHighlighted = true;
            }

            // 两端都在高亮集合中的边一并着色
            foreach (GraphElement el in graphElements)
            {
                if (el is not HtnEdge edge)
                {
                    continue;
                }

                if (edge.output?.node is HtnGraphNode from
                    && edge.input?.node is HtnGraphNode to
                    && highlightNodes.Contains(from)
                    && highlightNodes.Contains(to))
                {
                    edge.PlanHighlighted = true;
                }
            }

            ScheduleVisualRefresh();
        }

        public void ClearPlanHighlight()
        {
            foreach (HtnGraphNode node in _nodes.Values)
            {
                if (node.PlanHighlighted)
                {
                    node.PlanHighlighted = false;
                }
            }

            foreach (GraphElement el in graphElements)
            {
                if (el is HtnEdge edge && edge.PlanHighlighted)
                {
                    edge.PlanHighlighted = false;
                }
            }
        }

        private void EnsureSearchWindow()
        {
            if (_searchWindow == null)
            {
                _searchWindow = ScriptableObject.CreateInstance<DomainNodeSearchWindow>();
            }

            _searchWindow.Initialize(this);
        }

        public enum PortLinkKind
        {
            MethodOut,
            SequenceOut
        }

        /// <summary>方法出港 / 任务顺序出港：拖到空白可链已有或新建任务。</summary>
        public bool CanCreateTaskFromOutput(Port output)
        {
            return TryGetPortLink(output, out _, out _);
        }

        public bool TryGetPortLink(Port output, out string sourceNodeId, out PortLinkKind kind)
        {
            sourceNodeId = null;
            kind = PortLinkKind.MethodOut;
            if (output == null || !output.enabledSelf || _domain == null)
            {
                return false;
            }

            if (IsRootTaskPort(output))
            {
                return false;
            }

            if (output.node is not HtnGraphNode node)
            {
                return false;
            }

            if (node is MethodNode method && output == method.HierarchyOut)
            {
                sourceNodeId = node.NodeId;
                kind = PortLinkKind.MethodOut;
                return true;
            }

            if ((HtnGraphNode.IsSequencePort(output) || output == node.SequenceOut)
                && (node is CompoundTaskNode || node is PrimitiveTaskNode))
            {
                sourceNodeId = node.NodeId;
                kind = PortLinkKind.SequenceOut;
                return true;
            }

            return false;
        }

        public void OpenCreateNodeSearch(Port output, Vector2 panelMousePosition)
        {
            if (!TryGetPortLink(output, out string sourceNodeId, out PortLinkKind kind))
            {
                return;
            }

            PendingLinkSourceId = sourceNodeId;
            PendingLinkKind = kind;
            PendingLinkGraphPosition = PanelMouseToContentPosition(panelMousePosition);
            ActiveSearchGraphView = this;

            EnsureSearchWindow();
            Vector2 screen = PanelMouseToScreenPosition(panelMousePosition);
            _searchWindow.Open(screen);
        }

        public Vector2 PanelMouseToScreenPosition(Vector2 panelMousePosition)
        {
            EditorWindow window = _hostWindow != null ? _hostWindow : EditorWindow.focusedWindow;
            if (window == null)
            {
                return GUIUtility.GUIToScreenPoint(panelMousePosition);
            }

            Vector2 windowLocal = this.ChangeCoordinatesTo(window.rootVisualElement, panelMousePosition);
            return window.position.position + windowLocal;
        }

        public Vector2 PanelMouseToContentPosition(Vector2 panelMousePosition)
        {
            Vector2 world = this.LocalToWorld(panelMousePosition);
            return contentViewContainer.WorldToLocal(world);
        }

        /// <summary>
        /// 可链接的已有任务：原子可跨 Method 共享；已经出现过的复合任务在连上时会复制。
        /// 排除 Root、源自身、本 Method 已引用的。
        /// </summary>
        public List<BaseTask> GetLinkableExistingTasks(string sourceNodeId, PortLinkKind kind)
        {
            var result = new List<BaseTask>();
            if (_domain == null)
            {
                return result;
            }

            HtnGraphNode source = string.IsNullOrEmpty(sourceNodeId) ? null : GetNode(sourceNodeId);
            MethodNode owner = source != null ? ResolveLinkOwner(source, kind) : null;
            ExecuteMethod ownerMethod = owner?.GetMethod();
            BaseTask sourceTask = GetTask(source);
            List<BaseTask> all = DomainAssetService.CollectTasks(_domain);
            for (int i = 0; i < all.Count; i++)
            {
                BaseTask task = all[i];
                if (task == null || task == _domain.root || task == sourceTask)
                {
                    continue;
                }

                if (task is not PrimitiveTask && task is not CompoundTask)
                {
                    continue;
                }

                bool copyCompound = task is CompoundTask shared
                                    && DomainAssetService.IsCompoundReferenced(_domain, shared);
                if (owner != null
                    && !copyCompound
                    && !DomainAssetService.CanAddTaskToMethod(_domain, owner.Owner, task))
                {
                    continue;
                }

                // 原子任务已在本 Method 中则不再列出；复合任务可以再选，选中后会复制一份
                if (!copyCompound && ownerMethod?.tasks != null && ownerMethod.tasks.Contains(task))
                {
                    continue;
                }

                if (kind == PortLinkKind.SequenceOut && source != null)
                {
                    HtnGraphNode taskNode = task is PrimitiveTask
                        ? null
                        : GetNode(AssetId(task));
                    if (taskNode != null && WouldCreateSequenceCycle(source, taskNode))
                    {
                        continue;
                    }
                }

                result.Add(task);
            }

            result.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return result;
        }

        /// <summary>
        /// 搜索窗选中后：不 Rebuild。直接 Ensure 节点、ConnectPorts、SyncMethodTasks。
        /// </summary>
        public void LinkTaskFromPendingPort(
            string sourceNodeId,
            PortLinkKind kind,
            DomainNodeSearchWindow.NodeSearchChoice choice,
            Vector2 graphContentPosition)
        {
            if (_domain == null || choice == null || !choice.IsValid || string.IsNullOrEmpty(sourceNodeId))
            {
                return;
            }

            HtnGraphNode source = GetNode(sourceNodeId);
            if (source == null)
            {
                Debug.LogWarning($"UniHTN: 找不到源节点 {sourceNodeId}，未连接。");
                return;
            }

            MethodNode owner = ResolveLinkOwner(source, kind);
            if (owner == null)
            {
                Debug.LogWarning("UniHTN: 无法确定所属 Method，未连接任务。");
                return;
            }

            ExecuteMethod method = owner.GetMethod();
            if (method == null)
            {
                Debug.LogWarning("UniHTN: Method 数据无效，未连接任务。");
                return;
            }

            DomainAssetService.EnsureDefaultRoot(_domain);

            BaseTask task;
            bool createdNew = false;
            if (choice.IsExisting)
            {
                task = choice.ExistingTask;
            }
            else if (choice.IsNewCompound)
            {
                task = DomainAssetService.CreateCompoundTask(
                    _domain,
                    MakeUniqueTaskName("Compound"),
                    saveAssets: false);
                createdNew = true;
            }
            else
            {
                task = DomainAssetService.CreatePrimitiveTask(
                    _domain,
                    MakeUniqueTaskName(choice.NewPrimitiveType.Name),
                    choice.NewPrimitiveType,
                    saveAssets: false);
                createdNew = true;
            }

            if (task == null || (task is not PrimitiveTask && task is not CompoundTask))
            {
                Debug.LogWarning("UniHTN: Method 仅支持原子或复合任务。");
                return;
            }

            if (task is CompoundTask sharedCompound
                && DomainAssetService.IsCompoundReferenced(_domain, sharedCompound))
            {
                task = DomainAssetService.DuplicateCompound(_domain, sharedCompound);
                createdNew = true;
            }

            if (!DomainAssetService.CanAddTaskToMethod(_domain, owner.Owner, task))
            {
                Debug.LogWarning($"UniHTN: 不能将 {task.name} 加入 Method（Root 或会造成分解环）。");
                return;
            }

            if (method.tasks != null && method.tasks.Contains(task))
            {
                Debug.LogWarning($"UniHTN: {task.name} 已在当前 Method 中。");
                return;
            }

            if (createdNew)
            {
                UniHtnAssetIcons.ApplyIcon(task);
            }

            HtnGraphNode lastNode = GetLastMethodTaskNode(owner);

            Undo.SetCurrentGroupName("Add Task To Method");
            int undoGroup = Undo.GetCurrentGroup();
            DomainAssetService.RecordComplete(owner.Owner, "Add Task To Method");
            method.tasks ??= new List<BaseTask>();
            method.tasks.Add(task);
            int slot = method.tasks.Count - 1;
            EditorUtility.SetDirty(owner.Owner);
            Undo.CollapseUndoOperations(undoGroup);

            HtnGraphNode target;
            if (task is PrimitiveTask primitive)
            {
                // 本 Method 链上独立画一个引用节点（同一资产在别的 Method 里另画）
                target = EnsurePrimitiveUsage(owner, slot, primitive);
            }
            else
            {
                target = EnsureTaskNode(task);
            }

            if (target?.HierarchyIn == null)
            {
                Debug.LogWarning($"UniHTN: 无法创建任务节点 {task.name}。");
                return;
            }

            PlaceNodeToRightOf(lastNode != null ? lastNode : owner, target);
            if (lastNode == null)
            {
                ConnectMethodToTask(owner, target);
            }
            else
            {
                ConnectSequence(lastNode, target);
            }

            owner.RefreshBody();

            ScheduleSaveLayout();
            RepaintAllEdges();
            ScheduleVisualRefresh();
            ClearSelection();
            AddToSelection(target);
            NotifyNodeSelected(target);
            if (createdNew)
            {
                TaskCreated?.Invoke(task);
            }

            DomainStructureChanged?.Invoke();
        }

        /// <summary>当前 Method 绘制链上最后一个任务节点（按槽位引用 ID）。</summary>
        private HtnGraphNode GetLastMethodTaskNode(MethodNode owner)
        {
            ExecuteMethod method = owner?.GetMethod();
            if (owner?.Owner == null || method?.tasks == null || method.tasks.Count == 0)
            {
                return null;
            }

            for (int i = method.tasks.Count - 1; i >= 0; i--)
            {
                if (method.tasks[i] == null)
                {
                    continue;
                }

                HtnGraphNode node = GetNode(
                    PrimitiveTaskNode.UsageNodeId(owner.Owner, owner.MethodIndex, i));
                if (node != null)
                {
                    return node;
                }
            }

            return null;
        }

        private string MakeUniqueTaskName(string baseName)
        {
            return DomainAssetService.MakeUniqueSubAssetName(
                _domain,
                string.IsNullOrWhiteSpace(baseName) ? "Task" : baseName);
        }

        private MethodNode ResolveLinkOwner(HtnGraphNode source, PortLinkKind kind)
        {
            if (kind == PortLinkKind.MethodOut && source is MethodNode method)
            {
                return method;
            }

            if (kind == PortLinkKind.SequenceOut)
            {
                BaseTask task = GetTask(source);
                return FindMethodOwningTask(task) ?? FindMethodOwningOrLeading(task);
            }

            return null;
        }

        private void OnGraphGeometryChanged(GeometryChangedEvent evt)
        {
            if (evt.target != this)
            {
                return;
            }

            Vector2 size = layout.size;
            if ((size - _lastLayoutSize).sqrMagnitude < 0.25f)
            {
                return;
            }

            _lastLayoutSize = size;
            ScheduleEdgeRepaint();
        }

        /// <summary>
        /// 分栏缩放 / 拖节点时重绘连线，绝不 RemoveElement（否则会走 graphViewChanged 删掉 Domain 数据）。
        /// </summary>
        public void ScheduleEdgeRepaint()
        {
            // 拖动中需要尽快刷新，延迟过长会看起来像「线消失了」
            _edgeRepaintSchedule?.Pause();
            _edgeRepaintSchedule = schedule.Execute(RepaintAllEdges).StartingIn(0);
        }

        private void RepaintAllEdges()
        {
            _edgeBuffer.Clear();
            foreach (Edge edge in edges)
            {
                if (edge != null)
                {
                    _edgeBuffer.Add(edge);
                }
            }

            for (int i = 0; i < _edgeBuffer.Count; i++)
            {
                Edge edge = _edgeBuffer[i];
                if (edge.parent == null)
                {
                    continue;
                }

                try
                {
                    edge.UpdateEdgeControl();
                    edge.edgeControl?.UpdateLayout();
                    edge.MarkDirtyRepaint();
                }
                catch
                {
                    // 拖动布局中间帧偶发无效坐标，忽略单次失败
                }
            }

            MarkDirtyRepaint();
        }

        private static StyleSheet GetStyleSheet()
        {
            if (_styleSheet != null)
            {
                return _styleSheet;
            }

            string[] guids = AssetDatabase.FindAssets("DomainGraphView t:MonoScript");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!path.EndsWith("DomainGraphView.cs", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string ussPath = Path.ChangeExtension(path.Replace('\\', '/'), ".uss");
                _styleSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(ussPath);
                break;
            }

            return _styleSheet;
        }

        private void OnGraphMouseUp(MouseUpEvent evt)
        {
            // 点击悬浮 Inspector 不应改变图选中 / 左栏选中
            if (IsUnderFloatingInspector(evt.target as VisualElement))
            {
                return;
            }

            NotifySelection();
        }

        private static bool IsUnderFloatingInspector(VisualElement ve)
        {
            while (ve != null)
            {
                if (ve is DomainFloatingInspector)
                {
                    return true;
                }

                ve = ve.parent;
            }

            return false;
        }

        /// <summary>
        /// 将悬浮 Inspector 叠在 GraphView 上（不进 contentViewContainer，故不随画布缩放/平移）。
        /// </summary>
        public void AttachFloatingInspector(DomainNodeInspector inspector)
        {
            if (_floatingInspector != null || inspector == null)
            {
                return;
            }

            _floatingInspector = new DomainFloatingInspector(inspector);
            Add(_floatingInspector);
            _floatingInspector.BringToFront();
        }

        public void SetFloatingInspectorVisible(bool visible)
        {
            _floatingInspector?.SetVisible(visible);
            if (visible)
            {
                _floatingInspector?.BringToFront();
            }
        }

        public void RefreshFloatingInspector(string title)
        {
            _floatingInspector?.RefreshTitle(title);
            _floatingInspector?.BringToFront();
        }

        public void UpdateCompoundMethodPortLabel(CompoundTask owner, int methodIndex, string methodName)
        {
            if (owner == null)
            {
                return;
            }

            if (GetNode(AssetId(owner)) is CompoundTaskNode compound)
            {
                compound.UpdateMethodPortLabel(methodIndex, methodName);
            }
        }

        public void SetDomain(Domain domain)
        {
            _domain = domain;
            if (_domain != null)
            {
                DomainAssetService.EnsureDefaultRoot(_domain);
                DomainAssetService.SeparateSharedCompounds(_domain);
            }

            Rebuild();
        }

        public void Rebuild()
        {
            // DeleteElements 会走 graphViewChanged；必须抑制，否则会被当成「用户删除」毁掉 Domain 数据
            _isRebuilding = true;
            _layoutSaveSchedule?.Pause();
            try
            {
                DeleteElements(graphElements.Where(e => !(e is DomainFloatingInspector)).ToList());
                _nodes.Clear();
                _expandingTasks.Clear();

                if (_domain?.root == null)
                {
                    _floatingInspector?.BringToFront();
                    return;
                }

                BuildFromRoot(_domain.root);
                CreateHierarchyEdges();
                RefreshRootSequencePorts();
                ApplyPersistedOrAutoLayout();
                _floatingInspector?.BringToFront();
                ScheduleVisualRefresh();
            }
            finally
            {
                _isRebuilding = false;
            }
        }

        /// <summary>
        /// 节点布局稳定后重刷描边/拉伸层与全部连线。
        /// </summary>
        public void ScheduleVisualRefresh()
        {
            if (_visualRefreshQueued)
            {
                return;
            }

            _visualRefreshQueued = true;
            schedule.Execute(() =>
            {
                RefreshAllNodeVisuals();
                RepaintAllEdges();
            }).StartingIn(0);
            // 布局在首帧之后才稳定，补一次连线即可，避免连续四次全图重绘
            schedule.Execute(() =>
            {
                _visualRefreshQueued = false;
                RepaintAllEdges();
            }).StartingIn(50);
        }

        private void RefreshAllNodeVisuals()
        {
            foreach (HtnGraphNode node in _nodes.Values)
            {
                node?.RefreshVisualChrome();
            }

            MarkDirtyRepaint();
        }

        private void RefreshRootSequencePorts()
        {
            foreach (HtnGraphNode node in _nodes.Values)
            {
                if (node is CompoundTaskNode compound)
                {
                    // 根复合：任务入/出港全禁，只保留方法出港
                    bool enableTaskPorts = compound.Task != null && compound.Task != _domain.root;
                    compound.SetTaskPortsEnabled(enableTaskPorts);
                }
            }
        }

        private void ApplyPersistedOrAutoLayout()
        {
            string path = GetDomainAssetPath();
            bool restoredNodes = false;
            if (DomainGraphLayoutStore.TryLoad(
                    path,
                    out Vector2 viewPos,
                    out float scale,
                    out Dictionary<string, DomainGraphLayoutStore.NodeLayout> nodeLayouts))
            {
                restoredNodes = ApplyNodeLayouts(nodeLayouts);
                schedule.Execute(() =>
                {
                    _restoringLayout = true;
                    UpdateViewTransform(new Vector3(viewPos.x, viewPos.y, 0f), new Vector3(scale, scale, 1f));
                    _restoringLayout = false;
                    ScheduleVisualRefresh();
                }).StartingIn(0);
            }

            if (!restoredNodes)
            {
                AutoLayout();
                ScheduleSaveLayout();
                ScheduleVisualRefresh();
            }
        }

        private bool ApplyNodeLayouts(Dictionary<string, DomainGraphLayoutStore.NodeLayout> nodeLayouts)
        {
            if (nodeLayouts == null || nodeLayouts.Count == 0)
            {
                return false;
            }

            int applied = 0;
            foreach (HtnGraphNode node in _nodes.Values)
            {
                string id = DomainGraphLayoutStore.StableNodeId(node);
                if (string.IsNullOrEmpty(id) || !nodeLayouts.TryGetValue(id, out DomainGraphLayoutStore.NodeLayout saved))
                {
                    continue;
                }

                node.ApplyPersistedFold(saved.Expanded);
                Rect current = node.GetPosition();
                float w = saved.Rect.width > 1f ? saved.Rect.width : current.width;
                float h = saved.Rect.height > 1f ? saved.Rect.height : current.height;
                node.SetPosition(new Rect(saved.Rect.x, saved.Rect.y, w, h));
                applied++;
            }

            if (applied > 0)
            {
                ScheduleVisualRefresh();
            }

            return applied > 0;
        }

        private void OnViewTransformChanged(GraphView _)
        {
            if (_restoringLayout)
            {
                return;
            }

            ScheduleSaveLayout();
        }

        public void SaveLayoutNow()
        {
            _layoutSaveSchedule?.Pause();
            PersistLayout();
        }

        public void ScheduleSaveLayout()
        {
            if (_domain == null || _restoringLayout || _isRebuilding)
            {
                return;
            }

            _layoutSaveSchedule?.Pause();
            _layoutSaveSchedule = schedule.Execute(PersistLayout).StartingIn(200);
        }

        private void PersistLayout()
        {
            string path = GetDomainAssetPath();
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            var nodeLayouts = new Dictionary<string, DomainGraphLayoutStore.NodeLayout>(StringComparer.Ordinal);
            foreach (HtnGraphNode node in _nodes.Values)
            {
                string id = DomainGraphLayoutStore.StableNodeId(node);
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }

                nodeLayouts[id] = new DomainGraphLayoutStore.NodeLayout(node.GetPosition(), node.expanded);
            }

            Vector3 pos = viewTransform.position;
            float scale = viewTransform.scale.x;
            DomainGraphLayoutStore.Save(path, new Vector2(pos.x, pos.y), scale, nodeLayouts);
        }

        private string GetDomainAssetPath()
        {
            if (_domain == null)
            {
                return null;
            }

            string path = AssetDatabase.GetAssetPath(_domain);
            return string.IsNullOrEmpty(path) ? null : path.Replace('\\', '/');
        }

        public override EventPropagation DeleteSelection()
        {
            // 只统计节点；边会随节点一起删，不计入提示数量
            int nodeCount = 0;
            foreach (ISelectable selectable in selection)
            {
                if (selectable is DomainFloatingInspector)
                {
                    continue;
                }

                if (selectable is CompoundTaskNode compound && _domain != null && compound.Task == _domain.root)
                {
                    continue;
                }

                if (selectable is HtnGraphNode)
                {
                    nodeCount++;
                }
            }

            if (nodeCount <= 0)
            {
                // 仅选中边时也允许删，但提示条数用边数
                int edgeOnly = 0;
                foreach (ISelectable selectable in selection)
                {
                    if (selectable is Edge)
                    {
                        edgeOnly++;
                    }
                }

                if (edgeOnly <= 0)
                {
                    return EventPropagation.Continue;
                }

                if (!EditorUtility.DisplayDialog(
                        "删除确认",
                        $"确定删除选中的 {edgeOnly} 条连线吗？",
                        "删除",
                        "取消"))
                {
                    return EventPropagation.Stop;
                }

                return base.DeleteSelection();
            }

            if (!EditorUtility.DisplayDialog(
                    "删除确认",
                    $"确定删除选中的 {nodeCount} 个节点吗？\n任务节点会从 Domain 中移除，此操作可通过 Undo 撤销。",
                    "删除",
                    "取消"))
            {
                return EventPropagation.Stop;
            }

            return base.DeleteSelection();
        }

        public override List<Port> GetCompatiblePorts(Port startPort, NodeAdapter nodeAdapter)
        {
            var result = new List<Port>();
            ports.ForEach(port =>
            {
                if (port == startPort || port.node == startPort.node || port.direction == startPort.direction)
                {
                    return;
                }

                if (startPort.node is not HtnGraphNode startNode || port.node is not HtnGraphNode endNode)
                {
                    return;
                }

                if (!ArePortsCompatible(startPort, startNode, port, endNode))
                {
                    return;
                }

                result.Add(port);
            });
            return result;
        }

        private bool ArePortsCompatible(Port startPort, HtnGraphNode startNode, Port endPort, HtnGraphNode endNode)
        {
            // 统一成 output -> input 方向判断
            Port output = startPort.direction == Direction.Output ? startPort : endPort;
            Port input = startPort.direction == Direction.Input ? startPort : endPort;
            HtnGraphNode from = output.node as HtnGraphNode;
            HtnGraphNode to = input.node as HtnGraphNode;
            if (from == null || to == null || !output.enabledSelf || !input.enabledSelf)
            {
                return false;
            }

            // 根复合的任务入/出港不可连（只许方法出港）
            if (IsRootTaskPort(output) || IsRootTaskPort(input))
            {
                return false;
            }

            bool toIsTask = to is CompoundTaskNode || to is PrimitiveTaskNode;

            // Compound 方法出港 -> 仅同属该 Compound 的 Method
            if (from is CompoundTaskNode compound && compound.GetMethodIndex(output) >= 0)
            {
                return to is MethodNode method && method.Owner == compound.Task;
            }

            // Method 出港 -> 原子可共享；已出现过的复合任务落下后会复制，不再接到同一个节点
            if (from is MethodNode methodFrom && toIsTask)
            {
                BaseTask task = GetTask(to);
                if (task == null)
                {
                    return false;
                }

                if (task is CompoundTask sharedCompound
                    && DomainAssetService.IsCompoundReferenced(_domain, sharedCompound))
                {
                    return true;
                }

                if (!DomainAssetService.CanAddTaskToMethod(_domain, methodFrom.Owner, task))
                {
                    return false;
                }

                if (task is PrimitiveTask)
                {
                    // 已有本 Method→该任务的边则不再连；数据列表含引用但边缺失时仍允许补连
                    if (methodFrom.HierarchyOut?.connections != null)
                    {
                        foreach (Edge existing in methodFrom.HierarchyOut.connections)
                        {
                            if (GetTask(existing.input?.node as HtnGraphNode) == task)
                            {
                                return false;
                            }
                        }
                    }

                    return true;
                }

                return FindMethodOwningTask(task) == null;
            }

            // 顺序出港：顺序链自环 + 复合分解环
            if (HtnGraphNode.IsSequencePort(output) && toIsTask)
            {
                BaseTask fromTask = GetTask(from);
                BaseTask toTask = GetTask(to);
                if (fromTask == null || toTask == null || from == to)
                {
                    return false;
                }

                if (WouldCreateSequenceCycle(from, to))
                {
                    return false;
                }

                if (toTask is CompoundTask sharedCompound
                    && DomainAssetService.IsCompoundReferenced(_domain, sharedCompound))
                {
                    return true;
                }

                MethodNode chainOwner = FindMethodOwningOrLeading(fromTask)
                                       ?? FindMethodOwningOrLeading(toTask);
                if (chainOwner != null
                    && !DomainAssetService.CanAddTaskToMethod(_domain, chainOwner.Owner, toTask))
                {
                    return false;
                }

                if (toTask is CompoundTask && FindMethodOwningTask(toTask) != null)
                {
                    return false;
                }

                return true;
            }

            return false;
        }

        private bool IsRootTaskPort(Port port)
        {
            if (port?.node is not CompoundTaskNode compound || _domain?.root == null)
            {
                return false;
            }

            if (compound.Task != _domain.root)
            {
                return false;
            }

            return port == compound.HierarchyIn
                   || port == compound.SequenceOut
                   || HtnGraphNode.IsSequencePort(port);
        }

        private MethodNode FindMethodOwningTask(BaseTask task)
        {
            if (task == null)
            {
                return null;
            }

            foreach (HtnGraphNode node in _nodes.Values)
            {
                if (node is not MethodNode methodNode)
                {
                    continue;
                }

                ExecuteMethod method = methodNode.GetMethod();
                if (method?.tasks == null)
                {
                    continue;
                }

                for (int i = 0; i < method.tasks.Count; i++)
                {
                    if (method.tasks[i] == task)
                    {
                        return methodNode;
                    }
                }
            }

            return null;
        }

        private bool WouldCreateSequenceCycle(HtnGraphNode from, HtnGraphNode to)
        {
            // 若从 to 沿顺序出港能走到 from，再连 from->to 就会成环
            HtnGraphNode walk = to;
            var seen = new HashSet<string>();
            while (walk != null && seen.Add(walk.NodeId))
            {
                if (walk == from)
                {
                    return true;
                }

                walk = GetSequenceSuccessor(walk);
            }

            return false;
        }

        private static HtnGraphNode GetSequenceSuccessor(HtnGraphNode node)
        {
            Port sequence = node?.SequenceOut;
            if (sequence?.connections == null || !sequence.enabledSelf)
            {
                return null;
            }

            foreach (Edge edge in sequence.connections)
            {
                if (edge.input?.node is HtnGraphNode next)
                {
                    return next;
                }
            }

            return null;
        }

        private void BuildFromRoot(BaseTask root)
        {
            if (root is CompoundTask compound)
            {
                EnsureCompound(compound);
                if (compound.methods == null)
                {
                    return;
                }

                for (int m = 0; m < compound.methods.Count; m++)
                {
                    ExecuteMethod method = compound.methods[m];
                    if (method == null)
                    {
                        continue;
                    }

                    MethodNode methodNode = EnsureMethod(compound, m, method.name);
                    ConnectCompoundToMethod((CompoundTaskNode)GetNode(AssetId(compound)), methodNode, m);
                    ConnectMethodTaskChain(methodNode, method);
                }
            }
            else if (root is PrimitiveTask primitive)
            {
                EnsurePrimitive(primitive);
            }
        }

        private void ConnectMethodTaskChain(MethodNode methodNode, ExecuteMethod method)
        {
            if (methodNode == null || method?.tasks == null)
            {
                return;
            }

            // 每个 Method 独立画一条链：槽位 i 各画一个节点，顺序即连接关系（共享资产也会画多份）
            HtnGraphNode previous = null;
            for (int t = 0; t < method.tasks.Count; t++)
            {
                BaseTask sub = method.tasks[t];
                if (sub == null)
                {
                    continue;
                }

                HtnGraphNode child;
                if (sub is PrimitiveTask primitive)
                {
                    child = EnsurePrimitiveUsage(methodNode, t, primitive);
                }
                else
                {
                    // 复合任务每个对象只画一个节点；共享引用会先被复制成新对象
                    child = EnsureTaskNode(sub);
                }

                if (child == null)
                {
                    continue;
                }

                if (previous == null)
                {
                    ConnectMethodToTask(methodNode, child);
                }
                else
                {
                    ConnectSequence(previous, child);
                }

                Rect pos = child.GetPosition();
                if (pos.x * pos.x + pos.y * pos.y < 1f)
                {
                    PlaceNodeToRightOf(previous ?? methodNode, child);
                }

                previous = child;
            }
        }

        /// <summary>按 Method 槽位创建原子任务绘制节点；同一资产在不同槽位/Method 各一份。</summary>
        private PrimitiveTaskNode EnsurePrimitiveUsage(MethodNode methodNode, int slot, PrimitiveTask task)
        {
            if (methodNode?.Owner == null || task == null)
            {
                return null;
            }

            string id = PrimitiveTaskNode.UsageNodeId(methodNode.Owner, methodNode.MethodIndex, slot);
            if (_nodes.TryGetValue(id, out HtnGraphNode existing))
            {
                return (PrimitiveTaskNode)existing;
            }

            var node = new PrimitiveTaskNode(task, methodNode.Owner, methodNode.MethodIndex, slot);
            _nodes[id] = node;
            AddElement(node);
            return node;
        }

        private HtnGraphNode EnsureTaskNode(BaseTask task)
        {
            if (task is CompoundTask c)
            {
                bool first = _expandingTasks.Add(c.GetInstanceID());
                EnsureCompound(c);
                if (first && c.methods != null)
                {
                    for (int m = 0; m < c.methods.Count; m++)
                    {
                        ExecuteMethod method = c.methods[m];
                        if (method == null)
                        {
                            continue;
                        }

                        MethodNode methodNode = EnsureMethod(c, m, method.name);
                        ConnectCompoundToMethod((CompoundTaskNode)GetNode(AssetId(c)), methodNode, m);
                        ConnectMethodTaskChain(methodNode, method);
                    }
                }

                return GetNode(AssetId(c));
            }

            if (task is PrimitiveTask p)
            {
                return EnsurePrimitive(p);
            }

            return null;
        }

        private CompoundTaskNode EnsureCompound(CompoundTask task)
        {
            string id = AssetId(task);
            if (_nodes.TryGetValue(id, out HtnGraphNode existing))
            {
                // 不在此处 RebuildMethodPorts：会拆掉已有方法出港上的边
                return (CompoundTaskNode)existing;
            }

            var node = new CompoundTaskNode(task);
            _nodes[id] = node;
            AddElement(node);
            return node;
        }

        private PrimitiveTaskNode EnsurePrimitive(PrimitiveTask task)
        {
            string id = AssetId(task);
            if (_nodes.TryGetValue(id, out HtnGraphNode existing))
            {
                return (PrimitiveTaskNode)existing;
            }

            var node = new PrimitiveTaskNode(task);
            _nodes[id] = node;
            AddElement(node);
            return node;
        }

        private MethodNode EnsureMethod(CompoundTask owner, int index, string name)
        {
            string id = MethodNode.MethodId(owner, index);
            if (_nodes.TryGetValue(id, out HtnGraphNode existing))
            {
                return (MethodNode)existing;
            }

            var node = new MethodNode(owner, index, name);
            _nodes[id] = node;
            AddElement(node);
            return node;
        }

        private void CreateHierarchyEdges()
        {
            // ConnectHierarchy 已在构建时添加；此处无需重复
        }

        private void ConnectCompoundToMethod(CompoundTaskNode compound, MethodNode method, int methodIndex)
        {
            if (compound == null || method == null)
            {
                return;
            }

            Port output = compound.GetMethodPort(methodIndex);
            Port input = method.HierarchyIn;
            if (output == null || input == null)
            {
                return;
            }

            ConnectPorts(output, input);
            // 方法口在 extension 里时，强制按复合→方法着色，避免被其它边刷成黄
            foreach (Edge edge in output.connections)
            {
                if (edge is HtnEdge htn && edge.input == input)
                {
                    htn.ApplyStyle();
                }
            }
        }

        private void ConnectMethodToTask(MethodNode method, HtnGraphNode taskNode)
        {
            if (method?.HierarchyOut == null || taskNode?.HierarchyIn == null)
            {
                return;
            }

            ConnectPorts(method.HierarchyOut, taskNode.HierarchyIn);
        }

        private void ConnectSequence(HtnGraphNode from, HtnGraphNode to)
        {
            Port output = from?.SequenceOut;
            Port input = to?.HierarchyIn;
            if (output == null || input == null || !output.enabledSelf)
            {
                return;
            }

            ConnectPorts(output, input);
        }

        private void ConnectPorts(Port output, Port input)
        {
            foreach (Edge e in output.connections)
            {
                if (e.input == input)
                {
                    return;
                }
            }

            HtnEdge edge = HtnEdge.Create(output, input);
            AddElement(edge);
            edge.ApplyStyle();
            edge.schedule.Execute(edge.ApplyStyle).StartingIn(0);
            edge.schedule.Execute(edge.ApplyStyle).StartingIn(16);
            edge.schedule.Execute(() =>
            {
                edge.UpdateEdgeControl();
                edge.MarkDirtyRepaint();
            }).StartingIn(50);
        }

        private GraphViewChange OnGraphViewChanged(GraphViewChange change)
        {
            // Rebuild 清图时不要当作用户删除去改 Domain / 存空布局
            if (_isRebuilding)
            {
                return change;
            }

            if (change.edgesToCreate != null)
            {
                var replacements = new List<Edge>();
                for (int i = 0; i < change.edgesToCreate.Count; i++)
                {
                    Edge edge = change.edgesToCreate[i];
                    if (edge is HtnEdge htn)
                    {
                        ApplyNewEdge(htn);
                        htn.schedule.Execute(htn.ApplyStyle);
                        replacements.Add(htn);
                        continue;
                    }

                    Port output = edge.output;
                    Port input = edge.input;
                    if (output == null || input == null)
                    {
                        continue;
                    }

                    output.Disconnect(edge);
                    input.Disconnect(edge);
                    HtnEdge styled = HtnEdge.Create(output, input);
                    ApplyNewEdge(styled);
                    styled.schedule.Execute(styled.ApplyStyle);
                    replacements.Add(styled);
                }

                change.edgesToCreate.Clear();
                change.edgesToCreate.AddRange(replacements);
            }

            if (change.elementsToRemove != null)
            {
                // 根节点 / 悬浮 Inspector 不可删
                for (int i = change.elementsToRemove.Count - 1; i >= 0; i--)
                {
                    GraphElement el = change.elementsToRemove[i];
                    if (el is DomainFloatingInspector
                        || (el is CompoundTaskNode compound && _domain != null && compound.Task == _domain.root))
                    {
                        change.elementsToRemove.RemoveAt(i);
                    }
                }

                var removedNodes = new List<HtnGraphNode>();
                var dirtyMethods = new HashSet<MethodNode>();
                bool removedMethod = false;
                bool hadRemovals = change.elementsToRemove.Count > 0;

                for (int i = 0; i < change.elementsToRemove.Count; i++)
                {
                    GraphElement el = change.elementsToRemove[i];
                    if (el is Edge edge)
                    {
                        CollectMethodsAffectedByEdge(edge, dirtyMethods);
                    }
                    else if (el is HtnGraphNode node)
                    {
                        removedNodes.Add(node);
                    }
                }

                HandleRemovedNodesInOrder(removedNodes, dirtyMethods, ref removedMethod);

                if (hadRemovals)
                {
                    // 删节点时 Detach 已改 tasks；禁止再 SyncFromEdges（会把未删任务也清空）
                    bool hasNodeRemovals = removedNodes.Count > 0;
                    HashSet<MethodNode> methodsToSync = hasNodeRemovals ? null : dirtyMethods;
                    bool rebuildGraph = hasNodeRemovals || removedMethod;
                    schedule.Execute(() =>
                    {
                        if (methodsToSync != null)
                        {
                            foreach (MethodNode method in methodsToSync)
                            {
                                if (method != null && _nodes.ContainsKey(method.NodeId))
                                {
                                    SyncMethodTasksFromEdges(method);
                                    method.RefreshBody();
                                }
                            }
                        }

                        if (_domain != null)
                        {
                            EditorUtility.SetDirty(_domain);
                        }

                        ScheduleSaveLayout();
                        DomainStructureChanged?.Invoke();
                        if (rebuildGraph)
                        {
                            Rebuild();
                        }
                        else
                        {
                            RepaintAllEdges();
                        }
                    }).StartingIn(0);
                }
            }

            if (change.movedElements != null && change.movedElements.Count > 0)
            {
                ScheduleEdgeRepaint();
                ScheduleSaveLayout();
            }

            return change;
        }

        private void CollectMethodsAffectedByEdge(Edge edge, HashSet<MethodNode> dirtyMethods)
        {
            if (edge?.output?.node is not HtnGraphNode from)
            {
                return;
            }

            if (from is MethodNode methodNode)
            {
                dirtyMethods.Add(methodNode);
                return;
            }

            if (HtnGraphNode.IsSequencePort(edge.output) || edge.output == from.SequenceOut)
            {
                MethodNode owner = FindMethodOwningOrLeading(GetTask(from))
                                  ?? FindMethodOwningOrLeading(GetTask(edge.input?.node as HtnGraphNode));
                if (owner != null)
                {
                    dirtyMethods.Add(owner);
                }
            }
        }

        /// <summary>
        /// 图上删除节点时同步 Domain：任务移出 Method.tasks 并销毁子资产；方法从 Compound.methods 移除。
        /// </summary>
        /// <returns>是否删除了 Method 节点（需要 Rebuild）。</returns>
        private bool HandleNodeRemovedFromGraph(HtnGraphNode node, HashSet<MethodNode> dirtyMethods)
        {
            if (node == null)
            {
                return false;
            }

            _nodes.Remove(node.NodeId);

            if (node is MethodNode methodNode)
            {
                CompoundTask owner = methodNode.Owner;
                // Owner 可能已在同批删除中被 Destroy（Unity 假 null）
                if (owner == null)
                {
                    return true;
                }

                int index = methodNode.MethodIndex;
                if (owner.methods != null && index >= 0 && index < owner.methods.Count)
                {
                    DomainAssetService.RecordComplete(owner, "Delete Method");
                    owner.methods.RemoveAt(index);
                    EditorUtility.SetDirty(owner);
                }

                return true;
            }

            // Method 链上的引用节点：只从该 Method.tasks 去掉这一槽，不销毁共享资产
            if (node is PrimitiveTaskNode usage && usage.IsMethodUsage)
            {
                CompoundTask owner = usage.UsageOwner;
                if (owner?.methods != null
                    && usage.UsageMethodIndex >= 0
                    && usage.UsageMethodIndex < owner.methods.Count)
                {
                    ExecuteMethod method = owner.methods[usage.UsageMethodIndex];
                    if (method?.tasks != null)
                    {
                        DomainAssetService.RecordComplete(owner, "Remove Task From Method");
                        if (usage.UsageSlot >= 0
                            && usage.UsageSlot < method.tasks.Count
                            && method.tasks[usage.UsageSlot] == usage.Task)
                        {
                            method.tasks.RemoveAt(usage.UsageSlot);
                        }
                        else
                        {
                            method.tasks.Remove(usage.Task);
                        }

                        EditorUtility.SetDirty(owner);
                        MethodNode usageMethod = GetNode(
                            MethodNode.MethodId(owner, usage.UsageMethodIndex)) as MethodNode;
                        if (usageMethod != null)
                        {
                            dirtyMethods.Add(usageMethod);
                        }
                    }
                }

                return false;
            }

            BaseTask task = GetTask(node);
            if (task == null)
            {
                return false;
            }

            MethodNode ownerMethod = FindMethodOwningTask(task) ?? FindMethodOwningOrLeading(task);
            if (ownerMethod != null)
            {
                dirtyMethods.Add(ownerMethod);
            }

            if (_domain != null && !DomainAssetService.IsRootTask(_domain, task))
            {
                DomainAssetService.DestroySubAsset(_domain, task);
            }

            return false;
        }

        /// <summary>先删任务再删 Method，避免 Owner 已销毁还 Undo.RecordObject。</summary>
        private void HandleRemovedNodesInOrder(List<HtnGraphNode> removedNodes, HashSet<MethodNode> dirtyMethods, ref bool removedMethod)
        {
            var tasks = new List<HtnGraphNode>();
            var methods = new List<MethodNode>();
            for (int i = 0; i < removedNodes.Count; i++)
            {
                HtnGraphNode n = removedNodes[i];
                if (n is MethodNode m)
                {
                    methods.Add(m);
                }
                else
                {
                    tasks.Add(n);
                }
            }

            for (int i = 0; i < tasks.Count; i++)
            {
                HandleNodeRemovedFromGraph(tasks[i], dirtyMethods);
            }

            for (int i = 0; i < methods.Count; i++)
            {
                if (HandleNodeRemovedFromGraph(methods[i], dirtyMethods))
                {
                    removedMethod = true;
                }
            }
        }

        private void ApplyNewEdge(Edge edge)
        {
            if (edge?.output?.node is not HtnGraphNode from || edge.input?.node is not HtnGraphNode to)
            {
                return;
            }

            if (from is CompoundTaskNode compound && to is MethodNode method)
            {
                if (compound.GetMethodIndex(edge.output) < 0 || method.Owner != compound.Task)
                {
                    schedule.Execute(() =>
                    {
                        if (edge != null)
                        {
                            RemoveElement(edge);
                        }
                    });
                }

                return;
            }

            if (from is MethodNode methodNode && (to is CompoundTaskNode || to is PrimitiveTaskNode))
            {
                SyncMethodTasksFromEdges(methodNode);
                methodNode.RefreshBody();
                return;
            }

            if (HtnGraphNode.IsSequencePort(edge.output) && (to is CompoundTaskNode || to is PrimitiveTaskNode))
            {
                MethodNode owner = FindMethodOwningOrLeading(GetTask(from))
                                   ?? FindMethodOwningOrLeading(GetTask(to));
                if (owner != null)
                {
                    SyncMethodTasksFromEdges(owner);
                    owner.RefreshBody();
                }
            }
        }

        private void RemoveEdgeData(Edge edge)
        {
            if (edge?.output?.node is not HtnGraphNode from || edge.input?.node is not HtnGraphNode to)
            {
                return;
            }

            if (from is MethodNode methodNode)
            {
                SyncMethodTasksFromEdges(methodNode);
                methodNode.RefreshBody();
                return;
            }

            if (HtnGraphNode.IsSequencePort(edge.output))
            {
                MethodNode owner = FindMethodOwningOrLeading(GetTask(from))
                                   ?? FindMethodOwningOrLeading(GetTask(to));
                if (owner != null)
                {
                    SyncMethodTasksFromEdges(owner);
                    owner.RefreshBody();
                }
            }
        }

        private MethodNode FindMethodOwningOrLeading(BaseTask task)
        {
            if (task == null)
            {
                return null;
            }

            foreach (HtnGraphNode node in _nodes.Values)
            {
                if (node is not MethodNode methodNode)
                {
                    continue;
                }

                ExecuteMethod method = methodNode.GetMethod();
                if (method?.tasks != null)
                {
                    for (int i = 0; i < method.tasks.Count; i++)
                    {
                        if (method.tasks[i] == task)
                        {
                            return methodNode;
                        }
                    }
                }

                if (methodNode.HierarchyOut?.connections != null)
                {
                    foreach (Edge edge in methodNode.HierarchyOut.connections)
                    {
                        if (GetTask(edge.input?.node as HtnGraphNode) == task)
                        {
                            return methodNode;
                        }
                    }
                }
            }

            return null;
        }

        private void SyncMethodTasksFromEdges(MethodNode methodNode)
        {
            ExecuteMethod method = methodNode?.GetMethod();
            if (method == null)
            {
                return;
            }

            DomainAssetService.RecordComplete(methodNode.Owner, "Update Method Tasks");

            // 沿本 Method 自己的绘制链走节点（不按资产 ID 找节点，避免共享画成一份）
            var ordered = new List<BaseTask>();
            var seenNodes = new HashSet<HtnGraphNode>();
            HtnGraphNode currentNode = null;
            if (methodNode.HierarchyOut?.connections != null)
            {
                foreach (Edge edge in methodNode.HierarchyOut.connections)
                {
                    currentNode = edge.input?.node as HtnGraphNode;
                    if (currentNode != null)
                    {
                        break;
                    }
                }
            }

            while (currentNode != null && seenNodes.Add(currentNode))
            {
                BaseTask task = GetTask(currentNode);
                if (task != null)
                {
                    ordered.Add(task);
                }

                HtnGraphNode nextNode = null;
                Port sequence = currentNode.SequenceOut;
                if (sequence?.connections != null && sequence.enabledSelf)
                {
                    foreach (Edge edge in sequence.connections)
                    {
                        nextNode = edge.input?.node as HtnGraphNode;
                        if (nextNode != null)
                        {
                            break;
                        }
                    }
                }

                currentNode = nextNode;
            }

            method.tasks = ordered;
            EditorUtility.SetDirty(methodNode.Owner);
            if (_domain != null && DomainAssetService.SeparateSharedCompounds(_domain))
            {
                schedule.Execute(() =>
                {
                    if (_domain != null)
                    {
                        Rebuild();
                    }
                });
            }
        }

        private static BaseTask GetTask(HtnGraphNode node) =>
            node switch
            {
                CompoundTaskNode c => c.Task,
                PrimitiveTaskNode p => p.Task,
                _ => null
            };

        private static IEnumerable<Port> EnumerateOutputPorts(HtnGraphNode node)
        {
            if (node is CompoundTaskNode compound)
            {
                for (int i = 0; i < compound.MethodPorts.Count; i++)
                {
                    yield return compound.MethodPorts[i];
                }

                if (compound.SequenceOut != null)
                {
                    yield return compound.SequenceOut;
                }

                yield break;
            }

            if (node is MethodNode method && method.HierarchyOut != null)
            {
                yield return method.HierarchyOut;
            }

            if (node?.SequenceOut != null)
            {
                yield return node.SequenceOut;
            }
        }

        /// <summary>工具栏 / 外部调用：从左到右自动排布并保存布局。</summary>
        public void RunAutoLayout()
        {
            AutoLayout();
            ScheduleSaveLayout();
            ScheduleVisualRefresh();
            RepaintAllEdges();
        }

        /// <summary>新建节点落在源节点右侧，避免叠在一起。</summary>
        public void PlaceNodeToRightOf(HtnGraphNode source, HtnGraphNode created)
        {
            if (created == null)
            {
                return;
            }

            Rect size = created.GetPosition();
            float w = size.width > 1f ? size.width : 220f;
            float h = size.height > 1f ? size.height : 100f;
            if (source != null)
            {
                Rect s = source.GetPosition();
                created.SetPosition(new Rect(s.xMax + 80f, s.y, w, h));
            }
            else
            {
                created.SetPosition(new Rect(size.x, size.y, w, h));
            }
        }

        private void AutoLayout()
        {
            if (_domain?.root == null)
            {
                return;
            }

            HtnGraphNode rootNode = _domain.root is CompoundTask c
                ? GetNode(AssetId(c))
                : _domain.root is PrimitiveTask p ? GetNode(AssetId(p)) : null;
            if (rootNode == null)
            {
                return;
            }

            // 先按连线收成树：每个节点只跟第一个父节点走，避免同一节点被排两次。
            var childrenOf = new Dictionary<string, List<HtnGraphNode>>();
            var claimed = new HashSet<string> { rootNode.NodeId };
            BuildLayoutTree(rootNode, childrenOf, claimed);

            var depthOf = new Dictionary<string, int>();
            IndexLayoutDepth(rootNode, 0, childrenOf, depthOf);

            int columns = 1;
            foreach (int depth in depthOf.Values)
            {
                if (depth + 1 > columns)
                {
                    columns = depth + 1;
                }
            }

            var columnWidth = new float[columns];
            foreach (KeyValuePair<string, int> pair in depthOf)
            {
                if (!_nodes.TryGetValue(pair.Key, out HtnGraphNode node))
                {
                    continue;
                }

                ReadNodeSize(node, out float width, out _);
                if (width > columnWidth[pair.Value])
                {
                    columnWidth[pair.Value] = width;
                }
            }

            const float xGap = 72f;
            const float yGap = 28f;
            const float startX = 40f;
            const float startY = 40f;
            var columnX = new float[columns];
            columnX[0] = startX;
            for (int i = 1; i < columns; i++)
            {
                columnX[i] = columnX[i - 1] + columnWidth[i - 1] + xGap;
            }

            var subtreeHeight = new Dictionary<string, float>();
            MeasureSubtree(rootNode, childrenOf, subtreeHeight);

            var placed = new HashSet<string>();
            float bottom = PlaceSubtree(rootNode, startY, childrenOf, depthOf, columnX, subtreeHeight, placed, yGap);

            foreach (HtnGraphNode node in _nodes.Values)
            {
                if (node == null || placed.Contains(node.NodeId))
                {
                    continue;
                }

                ReadNodeSize(node, out float width, out float height);
                node.SetPosition(new Rect(startX, bottom, width, height));
                bottom += height + yGap;
            }
        }

        private static void BuildLayoutTree(
            HtnGraphNode node,
            Dictionary<string, List<HtnGraphNode>> childrenOf,
            HashSet<string> claimed)
        {
            if (node == null || childrenOf.ContainsKey(node.NodeId))
            {
                return;
            }

            var children = new List<HtnGraphNode>();
            childrenOf[node.NodeId] = children;
            foreach (HtnGraphNode child in EnumerateLayoutChildren(node))
            {
                if (child == null || !claimed.Add(child.NodeId))
                {
                    continue;
                }

                children.Add(child);
            }

            for (int i = 0; i < children.Count; i++)
            {
                BuildLayoutTree(children[i], childrenOf, claimed);
            }
        }

        private static void IndexLayoutDepth(
            HtnGraphNode node,
            int depth,
            Dictionary<string, List<HtnGraphNode>> childrenOf,
            Dictionary<string, int> depthOf)
        {
            if (node == null || depthOf.ContainsKey(node.NodeId))
            {
                return;
            }

            depthOf[node.NodeId] = depth;
            if (!childrenOf.TryGetValue(node.NodeId, out List<HtnGraphNode> children))
            {
                return;
            }

            for (int i = 0; i < children.Count; i++)
            {
                IndexLayoutDepth(children[i], depth + 1, childrenOf, depthOf);
            }
        }

        private static float MeasureSubtree(
            HtnGraphNode node,
            Dictionary<string, List<HtnGraphNode>> childrenOf,
            Dictionary<string, float> subtreeHeight)
        {
            if (node == null)
            {
                return 0f;
            }

            if (subtreeHeight.TryGetValue(node.NodeId, out float cached))
            {
                return cached;
            }

            ReadNodeSize(node, out _, out float height);
            const float yGap = 28f;
            float childrenSpan = 0f;
            if (childrenOf.TryGetValue(node.NodeId, out List<HtnGraphNode> children) && children.Count > 0)
            {
                for (int i = 0; i < children.Count; i++)
                {
                    childrenSpan += MeasureSubtree(children[i], childrenOf, subtreeHeight);
                }

                childrenSpan += yGap * (children.Count - 1);
            }

            float span = Mathf.Max(height, childrenSpan);
            subtreeHeight[node.NodeId] = span;
            return span;
        }

        private static float PlaceSubtree(
            HtnGraphNode node,
            float top,
            Dictionary<string, List<HtnGraphNode>> childrenOf,
            Dictionary<string, int> depthOf,
            float[] columnX,
            Dictionary<string, float> subtreeHeight,
            HashSet<string> placed,
            float yGap)
        {
            if (node == null || !placed.Add(node.NodeId))
            {
                return top;
            }

            ReadNodeSize(node, out float width, out float height);
            float span = subtreeHeight.TryGetValue(node.NodeId, out float measured) ? measured : height;
            int depth = depthOf.TryGetValue(node.NodeId, out int found) ? found : 0;
            if (depth < 0 || depth >= columnX.Length)
            {
                depth = 0;
            }

            // 节点比子树矮时，放在子树高度的中点；节点更高时，子树在它旁边居中。
            float y = top + Mathf.Max(0f, (span - height) * 0.5f);
            node.SetPosition(new Rect(columnX[depth], y, width, height));
            float bottom = y + height;

            if (!childrenOf.TryGetValue(node.NodeId, out List<HtnGraphNode> children) || children.Count == 0)
            {
                return Mathf.Max(bottom, top + span);
            }

            float childrenSpan = 0f;
            for (int i = 0; i < children.Count; i++)
            {
                if (subtreeHeight.TryGetValue(children[i].NodeId, out float childSpan))
                {
                    childrenSpan += childSpan;
                }
            }

            childrenSpan += yGap * (children.Count - 1);
            float childTop = top + Mathf.Max(0f, (span - childrenSpan) * 0.5f);
            for (int i = 0; i < children.Count; i++)
            {
                float childBottom = PlaceSubtree(
                    children[i],
                    childTop,
                    childrenOf,
                    depthOf,
                    columnX,
                    subtreeHeight,
                    placed,
                    yGap);
                bottom = Mathf.Max(bottom, childBottom);
                float childSpan = subtreeHeight.TryGetValue(children[i].NodeId, out float measuredChild)
                    ? measuredChild
                    : 0f;
                childTop += childSpan + yGap;
            }

            return Mathf.Max(bottom, top + span);
        }

        private static IEnumerable<HtnGraphNode> EnumerateLayoutChildren(HtnGraphNode node)
        {
            foreach (Port output in EnumerateOutputPorts(node))
            {
                if (output?.connections == null)
                {
                    continue;
                }

                foreach (Edge edge in output.connections)
                {
                    if (edge.input?.node is HtnGraphNode child)
                    {
                        yield return child;
                    }
                }
            }
        }

        private static void ReadNodeSize(HtnGraphNode node, out float width, out float height)
        {
            Rect current = node.GetPosition();
            width = current.width > 1f ? current.width : 220f;
            height = current.height > 1f ? current.height : 100f;
        }

        private void NotifySelection()
        {
            HtnGraphNode selected = selection.OfType<HtnGraphNode>().FirstOrDefault();
            NodeSelected?.Invoke(selected);
        }

        public void NotifyNodeSelected(HtnGraphNode node)
        {
            NodeSelected?.Invoke(node);
        }

        /// <summary>
        /// 按 Task 资产选中图节点；找不到则清空图选中。
        /// </summary>
        public bool TrySelectTask(BaseTask task)
        {
            ClearSelection();
            if (task == null)
            {
                NotifySelection();
                return false;
            }

            foreach (HtnGraphNode node in _nodes.Values)
            {
                bool match = node switch
                {
                    PrimitiveTaskNode p => p.Task == task,
                    CompoundTaskNode c => c.Task == task,
                    _ => false
                };
                if (!match)
                {
                    continue;
                }

                AddToSelection(node);
                // 左栏点选只同步高亮，不 FrameSelection，避免 GraphView 视口跳动
                NotifyNodeSelected(node);
                return true;
            }

            NotifySelection();
            return false;
        }

        public void ClearGraphSelection()
        {
            ClearSelection();
            NotifySelection();
        }

        private HtnGraphNode GetNode(string id) =>
            _nodes.TryGetValue(id, out HtnGraphNode n) ? n : null;

        private static string AssetId(UnityEngine.Object obj) => $"asset:{obj.GetInstanceID()}";

        private static string OnSerialize(IEnumerable<GraphElement> elements) => string.Empty;

        private static void OnPaste(string operationName, string data)
        {
        }

        public override void BuildContextualMenu(ContextualMenuPopulateEvent evt)
        {
            // 不调用 base，避免 GraphView 默认菜单；仿 ShaderGraph 空白处创建
            evt.menu.ClearItems();

            if (_domain == null)
            {
                evt.menu.AppendAction("Create Task/Compound Task", _ => { }, DropdownMenuAction.AlwaysDisabled);
                return;
            }

            // Root 固定存在；空白处可创建额外 Task（非 Root）
            evt.menu.AppendAction(
                "Create Task/Compound Task",
                _ => CreateCompoundTask(),
                DropdownMenuAction.AlwaysEnabled);

            List<Type> primitiveTypes = DomainAssetService.GetConcretePrimitiveTaskTypes();
            if (primitiveTypes.Count == 0)
            {
                evt.menu.AppendAction(
                    "Create Task/Primitive Task/(none)",
                    _ => { },
                    DropdownMenuAction.AlwaysDisabled);
            }
            else
            {
                for (int i = 0; i < primitiveTypes.Count; i++)
                {
                    Type type = primitiveTypes[i];
                    string label = "Create Task/Primitive Task/" + TypeMenuLabel(type);
                    evt.menu.AppendAction(label, _ => CreatePrimitiveTask(type), DropdownMenuAction.AlwaysEnabled);
                }
            }
        }

        private void CreateCompoundTask()
        {
            if (_domain == null)
            {
                return;
            }

            DomainAssetService.EnsureDefaultRoot(_domain);
            CompoundTask task = DomainAssetService.CreateCompoundTask(_domain, "CompoundTask");
            UniHtnAssetIcons.ApplyIcon(task);
            Rebuild();
            TrySelectTask(task);
            TaskCreated?.Invoke(task);
            DomainStructureChanged?.Invoke();
        }

        private void CreatePrimitiveTask(Type type)
        {
            if (_domain == null || type == null)
            {
                return;
            }

            PrimitiveTask task = DomainAssetService.CreatePrimitiveTask(_domain, type.Name, type);
            UniHtnAssetIcons.ApplyIcon(task);
            Rebuild();
            TrySelectTask(task);
            TaskCreated?.Invoke(task);
            DomainStructureChanged?.Invoke();
        }

        private static string TypeMenuLabel(Type type)
        {
            if (type == null)
            {
                return "(null)";
            }

            return string.IsNullOrEmpty(type.Name) ? type.FullName : type.Name;
        }
    }
}
