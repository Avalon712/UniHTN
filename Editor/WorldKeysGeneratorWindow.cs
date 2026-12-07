using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    public sealed class WorldKeysGeneratorWindow : EditorWindow
    {
        private const float MinTagPaneWidth = 140f;
        private const float MinKeyPaneWidth = 320f;
        private const float SplitterWidth = 6f;
        private const float ToolbarHeight = 22f;
        private const float StatusHeight = 22f;
        private const float SearchBarHeight = 22f;
        private const float KeyHeaderHeight = 22f;
        private const float KeyRowHeight = 24f;
        private const float TagRowHeight = 24f;
        private const float KeyActionColumnWidth = 28f;
        private const float KeyColumnPad = 6f;
        private const float KeyColumnDividerWidth = 8f;
        private const int KeyColumnCount = 5; // Index / 名称 / 类型 / Value / 引用
        private const int KeyFlexColumn = 1; // 名称列吸收剩余宽度
        private const string TagPaneWidthPrefsKey = "UniHTN.WorldKeys.TagPaneWidth";
        private const string AutoSavePrefsKey = "UniHTN.WorldKeys.AutoSave";
        private const string KeyColumnWidthsPrefsKey = "UniHTN.WorldKeys.KeyColumnWidths.v4";

        private static readonly float[] KeyColumnMinWidths = { 48f, 100f, 88f, 108f, 48f };
        private static readonly float[] KeyColumnDefaultWidths = { 56f, 180f, 100f, 120f, 56f };
        private static readonly string[] KeyColumnTitles = { "Index", "名称", "类型", "Value", "引用" };

        private WorldKeyEditor _editor => WorldKeyEditor.Instance;

        private float _tagPaneWidth = 220f;
        private bool _autoSave = true;
        private Vector2 _tagScroll;
        private Vector2 _keyScroll;
        private int _selectedTagId = -1;
        private int _selectedKeyIndex = -1;

        private float[] _keyColumnWidths;
        private int _resizingKeyColumn = -1;
        private float _resizeStartMouseX;
        private float _resizeStartLeftWidth;
        private float _resizeStartRightWidth;
        private bool _isResizingSplitter;
        private float _splitterStartMouseX;
        private float _splitterStartTagWidth;
        private Rect _keyScrollViewRect;
        private Rect _tagScrollViewRect;

        private string _tagSearch = string.Empty;
        private string _keySearch = string.Empty;
        private string _tagSearchError = string.Empty;
        private string _keySearchError = string.Empty;
        private Rect _tagSearchRect;
        private Rect _keySearchRect;

        private bool _renamingTag;
        private bool _renamingKey;
        private bool _focusRename;
        private Rect _renameFieldRect;
        private string _renameBuffer = string.Empty;

        private string _status = string.Empty;
        private MessageType _statusType = MessageType.None;
        private double _statusExpireTime;

        private GUIContent _reloadContent;
        private GUIContent _refreshRefsContent;
        private GUIContent _findRefsContent;
        private GUIContent _saveContent;
        private GUIContent _exportContent;
        private GUIContent _settingsContent;
        private GUIContent _autoSaveContent;
        private GUIContent _viewRefContent;
        private Texture _viewRefTexture;
        private bool _contentsReady;
        private double _lastMouseMoveRepaint;

        [MenuItem("UniHTN/World Keys Generator")]
        public static void Open()
        {
            var window = GetWindow<WorldKeysGeneratorWindow>("World Keys");
            window.titleContent = new GUIContent("World Keys", FindIcon("d_FilterByLabel", "FilterByLabel"));
            window.minSize = new Vector2(720f, 400f);
            window.Show();
        }

        private void OnEnable()
        {
            wantsMouseMove = true;
            _contentsReady = false;
            Styles.Ready = false; // 域重载/脚本变更后强制重建，避免脏样式搞乱布局
            _tagPaneWidth = EditorPrefs.GetFloat(TagPaneWidthPrefsKey, 220f);
            _autoSave = EditorPrefs.GetBool(AutoSavePrefsKey, true);
            LoadKeyColumnWidths();
            EnsureContents();
            _editor.Load();
            SyncSelectionAfterReload();
        }

        private void OnDisable()
        {
            EditorPrefs.SetFloat(TagPaneWidthPrefsKey, _tagPaneWidth);
            EditorPrefs.SetBool(AutoSavePrefsKey, _autoSave);
            SaveKeyColumnWidths();
            if (_autoSave)
            {
                _editor.Save();
                WorldKeyLookup.Invalidate();
            }
        }

        private void EnsureContents()
        {
            if (_contentsReady)
            {
                return;
            }

            Vector2 oldIconSize = EditorGUIUtility.GetIconSize();
            EditorGUIUtility.SetIconSize(new Vector2(16f, 16f));

            _reloadContent = IconText("重新加载", "从 JSON 重新加载", "Refresh", "d_Refresh");
            _refreshRefsContent = IconText("刷新引用", "重新扫描资源引用", "Linked", "d_Linked");
            _findRefsContent = IconText("查找引用", "查看当前选中 WorldKey 的引用",
                "Search Icon", "d_SearchIcon", "ViewToolZoom", "d_ViewToolZoom");
            _saveContent = IconText("保存", "保存 JSON", "SaveAs", "d_SaveAs");
            // 避免 Prefab Icon 这种超大预览图，改用 ScriptableObject 小图标
            _exportContent = IconText("导出", "导出 WorldKeys.g.cs",
                "cs Script Icon", "d_cs Script Icon", "TextAsset Icon", "d_TextAsset Icon");
            _settingsContent = IconText("设置", "导出与数据路径设置", "Settings", "d_Settings", "d_SettingsIcon");
            _autoSaveContent = new GUIContent("自动保存", "关闭窗口时自动保存 JSON");
            _viewRefTexture = FindIcon("Search Icon", "d_SearchIcon", "ViewToolZoom", "d_ViewToolZoom");
            // 仅用于 tooltip，不要带 image，避免 GUI.Label 再画一遍图标
            _viewRefContent = new GUIContent(string.Empty, "查看引用");

            EditorGUIUtility.SetIconSize(oldIconSize);
            _contentsReady = true;
        }

        private static GUIContent IconText(string text, string tooltip, params string[] iconNames)
        {
            Texture image = FindIcon(iconNames);
            // 图标与文字之间留空格，避免贴紧
            return new GUIContent(" " + text, image, tooltip ?? text);
        }

        private static Texture FindIcon(params string[] iconNames)
        {
            if (iconNames == null)
            {
                return null;
            }

            Vector2 oldIconSize = EditorGUIUtility.GetIconSize();
            EditorGUIUtility.SetIconSize(new Vector2(16f, 16f));
            try
            {
                for (int i = 0; i < iconNames.Length; i++)
                {
                    string name = iconNames[i];
                    if (string.IsNullOrEmpty(name))
                    {
                        continue;
                    }

                    try
                    {
                        GUIContent builtIn = EditorGUIUtility.IconContent(name);
                        if (builtIn?.image != null)
                        {
                            return builtIn.image;
                        }
                    }
                    catch
                    {
                        // 个别内置图标名在部分 Unity 版本不可用，忽略
                    }
                }
            }
            finally
            {
                EditorGUIUtility.SetIconSize(oldIconSize);
            }

            return null;
        }

        private void OnGUI()
        {
            EnsureContents();
            Styles.Ensure();

            if (Event.current.type == EventType.MouseMove
                && EditorApplication.timeSinceStartup - _lastMouseMoveRepaint > 0.033)
            {
                _lastMouseMoveRepaint = EditorApplication.timeSinceStartup;
                Repaint();
            }

            HandleClickOutsideRename();
            HandleClickOutsideSearch();

            // 工具栏仍用 GUILayout；其余全部绝对坐标，避免嵌套布局抢宽/错位
            DrawToolbar();
            Rect rest = GUILayoutUtility.GetRect(
                1f, 10000f, 1f, 10000f,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            float bodyH = Mathf.Max(0f, rest.height - StatusHeight);
            DrawBody(new Rect(rest.x, rest.y, rest.width, bodyH));
            DrawStatusBar(new Rect(rest.x, rest.y + bodyH, rest.width, StatusHeight));

            HandleShortcuts();

            if (_statusType != MessageType.None && EditorApplication.timeSinceStartup > _statusExpireTime)
            {
                _statusType = MessageType.None;
                _status = string.Empty;
            }
        }

        private void HandleClickOutsideSearch()
        {
            Event e = Event.current;
            if (e.type != EventType.MouseDown)
            {
                return;
            }

            string focused = GUI.GetNameOfFocusedControl();
            if (focused != "TagSearch" && focused != "KeySearch")
            {
                return;
            }

            if (_tagSearchRect.Contains(e.mousePosition) || _keySearchRect.Contains(e.mousePosition))
            {
                return;
            }

            GUI.FocusControl(null);
            Repaint();
        }

        /// <summary>
        /// 主体：搜索栏同行 → 左 Tag 列表 | 分割条 | 右 Key 表。全部按 body 矩形切分。
        /// </summary>
        private void DrawBody(Rect body)
        {
            float tagW = GetClampedTagPaneWidth();
            float keyW = Mathf.Max(MinKeyPaneWidth, body.width - tagW - SplitterWidth);
            // 窗口过窄时优先保证右栏下限，再回压左栏
            if (tagW + SplitterWidth + keyW > body.width)
            {
                tagW = Mathf.Max(MinTagPaneWidth, body.width - SplitterWidth - MinKeyPaneWidth);
                keyW = Mathf.Max(0f, body.width - tagW - SplitterWidth);
            }

            Rect searchLeft = new Rect(body.x, body.y, tagW, SearchBarHeight);
            Rect searchRight = new Rect(body.x + tagW + SplitterWidth, body.y, keyW, SearchBarHeight);
            Rect splitter = new Rect(body.x + tagW, body.y, SplitterWidth, body.height);
            Rect tagList = new Rect(body.x, body.y + SearchBarHeight, tagW, Mathf.Max(0f, body.height - SearchBarHeight));
            Rect keyList = new Rect(
                body.x + tagW + SplitterWidth,
                body.y + SearchBarHeight,
                keyW,
                Mathf.Max(0f, body.height - SearchBarHeight));

            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(searchLeft, Styles.SearchBarBackground);
                EditorGUI.DrawRect(searchRight, Styles.SearchBarBackground);
            }

            DrawSearchBar(searchLeft, ref _tagSearch, ref _tagSearchError, "TagSearch", "搜索 Tag", ref _tagSearchRect);
            DrawSearchBar(searchRight, ref _keySearch, ref _keySearchError, "KeySearch", "搜索 WorldKey", ref _keySearchRect);
            DrawSplitter(splitter);
            DrawTagList(tagList);
            DrawKeyList(keyList);
        }

        private void HandleClickOutsideRename()
        {
            if (!_renamingTag && !_renamingKey)
            {
                return;
            }

            Event e = Event.current;
            if (e.type != EventType.MouseDown)
            {
                return;
            }

            // 点在重命名框内：保持编辑
            if (_renameFieldRect.Contains(e.mousePosition))
            {
                return;
            }

            CommitCurrentRename();
            // 不 Use 事件，让点击继续作用于目标控件
        }

        private void CommitCurrentRename()
        {
            if (_renamingTag)
            {
                CommitTagRename();
                return;
            }

            if (_renamingKey)
            {
                TagDefinition tag = _editor.FindTagById(_selectedTagId);
                KeyDefinition key = FindSelectedKey(tag);
                if (tag != null && key != null)
                {
                    CommitKeyRename(tag, key);
                }
                else
                {
                    _renamingKey = false;
                    GUI.FocusControl(null);
                }
            }
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar, GUILayout.Height(ToolbarHeight));

            Vector2 oldIconSize = EditorGUIUtility.GetIconSize();
            EditorGUIUtility.SetIconSize(new Vector2(16f, 16f));

            if (ToolbarButton(_reloadContent))
            {
                _editor.Load();
                WorldKeyLookup.Invalidate();
                SyncSelectionAfterReload();
                SetStatus("已重新加载。", MessageType.Info);
            }

            if (ToolbarButton(_refreshRefsContent))
            {
                _editor.RefreshReferenceCache();
                SetStatus("引用已刷新。", MessageType.Info);
            }

            if (ToolbarButton(_findRefsContent))
            {
                OpenSelectedKeyReferences();
            }

            if (ToolbarButton(_saveContent))
            {
                _editor.Save();
                WorldKeyLookup.Invalidate();
                SetStatus("JSON 已保存。", MessageType.Info);
            }

            if (ToolbarButton(_exportContent))
            {
                if (_editor.TryExport(out string error))
                {
                    _editor.Save();
                    WorldKeyLookup.Invalidate();
                    SetStatus($"已导出 {_editor.ExportPath}", MessageType.Info);
                }
                else
                {
                    SetStatus(error, MessageType.Error);
                }
            }

            EditorGUI.BeginChangeCheck();
            Color oldToggle = GUI.contentColor;
            GUI.contentColor = Styles.ToolbarContentColor;
            bool autoSave = EditorGUILayout.ToggleLeft(
                _autoSaveContent,
                _autoSave,
                GUILayout.Width(72f),
                GUILayout.Height(20f));
            GUI.contentColor = oldToggle;
            if (EditorGUI.EndChangeCheck())
            {
                _autoSave = autoSave;
                EditorPrefs.SetBool(AutoSavePrefsKey, _autoSave);
                SetStatus(_autoSave ? "已开启自动保存。" : "已关闭自动保存。", MessageType.Info);
            }

            if (ToolbarButton(_settingsContent))
            {
                SettingsWindow.Open(_editor, () =>
                {
                    SetStatus($"导出：{_editor.ExportPath}  |  命名空间：{_editor.ExportNamespace}", MessageType.Info);
                    Repaint();
                });
            }

            EditorGUIUtility.SetIconSize(oldIconSize);
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        private static bool ToolbarButton(GUIContent content)
        {
            // 用固定宽高占位，避免 Prefab/Search 等大图标把整行 GUILayout 撑乱
            float textWidth = EditorStyles.toolbarButton.CalcSize(new GUIContent(content?.text ?? string.Empty)).x;
            float width = Mathf.Max(textWidth + (content?.image != null ? 22f : 10f), 36f);
            Rect rect = GUILayoutUtility.GetRect(width, 20f, Styles.ToolbarButton,
                GUILayout.Width(width), GUILayout.Height(20f), GUILayout.ExpandWidth(false));

            Color old = GUI.contentColor;
            GUI.contentColor = Styles.ToolbarContentColor;
            bool clicked = GUI.Button(rect, content ?? GUIContent.none, Styles.ToolbarButton);
            GUI.contentColor = old;
            return clicked;
        }

        private void DrawTagList(Rect pane)
        {
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(pane, Styles.ListBackground);
            }

            IReadOnlyList<TagDefinition> tags = _editor.Tags;
            int visibleCount = CountVisibleTags(tags);
            float contentH = Mathf.Max(visibleCount, 1) * TagRowHeight;
            if (tags.Count == 0 || visibleCount == 0)
            {
                contentH = Mathf.Max(contentH, 64f);
            }

            bool needVScroll = contentH > pane.height + 0.5f;
            float sb = needVScroll ? GetVerticalScrollbarWidth() : 0f;
            float rowW = Mathf.Max(1f, pane.width - sb);
            Rect content = new Rect(0f, 0f, rowW, contentH);
            _tagScrollViewRect = pane;
            _tagScroll = GUI.BeginScrollView(pane, _tagScroll, content, false, needVScroll);

            if (tags.Count == 0)
            {
                DrawEmptyHintInRect(new Rect(0f, 0f, rowW, 64f), "右键新建 Tag");
            }
            else if (visibleCount == 0)
            {
                DrawEmptyHintInRect(
                    new Rect(0f, 0f, rowW, 64f),
                    string.IsNullOrEmpty(_tagSearchError) ? "无匹配 Tag" : "正则无效");
            }
            else
            {
                int rowIndex = 0;
                for (int i = 0; i < tags.Count; i++)
                {
                    if (!IsTagVisible(tags[i]))
                    {
                        continue;
                    }

                    DrawTagRow(tags[i], rowIndex, new Rect(0f, rowIndex * TagRowHeight, rowW, TagRowHeight));
                    rowIndex++;
                }
            }

            GUI.EndScrollView();
            HandlePanelContextClick(pane, ShowTagContextMenu);
        }

        private void DrawTagRow(TagDefinition tag, int rowIndex, Rect row)
        {
            bool selected = tag.id == _selectedTagId;
            DrawRowBackground(row, selected, rowIndex);

            bool isRenaming = selected && _renamingTag;
            if (isRenaming)
            {
                Rect field = new Rect(row.x + 6f, row.y + 2f, row.width - 12f, row.height - 4f);
                _renameFieldRect = TagContentToWindowRect(field);
                GUI.SetNextControlName("TagRename");
                _renameBuffer = EditorGUI.TextField(field, _renameBuffer, Styles.RenameField);
                if (_focusRename)
                {
                    EditorGUI.FocusTextInControl("TagRename");
                    _focusRename = false;
                }

                if (WantConfirmRename())
                {
                    CommitTagRename();
                    Event.current.Use();
                }
                else if (WantCancelRename())
                {
                    CancelRename();
                    Event.current.Use();
                }

                return;
            }

            Rect iconRect = new Rect(row.x + 6f, row.y + 4f, 16f, 16f);
            Rect nameRect = new Rect(row.x + 26f, row.y, row.width - 58f, row.height);
            Rect countRect = new Rect(row.xMax - 30f, row.y, 24f, row.height);

            if (Styles.TagIcon != null)
            {
                GUI.DrawTexture(iconRect, Styles.TagIcon, ScaleMode.ScaleToFit);
            }

            GUI.Label(nameRect, tag.name, selected ? Styles.RowLabelSelected : Styles.RowLabel);
            GUI.Label(countRect, (tag.keys?.Length ?? 0).ToString(), Styles.CountBadge);

            if (Event.current.type == EventType.MouseDown && row.Contains(Event.current.mousePosition))
            {
                if (Event.current.button == 0)
                {
                    if (Event.current.clickCount == 2)
                    {
                        SelectTag(tag.id);
                        BeginRenameTag();
                    }
                    else
                    {
                        SelectTag(tag.id);
                    }

                    Event.current.Use();
                }
                else if (Event.current.button == 1)
                {
                    SelectTag(tag.id);
                    ShowTagContextMenu();
                    Event.current.Use();
                }
            }
        }

        private void ShowTagContextMenu()
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("新建 Tag"), false, CreateTagImmediate);

            TagDefinition selected = _editor.FindTagById(_selectedTagId);
            if (selected != null)
            {
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("重命名"), false, BeginRenameTag);
                menu.AddItem(new GUIContent("删除"), false, DeleteSelectedTag);
            }
            else
            {
                menu.AddDisabledItem(new GUIContent("重命名"));
                menu.AddDisabledItem(new GUIContent("删除"));
            }

            menu.ShowAsContext();
        }

        private void DrawKeyList(Rect pane)
        {
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(pane, Styles.ListBackground);
            }

            TagDefinition tag = _selectedTagId >= 0 ? _editor.FindTagById(_selectedTagId) : null;
            KeyDefinition[] keys = tag?.keys ?? Array.Empty<KeyDefinition>();
            int visibleCount = tag == null ? 0 : CountVisibleKeys(tag, keys);

            if (tag == null)
            {
                DrawEmptyHintInRect(pane, "在左侧选择 Tag，或右键新建");
                HandlePanelContextClick(pane, ShowKeyContextMenu);
                return;
            }

            Rect scroll = new Rect(
                pane.x,
                pane.y + KeyHeaderHeight,
                pane.width,
                Mathf.Max(0f, pane.height - KeyHeaderHeight));

            float contentH = visibleCount > 0 ? visibleCount * KeyRowHeight : 64f;
            bool needVScroll = contentH > scroll.height + 0.5f;
            float tableW = Mathf.Max(1f, pane.width - (needVScroll ? GetVerticalScrollbarWidth() : 0f));

            Rect headerBg = new Rect(pane.x, pane.y, pane.width, KeyHeaderHeight);
            Rect header = new Rect(pane.x, pane.y, tableW, KeyHeaderHeight);

            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(headerBg, Styles.ColumnHeaderBackground);
            }

            DrawKeyHeader(header);

            _keyScrollViewRect = scroll;
            _keyScroll = GUI.BeginScrollView(
                scroll,
                _keyScroll,
                new Rect(0f, 0f, tableW, contentH),
                false,
                false);

            if (keys.Length == 0)
            {
                DrawEmptyHintInRect(new Rect(0f, 0f, tableW, 64f), "右键新建 WorldKey");
            }
            else if (visibleCount == 0)
            {
                DrawEmptyHintInRect(
                    new Rect(0f, 0f, tableW, 64f),
                    string.IsNullOrEmpty(_keySearchError) ? "无匹配 WorldKey" : "正则无效");
            }
            else
            {
                int rowIndex = 0;
                for (int i = 0; i < keys.Length; i++)
                {
                    if (!IsKeyVisible(tag, keys[i]))
                    {
                        continue;
                    }

                    DrawKeyRow(tag, keys[i], rowIndex, new Rect(0f, rowIndex * KeyRowHeight, tableW, KeyRowHeight));
                    rowIndex++;
                }
            }

            GUI.EndScrollView();
            HandlePanelContextClick(pane, ShowKeyContextMenu);
            HandleKeyListBackgroundClick(pane);
        }

        private static float GetVerticalScrollbarWidth()
        {
            GUIStyle style = GUI.skin != null ? GUI.skin.verticalScrollbar : null;
            float w = style != null ? style.fixedWidth : 0f;
            return w >= 1f ? w : 14f;
        }

        /// <summary>
        /// 左键点在右栏空白处（未被行消费）时取消选中。
        /// </summary>
        private void HandleKeyListBackgroundClick(Rect listRect)
        {
            Event e = Event.current;
            if (e.type != EventType.MouseDown || e.button != 0 || _renamingKey)
            {
                return;
            }

            // 仅点在表头下方的空白列表区时取消选中（表头拖列宽不应清选中）
            Rect body = new Rect(
                listRect.x,
                listRect.y + KeyHeaderHeight,
                listRect.width,
                Mathf.Max(0f, listRect.height - KeyHeaderHeight));
            if (!body.Contains(e.mousePosition))
            {
                return;
            }

            if (_selectedKeyIndex < 0)
            {
                return;
            }

            _selectedKeyIndex = -1;
            e.Use();
            Repaint();
        }

        private void DrawKeyHeader(Rect header)
        {
            KeyColumnLayout layout = LayoutKeyColumns(header);
            for (int i = 0; i < KeyColumnCount; i++)
            {
                GUI.Label(layout.Columns[i], KeyColumnTitles[i], Styles.KeyHeaderLabel);
            }

            HandleKeyColumnResize(layout);
        }

        private void DrawKeyRow(TagDefinition tag, KeyDefinition key, int rowIndex, Rect row)
        {
            bool selected = key.index == _selectedKeyIndex;
            DrawRowBackground(row, selected, rowIndex);

            KeyColumnLayout layout = LayoutKeyColumns(row);
            uint packed = WorldKeyEditor.Pack(tag.id, key.index, key.DataType);
            int refs = _editor.GetReferenceCount(tag.id, key.index);

            Rect indexRect = layout.Columns[0];
            Rect nameRect = Inset(layout.Columns[1], 2f, 2f);
            Rect typeRect = Inset(layout.Columns[2], 2f, 2f);
            Rect valueRect = layout.Columns[3];
            Rect refsRect = layout.Columns[4];
            Rect viewRect = Inset(layout.Action, 2f, 2f);

            GUI.Label(indexRect, key.index.ToString(), Styles.KeyCellMuted);

            bool isRenaming = selected && _renamingKey;
            if (isRenaming)
            {
                // nameRect 在 ScrollView 内容坐标，点外结束编辑用窗口坐标
                _renameFieldRect = ContentToWindowRect(nameRect);
                GUI.SetNextControlName("KeyRename");
                _renameBuffer = EditorGUI.TextField(nameRect, _renameBuffer, Styles.RenameField);
                if (_focusRename)
                {
                    EditorGUI.FocusTextInControl("KeyRename");
                    _focusRename = false;
                }

                GUI.Label(typeRect, key.DataType.ToString(), Styles.KeyCellMuted);
                GUI.Label(valueRect, $"0x{packed:X6}", Styles.KeyCellMono);
                GUI.Label(refsRect, refs.ToString(), Styles.KeyCellMuted);

                if (WantConfirmRename())
                {
                    CommitKeyRename(tag, key);
                    Event.current.Use();
                }
                else if (WantCancelRename())
                {
                    CancelRename();
                    Event.current.Use();
                }

                return;
            }

            GUI.Label(nameRect, key.name, selected ? Styles.KeyCellLabelSelected : Styles.KeyCellLabel);
            DrawDataTypeCell(typeRect, tag, key, selected);
            GUI.Label(valueRect, $"0x{packed:X6}", Styles.KeyCellMono);
            GUI.Label(refsRect, refs.ToString(), Styles.KeyCellMuted);

            if (DrawSubtleIconButton(viewRect, _viewRefContent, _viewRefTexture, selected))
            {
                OpenKeyReferences(tag, key);
                return;
            }

            if (Event.current.type == EventType.MouseDown && row.Contains(Event.current.mousePosition))
            {
                if (viewRect.Contains(Event.current.mousePosition) || typeRect.Contains(Event.current.mousePosition))
                {
                    return;
                }

                if (Event.current.button == 0)
                {
                    if (Event.current.clickCount == 2 && nameRect.Contains(Event.current.mousePosition))
                    {
                        SelectKey(key.index);
                        BeginRenameKey();
                    }
                    else
                    {
                        SelectKey(key.index);
                    }

                    Event.current.Use();
                }
                else if (Event.current.button == 1)
                {
                    SelectKey(key.index);
                    ShowKeyContextMenu();
                    Event.current.Use();
                }
            }
        }

        private struct KeyColumnLayout
        {
            public Rect[] Columns;
            public Rect[] Dividers;
            public Rect Action;
        }

        private void LoadKeyColumnWidths()
        {
            _keyColumnWidths = new float[KeyColumnCount];
            string raw = EditorPrefs.GetString(KeyColumnWidthsPrefsKey, string.Empty);
            string[] parts = string.IsNullOrEmpty(raw) ? null : raw.Split(',');
            for (int i = 0; i < KeyColumnCount; i++)
            {
                float width = KeyColumnDefaultWidths[i];
                if (parts != null && i < parts.Length && float.TryParse(parts[i], out float parsed))
                {
                    width = parsed;
                }

                _keyColumnWidths[i] = SanitizeKeyColumnWidth(i, width);
            }
        }

        private static float SanitizeKeyColumnWidth(int index, float width)
        {
            if (float.IsNaN(width) || float.IsInfinity(width) || width <= 0f)
            {
                width = KeyColumnDefaultWidths[index];
            }

            return Mathf.Max(KeyColumnMinWidths[index], width);
        }

        private void SaveKeyColumnWidths()
        {
            if (_keyColumnWidths == null || _keyColumnWidths.Length != KeyColumnCount)
            {
                return;
            }

            EditorPrefs.SetString(KeyColumnWidthsPrefsKey, string.Join(",", _keyColumnWidths));
        }

        private float[] ComputeKeyColumnWidths(float available)
        {
            available = Mathf.Max(1f, available);
            var widths = new float[KeyColumnCount];
            float total = 0f;
            for (int i = 0; i < KeyColumnCount; i++)
            {
                widths[i] = SanitizeKeyColumnWidth(i, _keyColumnWidths[i]);
                total += widths[i];
            }

            if (total < available)
            {
                widths[KeyFlexColumn] += available - total;
                return widths;
            }

            // 超出时：先压名称列，再按可压缩余量等比压其它列
            float overflow = total - available;
            float flexCut = Mathf.Min(Mathf.Max(0f, widths[KeyFlexColumn] - KeyColumnMinWidths[KeyFlexColumn]), overflow);
            widths[KeyFlexColumn] -= flexCut;
            overflow -= flexCut;

            if (overflow > 0.01f)
            {
                float slack = 0f;
                for (int i = 0; i < KeyColumnCount; i++)
                {
                    if (i != KeyFlexColumn)
                    {
                        slack += Mathf.Max(0f, widths[i] - KeyColumnMinWidths[i]);
                    }
                }

                if (slack > 0.01f)
                {
                    for (int i = 0; i < KeyColumnCount; i++)
                    {
                        if (i == KeyFlexColumn)
                        {
                            continue;
                        }

                        float extra = Mathf.Max(0f, widths[i] - KeyColumnMinWidths[i]);
                        float cut = overflow * (extra / slack);
                        widths[i] = Mathf.Max(KeyColumnMinWidths[i], widths[i] - cut);
                    }
                }
            }

            return widths;
        }

        private KeyColumnLayout LayoutKeyColumns(Rect row)
        {
            if (_keyColumnWidths == null || _keyColumnWidths.Length != KeyColumnCount)
            {
                LoadKeyColumnWidths();
            }

            float available = Mathf.Max(1f, row.width - KeyColumnPad * 2f - KeyActionColumnWidth);
            float[] widths = ComputeKeyColumnWidths(available);

            var columns = new Rect[KeyColumnCount];
            var dividers = new Rect[KeyColumnCount - 1];
            float x = row.x + KeyColumnPad;
            for (int i = 0; i < KeyColumnCount; i++)
            {
                columns[i] = new Rect(x, row.y, widths[i], row.height);
                if (i < KeyColumnCount - 1)
                {
                    dividers[i] = new Rect(
                        x + widths[i] - KeyColumnDividerWidth * 0.5f,
                        row.y,
                        KeyColumnDividerWidth,
                        row.height);
                }

                x += widths[i];
            }

            return new KeyColumnLayout
            {
                Columns = columns,
                Dividers = dividers,
                Action = new Rect(row.xMax - KeyColumnPad - KeyActionColumnWidth, row.y, KeyActionColumnWidth, row.height)
            };
        }

        private void HandleKeyColumnResize(KeyColumnLayout layout)
        {
            Event e = Event.current;
            int controlId = GUIUtility.GetControlID("UniHTN.KeyColResize".GetHashCode(), FocusType.Passive);

            for (int i = 0; i < layout.Dividers.Length; i++)
            {
                EditorGUIUtility.AddCursorRect(layout.Dividers[i], MouseCursor.ResizeHorizontal);
                if (e.type == EventType.Repaint)
                {
                    float lineX = Mathf.Round(layout.Dividers[i].center.x);
                    EditorGUI.DrawRect(
                        new Rect(lineX, layout.Dividers[i].y + 3f, 1f, layout.Dividers[i].height - 6f),
                        Styles.SplitterLine);
                }
            }

            switch (e.GetTypeForControl(controlId))
            {
                case EventType.MouseDown:
                    if (e.button == 0)
                    {
                        for (int i = 0; i < layout.Dividers.Length; i++)
                        {
                            if (!layout.Dividers[i].Contains(e.mousePosition))
                            {
                                continue;
                            }

                            // 用当前显示宽度作为拖拽基准，避免压缩态与存储值脱节
                            for (int c = 0; c < KeyColumnCount; c++)
                            {
                                _keyColumnWidths[c] = layout.Columns[c].width;
                            }

                            _resizingKeyColumn = i;
                            _resizeStartMouseX = e.mousePosition.x;
                            _resizeStartLeftWidth = layout.Columns[i].width;
                            _resizeStartRightWidth = layout.Columns[i + 1].width;
                            GUIUtility.hotControl = controlId;
                            e.Use();
                            break;
                        }
                    }
                    break;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == controlId && _resizingKeyColumn >= 0)
                    {
                        int left = _resizingKeyColumn;
                        int right = left + 1;
                        float pair = _resizeStartLeftWidth + _resizeStartRightWidth;
                        float newLeft = Mathf.Clamp(
                            _resizeStartLeftWidth + (e.mousePosition.x - _resizeStartMouseX),
                            KeyColumnMinWidths[left],
                            pair - KeyColumnMinWidths[right]);
                        _keyColumnWidths[left] = newLeft;
                        _keyColumnWidths[right] = pair - newLeft;
                        e.Use();
                        Repaint();
                    }
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl == controlId)
                    {
                        GUIUtility.hotControl = 0;
                        _resizingKeyColumn = -1;
                        SaveKeyColumnWidths();
                        e.Use();
                    }
                    break;
            }
        }

        private static Rect Inset(Rect rect, float xPad, float yPad)
        {
            return new Rect(rect.x + xPad, rect.y + yPad, Mathf.Max(0f, rect.width - xPad * 2f), Mathf.Max(0f, rect.height - yPad * 2f));
        }

        private void ShowKeyContextMenu()
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("新建 WorldKey"), false, CreateKeyImmediate);

            TagDefinition tag = _editor.FindTagById(_selectedTagId);
            KeyDefinition key = FindSelectedKey(tag);
            if (key != null)
            {
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("重命名"), false, BeginRenameKey);
                menu.AddItem(new GUIContent("查看引用"), false, () => OpenKeyReferences(tag, key));

                if (!_editor.IsReferenced(tag.id, key.index))
                {
                    menu.AddItem(new GUIContent("删除"), false, DeleteSelectedKey);
                }
                else
                {
                    int refs = _editor.GetReferenceCount(tag.id, key.index);
                    menu.AddDisabledItem(new GUIContent($"删除（{refs} 处引用）"));
                }
            }
            else
            {
                menu.AddDisabledItem(new GUIContent("重命名"));
                menu.AddDisabledItem(new GUIContent("查看引用"));
                menu.AddDisabledItem(new GUIContent("删除"));
            }

            menu.ShowAsContext();
        }

        private void OpenSelectedKeyReferences()
        {
            TagDefinition tag = _editor.FindTagById(_selectedTagId);
            KeyDefinition key = FindSelectedKey(tag);
            if (tag == null || key == null)
            {
                SetStatus("请先在右栏选中一个 WorldKey。", MessageType.Warning);
                return;
            }

            OpenKeyReferences(tag, key);
        }

        private void DrawDataTypeCell(Rect rect, TagDefinition tag, KeyDefinition key, bool selected)
        {
            if (!selected)
            {
                GUI.Label(rect, key.DataType.ToString(), Styles.KeyCellMuted);
                return;
            }

            // 用标准 popup 外观，选中行时明显是下拉框
            if (EditorGUI.DropdownButton(rect, new GUIContent(key.DataType.ToString()), FocusType.Keyboard, Styles.TypePopup))
            {
                Rect activator = ContentToWindowRect(rect);
                ShowDataTypeMenu(activator, tag, key);
            }
        }

        private Rect ContentToWindowRect(Rect contentRect)
        {
            return new Rect(
                _keyScrollViewRect.x + contentRect.x - _keyScroll.x,
                _keyScrollViewRect.y + contentRect.y - _keyScroll.y,
                contentRect.width,
                contentRect.height);
        }

        private Rect TagContentToWindowRect(Rect contentRect)
        {
            return new Rect(
                _tagScrollViewRect.x + contentRect.x - _tagScroll.x,
                _tagScrollViewRect.y + contentRect.y - _tagScroll.y,
                contentRect.width,
                contentRect.height);
        }

        private void ShowDataTypeMenu(Rect activator, TagDefinition tag, KeyDefinition key)
        {
            var menu = new GenericMenu();
            EDataType[] values = (EDataType[])Enum.GetValues(typeof(EDataType));
            for (int i = 0; i < values.Length; i++)
            {
                EDataType type = values[i];
                bool on = type == key.DataType;
                menu.AddItem(new GUIContent(type.ToString()), on, () =>
                {
                    if (type == key.DataType)
                    {
                        return;
                    }

                    if (_editor.TryChangeDataType(tag.id, key.index, type, out string error))
                    {
                        SetStatus($"类型已改为 {type}。", MessageType.Info);
                    }
                    else
                    {
                        SetStatus(error, MessageType.Error);
                    }

                    Repaint();
                });
            }

            menu.DropDown(activator);
        }

        /// <summary>
        /// 扁平图标按钮：默认半透明，选中/悬停时更亮。
        /// </summary>
        private static bool DrawSubtleIconButton(Rect rect, GUIContent content, Texture icon, bool selected)
        {
            Event e = Event.current;
            bool hover = rect.Contains(e.mousePosition);

            if (e.type == EventType.Repaint)
            {
                if (hover)
                {
                    EditorGUI.DrawRect(rect, new Color(1f, 1f, 1f, selected ? 0.14f : 0.10f));
                }

                if (icon != null)
                {
                    Rect iconRect = new Rect(
                        rect.x + (rect.width - 14f) * 0.5f,
                        rect.y + (rect.height - 14f) * 0.5f,
                        14f,
                        14f);
                    Color old = GUI.color;
                    float alpha = hover ? 1f : (selected ? 0.92f : 0.78f);
                    GUI.color = new Color(1f, 1f, 1f, alpha);
                    GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit);
                    GUI.color = old;
                }
            }

            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);

            if (e.type == EventType.MouseDown && e.button == 0 && hover)
            {
                e.Use();
                return true;
            }

            if (hover && e.type == EventType.Repaint && content != null)
            {
                GUI.Label(rect, content);
            }

            return false;
        }

        private void OpenKeyReferences(TagDefinition tag, KeyDefinition key)
        {
            if (tag == null || key == null)
            {
                return;
            }

            // 先刷新计数缓存，再做详细查找；二者都可能较慢，放到按钮回调里而不是 OnGUI 绘制路径
            List<WorldKeyReference> refs = _editor.FindReferences(tag.id, key.index);
            _editor.RefreshReferenceCache();
            ReferencesWindow.Open(tag, key, refs);
            SetStatus($"\"{key.name}\" 共 {refs.Count} 处引用。", MessageType.Info);
        }

        private void DrawSplitter(Rect rect)
        {
            float lineX = Mathf.Round(rect.x + rect.width * 0.5f);
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(new Rect(lineX, rect.y, 1f, rect.height), Styles.SplitterLine);
            }

            EditorGUIUtility.AddCursorRect(rect, MouseCursor.ResizeHorizontal);

            int controlId = GUIUtility.GetControlID("UniHTN.PaneSplitter".GetHashCode(), FocusType.Passive);
            Event e = Event.current;
            switch (e.GetTypeForControl(controlId))
            {
                case EventType.MouseDown:
                    if (e.button == 0 && rect.Contains(e.mousePosition))
                    {
                        _isResizingSplitter = true;
                        _splitterStartMouseX = e.mousePosition.x;
                        _splitterStartTagWidth = GetClampedTagPaneWidth();
                        GUIUtility.hotControl = controlId;
                        e.Use();
                    }
                    break;

                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == controlId && _isResizingSplitter)
                    {
                        _tagPaneWidth = GetClampedTagPaneWidth(
                            _splitterStartTagWidth + (e.mousePosition.x - _splitterStartMouseX));
                        e.Use();
                        Repaint();
                    }
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl == controlId)
                    {
                        GUIUtility.hotControl = 0;
                        _isResizingSplitter = false;
                        EditorPrefs.SetFloat(TagPaneWidthPrefsKey, _tagPaneWidth);
                        e.Use();
                    }
                    break;
            }
        }

        private void DrawSearchBar(
            Rect bar,
            ref string search,
            ref string error,
            string controlName,
            string placeholder,
            ref Rect searchRect)
        {
            searchRect = bar;
            float warnW = string.IsNullOrEmpty(error) ? 0f : 18f;
            Rect fieldRect = new Rect(bar.x + 4f, bar.y + 2f, Mathf.Max(0f, bar.width - 8f - warnW), bar.height - 4f);

            GUI.SetNextControlName(controlName);
            Color old = GUI.backgroundColor;
            if (!string.IsNullOrEmpty(error))
            {
                GUI.backgroundColor = new Color(1f, 0.55f, 0.55f);
            }

            EditorGUI.BeginChangeCheck();
            string next = EditorGUI.TextField(fieldRect, search ?? string.Empty, EditorStyles.toolbarSearchField);
            if (EditorGUI.EndChangeCheck())
            {
                search = next ?? string.Empty;
                error = GetRegexError(search);
            }

            GUI.backgroundColor = old;

            if (warnW > 0f)
            {
                Texture warn = FindIcon("console.warnicon.sml", "console.warnicon");
                Rect warnRect = new Rect(bar.xMax - 4f - warnW, bar.y + (bar.height - 16f) * 0.5f, 16f, 16f);
                if (warn != null)
                {
                    GUI.DrawTexture(warnRect, warn, ScaleMode.ScaleToFit);
                }
            }

            if (string.IsNullOrEmpty(search)
                && GUI.GetNameOfFocusedControl() != controlName
                && Event.current.type == EventType.Repaint
                && fieldRect.width > 40f)
            {
                Rect hint = fieldRect;
                hint.xMin += 18f;
                hint.xMax -= 4f;
                GUI.Label(hint, placeholder, Styles.SearchPlaceholder);
            }
        }

        private int CountVisibleTags(IReadOnlyList<TagDefinition> tags)
        {
            int count = 0;
            for (int i = 0; i < tags.Count; i++)
            {
                if (IsTagVisible(tags[i]))
                {
                    count++;
                }
            }

            return count;
        }

        private int CountVisibleKeys(TagDefinition tag, KeyDefinition[] keys)
        {
            int count = 0;
            for (int i = 0; i < keys.Length; i++)
            {
                if (IsKeyVisible(tag, keys[i]))
                {
                    count++;
                }
            }

            return count;
        }

        private bool IsTagVisible(TagDefinition tag)
        {
            return MatchesRegex(tag.name, _tagSearch, ref _tagSearchError);
        }

        private bool IsKeyVisible(TagDefinition tag, KeyDefinition key)
        {
            if (string.IsNullOrEmpty(_keySearch))
            {
                return true;
            }

            uint packed = WorldKeyEditor.Pack(tag.id, key.index, key.DataType);
            string haystack = $"{key.name} {key.DataType} {key.index} 0x{packed:X6} {packed}";
            return MatchesRegex(haystack, _keySearch, ref _keySearchError);
        }

        private static bool MatchesRegex(string text, string pattern, ref string error)
        {
            if (string.IsNullOrEmpty(pattern))
            {
                error = string.Empty;
                return true;
            }

            try
            {
                error = string.Empty;
                return Regex.IsMatch(text ?? string.Empty, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
            catch (ArgumentException ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static string GetRegexError(string pattern)
        {
            if (string.IsNullOrEmpty(pattern))
            {
                return string.Empty;
            }

            try
            {
                _ = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                return string.Empty;
            }
            catch (ArgumentException ex)
            {
                return ex.Message;
            }
        }

        private static void DrawRowBackground(Rect row, bool selected, int rowIndex)
        {
            if (selected)
            {
                EditorGUI.DrawRect(row, Styles.Selection);
            }
            else if ((rowIndex & 1) == 1)
            {
                EditorGUI.DrawRect(row, Styles.RowAlt);
            }

            if (Event.current.type == EventType.Repaint
                && row.Contains(Event.current.mousePosition)
                && !selected)
            {
                EditorGUI.DrawRect(row, Styles.RowHover);
            }
        }

        private static void DrawEmptyHintInRect(Rect rect, string text)
        {
            if (Event.current.type == EventType.Repaint)
            {
                GUI.Label(rect, text, Styles.EmptyHint);
            }
        }

        private void DrawStatusBar(Rect rect)
        {
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, Styles.StatusBackground);
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1f), Styles.SeparatorLine);
            }

            string text = string.IsNullOrEmpty(_status) ? "就绪" : _status;
            Color color = _statusType switch
            {
                MessageType.Error => new Color(1f, 0.45f, 0.45f),
                MessageType.Warning => new Color(1f, 0.78f, 0.35f),
                MessageType.Info => new Color(0.55f, 0.82f, 1f),
                _ => Styles.MutedTextColor
            };

            Styles.StatusLeft.normal.textColor = color;
            GUI.Label(rect, text, Styles.StatusLeft);
            GUI.Label(rect, _autoSave ? "自动保存：开" : "自动保存：关", Styles.StatusRight);
        }

        private float GetClampedTagPaneWidth()
        {
            return GetClampedTagPaneWidth(_tagPaneWidth);
        }

        private float GetClampedTagPaneWidth(float width)
        {
            float max = Mathf.Max(MinTagPaneWidth, position.width - MinKeyPaneWidth - SplitterWidth - 16f);
            return Mathf.Clamp(width, MinTagPaneWidth, max);
        }

        private static void HandlePanelContextClick(Rect panelRect, Action showMenu)
        {
            Event e = Event.current;
            if (e.type != EventType.ContextClick || !panelRect.Contains(e.mousePosition))
            {
                return;
            }

            showMenu();
            e.Use();
        }

        private void CreateTagImmediate()
        {
            string name = AllocateUniqueTagName();
            if (!_editor.TryAddTag(name, out string error))
            {
                SetStatus(error, MessageType.Error);
                return;
            }

            TagDefinition created = null;
            for (int i = 0; i < _editor.Tags.Count; i++)
            {
                if (_editor.Tags[i].name == name)
                {
                    created = _editor.Tags[i];
                    break;
                }
            }

            if (created == null)
            {
                return;
            }

            _selectedTagId = created.id;
            _selectedKeyIndex = -1;
            BeginRenameTag();
            SetStatus($"已新建 Tag \"{name}\"。", MessageType.Info);
            Repaint();
        }

        private void CreateKeyImmediate()
        {
            if (_selectedTagId < 0)
            {
                SetStatus("请先选择 Tag。", MessageType.Warning);
                return;
            }

            string name = AllocateUniqueKeyName(_selectedTagId);
            if (!_editor.TryAddWorldKey(_selectedTagId, name, EDataType.Int, out string error))
            {
                SetStatus(error, MessageType.Error);
                return;
            }

            TagDefinition tag = _editor.FindTagById(_selectedTagId);
            KeyDefinition created = null;
            if (tag?.keys != null)
            {
                for (int i = 0; i < tag.keys.Length; i++)
                {
                    if (tag.keys[i].name == name)
                    {
                        created = tag.keys[i];
                        break;
                    }
                }
            }

            if (created == null)
            {
                return;
            }

            _selectedKeyIndex = created.index;
            BeginRenameKey();
            SetStatus($"已新建 WorldKey \"{name}\"。", MessageType.Info);
            Repaint();
        }

        private string AllocateUniqueTagName()
        {
            const string prefix = "Tag";
            if (!TagNameExists(prefix))
            {
                return prefix;
            }

            for (int i = 1; i < 10000; i++)
            {
                string candidate = prefix + i;
                if (!TagNameExists(candidate))
                {
                    return candidate;
                }
            }

            return prefix + Guid.NewGuid().ToString("N").Substring(0, 6);
        }

        private string AllocateUniqueKeyName(int tagId)
        {
            const string prefix = "NewKey";
            if (!KeyNameExists(tagId, prefix))
            {
                return prefix;
            }

            for (int i = 1; i < 10000; i++)
            {
                string candidate = prefix + i;
                if (!KeyNameExists(tagId, candidate))
                {
                    return candidate;
                }
            }

            return prefix + Guid.NewGuid().ToString("N").Substring(0, 6);
        }

        private bool TagNameExists(string name)
        {
            for (int i = 0; i < _editor.Tags.Count; i++)
            {
                if (string.Equals(_editor.Tags[i].name, name, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private bool KeyNameExists(int tagId, string name)
        {
            TagDefinition tag = _editor.FindTagById(tagId);
            if (tag?.keys == null)
            {
                return false;
            }

            for (int i = 0; i < tag.keys.Length; i++)
            {
                if (string.Equals(tag.keys[i].name, name, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private void BeginRenameTag()
        {
            TagDefinition tag = _editor.FindTagById(_selectedTagId);
            if (tag == null)
            {
                return;
            }

            _renamingKey = false;
            _renamingTag = true;
            _focusRename = true;
            _renameBuffer = tag.name;
            Repaint();
        }

        private void BeginRenameKey()
        {
            TagDefinition tag = _editor.FindTagById(_selectedTagId);
            KeyDefinition key = FindSelectedKey(tag);
            if (key == null)
            {
                return;
            }

            _renamingTag = false;
            _renamingKey = true;
            _focusRename = true;
            _renameBuffer = key.name;
            Repaint();
        }

        private void CancelRename()
        {
            _renamingTag = false;
            _renamingKey = false;
            _focusRename = false;
            GUI.FocusControl(null);
            Repaint();
        }

        private void CommitTagRename()
        {
            string name = _renameBuffer.Trim();
            _renamingTag = false;
            _focusRename = false;
            GUI.FocusControl(null);

            if (_editor.TryRenameTag(_selectedTagId, name, out string error))
            {
                SetStatus("Tag 已重命名。", MessageType.Info);
            }
            else
            {
                SetStatus(error, MessageType.Error);
            }

            Repaint();
        }

        private void CommitKeyRename(TagDefinition tag, KeyDefinition key)
        {
            string name = _renameBuffer.Trim();
            _renamingKey = false;
            _focusRename = false;
            GUI.FocusControl(null);

            if (_editor.TryRenameWorldKey(tag.id, key.index, name, out string error))
            {
                SetStatus("WorldKey 已重命名。", MessageType.Info);
            }
            else
            {
                SetStatus(error, MessageType.Error);
            }

            Repaint();
        }

        private void DeleteSelectedTag()
        {
            TagDefinition tag = _editor.FindTagById(_selectedTagId);
            if (tag == null)
            {
                return;
            }

            if (!EditorUtility.DisplayDialog("删除 Tag", $"确认删除 Tag \"{tag.name}\"？", "删除", "取消"))
            {
                return;
            }

            string name = tag.name;
            if (_editor.TryRemoveTag(_selectedTagId, out string error))
            {
                _selectedTagId = _editor.Tags.Count > 0 ? _editor.Tags[0].id : -1;
                _selectedKeyIndex = -1;
                SetStatus($"已删除 Tag \"{name}\"。", MessageType.Info);
            }
            else
            {
                SetStatus(error, MessageType.Error);
            }
        }

        private void DeleteSelectedKey()
        {
            TagDefinition tag = _editor.FindTagById(_selectedTagId);
            KeyDefinition key = FindSelectedKey(tag);
            if (tag == null || key == null)
            {
                return;
            }

            if (!EditorUtility.DisplayDialog("删除 WorldKey", $"确认删除 \"{key.name}\"？", "删除", "取消"))
            {
                return;
            }

            string name = key.name;
            int index = key.index;
            if (_editor.TryRemoveWorldKey(tag.id, index, out string error))
            {
                if (_selectedKeyIndex == index)
                {
                    _selectedKeyIndex = -1;
                }

                SetStatus($"已删除 WorldKey \"{name}\"。", MessageType.Info);
            }
            else
            {
                SetStatus(error, MessageType.Error);
            }
        }

        private void SelectTag(int tagId)
        {
            if (_renamingTag || _renamingKey)
            {
                CommitCurrentRename();
            }

            if (_selectedTagId == tagId)
            {
                return;
            }

            _selectedTagId = tagId;
            _selectedKeyIndex = -1;
            Repaint();
        }

        private void SelectKey(int index)
        {
            if (_renamingTag || _renamingKey)
            {
                CommitCurrentRename();
            }

            _selectedKeyIndex = index;
            Repaint();
        }

        private KeyDefinition FindSelectedKey(TagDefinition tag)
        {
            if (tag?.keys == null || _selectedKeyIndex < 0)
            {
                return null;
            }

            for (int i = 0; i < tag.keys.Length; i++)
            {
                if (tag.keys[i].index == _selectedKeyIndex)
                {
                    return tag.keys[i];
                }
            }

            return null;
        }

        private void SyncSelectionAfterReload()
        {
            _renamingTag = false;
            _renamingKey = false;
            if (_editor.Tags.Count == 0)
            {
                _selectedTagId = -1;
                _selectedKeyIndex = -1;
                return;
            }

            if (_editor.FindTagById(_selectedTagId) == null)
            {
                _selectedTagId = _editor.Tags[0].id;
            }

            _selectedKeyIndex = -1;
        }

        private void HandleShortcuts()
        {
            Event e = Event.current;
            if (e.type != EventType.KeyDown)
            {
                return;
            }

            if (e.keyCode == KeyCode.F2)
            {
                if (_selectedKeyIndex >= 0)
                {
                    BeginRenameKey();
                    e.Use();
                }
                else if (_selectedTagId >= 0)
                {
                    BeginRenameTag();
                    e.Use();
                }
            }
            else if (e.keyCode == KeyCode.Delete && !_renamingTag && !_renamingKey)
            {
                if (_selectedKeyIndex >= 0)
                {
                    DeleteSelectedKey();
                    e.Use();
                }
                else if (_selectedTagId >= 0)
                {
                    DeleteSelectedTag();
                    e.Use();
                }
            }
        }

        private static bool WantConfirmRename()
        {
            Event e = Event.current;
            return e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter);
        }

        private static bool WantCancelRename()
        {
            Event e = Event.current;
            return e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape;
        }

        private void SetStatus(string message, MessageType type)
        {
            _status = message;
            _statusType = type;
            _statusExpireTime = EditorApplication.timeSinceStartup + 4.0;
            Repaint();
        }

        private static class Styles
        {
            public static bool Ready;
            public static Color ToolbarBackground;
            public static Color PanelBackground;
            public static Color PaneHeaderBackground;
            public static Color SearchBarBackground;
            public static Color ColumnHeaderBackground;
            public static Color ListBackground;
            public static Color Selection;
            public static Color RowAlt;
            public static Color RowHover;
            public static Color SplitterLine;
            public static Color SeparatorLine;
            public static Color StatusBackground;
            public static Color MutedTextColor;
            public static Color ToolbarContentColor;
            public static Texture2D TagIcon;
            public static Texture2D SearchIcon;
            public static GUIStyle Toolbar;
            public static GUIStyle ToolbarButton;
            public static GUIStyle ToolbarToggle;
            public static GUIStyle ListBox;
            public static GUIStyle PaneHeaderLabel;
            public static GUIStyle ColumnHeaderLabel;
            public static GUIStyle KeyHeaderLabel;
            public static GUIStyle RowLabel;
            public static GUIStyle RowLabelSelected;
            public static GUIStyle KeyCellLabel;
            public static GUIStyle KeyCellLabelSelected;
            public static GUIStyle MutedLabel;
            public static GUIStyle KeyCellMuted;
            public static GUIStyle MonoLabel;
            public static GUIStyle KeyCellMono;
            public static GUIStyle CountBadge;
            public static GUIStyle EmptyHint;
            public static GUIStyle RenameField;
            public static GUIStyle SearchField;
            public static GUIStyle SearchPlaceholder;
            public static GUIStyle SearchClearButton;
            public static GUIStyle StatusLeft;
            public static GUIStyle StatusRight;
            public static GUIStyle TypePopup;

            public static void Ensure()
            {
                if (Ready)
                {
                    return;
                }

                bool pro = EditorGUIUtility.isProSkin;
                ToolbarBackground = pro ? new Color(0.19f, 0.19f, 0.19f) : new Color(0.78f, 0.78f, 0.78f);
                PanelBackground = pro ? new Color(0.22f, 0.22f, 0.22f) : new Color(0.84f, 0.84f, 0.84f);
                PaneHeaderBackground = pro ? new Color(0.16f, 0.16f, 0.16f) : new Color(0.72f, 0.72f, 0.72f);
                SearchBarBackground = pro ? new Color(0.18f, 0.18f, 0.18f) : new Color(0.76f, 0.76f, 0.76f);
                ColumnHeaderBackground = pro ? new Color(0.18f, 0.18f, 0.18f) : new Color(0.76f, 0.76f, 0.76f);
                ListBackground = pro ? new Color(0.25f, 0.25f, 0.25f) : new Color(0.90f, 0.90f, 0.90f);
                Selection = pro ? new Color(0.24f, 0.48f, 0.90f, 0.45f) : new Color(0.24f, 0.48f, 0.90f, 0.28f);
                RowAlt = pro ? new Color(1f, 1f, 1f, 0.09f) : new Color(0f, 0f, 0f, 0.08f);
                RowHover = pro ? new Color(1f, 1f, 1f, 0.12f) : new Color(0f, 0f, 0f, 0.10f);
                SplitterLine = pro ? new Color(0.55f, 0.55f, 0.55f, 0.55f) : new Color(0.40f, 0.40f, 0.40f, 0.45f);
                SeparatorLine = pro ? new Color(0f, 0f, 0f, 0.5f) : new Color(0f, 0f, 0f, 0.2f);
                StatusBackground = pro ? new Color(0.17f, 0.17f, 0.17f) : new Color(0.74f, 0.74f, 0.74f);
                MutedTextColor = pro ? new Color(0.72f, 0.72f, 0.72f) : new Color(0.35f, 0.35f, 0.35f);
                ToolbarContentColor = pro ? new Color(0.92f, 0.92f, 0.92f, 1f) : new Color(0.15f, 0.15f, 0.15f, 1f);

                TagIcon = FindIcon("FilterByLabel", "d_FilterByLabel") as Texture2D;
                SearchIcon = FindIcon("Search Icon", "d_SearchIcon", "ViewToolZoom") as Texture2D;

                Toolbar = new GUIStyle(EditorStyles.toolbar)
                {
                    fixedHeight = 0f,
                    padding = new RectOffset(6, 6, 3, 3)
                };

                Color toolbarText = ToolbarContentColor;
                ToolbarButton = new GUIStyle(EditorStyles.toolbarButton)
                {
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(6, 8, 1, 1),
                    fixedHeight = 20f,
                    fixedWidth = 0f,
                    stretchWidth = false,
                    imagePosition = ImagePosition.ImageLeft,
                    clipping = TextClipping.Clip,
                    normal = { textColor = toolbarText },
                    hover = { textColor = Color.white },
                    active = { textColor = Color.white }
                };

                ToolbarToggle = new GUIStyle(EditorStyles.toolbarButton)
                {
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(6, 8, 1, 1),
                    fixedHeight = 20f,
                    imagePosition = ImagePosition.ImageLeft,
                    clipping = TextClipping.Clip,
                    normal = { textColor = toolbarText },
                    hover = { textColor = Color.white },
                    active = { textColor = Color.white }
                };

                ListBox = new GUIStyle
                {
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0)
                };

                PaneHeaderLabel = new GUIStyle(EditorStyles.boldLabel)
                {
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(0, 0, 0, 0),
                    imagePosition = ImagePosition.ImageLeft
                };

                ColumnHeaderLabel = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleLeft,
                    normal = { textColor = MutedTextColor }
                };

                KeyHeaderLabel = new GUIStyle(EditorStyles.miniBoldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = MutedTextColor }
                };

                RowLabel = new GUIStyle(EditorStyles.label)
                {
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(2, 2, 0, 0)
                };

                RowLabelSelected = new GUIStyle(RowLabel)
                {
                    fontStyle = FontStyle.Bold
                };

                KeyCellLabel = new GUIStyle(EditorStyles.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    padding = new RectOffset(2, 2, 0, 0),
                    clipping = TextClipping.Clip
                };

                KeyCellLabelSelected = new GUIStyle(KeyCellLabel)
                {
                    fontStyle = FontStyle.Bold
                };

                MutedLabel = new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.MiddleLeft,
                    normal = { textColor = MutedTextColor }
                };

                KeyCellMuted = new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = MutedTextColor },
                    clipping = TextClipping.Clip
                };

                MonoLabel = new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.MiddleLeft,
                    font = EditorStyles.miniLabel.font,
                    normal = { textColor = pro ? new Color(0.75f, 0.85f, 0.70f) : new Color(0.20f, 0.45f, 0.25f) }
                };

                KeyCellMono = new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    font = EditorStyles.miniLabel.font,
                    clipping = TextClipping.Clip,
                    normal = { textColor = pro ? new Color(0.75f, 0.85f, 0.70f) : new Color(0.20f, 0.45f, 0.25f) }
                };

                CountBadge = new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = MutedTextColor },
                    fontStyle = FontStyle.Bold
                };

                EmptyHint = new GUIStyle(EditorStyles.centeredGreyMiniLabel)
                {
                    fontSize = 12,
                    wordWrap = true,
                    alignment = TextAnchor.MiddleCenter
                };

                RenameField = new GUIStyle(EditorStyles.textField)
                {
                    alignment = TextAnchor.MiddleLeft,
                    padding = new RectOffset(4, 4, 2, 2)
                };

                SearchField = new GUIStyle(EditorStyles.toolbarSearchField)
                {
                    alignment = TextAnchor.MiddleLeft,
                    fixedHeight = 0f,
                    padding = new RectOffset(4, 4, 1, 1)
                };

                SearchPlaceholder = new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.MiddleLeft,
                    normal = { textColor = MutedTextColor },
                    padding = new RectOffset(4, 4, 0, 0)
                };

                SearchClearButton = new GUIStyle(EditorStyles.miniLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = MutedTextColor },
                    hover = { textColor = Color.white }
                };

                StatusLeft = new GUIStyle(EditorStyles.miniLabel)
                {
                    padding = new RectOffset(8, 8, 0, 0),
                    alignment = TextAnchor.MiddleLeft
                };

                StatusRight = new GUIStyle(EditorStyles.miniLabel)
                {
                    normal = { textColor = MutedTextColor },
                    alignment = TextAnchor.MiddleRight,
                    padding = new RectOffset(8, 8, 0, 0)
                };

                TypePopup = new GUIStyle(EditorStyles.popup)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fixedHeight = 0f,
                    stretchHeight = true,
                    fontSize = EditorStyles.miniLabel.fontSize,
                    margin = new RectOffset(0, 0, 0, 0),
                    padding = new RectOffset(4, 16, 1, 1)
                };

                Ready = true;
            }
        }

        /// <summary>
        /// WorldKey 引用查看窗口。
        /// </summary>
        private sealed class ReferencesWindow : EditorWindow
        {
            private string _title = string.Empty;
            private List<WorldKeyReference> _refs = new List<WorldKeyReference>();
            private Vector2 _scroll;
            private int _selected;

            public static void Open(TagDefinition tag, KeyDefinition key, List<WorldKeyReference> refs)
            {
                uint packed = WorldKeyEditor.Pack(tag.id, key.index, key.DataType);
                var window = GetWindow<ReferencesWindow>(true, "WorldKey 引用", true);
                window._title = $"{tag.name}.{key.name}  (0x{packed:X6})";
                window._refs = refs ?? new List<WorldKeyReference>();
                window._selected = -1;
                window.minSize = new Vector2(640f, 320f);
                window.ShowUtility();
                window.Focus();
            }

            private void OnGUI()
            {
                EditorGUILayout.Space(6f);
                EditorGUILayout.LabelField(_title, EditorStyles.boldLabel);
                EditorGUILayout.LabelField($"共 {_refs.Count} 处引用（Condition / Effect / Sensor）", EditorStyles.miniLabel);
                EditorGUILayout.Space(4f);

                Rect header = EditorGUILayout.GetControlRect(false, 20f);
                DrawRefHeader(header);

                _scroll = EditorGUILayout.BeginScrollView(_scroll);
                for (int i = 0; i < _refs.Count; i++)
                {
                    DrawRefRow(i, _refs[i]);
                }

                if (_refs.Count == 0)
                {
                    EditorGUILayout.Space(24f);
                    EditorGUILayout.LabelField("未找到引用", EditorStyles.centeredGreyMiniLabel);
                }

                EditorGUILayout.EndScrollView();

                EditorGUILayout.Space(4f);
                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                GUI.enabled = _selected >= 0 && _selected < _refs.Count;
                if (GUILayout.Button("选中资产", GUILayout.Width(88f)))
                {
                    PingSelected(select: true);
                }

                if (GUILayout.Button("Ping", GUILayout.Width(64f)))
                {
                    PingSelected(select: false);
                }

                GUI.enabled = true;
                if (GUILayout.Button("关闭", GUILayout.Width(72f)))
                {
                    Close();
                }

                EditorGUILayout.EndHorizontal();
                EditorGUILayout.Space(6f);
            }

            private static void DrawRefHeader(Rect rect)
            {
                EditorGUI.DrawRect(rect, EditorGUIUtility.isProSkin
                    ? new Color(0.18f, 0.18f, 0.18f)
                    : new Color(0.76f, 0.76f, 0.76f));
                GUI.Label(new Rect(rect.x + 8f, rect.y, 80f, rect.height), "类型", EditorStyles.miniBoldLabel);
                GUI.Label(new Rect(rect.x + 96f, rect.y, 70f, rect.height), "宿主", EditorStyles.miniBoldLabel);
                GUI.Label(new Rect(rect.x + 174f, rect.y, 140f, rect.height), "资产", EditorStyles.miniBoldLabel);
                GUI.Label(new Rect(rect.x + 322f, rect.y, 280f, rect.height), "属性路径", EditorStyles.miniBoldLabel);
            }

            private void DrawRefRow(int index, WorldKeyReference reference)
            {
                Rect row = EditorGUILayout.GetControlRect(false, 22f);
                bool selected = index == _selected;
                if (selected)
                {
                    EditorGUI.DrawRect(row, new Color(0.24f, 0.48f, 0.90f, 0.35f));
                }
                else if ((index & 1) == 1)
                {
                    EditorGUI.DrawRect(row, new Color(1f, 1f, 1f, 0.03f));
                }

                GUI.Label(new Rect(row.x + 8f, row.y, 80f, row.height), reference.KindLabel, EditorStyles.miniLabel);
                GUI.Label(new Rect(row.x + 96f, row.y, 70f, row.height), reference.HostType, EditorStyles.miniLabel);
                GUI.Label(new Rect(row.x + 174f, row.y, 140f, row.height), reference.AssetName, EditorStyles.label);
                GUI.Label(new Rect(row.x + 322f, row.y, row.width - 330f, row.height), reference.PropertyPath, EditorStyles.miniLabel);

                Event e = Event.current;
                if (e.type == EventType.MouseDown && row.Contains(e.mousePosition))
                {
                    _selected = index;
                    if (e.clickCount == 2)
                    {
                        PingSelected(select: true);
                    }

                    e.Use();
                    Repaint();
                }
            }

            private void PingSelected(bool select)
            {
                if (_selected < 0 || _selected >= _refs.Count)
                {
                    return;
                }

                WorldKeyReference reference = _refs[_selected];
                if (reference.Asset == null)
                {
                    return;
                }

                EditorGUIUtility.PingObject(reference.Asset);
                if (select)
                {
                    Selection.activeObject = reference.Asset;
                }
            }
        }

        /// <summary>
        /// 导出相关设置弹窗。
        /// </summary>
        private sealed class SettingsWindow : EditorWindow
        {
            private WorldKeyEditor _editor;
            private Action _onChanged;
            private string _exportPath = WorldKeyEditor.DefaultExportPath;
            private string _exportNamespace = WorldKeyEditor.DefaultNamespace;
            private string _namespaceError = string.Empty;

            public static void Open(WorldKeyEditor editor, Action onChanged)
            {
                var window = GetWindow<SettingsWindow>(true, "World Keys 设置", true);
                window._editor = editor;
                window._onChanged = onChanged;
                window._exportPath = editor.ExportPath;
                window._exportNamespace = editor.ExportNamespace;
                window._namespaceError = string.Empty;
                window.minSize = new Vector2(480f, 220f);
                window.maxSize = new Vector2(720f, 300f);
                window.ShowUtility();
                window.Focus();
            }

            private void OnGUI()
            {
                if (_editor == null)
                {
                    Close();
                    return;
                }

                EditorGUILayout.Space(10f);
                EditorGUILayout.LabelField("导出设置", EditorStyles.boldLabel);
                EditorGUILayout.Space(4f);

                EditorGUILayout.BeginHorizontal();
                EditorGUI.BeginChangeCheck();
                _exportPath = EditorGUILayout.TextField("导出路径", _exportPath);
                if (EditorGUI.EndChangeCheck())
                {
                    ApplyPath(_exportPath);
                }

                if (GUILayout.Button("浏览…", GUILayout.Width(64f)))
                {
                    Browse();
                }

                EditorGUILayout.EndHorizontal();

                EditorGUI.BeginChangeCheck();
                Color old = GUI.backgroundColor;
                if (!string.IsNullOrEmpty(_namespaceError))
                {
                    GUI.backgroundColor = new Color(1f, 0.55f, 0.55f);
                }

                _exportNamespace = EditorGUILayout.TextField("命名空间", _exportNamespace);
                GUI.backgroundColor = old;
                if (EditorGUI.EndChangeCheck())
                {
                    ApplyNamespace(_exportNamespace);
                }

                if (!string.IsNullOrEmpty(_namespaceError))
                {
                    EditorGUILayout.HelpBox(_namespaceError, MessageType.Warning);
                }

                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("重置为默认", GUILayout.Width(96f)))
                {
                    ApplyPath(WorldKeyEditor.DefaultExportPath);
                    ApplyNamespace(WorldKeyEditor.DefaultNamespace);
                }

                EditorGUILayout.EndHorizontal();

                EditorGUILayout.Space(10f);
                EditorGUILayout.LabelField("数据文件（固定路径，不可修改）", EditorStyles.boldLabel);
                EditorGUI.BeginDisabledGroup(true);
                EditorGUILayout.TextField(WorldKeyEditor.JsonPath);
                EditorGUI.EndDisabledGroup();

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("在资源管理器中显示", GUILayout.Width(140f)))
                {
                    RevealJson();
                }

                if (GUILayout.Button("复制路径", GUILayout.Width(80f)))
                {
                    EditorGUIUtility.systemCopyBuffer = WorldKeyEditor.JsonPath;
                }

                EditorGUILayout.EndHorizontal();

                EditorGUILayout.Space(10f);
                EditorGUILayout.HelpBox(
                    $"JSON 固定保存在项目根目录 HTN/WorldKeys.json。\n上限：Tag ≤ {WorldKeyEditor.MaxTagCount}，每个 Tag 的 Key ≤ {WorldKeyEditor.MaxKeysPerTag}\n默认命名空间：{WorldKeyEditor.DefaultNamespace}",
                    MessageType.Info);

                GUILayout.FlexibleSpace();
                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("关闭", GUILayout.Width(80f)))
                {
                    Close();
                }

                EditorGUILayout.EndHorizontal();
                EditorGUILayout.Space(6f);
            }

            private void Browse()
            {
                string absolute = EditorUtility.SaveFilePanel(
                    "导出 WorldKeys.g.cs",
                    Application.dataPath,
                    "WorldKeys.g.cs",
                    "cs");
                if (string.IsNullOrEmpty(absolute))
                {
                    return;
                }

                string projectRoot = Directory.GetParent(Application.dataPath)!.FullName;
                if (!absolute.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
                {
                    EditorUtility.DisplayDialog("路径无效", "导出路径必须位于项目目录内。", "确定");
                    return;
                }

                string relative = absolute.Substring(projectRoot.Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Replace('\\', '/');
                ApplyPath(relative);
            }

            private void ApplyPath(string path)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    path = WorldKeyEditor.DefaultExportPath;
                }

                _exportPath = path.Replace('\\', '/');
                _editor.ExportPath = _exportPath;
                _onChanged?.Invoke();
            }

            private void ApplyNamespace(string ns)
            {
                if (string.IsNullOrWhiteSpace(ns))
                {
                    ns = WorldKeyEditor.DefaultNamespace;
                }

                _exportNamespace = ns.Trim();
                if (!WorldKeyEditor.ValidateNamespace(_exportNamespace, out _namespaceError))
                {
                    return;
                }

                _namespaceError = string.Empty;
                _editor.ExportNamespace = _exportNamespace;
                _onChanged?.Invoke();
            }

            private static void RevealJson()
            {
                string path = WorldKeyEditor.JsonPath;
                string directory = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(directory))
                {
                    return;
                }

                if (!Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                EditorUtility.RevealInFinder(File.Exists(path) ? path : directory);
            }
        }
    }
}
