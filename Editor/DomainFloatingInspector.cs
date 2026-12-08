using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Experimental.GraphView;
using UnityEngine;
using UnityEngine.UIElements;

namespace UniHTN.Editor
{
    /// <summary>
    /// Shader Graph 风格的悬浮 Inspector：标题栏拖拽/折叠；四边/四角命中条拉伸，悬停显示拉伸光标。
    /// </summary>
    public sealed class DomainFloatingInspector : GraphElement
    {
        private const float DefaultWidth = 340f;
        private const float DefaultHeight = 320f;
        private const float MinWidth = 240f;
        private const float MinHeight = 160f;
        private const float HeaderHeight = 28f;
        private const float Edge = 8f;

        [Flags]
        private enum ResizeDir
        {
            None = 0,
            Left = 1,
            Right = 2,
            Top = 4,
            Bottom = 8
        }

        private static StyleSheet _cursorSheet;

        private readonly DomainNodeInspector _inspector;
        private readonly IMGUIContainer _body;
        private readonly Label _titleLabel;
        private readonly Label _foldLabel;
        private readonly List<(VisualElement element, ResizeDir dir)> _edgeHandles = new List<(VisualElement, ResizeDir)>();
        private bool _placed;
        private bool _collapsed;
        private float _expandedHeight;

        private bool _resizing;
        private ResizeDir _resizeDir;
        private Vector2 _startMouse;
        private Rect _startPos;

        private static float CollapsedHeight => Edge + HeaderHeight + Edge;

