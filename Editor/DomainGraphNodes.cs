using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace UniHTN.Editor
{
    public enum HtnNodeKind
    {
        CompoundTask,
        PrimitiveTask,
        Method
    }

    public abstract class HtnGraphNode : Node
    {
        internal const string SequencePortKey = "sequence";

        private static readonly Color NodeBorder = new Color(0f, 0f, 0f, 1f);
        private static readonly Color NodeBody = new Color(0.16f, 0.16f, 0.16f, 1f);
        private static readonly Color NodeTitle = new Color(0.14f, 0.14f, 0.14f, 1f);
        private static readonly Color SelectedBorder = new Color(0.267f, 0.753f, 1f, 1f);
        /// <summary>模拟计划链路高亮（与选中青蓝区分）。</summary>
        public static readonly Color PlanHighlightBorder = new Color(1f, 0.42f, 0.12f, 1f);
        private static readonly Color DisabledPort = new Color(0.35f, 0.35f, 0.35f, 1f);

        public HtnNodeKind Kind { get; protected set; }
        public string NodeId { get; protected set; }

        public Port HierarchyIn { get; protected set; }
        public Port HierarchyOut { get; protected set; }

        /// <summary>方法内任务顺序：连到下一个任务。复合根节点会禁用。</summary>
        public Port SequenceOut { get; protected set; }

        /// <summary>由 DomainGraphView 注入，使拖线松手可弹创建窗。</summary>
        internal static IEdgeConnectorListener SharedEdgeListener { get; set; }

        protected HtnGraphNode(string id, string titleText, HtnNodeKind kind)
        {
            NodeId = id;
            Kind = kind;
            title = titleText;
            style.minWidth = 180;
            style.minHeight = 64;
            // 四边/角可拖拽拉伸（绝对定位覆盖；根节点 Ignore，避免挡住标题栏折叠按钮）
            capabilities |= Capabilities.Resizable;
            var resizer = new ResizableElement();
            resizer.style.position = Position.Absolute;
            resizer.style.left = 0;
            resizer.style.right = 0;
            resizer.style.top = 0;
            resizer.style.bottom = 0;
            resizer.style.backgroundColor = Color.clear;
            resizer.pickingMode = PickingMode.Ignore;
            hierarchy.Add(resizer);
            schedule.Execute(() =>
            {
                foreach (VisualElement child in resizer.Children())
                {
                    SetResizeHandlePicking(child);
                }
            }).StartingIn(0);
            RegisterCallback<GeometryChangedEvent>(OnNodeGeometryChanged);
        }

        private void OnNodeGeometryChanged(GeometryChangedEvent evt)
        {
            DomainGraphView view = GetFirstAncestorOfType<DomainGraphView>();
            if (view == null)
            {
                return;
            }

            bool moved = (evt.newRect.position - evt.oldRect.position).sqrMagnitude >= 0.01f;
            bool resized = (evt.newRect.size - evt.oldRect.size).sqrMagnitude >= 0.01f;
            if (moved || resized)
            {
                // 同步刷新本节点相关连线，避免拖动时线「掉」在旧位置或消失
                RefreshConnectedEdgesNow();
                view.ScheduleEdgeRepaint();
            }

            if (resized)
            {
                view.ScheduleSaveLayout();
            }
        }

        private void RefreshConnectedEdgesNow()
        {
            RefreshPortEdges(HierarchyIn);
            RefreshPortEdges(HierarchyOut);
            RefreshPortEdges(SequenceOut);
            if (inputContainer != null)
            {
                inputContainer.Query<Port>().ForEach(RefreshPortEdges);
            }

            if (outputContainer != null)
            {
                outputContainer.Query<Port>().ForEach(RefreshPortEdges);
            }

            // 复合任务方法出港在 extension 里
            if (extensionContainer != null)
            {
                extensionContainer.Query<Port>().ForEach(RefreshPortEdges);
            }
        }

        private static void RefreshPortEdges(Port port)
        {
            if (port?.connections == null)
            {
                return;
            }

            foreach (Edge edge in port.connections)
            {
                if (edge == null || edge.parent == null)
                {
                    continue;
                }

                edge.UpdateEdgeControl();
                edge.MarkDirtyRepaint();
            }
        }

        /// <summary>
        /// 纠正 Resizable / selection-border 首帧错位导致的黑边，并触发重绘。
        /// </summary>
        public void RefreshVisualChrome()
        {
            VisualElement selectionBorder = this.Q("selection-border");
            if (selectionBorder != null)
            {
                selectionBorder.style.position = Position.Absolute;
                selectionBorder.style.left = 0;
                selectionBorder.style.right = 0;
                selectionBorder.style.top = 0;
                selectionBorder.style.bottom = 0;
                selectionBorder.style.backgroundColor = Color.clear;
                selectionBorder.style.borderLeftWidth = 0;
                selectionBorder.style.borderRightWidth = 0;
                selectionBorder.style.borderTopWidth = 0;
                selectionBorder.style.borderBottomWidth = 0;
            }

            ResizableElement resizer = this.Q<ResizableElement>();
            if (resizer != null)
            {
                resizer.style.position = Position.Absolute;
                resizer.style.left = 0;
                resizer.style.right = 0;
                resizer.style.top = 0;
                resizer.style.bottom = 0;
                resizer.style.backgroundColor = Color.clear;
                // Ignore：事件穿透到标题按钮；边缘子元素仍可拖拽拉伸
                resizer.pickingMode = PickingMode.Ignore;
                foreach (VisualElement child in resizer.Children())
                {
                    SetResizeHandlePicking(child);
                }
            }

            if (mainContainer != null)
            {
                mainContainer.style.flexGrow = 1;
                mainContainer.style.width = Length.Percent(100);
                mainContainer.style.height = Length.Percent(100);
                mainContainer.style.backgroundColor = NodeBody;
            }

            ApplyBorder(ResolveBorderColor(), 1f);
            MarkDirtyRepaint();
        }

        private bool _planHighlighted;

        public bool PlanHighlighted
        {
            get => _planHighlighted;
            set
            {
                if (_planHighlighted == value)
                {
                    return;
                }

                _planHighlighted = value;
                ApplyBorder(ResolveBorderColor(), 1f);
                MarkDirtyRepaint();
            }
        }

        private Color ResolveBorderColor()
        {
            if (selected)
            {
                return SelectedBorder;
            }

            return _planHighlighted ? PlanHighlightBorder : NodeBorder;
        }

        public void SetTitleText(string text) => title = text;

        private float _expandedBodyHeight;
        private Button _titleFoldButton;
        private bool _foldStateApplied;

        /// <summary>
        /// 方法/原子任务：标题栏右侧自管折叠钮（自带 collapse-button 在方法节点上常被挤掉/点不到）。
        /// 复合任务关掉折叠，方法列表常显。
        /// </summary>
        protected void ConfigureBodyFold(bool enabled)
        {
            // 统一隐藏自带钮，避免和自定义钮叠两套
            VisualElement builtIn = this.Q("collapse-button");
            if (builtIn != null)
            {
                builtIn.style.display = DisplayStyle.None;
            }

            if (!enabled)
            {
                if (_titleFoldButton != null)
                {
                    _titleFoldButton.style.display = DisplayStyle.None;
                }

                expanded = true;
                RefreshExpandedState();
                return;
            }

            EnsureTitleFoldButton();
            _titleFoldButton.style.display = DisplayStyle.Flex;
            // 默认展开；布局恢复时再 ApplyPersistedFold
            if (!_foldStateApplied)
            {
                expanded = true;
                RefreshExpandedState();
                UpdateTitleFoldVisual();
            }
        }

        /// <summary>从布局文件恢复折叠状态（不改写已存宽高）。</summary>
        public void ApplyPersistedFold(bool bodyExpanded)
        {
            if (_titleFoldButton == null && this.Q("htn-title-fold") == null)
            {
                // 复合等无折叠的节点
                expanded = true;
                RefreshExpandedState();
                return;
            }

            EnsureTitleFoldButton();
            _foldStateApplied = true;
            expanded = bodyExpanded;
            RefreshExpandedState();
            UpdateTitleFoldVisual();
        }

        private void EnsureTitleFoldButton()
        {
            if (_titleFoldButton != null)
            {
                return;
            }

            // 标题标签让出右侧空间，避免把折叠钮挤出 overflow:hidden
            Label titleLabel = titleContainer.Q<Label>("title-label");
            if (titleLabel != null)
            {
                titleLabel.style.flexGrow = 1;
                titleLabel.style.flexShrink = 1;
                titleLabel.style.minWidth = 0;
                titleLabel.style.overflow = Overflow.Hidden;
                titleLabel.style.textOverflow = TextOverflow.Ellipsis;
            }

            titleContainer.style.flexDirection = FlexDirection.Row;
            titleContainer.style.alignItems = Align.Center;

            _titleFoldButton = new Button(OnTitleFoldClicked)
            {
                name = "htn-title-fold",
                text = "▼",
                focusable = false,
                tooltip = "折叠/展开详情"
            };
            _titleFoldButton.style.width = 18;
            _titleFoldButton.style.height = 18;
            _titleFoldButton.style.minWidth = 18;
            _titleFoldButton.style.minHeight = 18;
            _titleFoldButton.style.marginLeft = 2;
            _titleFoldButton.style.marginRight = 4;
            _titleFoldButton.style.paddingLeft = 0;
            _titleFoldButton.style.paddingRight = 0;
            _titleFoldButton.style.paddingTop = 0;
            _titleFoldButton.style.paddingBottom = 0;
            _titleFoldButton.style.flexShrink = 0;
            _titleFoldButton.style.backgroundColor = new Color(0.25f, 0.25f, 0.25f, 1f);
            _titleFoldButton.style.color = new Color(0.85f, 0.85f, 0.85f, 1f);
            _titleFoldButton.style.fontSize = 10;
            _titleFoldButton.style.unityTextAlign = TextAnchor.MiddleCenter;

            // 只拦冒泡拖节点；不要 StopImmediate，否则 Button.clicked 可能收不到
            _titleFoldButton.RegisterCallback<MouseDownEvent>(evt => evt.StopPropagation());
            _titleFoldButton.RegisterCallback<PointerDownEvent>(evt => evt.StopPropagation());

            titleContainer.Add(_titleFoldButton);
        }

        private void OnTitleFoldClicked()
        {
            expanded = !expanded;
            _foldStateApplied = true;
            RefreshExpandedState();
            UpdateTitleFoldVisual();
            ScheduleFitHeightAfterFold();
            GetFirstAncestorOfType<DomainGraphView>()?.ScheduleSaveLayout();
        }

        private void UpdateTitleFoldVisual()
        {
            if (_titleFoldButton != null)
            {
                _titleFoldButton.text = expanded ? "▼" : "▶";
            }
        }

        private void ScheduleFitHeightAfterFold()
        {
            // 刚折叠时节点高度往往还没收，先记下来供展开还原
            if (!expanded)
            {
                Rect rect = GetPosition();
                if (rect.height > 64f)
                {
                    _expandedBodyHeight = rect.height;
                }
            }

            schedule.Execute(FitHeightAfterFold).StartingIn(0);
            schedule.Execute(FitHeightAfterFold).StartingIn(1);
        }

        private static void SetResizeHandlePicking(VisualElement element)
        {
            if (element == null)
            {
                return;
            }

            // 默认全部穿透；只保留底边/左右薄边可拖，避免中间热区挡住内容与标题折叠
            string name = element.name ?? string.Empty;
            bool isTop = name.Contains("top", StringComparison.Ordinal);
            bool isEdge = name.Contains("bottom", StringComparison.Ordinal)
                || name == "left-resize"
                || name == "right-resize"
                || name == "left"
                || name == "right"
                || name == "bottom"
                || name == "bottom-resize"
                || name == "bottom-left-resize"
                || name == "bottom-right-resize";

            if (isTop || name == "middle-center" || name == "middle" || !isEdge)
            {
                element.pickingMode = PickingMode.Ignore;
                if (isTop)
                {
                    element.style.display = DisplayStyle.None;
                }
            }
            else
            {
                element.pickingMode = PickingMode.Position;
                if (name.Contains("left", StringComparison.Ordinal) && !name.Contains("bottom", StringComparison.Ordinal))
                {
                    element.style.width = 4;
                }
                else if (name.Contains("right", StringComparison.Ordinal) && !name.Contains("bottom", StringComparison.Ordinal))
                {
                    element.style.width = 4;
                }
                else if (name.Contains("bottom", StringComparison.Ordinal) && !name.Contains("left", StringComparison.Ordinal)
                    && !name.Contains("right", StringComparison.Ordinal))
                {
                    element.style.height = 4;
                }
            }

            foreach (VisualElement child in element.Children())
            {
                SetResizeHandlePicking(child);
            }
        }

        private void FitHeightAfterFold()
        {
            Rect rect = GetPosition();
            style.height = StyleKeyword.Auto;

            float height;
            if (expanded && _expandedBodyHeight > 64f)
            {
                height = _expandedBodyHeight;
            }
            else
            {
                float contentH = 0f;
                if (titleContainer != null)
                {
                    contentH += Mathf.Max(0f, titleContainer.layout.height);
                }

                VisualElement top = this.Q("top");
                if (top != null)
                {
                    contentH += Mathf.Max(0f, top.layout.height);
                }

                if (expanded && extensionContainer != null
                    && extensionContainer.resolvedStyle.display != DisplayStyle.None)
                {
                    contentH += Mathf.Max(0f, extensionContainer.layout.height);
                }

                height = contentH > 8f ? contentH + 8f : Mathf.Max(64f, layout.height);
                height = Mathf.Max(expanded ? 64f : 48f, height);
            }

            SetPosition(new Rect(rect.x, rect.y, Mathf.Max(rect.width, 180f), height));

            DomainGraphView view = GetFirstAncestorOfType<DomainGraphView>();
            view?.ScheduleEdgeRepaint();
            view?.ScheduleSaveLayout();
        }

        public override void OnSelected()
        {
            base.OnSelected();
            ApplyBorder(SelectedBorder, 1f);
            DomainGraphView view = GetFirstAncestorOfType<DomainGraphView>();
            view?.NotifyNodeSelected(this);
            view?.ScheduleEdgeRepaint();
        }

        public override void OnUnselected()
        {
            base.OnUnselected();
            ApplyBorder(ResolveBorderColor(), 1f);
            GetFirstAncestorOfType<DomainGraphView>()?.ScheduleEdgeRepaint();
        }

        public static bool IsSequencePort(Port port) =>
            port != null && Equals(port.userData, SequencePortKey);

        protected Port CreateInputPort(Port.Capacity capacity = Port.Capacity.Multi)
        {
            HierarchyIn = CreateHtnPort(Direction.Input, capacity);
            HierarchyIn.portName = string.Empty;
            HierarchyIn.portColor = HtnEdge.CompoundToMethod;
            StyleInputPort(HierarchyIn);
            inputContainer.Add(HierarchyIn);
            return HierarchyIn;
        }

        protected Port CreateOutputPort(
            string name,
            Port.Capacity capacity = Port.Capacity.Multi,
            VisualElement parent = null)
        {
            Port port = CreateHtnPort(Direction.Output, capacity);
            port.portName = name ?? string.Empty;
            port.portColor = HtnEdge.CompoundToMethod;
            StyleOutputPort(port);
            (parent ?? outputContainer).Add(port);
            return port;
        }

        private static Port CreateHtnPort(Direction direction, Port.Capacity capacity)
        {
            // Port 构造函数不可访问，用 Create 后再换成自定义 Listener（拖到空白弹窗）
            Port port = Port.Create<HtnEdge>(Orientation.Horizontal, direction, capacity, typeof(bool));
            InstallEdgeConnector(port, SharedEdgeListener ?? new NullEdgeConnectorListener());
            return port;
        }

        private static void InstallEdgeConnector(Port port, IEdgeConnectorListener listener)
        {
            if (port == null || listener == null)
            {
                return;
            }

            var connector = new EdgeConnector<HtnEdge>(listener);

            // 去掉 Create 自带的 DefaultEdgeConnectorListener，避免双绑定
            System.Reflection.FieldInfo field = typeof(Port).GetField(
                "m_EdgeConnector",
                System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Public);

            if (field != null)
            {
                if (field.GetValue(port) is IManipulator oldManipulator)
                {
                    port.RemoveManipulator(oldManipulator);
                }

                field.SetValue(port, connector);
            }
            else if (port.edgeConnector != null)
            {
                port.RemoveManipulator(port.edgeConnector);
            }

            port.AddManipulator(connector);
        }

        /// <summary>SharedEdgeListener 未就绪时的兜底（仅支持港到港，不弹窗）。</summary>
        private sealed class NullEdgeConnectorListener : IEdgeConnectorListener
        {
            public void OnDropOutsidePort(Edge edge, Vector2 position)
            {
            }

            public void OnDrop(GraphView graphView, Edge edge)
            {
                if (graphView == null || edge?.input == null || edge.output == null)
                {
                    return;
                }

                graphView.AddElement(edge);
            }
        }

        protected Port CreateSequenceOutPort()
        {
            Port port = CreateOutputPort(string.Empty, Port.Capacity.Single);
            port.portColor = HtnEdge.MethodToTask;
            port.userData = SequencePortKey;
            SequenceOut = port;
            HierarchyOut = port;
            return port;
        }

        public void SetSequenceOutEnabled(bool enabled) =>
            SetTaskPortsEnabled(enabled);

        /// <summary>任务级入/出港（根复合任务会关掉，只留方法出港）。</summary>
        public void SetTaskPortsEnabled(bool enabled)
        {
            SetPortEnabled(HierarchyIn, enabled, HtnEdge.MethodToTask);
            SetPortEnabled(SequenceOut, enabled, HtnEdge.MethodToTask);
        }

        private void SetPortEnabled(Port port, bool enabled, Color activeColor)
        {
            if (port == null)
            {
                return;
            }

            port.SetEnabled(enabled);
            port.portColor = enabled ? activeColor : DisabledPort;
            if (!enabled)
            {
                DisconnectPort(port);
            }
        }

        private static void DisconnectPort(Port port)
        {
            if (port?.connections == null)
            {
                return;
            }

            GraphView view = port.GetFirstAncestorOfType<GraphView>();
            List<Edge> edges = new List<Edge>(port.connections);
            for (int i = 0; i < edges.Count; i++)
            {
                Edge edge = edges[i];
                edge.output?.Disconnect(edge);
                edge.input?.Disconnect(edge);
                if (view != null)
                {
                    view.RemoveElement(edge);
                }
                else
                {
                    edge.RemoveFromHierarchy();
                }
            }
        }

        private static void StyleInputPort(Port port)
        {
            port.style.flexDirection = FlexDirection.Row;
            port.style.alignItems = Align.Center;
            port.style.marginLeft = 0;
            port.style.paddingLeft = 0;
            EnsureConnectorOrder(port, connectorOnRight: false);
        }

        private static void StyleOutputPort(Port port)
        {
            // 拉满 output 宽度：名称在左，连接点在右
            port.style.width = Length.Percent(100);
            port.style.flexDirection = FlexDirection.Row;
            port.style.alignItems = Align.Center;
            port.style.marginRight = 0;
            port.style.paddingRight = 0;
            EnsureConnectorOrder(port, connectorOnRight: true);

            Label type = port.Q<Label>("type");
            bool hasLabel = type != null && !string.IsNullOrEmpty(port.portName);
            if (type != null)
            {
                type.style.flexGrow = hasLabel ? 1f : 0f;
                type.style.flexShrink = 1f;
                type.style.unityTextAlign = TextAnchor.MiddleLeft;
                type.style.marginRight = hasLabel ? 2 : 0;
                type.style.minWidth = 0;
            }

            port.style.justifyContent = hasLabel ? Justify.FlexStart : Justify.FlexEnd;
        }

        private static void EnsureConnectorOrder(Port port, bool connectorOnRight)
        {
            VisualElement connector = port.Q("connector");
            Label type = port.Q<Label>("type");
            if (connector == null)
            {
                return;
            }

            if (type == null)
            {
                port.Add(connector);
                return;
            }

            if (connectorOnRight)
            {
                // 方法名在左，端口在右
                port.Insert(0, type);
                port.Add(connector);
            }
            else
            {
                // 入港：端口在左，文字在右
                port.Insert(0, connector);
                port.Add(type);
            }
        }

        protected void ApplyNodeChrome()
        {
            style.overflow = Overflow.Hidden;
            style.borderTopLeftRadius = 2;
            style.borderTopRightRadius = 2;
            style.borderBottomLeftRadius = 2;
            style.borderBottomRightRadius = 2;
            style.backgroundColor = NodeBody;
            titleContainer.style.backgroundColor = NodeTitle;
            mainContainer.style.backgroundColor = NodeBody;
            mainContainer.style.overflow = Overflow.Hidden;
            mainContainer.style.flexGrow = 1;
            mainContainer.style.width = Length.Percent(100);
            mainContainer.style.height = Length.Percent(100);
            mainContainer.style.marginLeft = 0;
            mainContainer.style.marginRight = 0;
            mainContainer.style.marginTop = 0;
            mainContainer.style.marginBottom = 0;
            mainContainer.style.borderTopLeftRadius = 2;
            mainContainer.style.borderTopRightRadius = 2;
            mainContainer.style.borderBottomLeftRadius = 2;
            mainContainer.style.borderBottomRightRadius = 2;

            inputContainer.style.flexGrow = 0;
            inputContainer.style.flexShrink = 0;
            inputContainer.style.alignItems = Align.FlexStart;

            outputContainer.style.flexGrow = 1;
            outputContainer.style.flexShrink = 1;
            outputContainer.style.alignItems = Align.Stretch;
            outputContainer.style.minWidth = 24;

            VisualElement top = this.Q("top");
            if (top != null)
            {
                top.style.flexDirection = FlexDirection.Row;
                top.style.width = Length.Percent(100);
                top.style.alignItems = Align.Stretch;
            }

            VisualElement contents = this.Q("contents");
            if (contents != null)
            {
                contents.style.width = Length.Percent(100);
            }

            VisualElement selectionBorder = this.Q("selection-border");
            if (selectionBorder != null)
            {
                selectionBorder.style.position = Position.Absolute;
                selectionBorder.style.left = 0;
                selectionBorder.style.right = 0;
                selectionBorder.style.top = 0;
                selectionBorder.style.bottom = 0;
                selectionBorder.style.borderTopLeftRadius = 2;
                selectionBorder.style.borderTopRightRadius = 2;
                selectionBorder.style.borderBottomLeftRadius = 2;
                selectionBorder.style.borderBottomRightRadius = 2;
            }

            ApplyBorder(NodeBorder, 1f);
        }

        private void ApplyBorder(Color color, float width)
        {
            style.borderTopWidth = width;
            style.borderBottomWidth = width;
            style.borderLeftWidth = width;
            style.borderRightWidth = width;
            style.borderTopColor = color;
            style.borderBottomColor = color;
            style.borderLeftColor = color;
            style.borderRightColor = color;
        }

        protected void InsertTitleIcon(Texture icon)
        {
            if (icon == null)
            {
                return;
            }

            titleContainer.Insert(0, new Image
            {
                image = icon,
                style = { width = 16, height = 16, marginRight = 4, marginTop = 2 }
            });
        }

        protected static string AssetNodeId(UnityEngine.Object obj) =>
            obj != null
                ? $"asset:{obj.GetInstanceID()}"
                : $"tmp:{Guid.NewGuid():N}";
    }

    public sealed class CompoundTaskNode : HtnGraphNode
    {
        public CompoundTask Task { get; }
        public IReadOnlyList<Port> MethodPorts => _methodPorts;

        private readonly List<Port> _methodPorts = new List<Port>();
        private readonly VisualElement _methodsHost;

        public CompoundTaskNode(CompoundTask task) : base(
            AssetNodeId(task),
            task != null ? task.name : "CompoundTask",
            HtnNodeKind.CompoundTask)
        {
            Task = task;
            ApplyNodeChrome();
            InsertTitleIcon(UniHtnAssetIcons.CompoundIcon);
            // 顶栏与原始任务一致：左入 / 右出；方法出港放在下方
            // Multi：同一任务实例可被多个 Method/前驱共享
            CreateInputPort(Port.Capacity.Multi);
            HierarchyIn.portColor = HtnEdge.MethodToTask;
            CreateSequenceOutPort();

            _methodsHost = new VisualElement { name = "htn-methods" };
            _methodsHost.style.width = Length.Percent(100);
            _methodsHost.style.flexDirection = FlexDirection.Column;
            _methodsHost.style.marginTop = 2;
            _methodsHost.style.marginBottom = 4;
            _methodsHost.style.paddingLeft = 4;
            _methodsHost.style.paddingRight = 4;
            extensionContainer.Add(_methodsHost);
            expanded = true;
            ConfigureBodyFold(false);

            RebuildMethodPorts();
            RefreshExpandedState();
            RefreshPorts();
        }

        public Port GetMethodPort(int methodIndex)
        {
            if (methodIndex < 0 || methodIndex >= _methodPorts.Count)
            {
                return null;
            }

            return _methodPorts[methodIndex];
        }

        /// <summary>只改端口显示名，不重建 Port（避免断边、丢选中）。</summary>
        public void UpdateMethodPortLabel(int methodIndex, string methodName)
        {
            Port port = GetMethodPort(methodIndex);
            if (port == null)
            {
                return;
            }

            string label = string.IsNullOrEmpty(methodName) ? $"Method{methodIndex}" : methodName;
            port.portName = $"{methodIndex + 1}. {label}";
            port.MarkDirtyRepaint();
            RefreshPorts();
        }

        public int GetMethodIndex(Port port)
        {
            if (port == null || IsSequencePort(port))
            {
                return -1;
            }

            for (int i = 0; i < _methodPorts.Count; i++)
            {
                if (_methodPorts[i] == port)
                {
                    return i;
                }
            }

            return -1;
        }

        public void RebuildMethodPorts()
        {
            for (int i = _methodPorts.Count - 1; i >= 0; i--)
            {
                Port port = _methodPorts[i];
                if (port != null && port.parent != null)
                {
                    port.parent.Remove(port);
                }
            }

            _methodPorts.Clear();
            _methodsHost?.Clear();

            if (Task?.methods != null)
            {
                for (int i = 0; i < Task.methods.Count; i++)
                {
                    ExecuteMethod method = Task.methods[i];
                    string methodName = method != null && !string.IsNullOrEmpty(method.name)
                        ? method.name
                        : $"Method{i}";
                    // 越靠前优先级越高；名称在左，端口在右；挂在顶栏下方
                    Port port = CreateOutputPort($"{i + 1}. {methodName}", Port.Capacity.Single, _methodsHost);
                    port.userData = i;
                    port.portColor = HtnEdge.CompoundToMethod;
                    _methodPorts.Add(port);
                }
            }

            // 顶栏只保留任务级出港
            if (SequenceOut != null)
            {
                if (SequenceOut.parent != outputContainer)
                {
                    SequenceOut.RemoveFromHierarchy();
                    outputContainer.Add(SequenceOut);
                }

                HierarchyOut = SequenceOut;
            }

            RefreshPorts();
        }
    }

    public sealed class PrimitiveTaskNode : HtnGraphNode
    {
        public PrimitiveTask Task { get; }

        /// <summary>所属 Method 的 Compound；非 Method 链上的根/独立节点时为 null。</summary>
        public CompoundTask UsageOwner { get; }

        /// <summary>在 Owner.methods 中的下标；独立节点为 -1。</summary>
        public int UsageMethodIndex { get; }

        /// <summary>在 ExecuteMethod.tasks 中的槽位；独立节点为 -1。</summary>
        public int UsageSlot { get; }

        public bool IsMethodUsage => UsageOwner != null && UsageSlot >= 0;

        private readonly IMGUIContainer _body;

        public PrimitiveTaskNode(PrimitiveTask task) : this(task, AssetNodeId(task), null, -1, -1)
        {
        }

        /// <summary>Method 链上的引用绘制：同一资产可在不同 Method/槽位各有一个节点。</summary>
        public PrimitiveTaskNode(
            PrimitiveTask task,
            CompoundTask usageOwner,
            int usageMethodIndex,
            int usageSlot) : this(
            task,
            UsageNodeId(usageOwner, usageMethodIndex, usageSlot),
            usageOwner,
            usageMethodIndex,
            usageSlot)
        {
        }

        private PrimitiveTaskNode(
            PrimitiveTask task,
            string nodeId,
            CompoundTask usageOwner,
            int usageMethodIndex,
            int usageSlot) : base(
            nodeId,
            task != null ? task.name : "PrimitiveTask",
            HtnNodeKind.PrimitiveTask)
        {
            Task = task;
            UsageOwner = usageOwner;
            UsageMethodIndex = usageMethodIndex;
            UsageSlot = usageSlot;
            ApplyNodeChrome();
            InsertTitleIcon(UniHtnAssetIcons.PrimitiveIcon);
            // 每条 Method 链上的引用节点各自独立，入港 Single 即可
            CreateInputPort(Port.Capacity.Single);
            HierarchyIn.portColor = HtnEdge.MethodToTask;
            CreateSequenceOutPort();

            _body = new IMGUIContainer(DrawBody)
            {
                style =
                {
                    minWidth = 200,
                    marginLeft = 4,
                    marginRight = 4,
                    marginBottom = 4
                }
            };
            extensionContainer.Add(_body);
            expanded = true;
            ConfigureBodyFold(true);
            RefreshExpandedState();
            RefreshPorts();
        }

        public static string UsageNodeId(CompoundTask owner, int methodIndex, int slot) =>
            owner != null
                ? $"usage:{owner.GetInstanceID()}:{methodIndex}:{slot}"
                : $"usage:?:{methodIndex}:{slot}";

        public void RefreshBody() => _body?.MarkDirtyRepaint();

        private void DrawBody()
        {
            if (Task == null)
            {
                return;
            }

            EditorGUILayout.LabelField("Preconditions", EditorStyles.miniBoldLabel);
            if (Task.preconditions == null || Task.preconditions.Count == 0)
            {
                EditorGUILayout.LabelField("(none)", EditorStyles.miniLabel);
            }
            else
            {
                for (int i = 0; i < Task.preconditions.Count; i++)
                {
                    Condition c = Task.preconditions[i];
                    string key = WorldKeyLookup.GetDisplayName(c.WorldKey);
                    EditorGUILayout.LabelField(
                        $"{key} {Condition.OperatorSymbol(c.Operator)} {c.FormatData()}",
                        EditorStyles.miniLabel);
                }
            }

            EditorGUILayout.Space(2);
            EditorGUILayout.LabelField("Effects", EditorStyles.miniBoldLabel);
            if (Task.effects == null || Task.effects.Count == 0)
            {
                EditorGUILayout.LabelField("(none)", EditorStyles.miniLabel);
            }
            else
            {
                for (int i = 0; i < Task.effects.Count; i++)
                {
                    string brief = EffectListDrawer.FormatBrief(Task.effects[i]);
                    if (!string.IsNullOrEmpty(brief))
                    {
                        EditorGUILayout.LabelField(brief, EditorStyles.miniLabel);
                    }
                }
            }
        }
    }

    public sealed class MethodNode : HtnGraphNode
    {
        public CompoundTask Owner { get; }
        public int MethodIndex { get; private set; }

        private readonly IMGUIContainer _body;
        private SerializedObject _serializedOwner;

        public MethodNode(CompoundTask owner, int methodIndex, string methodName) : base(
            MethodId(owner, methodIndex),
            string.IsNullOrEmpty(methodName) ? $"Method {methodIndex}" : methodName,
            HtnNodeKind.Method)
        {
            Owner = owner;
            MethodIndex = methodIndex;

            ApplyNodeChrome();
            InsertTitleIcon(UniHtnAssetIcons.MethodIcon);
            CreateInputPort(Port.Capacity.Single);
            HierarchyIn.portColor = HtnEdge.CompoundToMethod;
            // 只连方法内第一个任务；后续由 Sequence 串到末尾
            HierarchyOut = CreateOutputPort(string.Empty, Port.Capacity.Single);
            HierarchyOut.portColor = HtnEdge.MethodToTask;

            _body = new IMGUIContainer(DrawBody)
            {
                style =
                {
                    minWidth = 220,
                    marginLeft = 4,
                    marginRight = 4,
                    marginBottom = 4
                }
            };
            extensionContainer.Add(_body);
            expanded = true;
            ConfigureBodyFold(true);
            RefreshExpandedState();
            RefreshPorts();
        }

        public void SetMethodIndex(int index)
        {
            MethodIndex = index;
            NodeId = MethodId(Owner, index);
        }

        public void RefreshBody() => _body?.MarkDirtyRepaint();

        internal ExecuteMethod GetMethod()
        {
            if (Owner?.methods == null || MethodIndex < 0 || MethodIndex >= Owner.methods.Count)
            {
                return null;
            }

            return Owner.methods[MethodIndex];
        }

        private void DrawBody()
        {
            if (Owner == null || MethodIndex < 0)
            {
                return;
            }

            _serializedOwner ??= new SerializedObject(Owner);
            _serializedOwner.Update();
            SerializedProperty methods = _serializedOwner.FindProperty("methods");
            if (methods == null || MethodIndex >= methods.arraySize)
            {
                EditorGUILayout.LabelField("Preconditions", EditorStyles.miniBoldLabel);
                EditorGUILayout.LabelField("(none)", EditorStyles.miniLabel);
                return;
            }

            SerializedProperty methodProp = methods.GetArrayElementAtIndex(MethodIndex);
            SerializedProperty pre = methodProp.FindPropertyRelative("preconditions");
            if (pre != null)
            {
                // 可改运算符/值，不可改 WorldKey，也不可增删
                ListConditionDrawer.DrawLayout(pre, lockWorldKey: true);
            }

            _serializedOwner.ApplyModifiedProperties();
        }

        public static string MethodId(CompoundTask owner, int index) =>
            owner != null ? $"method:{owner.GetInstanceID()}:{index}" : $"method:{index}";
    }
}
