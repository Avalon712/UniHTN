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
        private const float KeyColumnPad = 6f;
        private const float KeyColumnDividerWidth = 8f;
        private const int KeyColumnCount = 5; // Index / 名称 / 类型 / 引用 / 备注
        private const int ColIndex = 0;
        private const int ColName = 1;
        private const int ColType = 2;
        private const int ColRefs = 3;
        private const int ColComment = 4;
        private const int KeyFlexColumn = ColComment;
        private static readonly float[] KeyColumnMinWidths = { 48f, 80f, 72f, 88f, 80f };
        private static readonly float[] KeyColumnDefaultWidths = { 56f, 160f, 88f, 96f, 220f };
        private static readonly string[] KeyColumnTitles = { "Index", "Name", "Type", "Refs", "Comment" };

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
        private double _renameFocusUntil;
        private Rect _renameFieldRect;
        private string _renameBuffer = string.Empty;
        private const string TagRenameControl = "TagRename";
        private const string KeyRenameControl = "KeyRename";

        private string _status = string.Empty;
        private MessageType _statusType = MessageType.None;
        private double _statusExpireTime;

        private GUIContent _reloadContent;
        private GUIContent _refreshRefsContent;
        private GUIContent _findRefsContent;
        private GUIContent _saveContent;
        private GUIContent _exportContent;
        private GUIContent _htnKeysContent;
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
            HtnEditorSettings.Data settings = HtnEditorSettings.Current;
            _tagPaneWidth = settings.worldKeysTagPaneWidth;
            _autoSave = settings.worldKeysAutoSave;
            LoadKeyColumnWidths();
            EnsureContents();
            _editor.Load();
            _editor.RefreshReferenceCache();
            SyncSelectionAfterReload();
        }

        private void OnDisable()
        {
            HtnEditorSettings.Data settings = HtnEditorSettings.Current;
            settings.worldKeysTagPaneWidth = _tagPaneWidth;
            settings.worldKeysAutoSave = _autoSave;
            HtnEditorSettings.Save();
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

            _reloadContent = IconText("Reload", "Reload from JSON", "Refresh", "d_Refresh");
            _refreshRefsContent = IconText("Refresh Refs", "Rescan asset references", "Linked", "d_Linked");
            _findRefsContent = IconText("Find Refs", "Show references of the selected WorldKey",
                "Search Icon", "d_SearchIcon", "ViewToolZoom", "d_ViewToolZoom");
            _saveContent = IconText("Save", "Save JSON", "SaveAs", "d_SaveAs");
            _exportContent = IconText("Export", "Export WorldKeys.g.cs. Conflicts with HTN/*.htn.json abort the export.",
                "cs Script Icon", "d_cs Script Icon", "TextAsset Icon", "d_TextAsset Icon");
            _htnKeysContent = IconText("HTN Keys", "Collect WorldKeys from HTN/*.htn.json. Conflicts abort without changes.",
                "Import", "d_Import", "TextAsset Icon", "d_TextAsset Icon");
            _settingsContent = IconText("Settings", "Export and data path settings", "Settings", "d_Settings", "d_SettingsIcon");
            _autoSaveContent = new GUIContent("Auto Save", "Save JSON automatically when the window closes");
            _viewRefTexture = FindIcon("Search Icon", "d_SearchIcon", "ViewToolZoom", "d_ViewToolZoom");
            _viewRefContent = new GUIContent(string.Empty, "View references");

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

            // Enter/Esc 必须在 TextField 绘制前处理，否则会被输入框吃掉
            HandleRenameKeyboard();
            HandleClickOutsideRename();
            HandleClickOutsideSearch();
            HandleRenameFocusLoss();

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

            DrawSearchBar(searchLeft, ref _tagSearch, ref _tagSearchError, "TagSearch", "Search Tag", ref _tagSearchRect);
            DrawSearchBar(searchRight, ref _keySearch, ref _keySearchError, "KeySearch", "Search WorldKey", ref _keySearchRect);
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

        private void CommitCurrentRename(bool clearKeySelection = false)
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
                    CommitKeyRename(tag, key, clearKeySelection);
                }
                else
                {
                    CancelRename(clearKeySelection);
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
                SetStatus("Reloaded.", MessageType.Info);
            }

            if (ToolbarButton(_refreshRefsContent))
            {
                _editor.RefreshReferenceCache();
                SetStatus("References refreshed.", MessageType.Info);
            }

            if (ToolbarButton(_findRefsContent))
            {
                OpenSelectedKeyReferences();
            }

            if (ToolbarButton(_saveContent))
            {
                _editor.Save();
                WorldKeyLookup.Invalidate();
                SetStatus("JSON saved.", MessageType.Info);
            }

            if (ToolbarButton(_exportContent))
            {
                if (HtnBuild.ExportLoadedWorldKeys(out string report))
                {
                    SetStatus($"Exported {_editor.ExportPath}", MessageType.Info);
                }
                else
                {
                    Debug.LogError(report);
                    SetStatus("Export failed. WorldKeys.g.cs was not written.", MessageType.Error);
                    string body = report ?? string.Empty;
                    if (body.Length > 1800)
                    {
                        body = body.Substring(0, 1800) + "\n…完整列表见 Console。";
                    }

                    EditorUtility.DisplayDialog("Export 失败", body, "OK");
                }
            }

            if (ToolbarButton(_htnKeysContent))
            {
                ApplyHtnKeys();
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
                HtnEditorSettings.Current.worldKeysAutoSave = _autoSave;
                HtnEditorSettings.Save();
                SetStatus(_autoSave ? "Auto Save enabled." : "Auto Save disabled.", MessageType.Info);
            }

            if (ToolbarButton(_settingsContent))
            {
                SettingsWindow.Open(_editor, () =>
                {
                    SetStatus($"Export: {_editor.ExportPath}  |  Namespace: {_editor.ExportNamespace}", MessageType.Info);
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
                DrawEmptyHintInRect(new Rect(0f, 0f, rowW, 64f), "Right-click to create Tag");
            }
            else if (visibleCount == 0)
            {
                DrawEmptyHintInRect(
                    new Rect(0f, 0f, rowW, 64f),
                    string.IsNullOrEmpty(_tagSearchError) ? "No matching Tag" : "Invalid regex");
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
                GUI.SetNextControlName(TagRenameControl);
                _renameBuffer = EditorGUI.TextField(field, _renameBuffer, Styles.RenameField);
                TryFocusRenameControl(TagRenameControl);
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
            menu.AddItem(new GUIContent("New Tag"), false, CreateTagImmediate);

            TagDefinition selected = _editor.FindTagById(_selectedTagId);
            if (selected != null)
            {
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("Rename"), false, BeginRenameTag);
                menu.AddItem(new GUIContent("Delete"), false, DeleteSelectedTag);
            }
            else
            {
                menu.AddDisabledItem(new GUIContent("Rename"));
                menu.AddDisabledItem(new GUIContent("Delete"));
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
                DrawEmptyHintInRect(pane, "Select a Tag on the left, or right-click to create");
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
                DrawEmptyHintInRect(new Rect(0f, 0f, tableW, 64f), "Right-click to create WorldKey");
            }
            else if (visibleCount == 0)
            {
                DrawEmptyHintInRect(
                    new Rect(0f, 0f, tableW, 64f),
                    string.IsNullOrEmpty(_keySearchError) ? "No matching WorldKey" : "Invalid regex");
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
            if (e.type != EventType.MouseDown || e.button != 0)
            {
                return;
            }

            // 重命名中点空白：先提交再清除选中
            if (_renamingKey)
            {
                Rect bodyWhileRename = new Rect(
                    listRect.x,
                    listRect.y + KeyHeaderHeight,
                    listRect.width,
                    Mathf.Max(0f, listRect.height - KeyHeaderHeight));
                if (!bodyWhileRename.Contains(e.mousePosition) || _renameFieldRect.Contains(e.mousePosition))
                {
                    return;
                }

                CommitCurrentRename(clearKeySelection: true);
                e.Use();
                Repaint();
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

            // 点在某行上时由 DrawKeyRow 消费；此处仅处理未被消费的空白点击
            if (e.type != EventType.MouseDown)
            {
                return;
            }

            _selectedKeyIndex = -1;
            GUI.FocusControl(null);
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
            int refs = _editor.GetReferenceCount(tag.id, key.index);

            Rect indexRect = layout.Columns[ColIndex];
            Rect nameRect = Inset(layout.Columns[ColName], 2f, 2f);
            Rect typeRect = Inset(layout.Columns[ColType], 2f, 2f);
            Rect refsRect = layout.Columns[ColRefs];
            Rect commentRect = Inset(layout.Columns[ColComment], 2f, 2f);

            GUI.Label(indexRect, key.index.ToString(), Styles.KeyCellMuted);

            bool isRenaming = selected && _renamingKey;
            if (isRenaming)
            {
                // nameRect 在 ScrollView 内容坐标，点外结束编辑用窗口坐标
                _renameFieldRect = ContentToWindowRect(nameRect);
                GUI.SetNextControlName(KeyRenameControl);
                _renameBuffer = EditorGUI.TextField(nameRect, _renameBuffer, Styles.RenameField);
                TryFocusRenameControl(KeyRenameControl);

                GUI.Label(typeRect, key.DataType.ToString(), Styles.KeyCellMuted);
                if (DrawRefsCell(refsRect, refs, selected))
                {
                    OpenKeyReferences(tag, key);
                }

                GUI.Label(commentRect, key.comment ?? string.Empty, Styles.KeyCellLabel);
                return;
            }

            GUI.Label(nameRect, key.name, selected ? Styles.KeyCellLabelSelected : Styles.KeyCellLabel);
            DrawDataTypeCell(typeRect, tag, key, selected);
            if (DrawRefsCell(refsRect, refs, selected))
            {
                OpenKeyReferences(tag, key);
                return;
            }

            DrawCommentCell(commentRect, key, selected);

            if (Event.current.type == EventType.MouseDown && row.Contains(Event.current.mousePosition))
            {
                if (typeRect.Contains(Event.current.mousePosition)
                    || (selected && commentRect.Contains(Event.current.mousePosition)))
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
        }

        private void LoadKeyColumnWidths()
        {
            _keyColumnWidths = new float[KeyColumnCount];
            string raw = HtnEditorSettings.Current.worldKeysColumnWidthsV5;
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

            HtnEditorSettings.Current.worldKeysColumnWidthsV5 = string.Join(",", _keyColumnWidths);
            HtnEditorSettings.Save();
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

            float available = Mathf.Max(1f, row.width - KeyColumnPad * 2f);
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
                Dividers = dividers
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
            menu.AddItem(new GUIContent("New WorldKey"), false, CreateKeyImmediate);

            TagDefinition tag = _editor.FindTagById(_selectedTagId);
            KeyDefinition key = FindSelectedKey(tag);
            if (key != null)
            {
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("Rename"), false, BeginRenameKey);
                menu.AddItem(new GUIContent("View References"), false, () => OpenKeyReferences(tag, key));

                if (!_editor.IsReferenced(tag.id, key.index))
                {
                    menu.AddItem(new GUIContent("Delete"), false, DeleteSelectedKey);
                }
                else
                {
                    int refs = _editor.GetReferenceCount(tag.id, key.index);
                    menu.AddDisabledItem(new GUIContent($"Delete ({refs} refs)"));
                }
            }
            else
            {
                menu.AddDisabledItem(new GUIContent("Rename"));
                menu.AddDisabledItem(new GUIContent("View References"));
                menu.AddDisabledItem(new GUIContent("Delete"));
            }

            menu.ShowAsContext();
        }

        private void OpenSelectedKeyReferences()
        {
            TagDefinition tag = _editor.FindTagById(_selectedTagId);
            KeyDefinition key = FindSelectedKey(tag);
            if (tag == null || key == null)
            {
                SetStatus("Select a WorldKey in the right pane first.", MessageType.Warning);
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

            // 用标准 popup 外观，选中行时明显是下拉框。
            // 此处仍在 ScrollView 的 GUI 组里，DropDown 会自己换算到屏幕坐标。
            if (EditorGUI.DropdownButton(rect, new GUIContent(key.DataType.ToString()), FocusType.Keyboard, Styles.TypePopup))
            {
                ShowDataTypeMenu(rect, tag, key);
            }
        }

        private static void DrawCommentCell(Rect rect, KeyDefinition key, bool selected)
        {
            string comment = key.comment ?? string.Empty;
            if (!selected)
            {
                GUI.Label(rect, comment, Styles.KeyCellLabel);
                return;
            }

            EditorGUI.BeginChangeCheck();
            string next = EditorGUI.TextField(rect, comment);
            if (EditorGUI.EndChangeCheck())
            {
                key.comment = next ?? string.Empty;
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
                        SetStatus($"Type changed to {type}.", MessageType.Info);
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
        /// Refs 列：引用次数和查引用按钮放在同一列，整体居中。
        /// </summary>
        private bool DrawRefsCell(Rect rect, int refs, bool selected)
        {
            const float icon = 16f;
            const float gap = 10f;
            string text = refs.ToString();
            float textWidth = Styles.KeyCellMuted.CalcSize(new GUIContent(text)).x;
            float group = textWidth + gap + icon;
            float start = rect.x + Mathf.Max(0f, (rect.width - group) * 0.5f);
            var countRect = new Rect(start, rect.y, textWidth, rect.height);
            var viewRect = new Rect(start + textWidth + gap, rect.y + (rect.height - icon) * 0.5f, icon, icon);
            GUI.Label(countRect, text, Styles.KeyCellMuted);
            return DrawSubtleIconButton(viewRect, _viewRefContent, _viewRefTexture, selected);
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
            SetStatus($"\"{key.name}\": {refs.Count} reference(s).", MessageType.Info);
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
                        HtnEditorSettings.Current.worldKeysTagPaneWidth = _tagPaneWidth;
                        HtnEditorSettings.Save();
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

            string haystack = $"{key.name} {key.DataType} {key.index} {key.comment}";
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

            string text = string.IsNullOrEmpty(_status) ? "Ready" : _status;
            Color color = _statusType switch
            {
                MessageType.Error => new Color(1f, 0.45f, 0.45f),
                MessageType.Warning => new Color(1f, 0.78f, 0.35f),
                MessageType.Info => new Color(0.55f, 0.82f, 1f),
                _ => Styles.MutedTextColor
            };

            Styles.StatusLeft.normal.textColor = color;
            GUI.Label(rect, text, Styles.StatusLeft);
            GUI.Label(rect, _autoSave ? "Auto Save: On" : "Auto Save: Off", Styles.StatusRight);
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
            SetStatus($"Created Tag \"{name}\".", MessageType.Info);
            Repaint();
        }

        private void CreateKeyImmediate()
        {
            if (_selectedTagId < 0)
            {
                SetStatus("Select a Tag first.", MessageType.Warning);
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
            SetStatus($"Created WorldKey \"{name}\".", MessageType.Info);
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
            _renameFocusUntil = EditorApplication.timeSinceStartup + 0.2;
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
            _renameFocusUntil = EditorApplication.timeSinceStartup + 0.2;
            _renameBuffer = key.name;
            Repaint();
        }

        private void CancelRename(bool clearKeySelection = false)
        {
            _renamingTag = false;
            _renamingKey = false;
            _renameFocusUntil = 0;
            if (clearKeySelection)
            {
                _selectedKeyIndex = -1;
            }

            GUI.FocusControl(null);
            Repaint();
        }

        private void CommitTagRename()
        {
            string name = _renameBuffer.Trim();
            _renamingTag = false;
            _renameFocusUntil = 0;
            GUI.FocusControl(null);

            if (_editor.TryRenameTag(_selectedTagId, name, out string error))
            {
                SetStatus("Tag renamed.", MessageType.Info);
            }
            else
            {
                SetStatus(error, MessageType.Error);
            }

            Repaint();
        }

        private void CommitKeyRename(TagDefinition tag, KeyDefinition key, bool clearSelection = false)
        {
            string name = _renameBuffer.Trim();
            _renamingKey = false;
            _renameFocusUntil = 0;
            GUI.FocusControl(null);

            if (_editor.TryRenameWorldKey(tag.id, key.index, name, out string error))
            {
                SetStatus("WorldKey renamed.", MessageType.Info);
            }
            else
            {
                SetStatus(error, MessageType.Error);
            }

            if (clearSelection)
            {
                _selectedKeyIndex = -1;
            }

            Repaint();
        }

        private void TryFocusRenameControl(string controlName)
        {
            if (EditorApplication.timeSinceStartup > _renameFocusUntil)
            {
                return;
            }

            EditorGUI.FocusTextInControl(controlName);
            GUI.FocusControl(controlName);
            Repaint();
        }

        /// <summary>
        /// Enter/Esc 在 TextField 之前处理，避免被输入框吞掉。
        /// Enter 确认 Key 重命名后清除选中；Esc 取消并清除选中。
        /// </summary>
        private void HandleRenameKeyboard()
        {
            if (!_renamingTag && !_renamingKey)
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
                if (_renamingKey)
                {
                    TagDefinition tag = _editor.FindTagById(_selectedTagId);
                    KeyDefinition key = FindSelectedKey(tag);
                    if (tag != null && key != null)
                    {
                        CommitKeyRename(tag, key, clearSelection: true);
                    }
                    else
                    {
                        CancelRename(clearKeySelection: true);
                    }
                }
                else
                {
                    CommitTagRename();
                }
            }
            else
            {
                CancelRename(clearKeySelection: _renamingKey);
            }

            e.Use();
            GUIUtility.keyboardControl = 0;
            GUI.FocusControl(null);
            Repaint();
        }

        /// <summary>焦点转到其它命名控件时提交（宽限期内 / 空焦点忽略，避免 IMGUI 过渡误提交）。</summary>
        private void HandleRenameFocusLoss()
        {
            if (!_renamingTag && !_renamingKey)
            {
                return;
            }

            if (EditorApplication.timeSinceStartup <= _renameFocusUntil)
            {
                return;
            }

            if (Event.current.type != EventType.Layout)
            {
                return;
            }

            string focused = GUI.GetNameOfFocusedControl();
            if (string.IsNullOrEmpty(focused))
            {
                return;
            }

            string expected = _renamingKey ? KeyRenameControl : TagRenameControl;
            if (focused == expected)
            {
                return;
            }

            CommitCurrentRename();
        }

        private void DeleteSelectedTag()
        {
            TagDefinition tag = _editor.FindTagById(_selectedTagId);
            if (tag == null)
            {
                return;
            }

            if (!EditorUtility.DisplayDialog("Delete Tag", $"Delete Tag \"{tag.name}\"?", "Delete", "Cancel"))
            {
                return;
            }

            string name = tag.name;
            if (_editor.TryRemoveTag(_selectedTagId, out string error))
            {
                _selectedTagId = _editor.Tags.Count > 0 ? _editor.Tags[0].id : -1;
                _selectedKeyIndex = -1;
                SetStatus($"Deleted Tag \"{name}\".", MessageType.Info);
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

            if (!EditorUtility.DisplayDialog("Delete WorldKey", $"Delete \"{key.name}\"?", "Delete", "Cancel"))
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

                SetStatus($"Deleted WorldKey \"{name}\".", MessageType.Info);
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
            _renameFocusUntil = 0;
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
            if (e.type != EventType.KeyDown || _renamingTag || _renamingKey)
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
            else if (e.keyCode == KeyCode.Escape && _selectedKeyIndex >= 0)
            {
                _selectedKeyIndex = -1;
                GUI.FocusControl(null);
                e.Use();
                Repaint();
            }
            else if (e.keyCode == KeyCode.Delete)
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

        private void ApplyHtnKeys()
        {
            if (HtnWorldKeyApply.TryApply(out string report))
            {
                SetStatus("HTN Keys 已写入 WorldKeys.json。", MessageType.Info);
                EditorUtility.DisplayDialog("HTN Keys", report, "OK");
                return;
            }

            Debug.LogError(report);
            SetStatus("HTN Keys 失败，未修改 WorldKeys.json。", MessageType.Error);
            string body = report ?? string.Empty;
            if (body.Length > 1800)
            {
                body = body.Substring(0, 1800) + "\n…完整列表见 Console。";
            }

            EditorUtility.DisplayDialog("HTN Keys 失败", body, "OK");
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
                var window = GetWindow<ReferencesWindow>(true, "WorldKey References", true);
                window._title = $"{tag.name}.{key.name}  (0x{packed:X6})";
                window._refs = refs ?? new List<WorldKeyReference>();
                window._selected = -1;
                window.minSize = new Vector2(760f, 320f);
                window.ShowUtility();
                window.Focus();
            }

            private void OnGUI()
            {
                EditorGUILayout.Space(6f);
                EditorGUILayout.LabelField(_title, EditorStyles.boldLabel);
                EditorGUILayout.LabelField($"{_refs.Count} reference(s) (Condition / Effect / Sensor)", EditorStyles.miniLabel);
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
                    EditorGUILayout.LabelField("No references found", EditorStyles.centeredGreyMiniLabel);
                }

                EditorGUILayout.EndScrollView();

                EditorGUILayout.Space(4f);
                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                GUI.enabled = _selected >= 0 && _selected < _refs.Count;
                if (GUILayout.Button("Select Asset", GUILayout.Width(88f)))
                {
                    PingSelected(select: true);
                }

                if (GUILayout.Button("Ping", GUILayout.Width(64f)))
                {
                    PingSelected(select: false);
                }

                GUI.enabled = true;
                if (GUILayout.Button("Close", GUILayout.Width(72f)))
                {
                    Close();
                }

                EditorGUILayout.EndHorizontal();
                EditorGUILayout.Space(6f);
            }

            private static void LayoutRefColumns(Rect row, out Rect typeRect, out Rect hostRect, out Rect assetRect, out Rect pathRect)
            {
                const float pad = 8f;
                const float typeW = 72f;
                const float hostW = 56f;
                const float gap = 6f;
                float x = row.x + pad;
                typeRect = new Rect(x, row.y, typeW, row.height);
                x += typeW + gap;
                hostRect = new Rect(x, row.y, hostW, row.height);
                x += hostW + gap;
                float remain = Mathf.Max(80f, row.xMax - pad - x);
                float assetW = remain * 0.55f;
                float propW = remain - assetW - gap;
                assetRect = new Rect(x, row.y, assetW, row.height);
                pathRect = new Rect(assetRect.xMax + gap, row.y, propW, row.height);
            }

            private static void DrawRefHeader(Rect rect)
            {
                EditorGUI.DrawRect(rect, EditorGUIUtility.isProSkin
                    ? new Color(0.18f, 0.18f, 0.18f)
                    : new Color(0.76f, 0.76f, 0.76f));
                LayoutRefColumns(rect, out Rect typeRect, out Rect hostRect, out Rect assetRect, out Rect pathRect);
                GUI.Label(typeRect, "Type", EditorStyles.miniBoldLabel);
                GUI.Label(hostRect, "Host", EditorStyles.miniBoldLabel);
                GUI.Label(assetRect, "Asset Path", EditorStyles.miniBoldLabel);
                GUI.Label(pathRect, "Property Path", EditorStyles.miniBoldLabel);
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

                LayoutRefColumns(row, out Rect typeRect, out Rect hostRect, out Rect assetRect, out Rect pathRect);
                GUI.Label(typeRect, reference.KindLabel, EditorStyles.miniLabel);
                GUI.Label(hostRect, reference.HostType, EditorStyles.miniLabel);

                string assetPath = reference.DisplayAssetPath;
                GUI.Label(assetRect, new GUIContent(assetPath, assetPath), EditorStyles.label);
                GUI.Label(
                    pathRect,
                    new GUIContent(reference.PropertyPath, reference.PropertyPath),
                    EditorStyles.miniLabel);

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
                UnityEngine.Object asset = reference.Asset;
                if (asset == null && !string.IsNullOrEmpty(reference.AssetPath))
                {
                    asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(reference.AssetPath);
                }

                if (asset == null)
                {
                    return;
                }

                // Domain 子资产：先 Ping 主资产再 Ping 子资产，确保 Project 窗口展开定位
                if (!string.IsNullOrEmpty(reference.AssetPath) && !AssetDatabase.IsMainAsset(asset))
                {
                    UnityEngine.Object main = AssetDatabase.LoadMainAssetAtPath(reference.AssetPath);
                    if (main != null)
                    {
                        EditorGUIUtility.PingObject(main);
                    }
                }

                EditorUtility.FocusProjectWindow();
                EditorGUIUtility.PingObject(asset);
                if (select)
                {
                    Selection.activeObject = asset;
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
            private int _suppressPathEdit;

            public static void Open(WorldKeyEditor editor, Action onChanged)
            {
                var window = GetWindow<SettingsWindow>(true, "World Keys Settings", true);
                window._editor = editor;
                window._onChanged = onChanged;
                window._exportPath = editor.ExportPath;
                window._exportNamespace = editor.ExportNamespace;
                window._namespaceError = string.Empty;
                window.minSize = new Vector2(520f, 248f);
                window.maxSize = new Vector2(860f, 360f);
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
                EditorGUILayout.LabelField("Export Settings", EditorStyles.boldLabel);
                EditorGUILayout.Space(4f);

                EditorGUILayout.LabelField("Export Path");
                EditorGUILayout.BeginHorizontal();
                EditorGUI.BeginChangeCheck();
                string editedPath = EditorGUILayout.TextArea(_exportPath, GUILayout.MinHeight(36f));
                if (EditorGUI.EndChangeCheck() && _suppressPathEdit <= 0)
                {
                    ApplyPath(editedPath);
                }

                if (Event.current.type == EventType.Repaint && _suppressPathEdit > 0)
                {
                    _suppressPathEdit--;
                }

                if (GUILayout.Button("Browse…", GUILayout.Width(72f), GUILayout.Height(36f)))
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

                _exportNamespace = EditorGUILayout.TextField("Namespace", _exportNamespace);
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
                if (GUILayout.Button("Reset Defaults", GUILayout.Width(96f)))
                {
                    ApplyPath(WorldKeyEditor.DefaultExportPath);
                    ApplyNamespace(WorldKeyEditor.DefaultNamespace);
                }

                EditorGUILayout.EndHorizontal();

                EditorGUILayout.Space(10f);
                EditorGUILayout.LabelField("Data File (fixed path)", EditorStyles.boldLabel);
                EditorGUI.BeginDisabledGroup(true);
                EditorGUILayout.TextField(WorldKeyEditor.JsonPath);
                EditorGUI.EndDisabledGroup();

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Show in Explorer", GUILayout.Width(140f)))
                {
                    RevealJson();
                }

                if (GUILayout.Button("Copy Path", GUILayout.Width(80f)))
                {
                    EditorGUIUtility.systemCopyBuffer = WorldKeyEditor.JsonPath;
                }

                EditorGUILayout.EndHorizontal();

                EditorGUILayout.Space(10f);
                EditorGUILayout.HelpBox(
                    $"JSON is stored at project root HTN/WorldKeys.json.\nLimits: Tag ≤ {WorldKeyEditor.MaxTagCount}, Keys/Tag ≤ {WorldKeyEditor.MaxKeysPerTag}\nDefault namespace: {WorldKeyEditor.DefaultNamespace}",
                    MessageType.Info);

                GUILayout.FlexibleSpace();
                EditorGUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Close", GUILayout.Width(80f)))
                {
                    Close();
                }

                EditorGUILayout.EndHorizontal();
                EditorGUILayout.Space(6f);
            }

            private void Browse()
            {
                string startDir = Application.dataPath;
                string current = (_exportPath ?? string.Empty).Replace('\\', '/');
                string currentName = Path.GetFileName(current);
                if (current.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                {
                    string absCurrent = Path.GetFullPath(Path.Combine(
                        Directory.GetParent(Application.dataPath)!.FullName,
                        current));
                    string dir = Directory.Exists(absCurrent) ? absCurrent : Path.GetDirectoryName(absCurrent);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        startDir = dir;
                    }
                }

                string absolute = EditorUtility.SaveFilePanel(
                    "Export WorldKeys.g.cs",
                    startDir,
                    string.IsNullOrEmpty(currentName) ? "WorldKeys.g.cs" : currentName,
                    "cs");
                if (string.IsNullOrEmpty(absolute))
                {
                    return;
                }

                string projectRoot = Path.GetFullPath(Directory.GetParent(Application.dataPath)!.FullName)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Replace('\\', '/');
                string full = Path.GetFullPath(absolute).Replace('\\', '/');
                if (!full.StartsWith(projectRoot + "/", StringComparison.OrdinalIgnoreCase))
                {
                    EditorUtility.DisplayDialog("Invalid Path", "Export path must be inside the project.", "OK");
                    return;
                }

                string relative = full.Substring(projectRoot.Length).TrimStart('/');
                if (!relative.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                {
                    EditorUtility.DisplayDialog("Invalid Path", "Export path must be inside the Assets folder.", "OK");
                    return;
                }

                GUIUtility.keyboardControl = 0;
                EditorGUIUtility.editingTextField = false;
                _suppressPathEdit = 2;
                ApplyPath(relative);
                Repaint();
            }

            private void ApplyPath(string path)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    path = WorldKeyEditor.DefaultExportPath;
                }

                _exportPath = path.Replace('\\', '/');
                _editor.ExportPath = _exportPath;
                _editor.Save();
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