        public DomainFloatingInspector(DomainNodeInspector inspector)
        {
            _inspector = inspector;
            HtnEditorSettings.Data settings = HtnEditorSettings.Current;
            _collapsed = settings.floatingInspectorCollapsed;
            _expandedHeight = settings.floatingInspectorH > 1f ? settings.floatingInspectorH : DefaultHeight;

            name = "domain-floating-inspector";
            pickingMode = PickingMode.Position;
            capabilities = Capabilities.Movable;

            Color bg = GetInspectorBackground();
            Color border = GetInspectorBorder();

            style.overflow = Overflow.Visible;
            style.flexDirection = FlexDirection.Column;
            style.backgroundColor = bg;
            style.borderTopLeftRadius = 3;
            style.borderTopRightRadius = 3;
            style.borderBottomLeftRadius = 3;
            style.borderBottomRightRadius = 3;
            style.borderTopWidth = 1;
            style.borderBottomWidth = 1;
            style.borderLeftWidth = 1;
            style.borderRightWidth = 1;
            style.borderTopColor = border;
            style.borderBottomColor = border;
            style.borderLeftColor = border;
            style.borderRightColor = border;
            style.minWidth = MinWidth;
            style.minHeight = _collapsed ? CollapsedHeight : MinHeight;

            StyleSheet sheet = GetCursorSheet();
            if (sheet != null)
            {
                styleSheets.Add(sheet);
            }

            HtnEditorSettings.Data layout = HtnEditorSettings.Current;
            float w = layout.floatingInspectorW > 1f ? layout.floatingInspectorW : DefaultWidth;
            float h = _collapsed ? CollapsedHeight : _expandedHeight;
            float x = layout.floatingInspectorX;
            float y = layout.floatingInspectorY;
            if (x >= 0f && y >= 0f)
            {
                SetPosition(new Rect(x, y, w, h));
                _placed = true;
            }
            else
            {
                SetPosition(new Rect(16f, 16f, w, h));
            }

            Color headerBg = GetInspectorHeaderBackground();
            Color headerAccent = GetInspectorHeaderAccent();

            var header = new VisualElement
            {
                name = "inspector-header",
                style =
                {
                    height = HeaderHeight,
                    flexShrink = 0,
                    flexDirection = FlexDirection.Row,
                    alignItems = Align.Center,
                    backgroundColor = headerBg,
                    marginLeft = Edge,
                    marginRight = Edge,
                    marginTop = Edge,
                    paddingLeft = 4,
                    paddingRight = 12,
                    borderBottomWidth = 1,
                    borderBottomColor = headerAccent,
                    borderTopLeftRadius = 2,
                    borderTopRightRadius = 2
                }
            };

            _foldLabel = new Label
            {
                name = "inspector-fold",
                text = _collapsed ? "▶" : "▼",
                style =
                {
                    width = 16,
                    height = HeaderHeight,
                    unityTextAlign = TextAnchor.MiddleCenter,
                    color = GetInspectorHeaderLabelColor(),
                    fontSize = 9,
                    flexShrink = 0,
                    marginRight = 2
                }
            };
            _foldLabel.RegisterCallback<MouseDownEvent>(OnFoldClicked);
            header.Add(_foldLabel);

            _titleLabel = new Label("Inspector")
            {
                style =
                {
                    unityFontStyleAndWeight = FontStyle.Bold,
                    color = GetInspectorHeaderLabelColor(),
                    flexGrow = 1,
                    overflow = Overflow.Hidden,
                    textOverflow = TextOverflow.Ellipsis,
                    unityTextAlign = TextAnchor.MiddleLeft
                }
            };
            header.Add(_titleLabel);
            Add(header);
            header.AddManipulator(new PanelHeaderDragger(this, SaveLayout));

            _body = new IMGUIContainer(DrawBody)
            {
                style =
                {
                    flexGrow = 1,
                    flexShrink = 1,
                    // 边距只留给边缘拉伸；内容左右 padding 在 OnGUI 内等宽处理，避免 ScrollBar 造成右偏
                    marginLeft = Edge,
                    marginRight = Edge,
                    marginTop = 0,
                    marginBottom = Edge,
                    paddingLeft = 0,
                    paddingRight = 0,
                    paddingTop = 0,
                    paddingBottom = 0,
                    display = _collapsed ? DisplayStyle.None : DisplayStyle.Flex
                }
            };
            Add(_body);

            // 内容之上的边缘/角落命中条
            AddEdgeHandle("edge-left", ResizeDir.Left, "cursor-ew",
                left: 0, top: Edge, right: StyleKeyword.Auto, bottom: Edge,
                width: Edge, height: StyleKeyword.Auto);
            AddEdgeHandle("edge-right", ResizeDir.Right, "cursor-ew",
                left: StyleKeyword.Auto, top: Edge, right: 0, bottom: Edge,
                width: Edge, height: StyleKeyword.Auto);
            AddEdgeHandle("edge-top", ResizeDir.Top, "cursor-ns",
                left: Edge, top: 0, right: Edge, bottom: StyleKeyword.Auto,
                width: StyleKeyword.Auto, height: Edge);
            AddEdgeHandle("edge-bottom", ResizeDir.Bottom, "cursor-ns",
                left: Edge, top: StyleKeyword.Auto, right: Edge, bottom: 0,
                width: StyleKeyword.Auto, height: Edge);

            AddEdgeHandle("corner-tl", ResizeDir.Left | ResizeDir.Top, "cursor-nwse",
                left: 0, top: 0, right: StyleKeyword.Auto, bottom: StyleKeyword.Auto,
                width: Edge, height: Edge);
            AddEdgeHandle("corner-tr", ResizeDir.Right | ResizeDir.Top, "cursor-nesw",
                left: StyleKeyword.Auto, top: 0, right: 0, bottom: StyleKeyword.Auto,
                width: Edge, height: Edge);
            AddEdgeHandle("corner-bl", ResizeDir.Left | ResizeDir.Bottom, "cursor-nesw",
                left: 0, top: StyleKeyword.Auto, right: StyleKeyword.Auto, bottom: 0,
                width: Edge, height: Edge);
            AddEdgeHandle("corner-br", ResizeDir.Right | ResizeDir.Bottom, "cursor-nwse",
                left: StyleKeyword.Auto, top: StyleKeyword.Auto, right: 0, bottom: 0,
                width: Edge, height: Edge);

            ApplyCollapsedVisuals();

            // 阻止点击冒泡到 GraphView，避免清空选中
            RegisterCallback<MouseDownEvent>(e => e.StopPropagation());
            RegisterCallback<MouseUpEvent>(e => e.StopPropagation());
            RegisterCallback<WheelEvent>(e => e.StopPropagation());
            RegisterCallback<AttachToPanelEvent>(_ => PlaceDefaultIfNeeded());
        }

