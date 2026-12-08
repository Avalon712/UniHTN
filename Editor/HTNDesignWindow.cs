using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// 脱离 Domain 资产的抽象 HTN 设计器：JSON 存盘、层级树编辑、模拟、导出真实资产。
    /// </summary>
    public sealed class HTNDesignWindow : EditorWindow
    {
        private enum SelKind
        {
            None,
            Domain,
            WorldKeys,
            Tag,
            WorldKey,
            PrimitiveList,
            Primitive,
            Compound,
            Method
        }

        private const float RowH = 22f;
        private const float Indent = 16f;
        private const float SimH = 200f;

        private HtnDesignDocument _doc;
        private string _filePath;
        private string _status = "Ready";

        private SelKind _selKind;
        private int _selTag = -1;
        private int _selKey = -1;
        private int _selPrimitive = -1;
        private int _selCompound = -1;
        private int _selMethod = -1;

        private readonly Dictionary<string, bool> _fold = new Dictionary<string, bool>();
        private Vector2 _treeScroll;
        private Vector2 _inspectorScroll;
        private float _leftWidth = 300f;
        private bool _draggingSplit;
        private bool _showSchema;
        private int _treeRowIndex;

        private readonly Dictionary<string, int> _simWorld = new Dictionary<string, int>();
        private readonly List<string> _simPlan = new List<string>();
        private Vector2 _simWorldScroll;
        private Vector2 _simPlanScroll;
        private bool _showSim;

        private static readonly string[] DataTypeNames = Enum.GetNames(typeof(EDataType));
        private static readonly string[] OpNames = { "==", "!=", "<", "<=", ">", ">=" };
        private static readonly string[] BoolOpNames = { "==", "!=" };
        private static readonly string[] EffectTypeNames = Enum.GetNames(typeof(EEffectType));

        [MenuItem("UniHTN/HTN Design")]
        public static void Open()
        {
            var w = GetWindow<HTNDesignWindow>();
            w.titleContent = new GUIContent("HTN Design", UniHtnAssetIcons.DomainIcon);
            w.minSize = new Vector2(1000f, 600f);
            w.Show();
        }

        private void OnEnable()
        {
            if (_doc == null)
            {
                _doc = HtnDesignDocument.CreateEmpty("NewDesign");
                SelectDomain();
            }

            _doc.Normalize();
            wantsMouseMove = true;
        }

        private void OnGUI()
        {
            Styles.Ensure();
            DrawToolbar();

            Rect body = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            float simH = _showSim ? SimH : 0f;
            float statusH = 22f;
            float mainH = Mathf.Max(80f, body.height - simH - statusH);

            Rect treeRect = new Rect(body.x, body.y, _leftWidth, mainH);
            Rect splitRect = new Rect(body.x + _leftWidth, body.y, 4f, mainH);
            Rect inspRect = new Rect(body.x + _leftWidth + 4f, body.y, Mathf.Max(0f, body.width - _leftWidth - 4f), mainH);
            Rect simRect = new Rect(body.x, body.y + mainH, body.width, simH);
            Rect statusRect = new Rect(body.x, body.yMax - statusH, body.width, statusH);

            DrawTreePane(treeRect);
            DrawSplitter(splitRect);
            DrawInspectorPane(inspRect);
            if (_showSim)
            {
                DrawSimBar(simRect);
            }

            DrawStatus(statusRect);
            HandleSplitDrag(body);
            if (Event.current.type == EventType.MouseMove)
            {
                Repaint();
            }
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar, GUILayout.Height(22f));
            if (ToolbarBtn(BuiltinIcon("Toolbar Plus"), "New", 56f))
            {
                if (EditorUtility.DisplayDialog("New Design", "Discard current document?", "OK", "Cancel"))
                {
                    _doc = HtnDesignDocument.CreateEmpty("NewDesign");
                    _filePath = null;
                    ClearSelection();
                    SelectDomain();
                    _status = "New design created.";
                }
            }

            if (ToolbarBtn(BuiltinIcon("Folder Icon"), "Open", 58f))
            {
                string path = HtnDesignIO.OpenFilePanel();
                if (!string.IsNullOrEmpty(path))
                {
                    HtnDesignDocument loaded = HtnDesignIO.Load(path);
                    if (loaded != null)
                    {
                        _doc = loaded;
                        _filePath = path;
                        ClearSelection();
                        SelectDomain();
                        _status = $"Opened {HtnDesignIO.DisplayPath(path)}";
                    }
                }
            }

            if (ToolbarBtn(BuiltinIcon("SaveAs"), "Save", 56f))
            {
                SaveDoc();
            }

            if (ToolbarBtn(null, "Save As", 64f))
            {
                _filePath = null;
                SaveDoc();
            }

            GUILayout.Space(6f);
            if (ToolbarBtn(UniHtnAssetIcons.DomainIcon, "Export", 72f))
            {
                HtnDesignExporter.ExportResult r = HtnDesignExporter.Export(_doc);
                _status = r.Message;
                if (r.Domain != null)
                {
                    EditorGUIUtility.PingObject(r.Domain);
                    Selection.activeObject = r.Domain;
                }
            }

            GUILayout.Space(6f);
            bool nextSim = GUILayout.Toggle(
                _showSim,
                new GUIContent(" Simulate", BuiltinIcon("PlayButton")),
                EditorStyles.toolbarButton,
                GUILayout.Width(88f));
            if (nextSim != _showSim)
            {
                _showSim = nextSim;
            }

            GUILayout.FlexibleSpace();
            GUILayout.Label(HtnDesignIO.DisplayPath(_filePath), Styles.PathLabel);
            EditorGUILayout.EndHorizontal();
        }

        private static bool ToolbarBtn(Texture icon, string text, float width)
        {
            GUIContent c = icon != null ? new GUIContent(" " + text, icon) : new GUIContent(text);
            return GUILayout.Button(c, EditorStyles.toolbarButton, GUILayout.Width(width));
        }

        private void SaveDoc()
        {
            if (_doc == null)
            {
                return;
            }

            if (string.IsNullOrEmpty(_filePath))
            {
                _filePath = HtnDesignIO.MakeUniquePath(_doc.name);
            }

            HtnDesignIO.Save(_doc, _filePath);
            _status = $"Saved {HtnDesignIO.DisplayPath(_filePath)}";
        }

        private void DrawTreePane(Rect rect)
        {
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, Styles.PaneBg);
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 26f), Styles.PaneHeaderBg);
            }

            Rect toolbar = new Rect(rect.x + 4f, rect.y + 3f, rect.width - 8f, 20f);
            float half = (toolbar.width - 4f) * 0.5f;
            if (GUI.Button(new Rect(toolbar.x, toolbar.y, half, 20f),
                    new GUIContent(" Primitive", UniHtnAssetIcons.PrimitiveIcon), EditorStyles.miniButtonLeft))
            {
                AddPrimitive();
            }

            if (GUI.Button(new Rect(toolbar.x + half + 4f, toolbar.y, half, 20f),
                    new GUIContent(" Compound", UniHtnAssetIcons.CompoundIcon), EditorStyles.miniButtonRight))
            {
                AddCompound();
            }

            Rect scrollRect = new Rect(rect.x, rect.y + 26f, rect.width, Mathf.Max(0f, rect.height - 26f));
            Rect view = new Rect(0f, 0f, scrollRect.width - 16f, EstimateTreeHeight());
            _treeScroll = GUI.BeginScrollView(scrollRect, _treeScroll, view);
            _treeRowIndex = 0;
            float y = 2f;
            y = DrawTreeRow(ref y, view.width, "Domain", SelKind.Domain, -1, 0, false, UniHtnAssetIcons.DomainIcon);
            y = DrawTreeRow(ref y, view.width, "WorldKeys", SelKind.WorldKeys, -1, 0, true, BuiltinIcon("FilterByLabel"));
            if (IsFold("WorldKeys") && _doc.worldKeyTags != null)
            {
                for (int t = 0; t < _doc.worldKeyTags.Count; t++)
                {
                    HtnDesignTag tag = _doc.worldKeyTags[t];
                    y = DrawTreeRow(ref y, view.width, tag.name, SelKind.Tag, t, 1, true, BuiltinIcon("FilterByLabel"));
                    if (IsFold("tag:" + t) && tag.keys != null)
                    {
                        for (int k = 0; k < tag.keys.Count; k++)
                        {
                            y = DrawTreeRow(
                                ref y,
                                view.width,
                                $"{tag.keys[k].name}  ·  {tag.keys[k].dataType}",
                                SelKind.WorldKey,
                                t,
                                2,
                                false,
                                BuiltinIcon("FilterByType"),
                                k);
                        }
                    }
                }
            }

            y = DrawTreeRow(ref y, view.width, "Primitives", SelKind.PrimitiveList, -1, 0, true, UniHtnAssetIcons.PrimitiveIcon);
            if (IsFold("Primitives") && _doc.primitives != null)
            {
                for (int i = 0; i < _doc.primitives.Count; i++)
                {
                    y = DrawTreeRow(
                        ref y,
                        view.width,
                        _doc.primitives[i].name,
                        SelKind.Primitive,
                        i,
                        1,
                        false,
                        UniHtnAssetIcons.PrimitiveIcon);
                }
            }

            y += 6f;
            y = DrawSectionLabel(ref y, view.width, "NETWORK");
            if (!string.IsNullOrEmpty(_doc.rootId))
            {
                HtnDesignCompound root = _doc.FindCompound(_doc.rootId);
                if (root != null)
                {
                    DrawCompoundTree(ref y, view.width, root, 0, new HashSet<string>());
                }
            }

            GUI.EndScrollView();
        }

        private float EstimateTreeHeight()
        {
            int rows = 8 + (_doc.primitives?.Count ?? 0) + (_doc.compounds?.Count ?? 0) * 3;
            if (_doc.worldKeyTags != null)
            {
                rows += _doc.worldKeyTags.Count;
                for (int i = 0; i < _doc.worldKeyTags.Count; i++)
                {
                    rows += _doc.worldKeyTags[i].keys?.Count ?? 0;
                }
            }

            return Mathf.Max(200f, rows * RowH + 40f);
        }

        private void DrawCompoundTree(ref float y, float width, HtnDesignCompound compound, int depth, HashSet<string> stack)
        {
            if (compound == null || !stack.Add(compound.id))
            {
                y = DrawTreeRow(ref y, width, compound != null ? compound.name + " (cycle)" : "?", SelKind.None, -1, depth, false, null);
                return;
            }

            int cIndex = _doc.compounds.IndexOf(compound);
            bool isRoot = compound.id == _doc.rootId;
            y = DrawTreeRow(
                ref y,
                width,
                isRoot ? compound.name + "  (Root)" : compound.name,
                SelKind.Compound,
                cIndex,
                depth,
                true,
                UniHtnAssetIcons.CompoundIcon);

            string foldKey = "c:" + compound.id;
            if (!IsFold(foldKey) || compound.methods == null)
            {
                stack.Remove(compound.id);
                return;
            }

            for (int m = 0; m < compound.methods.Count; m++)
            {
                HtnDesignMethod method = compound.methods[m];
                y = DrawTreeRow(
                    ref y,
                    width,
                    method.name,
                    SelKind.Method,
                    cIndex,
                    depth + 1,
                    true,
                    UniHtnAssetIcons.MethodIcon,
                    m);

                string mFold = $"m:{compound.id}:{m}";
                if (!IsFold(mFold) || method.tasks == null)
                {
                    continue;
                }

                for (int t = 0; t < method.tasks.Count; t++)
                {
                    string tid = method.tasks[t];
                    HtnDesignPrimitive p = _doc.FindPrimitive(tid);
                    if (p != null)
                    {
                        int pi = _doc.primitives.IndexOf(p);
                        y = DrawTreeRow(ref y, width, p.name, SelKind.Primitive, pi, depth + 2, false, UniHtnAssetIcons.PrimitiveIcon);
                        continue;
                    }

                    HtnDesignCompound child = _doc.FindCompound(tid);
                    if (child != null)
                    {
                        DrawCompoundTree(ref y, width, child, depth + 2, stack);
                    }
                    else
                    {
                        y = DrawTreeRow(ref y, width, tid + " (missing)", SelKind.None, -1, depth + 2, false, null);
                    }
                }
            }

            stack.Remove(compound.id);
        }

        private float DrawSectionLabel(ref float y, float width, string text)
        {
            Rect row = new Rect(0f, y, width, 18f);
            GUI.Label(new Rect(row.x + 10f, row.y, row.width - 12f, row.height), text, Styles.SectionLabel);
            y += 18f;
            return y;
        }

        private float DrawTreeRow(
            ref float y,
            float width,
            string label,
            SelKind kind,
            int index,
            int depth,
            bool foldable,
            Texture icon,
            int secondary = -1)
        {
            Rect row = new Rect(0f, y, width, RowH);
            bool selected = IsSelected(kind, index, secondary);
            bool hover = !selected && row.Contains(Event.current.mousePosition);

            if (Event.current.type == EventType.Repaint)
            {
                if (selected)
                {
                    EditorGUI.DrawRect(row, Styles.Selection);
                }
                else if (hover)
                {
                    EditorGUI.DrawRect(row, Styles.Hover);
                }
                else if ((_treeRowIndex & 1) == 1)
                {
                    EditorGUI.DrawRect(row, Styles.RowAlt);
                }
            }

            _treeRowIndex++;
            float x = 6f + depth * Indent;
            string foldKey = FoldKey(kind, index, secondary, label);
            if (foldable)
            {
                bool fold = IsFold(foldKey);
                fold = EditorGUI.Foldout(new Rect(x, y, 14f, RowH), fold, GUIContent.none, true);
                SetFold(foldKey, fold);
            }

            x += 14f;
            if (icon != null)
            {
                GUI.DrawTexture(new Rect(x, y + 3f, 16f, 16f), icon, ScaleMode.ScaleToFit);
                x += 20f;
            }

            GUI.Label(new Rect(x, y, row.xMax - x - 4f, RowH), label, selected ? Styles.RowLabelSelected : Styles.RowLabel);

            if (Event.current.type == EventType.MouseDown
                && Event.current.button == 0
                && row.Contains(Event.current.mousePosition)
                && kind != SelKind.None)
            {
                Select(kind, index, secondary);
                Event.current.Use();
                Repaint();
            }

            y += RowH;
            return y;
        }

        private void DrawSplitter(Rect r)
        {
            EditorGUIUtility.AddCursorRect(r, MouseCursor.ResizeHorizontal);
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(r, Styles.Splitter);
            }

            if (Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition))
            {
                _draggingSplit = true;
                Event.current.Use();
            }
        }

        private void HandleSplitDrag(Rect body)
        {
            if (!_draggingSplit)
            {
                return;
            }

            if (Event.current.type == EventType.MouseDrag)
            {
                _leftWidth = Mathf.Clamp(Event.current.mousePosition.x - body.x, 220f, body.width - 360f);
                Event.current.Use();
                Repaint();
            }
            else if (Event.current.type == EventType.MouseUp)
            {
                _draggingSplit = false;
                Event.current.Use();
            }
        }

        private void DrawInspectorPane(Rect rect)
        {
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, Styles.InspectorBg);
            }

            GUILayout.BeginArea(rect);
            _inspectorScroll = EditorGUILayout.BeginScrollView(_inspectorScroll);
            GUILayout.Space(10f);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(14f);
            EditorGUILayout.BeginVertical(GUILayout.MaxWidth(720f));
            switch (_selKind)
            {
                case SelKind.Domain:
                    DrawDomainInspector();
                    break;
                case SelKind.WorldKeys:
                    DrawWorldKeysInspector();
                    break;
                case SelKind.Tag:
                    DrawTagInspector();
                    break;
                case SelKind.WorldKey:
                    DrawWorldKeyInspector();
                    break;
                case SelKind.PrimitiveList:
                    DrawEmptyHint("选择一个 Primitive，或点击左侧 + Primitive。");
                    break;
                case SelKind.Primitive:
                    DrawPrimitiveInspector();
                    break;
                case SelKind.Compound:
                    DrawCompoundInspector();
                    break;
                case SelKind.Method:
                    DrawMethodInspector();
                    break;
                default:
                    DrawEmptyHint("在左侧层级中选择一个节点。");
                    break;
            }

            EditorGUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            GUILayout.Space(16f);
            EditorGUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawInspectorHeader(string title, string subtitle = null)
        {
            GUILayout.Label(title, Styles.InspectorTitle);
            if (!string.IsNullOrEmpty(subtitle))
            {
                GUILayout.Label(subtitle, Styles.Muted);
            }

            GUILayout.Space(8f);
        }

        private void BeginCard()
        {
            EditorGUILayout.BeginVertical(Styles.Card);
            GUILayout.Space(6f);
        }

        private void EndCard()
        {
            GUILayout.Space(6f);
            EditorGUILayout.EndVertical();
            GUILayout.Space(10f);
        }

        private static void DrawEmptyHint(string text)
        {
            EditorGUILayout.BeginVertical(Styles.Card);
            GUILayout.Space(18f);
            GUILayout.Label(text, Styles.EmptyHint);
            GUILayout.Space(18f);
            EditorGUILayout.EndVertical();
        }

        private void DrawDomainInspector()
        {
            DrawInspectorHeader("Domain", "抽象设计文档（与资产无关）");
            BeginCard();
            _doc.name = EditorGUILayout.TextField("Name", _doc.name);
            EditorGUILayout.LabelField("Root Id", _doc.rootId);
            EditorGUILayout.LabelField("Save Path", HtnDesignIO.DisplayPath(_filePath));
            EndCard();

            _showSchema = EditorGUILayout.BeginFoldoutHeaderGroup(_showSchema, "JSON Schema（给 AI / 外部工具）");
            if (_showSchema)
            {
                BeginCard();
                EditorGUILayout.SelectableLabel(HtnDesignDocument.SchemaHelp, Styles.SchemaText, GUILayout.MinHeight(140f));
                EndCard();
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        private void DrawWorldKeysInspector()
        {
            DrawInspectorHeader("World Keys", "本设计独立的 Tag / Key 定义");
            BeginCard();
            if (GUILayout.Button(new GUIContent(" Add Tag", BuiltinIcon("Toolbar Plus")), GUILayout.Height(24f)))
            {
                _doc.worldKeyTags.Add(new HtnDesignTag { name = "Tag" + _doc.worldKeyTags.Count });
            }

            GUILayout.Space(6f);
            for (int i = 0; i < _doc.worldKeyTags.Count; i++)
            {
                EditorGUILayout.BeginHorizontal();
                _doc.worldKeyTags[i].name = EditorGUILayout.TextField(_doc.worldKeyTags[i].name);
                if (GUILayout.Button("✕", GUILayout.Width(24f)))
                {
                    _doc.worldKeyTags.RemoveAt(i);
                    break;
                }

                EditorGUILayout.EndHorizontal();
            }

            EndCard();
        }

        private void DrawTagInspector()
        {
            if (_selTag < 0 || _selTag >= _doc.worldKeyTags.Count)
            {
                return;
            }

            HtnDesignTag tag = _doc.worldKeyTags[_selTag];
            DrawInspectorHeader("Tag", tag.name);
            BeginCard();
            tag.name = EditorGUILayout.TextField("Name", tag.name);
            GUILayout.Space(4f);
            if (GUILayout.Button(new GUIContent(" Add WorldKey", BuiltinIcon("Toolbar Plus")), GUILayout.Height(24f)))
            {
                tag.keys.Add(new HtnDesignWorldKey { name = "NewKey" + tag.keys.Count, dataType = nameof(EDataType.Int) });
            }

            EndCard();
        }

        private void DrawWorldKeyInspector()
        {
            if (_selTag < 0 || _selTag >= _doc.worldKeyTags.Count)
            {
                return;
            }

            HtnDesignTag tag = _doc.worldKeyTags[_selTag];
            if (_selKey < 0 || _selKey >= tag.keys.Count)
            {
                return;
            }

            HtnDesignWorldKey key = tag.keys[_selKey];
            DrawInspectorHeader("WorldKey", $"{tag.name}.{key.name}");
            BeginCard();
            key.name = EditorGUILayout.TextField("Name", key.name);
            int typeIndex = Mathf.Max(0, Array.IndexOf(DataTypeNames, key.dataType));
            typeIndex = EditorGUILayout.Popup("DataType", typeIndex, DataTypeNames);
            key.dataType = DataTypeNames[typeIndex];
            EditorGUILayout.LabelField("Path", $"{tag.name}.{key.name}");
            GUILayout.Space(8f);
            if (GUILayout.Button("Delete WorldKey", GUILayout.Height(24f)))
            {
                tag.keys.RemoveAt(_selKey);
                _selKind = SelKind.Tag;
            }

            EndCard();
        }

        private void DrawPrimitiveInspector()
        {
            if (_selPrimitive < 0 || _selPrimitive >= _doc.primitives.Count)
            {
                return;
            }

            HtnDesignPrimitive p = _doc.primitives[_selPrimitive];
            DrawInspectorHeader("Primitive Task", p.id);
            BeginCard();
            p.name = EditorGUILayout.TextField("Name", p.name);
            EndCard();

            DrawConditionList("Preconditions", p.preconditions);
            DrawEffectList("Effects", p.effects);

            if (GUILayout.Button("Delete Primitive", GUILayout.Height(24f), GUILayout.Width(140f)))
            {
                RemoveTaskRefs(p.id);
                _doc.primitives.RemoveAt(_selPrimitive);
                ClearSelection();
            }
        }

        private void DrawCompoundInspector()
        {
            if (_selCompound < 0 || _selCompound >= _doc.compounds.Count)
            {
                return;
            }

            HtnDesignCompound c = _doc.compounds[_selCompound];
            bool isRoot = c.id == _doc.rootId;
            DrawInspectorHeader("Compound Task", isRoot ? $"{c.id}  ·  Root" : c.id);
            BeginCard();
            c.name = EditorGUILayout.TextField("Name", c.name);
            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginDisabledGroup(isRoot);
            if (GUILayout.Button(isRoot ? "Root (locked)" : "Set As Root", GUILayout.Height(24f), GUILayout.Width(120f)))
            {
                _doc.rootId = c.id;
            }

            EditorGUI.EndDisabledGroup();
            if (GUILayout.Button(new GUIContent(" Add Method", BuiltinIcon("Toolbar Plus")), GUILayout.Height(24f), GUILayout.Width(120f)))
            {
                c.methods.Add(new HtnDesignMethod { name = "Method" + c.methods.Count });
            }

            EditorGUILayout.EndHorizontal();
            EndCard();

            if (!isRoot && GUILayout.Button("Delete Compound", GUILayout.Height(24f), GUILayout.Width(140f)))
            {
                RemoveTaskRefs(c.id);
                _doc.compounds.RemoveAt(_selCompound);
                ClearSelection();
            }
        }

        private void DrawMethodInspector()
        {
            if (_selCompound < 0 || _selCompound >= _doc.compounds.Count)
            {
                return;
            }

            HtnDesignCompound c = _doc.compounds[_selCompound];
            if (_selMethod < 0 || _selMethod >= c.methods.Count)
            {
                return;
            }

            HtnDesignMethod m = c.methods[_selMethod];
            DrawInspectorHeader("Method", $"under {c.name}");
            BeginCard();
            m.name = EditorGUILayout.TextField("Name", m.name);
            EndCard();

            DrawConditionList("Preconditions", m.preconditions);

            DrawInspectorHeader("Tasks", "按顺序执行");
            BeginCard();
            for (int i = 0; i < m.tasks.Count; i++)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label($"{i + 1}.", GUILayout.Width(22f));
                m.tasks[i] = DrawTaskIdPopup(m.tasks[i]);
                if (GUILayout.Button("↑", GUILayout.Width(24f)) && i > 0)
                {
                    (m.tasks[i - 1], m.tasks[i]) = (m.tasks[i], m.tasks[i - 1]);
                }

                if (GUILayout.Button("↓", GUILayout.Width(24f)) && i < m.tasks.Count - 1)
                {
                    (m.tasks[i + 1], m.tasks[i]) = (m.tasks[i], m.tasks[i + 1]);
                }

                if (GUILayout.Button("✕", GUILayout.Width(24f)))
                {
                    m.tasks.RemoveAt(i);
                    break;
                }

                EditorGUILayout.EndHorizontal();
            }

            GUILayout.Space(4f);
            if (GUILayout.Button(new GUIContent(" Add Task Ref", BuiltinIcon("Toolbar Plus")), GUILayout.Height(24f)))
            {
                string first = FirstTaskId();
                if (!string.IsNullOrEmpty(first))
                {
                    m.tasks.Add(first);
                }
            }

            EndCard();

            if (GUILayout.Button("Delete Method", GUILayout.Height(24f), GUILayout.Width(120f)))
            {
                c.methods.RemoveAt(_selMethod);
                _selKind = SelKind.Compound;
            }
        }

        private void DrawConditionList(string title, List<HtnDesignCondition> list)
        {
            DrawInspectorHeader(title);
            BeginCard();
            for (int i = 0; i < list.Count; i++)
            {
                HtnDesignCondition c = list[i];
                EditorGUILayout.BeginHorizontal();
                c.key = DrawWorldKeyPopup(c.key);
                string[] ops = IsBoolWorldKey(c.key) ? BoolOpNames : OpNames;
                int op = Mathf.Max(0, Array.IndexOf(ops, c.op));
                if (Array.IndexOf(ops, c.op) < 0)
                {
                    op = 0;
                    c.op = ops[0];
                }

                op = EditorGUILayout.Popup(op, ops, GUILayout.Width(52f));
                c.op = ops[op];
                c.value = EditorGUILayout.TextField(c.value, GUILayout.Width(72f));
                if (GUILayout.Button("✕", GUILayout.Width(24f)))
                {
                    list.RemoveAt(i);
                    break;
                }

                EditorGUILayout.EndHorizontal();
            }

            if (GUILayout.Button(new GUIContent(" Add Condition", BuiltinIcon("Toolbar Plus")), GUILayout.Height(22f)))
            {
                list.Add(new HtnDesignCondition { key = FirstWorldKeyPath(), op = "==", value = "0" });
            }

            EndCard();
        }

        private void DrawEffectList(string title, List<HtnDesignEffect> list)
        {
            DrawInspectorHeader(title);
            BeginCard();
            for (int i = 0; i < list.Count; i++)
            {
                HtnDesignEffect e = list[i];
                EditorGUILayout.BeginHorizontal();
                e.key = DrawWorldKeyPopup(e.key);
                int ti = Mathf.Max(0, Array.IndexOf(EffectTypeNames, e.type));
                ti = EditorGUILayout.Popup(ti, EffectTypeNames, GUILayout.Width(90f));
                e.type = EffectTypeNames[ti];
                e.value = EditorGUILayout.TextField(e.value, GUILayout.Width(72f));
                if (GUILayout.Button("✕", GUILayout.Width(24f)))
                {
                    list.RemoveAt(i);
                    break;
                }

                EditorGUILayout.EndHorizontal();
            }

            if (GUILayout.Button(new GUIContent(" Add Effect", BuiltinIcon("Toolbar Plus")), GUILayout.Height(22f)))
            {
                list.Add(new HtnDesignEffect { key = FirstWorldKeyPath(), type = nameof(EEffectType.Set), value = "0" });
            }

            EndCard();
        }

        private void DrawSimBar(Rect rect)
        {
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, Styles.SimBg);
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1f), Styles.Separator);
            }

            GUILayout.BeginArea(new Rect(rect.x + 8f, rect.y + 4f, rect.width - 16f, rect.height - 8f));
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("Simulate", Styles.InspectorTitle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Reset World", EditorStyles.miniButton, GUILayout.Width(90f)))
            {
                _simWorld.Clear();
                EnsureSimWorldDefaults();
            }

            if (GUILayout.Button("Plan", EditorStyles.miniButton, GUILayout.Width(56f)))
            {
                RunAbstractPlan();
            }

            if (GUILayout.Button("Execute", EditorStyles.miniButton, GUILayout.Width(64f)))
            {
                ExecuteAbstractPlan();
            }

            if (GUILayout.Button("Clear", EditorStyles.miniButton, GUILayout.Width(56f)))
            {
                _simPlan.Clear();
            }

            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical(Styles.Card, GUILayout.Width(rect.width * 0.48f));
            GUILayout.Label("World State", Styles.SectionLabel);
            _simWorldScroll = EditorGUILayout.BeginScrollView(_simWorldScroll);
            EnsureSimWorldDefaults();
            List<string> keys = new List<string>(_simWorld.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
            {
                string k = keys[i];
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(k, GUILayout.MinWidth(120f));
                _simWorld[k] = EditorGUILayout.IntField(_simWorld[k], GUILayout.Width(72f));
                EditorGUILayout.EndHorizontal();
            }

            if (keys.Count == 0)
            {
                GUILayout.Label("先定义 WorldKey。", Styles.Muted);
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();

            EditorGUILayout.BeginVertical(Styles.Card);
            GUILayout.Label("Plan Queue", Styles.SectionLabel);
            _simPlanScroll = EditorGUILayout.BeginScrollView(_simPlanScroll);
            if (_simPlan.Count == 0)
            {
                GUILayout.Label("（空）点击 Plan 生成。", Styles.Muted);
            }
            else
            {
                for (int i = 0; i < _simPlan.Count; i++)
                {
                    GUILayout.Label($"{i + 1}.  {_simPlan[i]}", EditorStyles.label);
                }
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawStatus(Rect rect)
        {
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, Styles.StatusBg);
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1f), Styles.Separator);
            }

            GUI.Label(new Rect(rect.x + 8f, rect.y, rect.width - 16f, rect.height), _status, Styles.Muted);
        }

        private void SelectDomain() => _selKind = SelKind.Domain;

        private void ClearSelection()
        {
            _selKind = SelKind.None;
            _selTag = _selKey = _selPrimitive = _selCompound = _selMethod = -1;
        }

        private void Select(SelKind kind, int index, int secondary)
        {
            _selKind = kind;
            _selTag = _selKey = _selPrimitive = _selCompound = _selMethod = -1;
            switch (kind)
            {
                case SelKind.Tag:
                    _selTag = index;
                    break;
                case SelKind.WorldKey:
                    _selTag = index;
                    _selKey = secondary;
                    break;
                case SelKind.Primitive:
                    _selPrimitive = index;
                    break;
                case SelKind.Compound:
                    _selCompound = index;
                    break;
                case SelKind.Method:
                    _selCompound = index;
                    _selMethod = secondary;
                    break;
            }
        }

        private bool IsSelected(SelKind kind, int index, int secondary)
        {
            if (_selKind != kind)
            {
                return false;
            }

            return kind switch
            {
                SelKind.Tag => _selTag == index,
                SelKind.WorldKey => _selTag == index && _selKey == secondary,
                SelKind.Primitive => _selPrimitive == index,
                SelKind.Compound => _selCompound == index,
                SelKind.Method => _selCompound == index && _selMethod == secondary,
                SelKind.Domain => true,
                SelKind.WorldKeys => true,
                SelKind.PrimitiveList => true,
                _ => false
            };
        }

        private string FoldKey(SelKind kind, int index, int secondary, string label)
        {
            return kind switch
            {
                SelKind.WorldKeys => "WorldKeys",
                SelKind.Tag => "tag:" + index,
                SelKind.PrimitiveList => "Primitives",
                SelKind.Compound when index >= 0 && index < _doc.compounds.Count => "c:" + _doc.compounds[index].id,
                SelKind.Method when index >= 0 && index < _doc.compounds.Count => $"m:{_doc.compounds[index].id}:{secondary}",
                _ => label
            };
        }

        private bool IsFold(string key)
        {
            if (!_fold.TryGetValue(key, out bool v))
            {
                v = true;
                _fold[key] = v;
            }

            return v;
        }

        private void SetFold(string key, bool v) => _fold[key] = v;

        private void AddPrimitive()
        {
            var p = new HtnDesignPrimitive
            {
                id = HtnDesignDocument.NewId("p"),
                name = "Primitive" + _doc.primitives.Count
            };
            _doc.primitives.Add(p);
            Select(SelKind.Primitive, _doc.primitives.Count - 1, -1);
        }

        private void AddCompound()
        {
            var c = new HtnDesignCompound
            {
                id = HtnDesignDocument.NewId("c"),
                name = "Compound" + _doc.compounds.Count,
                methods = new List<HtnDesignMethod>
                {
                    new HtnDesignMethod { name = "Method0" }
                }
            };
            _doc.compounds.Add(c);
            Select(SelKind.Compound, _doc.compounds.Count - 1, -1);
        }

        private void RemoveTaskRefs(string id)
        {
            for (int c = 0; c < _doc.compounds.Count; c++)
            {
                List<HtnDesignMethod> methods = _doc.compounds[c].methods;
                if (methods == null)
                {
                    continue;
                }

                for (int m = 0; m < methods.Count; m++)
                {
                    methods[m].tasks?.RemoveAll(t => t == id);
                }
            }
        }

        private string FirstTaskId()
        {
            if (_doc.primitives.Count > 0)
            {
                return _doc.primitives[0].id;
            }

            if (_doc.compounds.Count > 0)
            {
                return _doc.compounds[0].id;
            }

            return null;
        }

        private string FirstWorldKeyPath()
        {
            for (int t = 0; t < _doc.worldKeyTags.Count; t++)
            {
                HtnDesignTag tag = _doc.worldKeyTags[t];
                if (tag.keys != null && tag.keys.Count > 0)
                {
                    return $"{tag.name}.{tag.keys[0].name}";
                }
            }

            return string.Empty;
        }

        private bool IsBoolWorldKey(string keyPath)
        {
            if (string.IsNullOrEmpty(keyPath) || _doc?.worldKeyTags == null)
            {
                return false;
            }

            int dot = keyPath.IndexOf('.');
            if (dot <= 0 || dot >= keyPath.Length - 1)
            {
                return false;
            }

            string tagName = keyPath.Substring(0, dot);
            string keyName = keyPath.Substring(dot + 1);
            for (int t = 0; t < _doc.worldKeyTags.Count; t++)
            {
                HtnDesignTag tag = _doc.worldKeyTags[t];
                if (tag == null || tag.name != tagName || tag.keys == null)
                {
                    continue;
                }

                for (int k = 0; k < tag.keys.Count; k++)
                {
                    if (tag.keys[k] != null
                        && tag.keys[k].name == keyName
                        && string.Equals(tag.keys[k].dataType, nameof(EDataType.Bool), StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private string DrawWorldKeyPopup(string current)
        {
            var options = new List<string>();
            for (int t = 0; t < _doc.worldKeyTags.Count; t++)
            {
                HtnDesignTag tag = _doc.worldKeyTags[t];
                if (tag.keys == null)
                {
                    continue;
                }

                for (int k = 0; k < tag.keys.Count; k++)
                {
                    options.Add($"{tag.name}.{tag.keys[k].name}");
                }
            }

            if (options.Count == 0)
            {
                EditorGUILayout.LabelField("(no keys)", GUILayout.Width(120f));
                return current;
            }

            int idx = Mathf.Max(0, options.IndexOf(current));
            idx = EditorGUILayout.Popup(idx, options.ToArray(), GUILayout.MinWidth(140f));
            return options[idx];
        }

        private string DrawTaskIdPopup(string current)
        {
            var options = new List<string>();
            var labels = new List<string>();
            for (int i = 0; i < _doc.primitives.Count; i++)
            {
                options.Add(_doc.primitives[i].id);
                labels.Add($"P · {_doc.primitives[i].name}");
            }

            for (int i = 0; i < _doc.compounds.Count; i++)
            {
                options.Add(_doc.compounds[i].id);
                labels.Add($"C · {_doc.compounds[i].name}");
            }

            if (options.Count == 0)
            {
                return current;
            }

            int idx = Mathf.Max(0, options.IndexOf(current));
            idx = EditorGUILayout.Popup(idx, labels.ToArray());
            return options[idx];
        }

        private void EnsureSimWorldDefaults()
        {
            for (int t = 0; t < _doc.worldKeyTags.Count; t++)
            {
                HtnDesignTag tag = _doc.worldKeyTags[t];
                if (tag.keys == null)
                {
                    continue;
                }

                for (int k = 0; k < tag.keys.Count; k++)
                {
                    string path = $"{tag.name}.{tag.keys[k].name}";
                    if (!_simWorld.ContainsKey(path))
                    {
                        _simWorld[path] = 0;
                    }
                }
            }
        }

        private void RunAbstractPlan()
        {
            _simPlan.Clear();
            EnsureSimWorldDefaults();
            HtnDesignCompound root = _doc.FindCompound(_doc.rootId);
            if (root == null)
            {
                _status = "Simulate: no root.";
                return;
            }

            var world = new Dictionary<string, int>(_simWorld);
            if (!TryExpandCompound(root, world, _simPlan, new HashSet<string>(), 0))
            {
                _simPlan.Clear();
                _status = "Simulate: planning failed.";
                return;
            }

            _status = $"Simulate: plan {_simPlan.Count} step(s).";
        }

        private bool TryExpandCompound(
            HtnDesignCompound compound,
            Dictionary<string, int> world,
            List<string> plan,
            HashSet<string> stack,
            int depth)
        {
            if (compound == null || depth > 32 || !stack.Add(compound.id))
            {
                return false;
            }

            if (compound.methods == null || compound.methods.Count == 0)
            {
                stack.Remove(compound.id);
                return false;
            }

            for (int m = 0; m < compound.methods.Count; m++)
            {
                HtnDesignMethod method = compound.methods[m];
                if (!SatisfyAll(method.preconditions, world))
                {
                    continue;
                }

                var snapshot = new Dictionary<string, int>(world);
                var localPlan = new List<string>();
                bool ok = true;
                if (method.tasks != null)
                {
                    for (int t = 0; t < method.tasks.Count; t++)
                    {
                        string tid = method.tasks[t];
                        HtnDesignPrimitive p = _doc.FindPrimitive(tid);
                        if (p != null)
                        {
                            if (!SatisfyAll(p.preconditions, world))
                            {
                                ok = false;
                                break;
                            }

                            localPlan.Add(p.name);
                            ApplyEffects(p.effects, world);
                            continue;
                        }

                        HtnDesignCompound child = _doc.FindCompound(tid);
                        if (child == null || !TryExpandCompound(child, world, localPlan, stack, depth + 1))
                        {
                            ok = false;
                            break;
                        }
                    }
                }

                if (ok)
                {
                    plan.AddRange(localPlan);
                    stack.Remove(compound.id);
                    return true;
                }

                world.Clear();
                foreach (KeyValuePair<string, int> kv in snapshot)
                {
                    world[kv.Key] = kv.Value;
                }
            }

            stack.Remove(compound.id);
            return false;
        }

        private void ExecuteAbstractPlan()
        {
            for (int i = 0; i < _simPlan.Count; i++)
            {
                string name = _simPlan[i];
                HtnDesignPrimitive p = null;
                for (int j = 0; j < _doc.primitives.Count; j++)
                {
                    if (_doc.primitives[j].name == name)
                    {
                        p = _doc.primitives[j];
                        break;
                    }
                }

                if (p != null)
                {
                    ApplyEffects(p.effects, _simWorld);
                }
            }

            _simPlan.Clear();
            _status = "Simulate: executed plan, world updated.";
        }

        private static bool SatisfyAll(List<HtnDesignCondition> list, Dictionary<string, int> world)
        {
            if (list == null)
            {
                return true;
            }

            for (int i = 0; i < list.Count; i++)
            {
                HtnDesignCondition c = list[i];
                world.TryGetValue(c.key, out int raw);
                int.TryParse(c.value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int expected);
                bool ok = c.op switch
                {
                    "!=" => raw != expected,
                    "<" => raw < expected,
                    "<=" => raw <= expected,
                    ">" => raw > expected,
                    ">=" => raw >= expected,
                    _ => raw == expected
                };
                if (!ok)
                {
                    return false;
                }
            }

            return true;
        }

        private static void ApplyEffects(List<HtnDesignEffect> list, Dictionary<string, int> world)
        {
            if (list == null)
            {
                return;
            }

            for (int i = 0; i < list.Count; i++)
            {
                HtnDesignEffect e = list[i];
                if (string.IsNullOrEmpty(e.key))
                {
                    continue;
                }

                world.TryGetValue(e.key, out int raw);
                int.TryParse(e.value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int operand);
                if (!Enum.TryParse(e.type, true, out EEffectType type))
                {
                    type = EEffectType.Set;
                }

                switch (type)
                {
                    case EEffectType.Add:
                        raw += operand;
                        break;
                    case EEffectType.Subtract:
                        raw -= operand;
                        break;
                    case EEffectType.Multiply:
                        raw *= operand;
                        break;
                    case EEffectType.Set:
                        raw = operand;
                        break;
                }

                world[e.key] = raw;
            }
        }

        private static readonly Dictionary<string, Texture> BuiltinIconCache = new Dictionary<string, Texture>();

        /// <summary>仅使用已知可用的内置图标名；缺失时静默返回 null，避免刷 Console。</summary>
        private static Texture BuiltinIcon(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            if (BuiltinIconCache.TryGetValue(name, out Texture cached))
            {
                return cached;
            }

            Texture tex = null;
            // IconContent 对无效名会打 Error，用 FindTexture / 已知名更稳
            tex = EditorGUIUtility.FindTexture(name);
            if (tex == null)
            {
                // 少数图标只能靠 IconContent；先用不会报错的常见名
                switch (name)
                {
                    case "Toolbar Plus":
                    case "Folder Icon":
                    case "SaveAs":
                    case "PlayButton":
                    case "FilterByLabel":
                    case "FilterByType":
                    case "Settings":
                        GUIContent c = EditorGUIUtility.IconContent(name);
                        tex = c != null ? c.image : null;
                        break;
                }
            }

            BuiltinIconCache[name] = tex;
            return tex;
        }

        private static class Styles
        {
            public static bool Ready;
            public static Color PaneBg;
            public static Color PaneHeaderBg;
            public static Color InspectorBg;
            public static Color SimBg;
            public static Color StatusBg;
            public static Color Selection;
            public static Color Hover;
            public static Color RowAlt;
            public static Color Splitter;
            public static Color Separator;
            public static GUIStyle RowLabel;
            public static GUIStyle RowLabelSelected;
            public static GUIStyle SectionLabel;
            public static GUIStyle InspectorTitle;
            public static GUIStyle Muted;
            public static GUIStyle EmptyHint;
            public static GUIStyle PathLabel;
            public static GUIStyle SchemaText;
            public static GUIStyle Card;

            public static void Ensure()
            {
                if (Ready && Card != null)
                {
                    return;
                }

                bool pro = EditorGUIUtility.isProSkin;
                PaneBg = pro ? new Color(0.19f, 0.19f, 0.19f) : new Color(0.76f, 0.76f, 0.76f);
                PaneHeaderBg = pro ? new Color(0.22f, 0.22f, 0.22f) : new Color(0.82f, 0.82f, 0.82f);
                InspectorBg = pro ? new Color(0.22f, 0.22f, 0.22f) : new Color(0.85f, 0.85f, 0.85f);
                SimBg = pro ? new Color(0.18f, 0.18f, 0.18f) : new Color(0.78f, 0.78f, 0.78f);
                StatusBg = pro ? new Color(0.16f, 0.16f, 0.16f) : new Color(0.72f, 0.72f, 0.72f);
                Selection = pro ? new Color(0.17f, 0.36f, 0.53f, 0.85f) : new Color(0.24f, 0.48f, 0.90f, 0.35f);
                Hover = pro ? new Color(1f, 1f, 1f, 0.05f) : new Color(0f, 0f, 0f, 0.05f);
                RowAlt = pro ? new Color(1f, 1f, 1f, 0.015f) : new Color(0f, 0f, 0f, 0.02f);
                Splitter = pro ? new Color(0.05f, 0.05f, 0.05f, 0.8f) : new Color(0.45f, 0.45f, 0.45f, 0.6f);
                Separator = pro ? new Color(0f, 0f, 0f, 0.5f) : new Color(0f, 0f, 0f, 0.2f);

                RowLabel = new GUIStyle(EditorStyles.label)
                {
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(0, 0, 0, 0)
                };
                RowLabelSelected = new GUIStyle(RowLabel) { fontStyle = FontStyle.Bold };

                SectionLabel = new GUIStyle(EditorStyles.miniLabel)
                {
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = pro ? new Color(0.65f, 0.65f, 0.65f) : new Color(0.35f, 0.35f, 0.35f) }
                };

                InspectorTitle = new GUIStyle(EditorStyles.boldLabel)
                {
                    fontSize = 13,
                    padding = new RectOffset(0, 0, 2, 2)
                };

                Muted = new GUIStyle(EditorStyles.miniLabel)
                {
                    normal = { textColor = pro ? new Color(0.6f, 0.6f, 0.6f) : new Color(0.4f, 0.4f, 0.4f) }
                };

                EmptyHint = new GUIStyle(EditorStyles.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = true,
                    normal = { textColor = pro ? new Color(0.7f, 0.7f, 0.7f) : new Color(0.35f, 0.35f, 0.35f) }
                };

                PathLabel = new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.MiddleRight,
                    padding = new RectOffset(8, 8, 0, 0),
                    normal = { textColor = pro ? new Color(0.7f, 0.7f, 0.7f) : new Color(0.35f, 0.35f, 0.35f) }
                };

                SchemaText = new GUIStyle(EditorStyles.label)
                {
                    wordWrap = true,
                    richText = false,
                    fontSize = 11,
                    padding = new RectOffset(4, 4, 4, 4)
                };

                Card = new GUIStyle("helpBox")
                {
                    padding = new RectOffset(10, 10, 8, 8),
                    margin = new RectOffset(0, 0, 0, 0)
                };

                Ready = true;
            }
        }
    }
}