        private void OnFoldClicked(MouseDownEvent e)
        {
            if (e.button != 0)
            {
                return;
            }

            SetCollapsed(!_collapsed);
            e.StopImmediatePropagation();
        }

        private void SetCollapsed(bool collapsed)
        {
            if (_collapsed == collapsed)
            {
                return;
            }

            Rect pos = GetPosition();
            if (!collapsed)
            {
                // 展开：恢复高度
                _collapsed = false;
                style.minHeight = MinHeight;
                float h = Mathf.Max(MinHeight, _expandedHeight);
                SetPosition(new Rect(pos.x, pos.y, pos.width, h));
            }
            else
            {
                // 折叠：记下展开高度
                if (pos.height > CollapsedHeight + 1f)
                {
                    _expandedHeight = pos.height;
                }

                _collapsed = true;
                style.minHeight = CollapsedHeight;
                SetPosition(new Rect(pos.x, pos.y, pos.width, CollapsedHeight));
            }

            HtnEditorSettings.Current.floatingInspectorCollapsed = _collapsed;
            HtnEditorSettings.Save();
            ApplyCollapsedVisuals();
            SaveLayout();
        }

        private void ApplyCollapsedVisuals()
        {
            _foldLabel.text = _collapsed ? "▶" : "▼";
            _body.style.display = _collapsed ? DisplayStyle.None : DisplayStyle.Flex;

            for (int i = 0; i < _edgeHandles.Count; i++)
            {
                (VisualElement element, ResizeDir dir) = _edgeHandles[i];
                bool heightResize = (dir & (ResizeDir.Top | ResizeDir.Bottom)) != 0;
                element.style.display = _collapsed && heightResize ? DisplayStyle.None : DisplayStyle.Flex;
            }
        }

        public void SetVisible(bool visible)
        {
            style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        public void RefreshTitle(string title)
        {
            _titleLabel.text = string.IsNullOrEmpty(title) ? "Inspector" : title;
            _body.MarkDirtyRepaint();
        }

        private void AddEdgeHandle(
            string handleName,
            ResizeDir dir,
            string cursorClass,
            StyleLength left,
            StyleLength top,
            StyleLength right,
            StyleLength bottom,
            StyleLength width,
            StyleLength height)
        {
            var handle = new VisualElement
            {
                name = handleName,
                pickingMode = PickingMode.Position
            };
            handle.AddToClassList(cursorClass);
            handle.style.position = Position.Absolute;
            handle.style.left = left;
            handle.style.top = top;
            handle.style.right = right;
            handle.style.bottom = bottom;
            handle.style.width = width;
            handle.style.height = height;
            handle.style.backgroundColor = Color.clear;
            _edgeHandles.Add((handle, dir));

            handle.RegisterCallback<MouseDownEvent>(e =>
            {
                if (e.button != 0)
                {
                    return;
                }

                BeginResize(dir, e.mousePosition);
                handle.CaptureMouse();
                e.StopImmediatePropagation();
            });

            handle.RegisterCallback<MouseMoveEvent>(e =>
            {
                if (!_resizing || !handle.HasMouseCapture())
                {
                    return;
                }

                ApplyResize(e.mousePosition);
                e.StopImmediatePropagation();
            });

            handle.RegisterCallback<MouseUpEvent>(e =>
            {
                if (!_resizing)
                {
                    return;
                }

                EndResize();
                if (handle.HasMouseCapture())
                {
                    handle.ReleaseMouse();
                }

                e.StopImmediatePropagation();
            });

            // 必须挂到 hierarchy 末尾，保证压在 header/body 之上
            hierarchy.Add(handle);
        }

        private void BeginResize(ResizeDir dir, Vector2 mouse)
        {
            _resizing = true;
            _resizeDir = _collapsed ? dir & (ResizeDir.Left | ResizeDir.Right) : dir;
            if (_resizeDir == ResizeDir.None)
            {
                _resizing = false;
                return;
            }

            _startMouse = mouse;
            _startPos = GetPosition();
        }

        private void ApplyResize(Vector2 mouse)
        {
            Vector2 delta = mouse - _startMouse;
            Rect next = _startPos;
            float minH = _collapsed ? CollapsedHeight : MinHeight;

            if ((_resizeDir & ResizeDir.Left) != 0)
            {
                float newW = _startPos.width - delta.x;
                if (newW >= MinWidth)
                {
                    next.x = _startPos.x + delta.x;
                    next.width = newW;
                }
                else
                {
                    next.x = _startPos.xMax - MinWidth;
                    next.width = MinWidth;
                }
            }
            else if ((_resizeDir & ResizeDir.Right) != 0)
            {
                next.width = Mathf.Max(MinWidth, _startPos.width + delta.x);
            }

            if (!_collapsed)
            {
                if ((_resizeDir & ResizeDir.Top) != 0)
                {
                    float newH = _startPos.height - delta.y;
                    if (newH >= MinHeight)
                    {
                        next.y = _startPos.y + delta.y;
                        next.height = newH;
                    }
                    else
                    {
                        next.y = _startPos.yMax - MinHeight;
                        next.height = MinHeight;
                    }
                }
                else if ((_resizeDir & ResizeDir.Bottom) != 0)
                {
                    next.height = Mathf.Max(MinHeight, _startPos.height + delta.y);
                }
            }
            else
            {
                next.height = CollapsedHeight;
            }

            if (parent != null)
            {
                Rect parentRect = parent.layout;
                next.x = Mathf.Clamp(next.x, 0f, Mathf.Max(0f, parentRect.width - 48f));
                next.y = Mathf.Clamp(next.y, 0f, Mathf.Max(0f, parentRect.height - 48f));
                next.width = Mathf.Clamp(next.width, MinWidth, Mathf.Max(MinWidth, parentRect.width - next.x));
                next.height = Mathf.Clamp(next.height, minH, Mathf.Max(minH, parentRect.height - next.y));
            }

            SetPosition(next);
        }

        private void EndResize()
        {
            _resizing = false;
            _resizeDir = ResizeDir.None;
            Rect pos = GetPosition();
            if (!_collapsed && pos.height > CollapsedHeight + 1f)
            {
                _expandedHeight = pos.height;
            }

            SaveLayout();
        }

        private void PlaceDefaultIfNeeded()
        {
            if (_placed || parent == null)
            {
                return;
            }

            schedule.Execute(() =>
            {
                if (_placed || parent == null)
                {
                    return;
                }

                float pw = parent.layout.width;
                float ph = parent.layout.height;
                if (pw < 8f || ph < 8f)
                {
                    return;
                }

                float w = HtnEditorSettings.Current.floatingInspectorW > 1f
                    ? HtnEditorSettings.Current.floatingInspectorW
                    : DefaultWidth;
                float h = _collapsed ? CollapsedHeight : Mathf.Min(_expandedHeight, ph - 24f);
                float x = Mathf.Max(8f, pw - w - 16f);
                float y = 16f;
                SetPosition(new Rect(x, y, w, h));
                _placed = true;
                SaveLayout();
            });
        }

        private void DrawBody()
        {
            Rect rect = new Rect(0, 0, _body.contentRect.width, _body.contentRect.height);
            if (rect.width < 1f || rect.height < 1f)
            {
                return;
            }

            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, GetInspectorBackground());
            }

            _inspector.OnGUI(rect);
        }

        private void SaveLayout()
        {
            Rect pos = GetPosition();
            if (pos.width <= 1f || pos.height <= 1f)
            {
                return;
            }

            HtnEditorSettings.Data settings = HtnEditorSettings.Current;
            settings.floatingInspectorW = pos.width;
            settings.floatingInspectorH = _collapsed ? Mathf.Max(MinHeight, _expandedHeight) : pos.height;
            settings.floatingInspectorX = pos.x;
            settings.floatingInspectorY = pos.y;
            settings.floatingInspectorCollapsed = _collapsed;
            HtnEditorSettings.Save();
        }

        /// <summary>与 Unity 默认 Inspector 窗口背景一致（Pro: #383838 / Personal: #C2C2C2）。</summary>
        private static Color GetInspectorBackground()
        {
            return EditorGUIUtility.isProSkin
                ? new Color32(56, 56, 56, 255)
                : new Color32(194, 194, 194, 255);
        }

        /// <summary>标题栏：略深于内容区的中性灰，轻微区分即可。</summary>
        private static Color GetInspectorHeaderBackground()
        {
            return EditorGUIUtility.isProSkin
                ? new Color32(45, 45, 45, 255)
                : new Color32(175, 175, 175, 255);
        }

        private static Color GetInspectorHeaderAccent()
        {
            return EditorGUIUtility.isProSkin
                ? new Color32(70, 70, 70, 255)
                : new Color32(150, 150, 150, 255);
        }

        private static Color GetInspectorHeaderLabelColor()
        {
            return EditorGUIUtility.isProSkin
                ? new Color(0.88f, 0.88f, 0.88f, 1f)
                : new Color(0.12f, 0.12f, 0.12f, 1f);
        }

        private static Color GetInspectorBorder()
        {
            return EditorGUIUtility.isProSkin
                ? new Color32(35, 35, 35, 255)
                : new Color32(130, 130, 130, 255);
        }

        private static StyleSheet GetCursorSheet()
        {
            if (_cursorSheet != null)
            {
                return _cursorSheet;
            }

            string scriptPath = FindOwnScriptPath();
            if (!string.IsNullOrEmpty(scriptPath))
            {
                string ussPath = Path.ChangeExtension(scriptPath, ".uss");
                _cursorSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(ussPath);
            }

            return _cursorSheet;
        }

        private static string FindOwnScriptPath()
        {
            string[] guids = AssetDatabase.FindAssets("DomainFloatingInspector t:MonoScript");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (path.EndsWith("DomainFloatingInspector.cs", StringComparison.OrdinalIgnoreCase))
                {
                    return path.Replace('\\', '/');
                }
            }

            return null;
        }

        private sealed class PanelHeaderDragger : MouseManipulator
        {
            private readonly GraphElement _panel;
            private readonly Action _onDragEnded;
            private bool _active;
            private Vector2 _startMouse;
            private Rect _startPos;

            public PanelHeaderDragger(GraphElement panel, Action onDragEnded)
            {
                _panel = panel;
                _onDragEnded = onDragEnded;
                activators.Add(new ManipulatorActivationFilter { button = MouseButton.LeftMouse });
            }

            protected override void RegisterCallbacksOnTarget()
            {
                target.RegisterCallback<MouseDownEvent>(OnMouseDown);
                target.RegisterCallback<MouseMoveEvent>(OnMouseMove);
                target.RegisterCallback<MouseUpEvent>(OnMouseUp);
            }

            protected override void UnregisterCallbacksFromTarget()
            {
                target.UnregisterCallback<MouseDownEvent>(OnMouseDown);
                target.UnregisterCallback<MouseMoveEvent>(OnMouseMove);
                target.UnregisterCallback<MouseUpEvent>(OnMouseUp);
            }

            private void OnMouseDown(MouseDownEvent e)
            {
                if (!CanStartManipulation(e))
                {
                    return;
                }

                _active = true;
                _startMouse = e.mousePosition;
                _startPos = _panel.GetPosition();
                target.CaptureMouse();
                e.StopPropagation();
            }

            private void OnMouseMove(MouseMoveEvent e)
            {
                if (!_active || !target.HasMouseCapture())
                {
                    return;
                }

                Vector2 delta = e.mousePosition - _startMouse;
                Rect next = new Rect(_startPos.x + delta.x, _startPos.y + delta.y, _startPos.width, _startPos.height);
                if (_panel.parent != null)
                {
                    Rect parent = _panel.parent.layout;
                    next.x = Mathf.Clamp(next.x, 0f, Mathf.Max(0f, parent.width - next.width));
                    next.y = Mathf.Clamp(next.y, 0f, Mathf.Max(0f, parent.height - next.height));
                }

                _panel.SetPosition(next);
                e.StopPropagation();
            }

            private void OnMouseUp(MouseUpEvent e)
            {
                if (!_active || !CanStopManipulation(e))
                {
                    return;
                }

                _active = false;
                target.ReleaseMouse();
                _onDragEnded?.Invoke();
                e.StopPropagation();
            }
        }
    }
}
