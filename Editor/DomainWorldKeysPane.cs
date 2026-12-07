using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// Domain Editor 左栏 World Keys 页：按 Tag 分区的简化管理（增删改名 / 兼容改类型）。
    /// 规则与 WorldKeysGeneratorWindow / WorldKeyEditor 一致。
    /// </summary>
    public sealed class DomainWorldKeysPane
    {
        private const float MinTagRegionH = 72f;
        private const float DefaultTagRegionH = 140f;
        private const float SplitterH = 5f;
        private const string TagHeightPrefsPrefix = "UniHTN.Domain.WorldKeys.TagH.";
        private const string TagFoldPrefsPrefix = "UniHTN.Domain.WorldKeys.TagFold.";
        private const string InlineRenameControl = "UniHTN.WorldKeys.InlineRename";

        private enum RenameKind
        {
            None,
            Tag,
            Key
        }

        private Vector2 _scroll;
        private readonly Dictionary<int, float> _tagHeights = new Dictionary<int, float>();
        private readonly Dictionary<int, bool> _tagFoldouts = new Dictionary<int, bool>();
        private readonly Dictionary<int, Vector2> _tagScrolls = new Dictionary<int, Vector2>();

        private int _selectedTagId = -1;
        private int _selectedKeyIndex = -1;
        private int _draggingTagId = -1;

        private RenameKind _renameKind = RenameKind.None;
        private string _renameBuffer = string.Empty;
        private bool _focusRename;
        private Rect _renameFieldRect;

        private bool _refsReady;
        private long _jsonStamp = -1;
        private bool _contextMenuHandled;
        private Action<string> _setStatus;

        public void OnEnable()
        {
            _refsReady = false;
            _jsonStamp = -1;
        }

        /// <summary>切入 World Keys 页签时调用：仅当 JSON 有变化才 Reload。</summary>
        public void OnEnterTab()
        {
            RefreshIfChanged(forceRefs: true);
        }

        public void Draw(Action<string> setStatus)
        {
            _setStatus = setStatus;
            _contextMenuHandled = false;
            WorldKeyEditor editor = WorldKeyLookup.Editor;
            RefreshIfChanged(forceRefs: false);

            _scroll = EditorGUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));
            IReadOnlyList<TagDefinition> tags = editor.Tags;
            if (tags == null || tags.Count == 0)
            {
                EditorGUILayout.HelpBox("No Tags. Right-click blank area: Add Tag.", MessageType.Info);
            }
            else
            {
                for (int i = 0; i < tags.Count; i++)
                {
                    DrawTagRegion(editor, tags[i]);
                }
            }

            EditorGUILayout.EndScrollView();

            HandleBlankContextMenu(editor);
            HandleOutsideRenameClick();
            HandleSplitterDrag(Event.current);
        }

        private void RefreshIfChanged(bool forceRefs)
        {
            long stamp = ReadJsonStamp();
            bool changed = stamp != _jsonStamp;
            WorldKeyEditor editor = WorldKeyLookup.Editor;
            if (changed)
            {
                WorldKeyLookup.Invalidate();
                editor = WorldKeyLookup.Editor;
                editor.Load();
                editor.RefreshReferenceCache();
                _jsonStamp = stamp;
                _refsReady = true;
                return;
            }

            // Lookup 周期性 Load / Persist 后可能把缓存标脏；绘制前补扫，避免引用数闪 0
            if (forceRefs || !_refsReady || !editor.IsReferenceCacheReady)
            {
                editor.RefreshReferenceCache();
                _refsReady = true;
            }
        }

        private static long ReadJsonStamp()
        {
            string path = WorldKeyEditor.JsonPath;
            if (!File.Exists(path))
            {
                return 0;
            }

            var info = new FileInfo(path);
            return info.LastWriteTimeUtc.Ticks ^ info.Length;
        }

        private void DrawTagRegion(WorldKeyEditor editor, TagDefinition tag)
        {
            if (tag == null)
            {
                return;
            }

            bool expanded = GetTagFoldout(tag.id, true);
            int keyCount = tag.keys != null ? tag.keys.Length : 0;
            Rect headerRect = GUILayoutUtility.GetRect(0f, 22f, GUILayout.ExpandWidth(true));
            bool tagSelected = _selectedTagId == tag.id && _selectedKeyIndex < 0;
            if (Event.current.type == EventType.Repaint)
            {
                Color bg = tagSelected
                    ? new Color(0.24f, 0.48f, 0.90f, 0.35f)
                    : (EditorGUIUtility.isProSkin
                        ? new Color(0.22f, 0.22f, 0.22f, 1f)
                        : new Color(0.7f, 0.7f, 0.7f, 1f));
                EditorGUI.DrawRect(headerRect, bg);
            }

            Rect foldRect = new Rect(headerRect.x + 2f, headerRect.y, 16f, headerRect.height);
            expanded = EditorGUI.Foldout(foldRect, expanded, GUIContent.none, true);
            SetTagFoldout(tag.id, expanded);

            Rect titleRect = new Rect(headerRect.x + 18f, headerRect.y, headerRect.width - 22f, headerRect.height);
            bool renamingTag = _renameKind == RenameKind.Tag && _selectedTagId == tag.id;
            if (renamingTag)
            {
                DrawInlineRename(titleRect);
            }
            else
            {
                GUI.Label(titleRect, $"{tag.name} ({keyCount})", EditorStyles.boldLabel);
            }

            Event e = Event.current;
            if (!renamingTag && e.type == EventType.MouseDown && titleRect.Contains(e.mousePosition))
            {
                _selectedTagId = tag.id;
                _selectedKeyIndex = -1;
                if (e.button == 0 && e.clickCount >= 2)
                {
                    BeginRenameTag(tag);
                }
                else if (e.button == 1)
                {
                    ShowTagContextMenu(editor, tag);
                }

                e.Use();
            }

            if (!expanded)
            {
                return;
            }

            float height = GetTagHeight(tag.id);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Height(height));

            Vector2 tagScroll = GetTagScroll(tag.id);
            tagScroll = EditorGUILayout.BeginScrollView(tagScroll, GUILayout.ExpandHeight(true));
            SetTagScroll(tag.id, tagScroll);

            KeyDefinition[] keys = tag.keys ?? Array.Empty<KeyDefinition>();
            if (keys.Length == 0)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.centeredGreyMiniLabel);
            }
            else
            {
                for (int i = 0; i < keys.Length; i++)
                {
                    DrawKeyRow(editor, tag, keys[i], i);
                }
            }

            EditorGUILayout.EndScrollView();

            EditorGUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("+", GUILayout.Width(28), GUILayout.Height(20)))
            {
                AddWorldKey(editor, tag);
            }

            EditorGUI.BeginDisabledGroup(_selectedTagId != tag.id || _selectedKeyIndex < 0);
            if (GUILayout.Button("-", GUILayout.Width(28), GUILayout.Height(20)))
            {
                DeleteSelectedKey(editor);
            }

            EditorGUI.EndDisabledGroup();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.EndVertical();
            DrawTagSplitter(tag.id);
        }

        private void DrawKeyRow(WorldKeyEditor editor, TagDefinition tag, KeyDefinition key, int rowIndex)
        {
            if (key == null)
            {
                return;
            }

            Rect row = EditorGUILayout.GetControlRect(false, 20f);
            bool selected = _selectedTagId == tag.id && _selectedKeyIndex == key.index;
            bool renaming = _renameKind == RenameKind.Key && selected;

            if (selected)
            {
                EditorGUI.DrawRect(row, new Color(0.24f, 0.48f, 0.90f, 0.35f));
            }
            else if (rowIndex % 2 == 1)
            {
                EditorGUI.DrawRect(row, EditorGUIUtility.isProSkin
                    ? new Color(1f, 1f, 1f, 0.04f)
                    : new Color(0f, 0f, 0f, 0.04f));
            }

            if (!selected && row.Contains(Event.current.mousePosition))
            {
                EditorGUI.DrawRect(row, new Color(1f, 1f, 1f, 0.06f));
            }

            float typeW = 56f;
            float refsW = 36f;
            Rect typeRect = new Rect(row.xMax - typeW - 4f, row.y, typeW, row.height);
            Rect refsRect = new Rect(typeRect.x - refsW - 2f, row.y, refsW, row.height);
            Rect nameRect = new Rect(row.x + 4f, row.y, refsRect.x - row.x - 6f, row.height);

            if (renaming)
            {
                DrawInlineRename(nameRect);
            }
            else
            {
                GUI.Label(nameRect, key.name, EditorStyles.label);
            }

            int refs = editor.GetReferenceCount(tag.id, key.index);
            GUI.Label(refsRect, refs.ToString(), EditorStyles.centeredGreyMiniLabel);

            DrawDataTypePopup(typeRect, editor, tag, key);

            Event e = Event.current;
            if (!renaming && e.type == EventType.MouseDown && nameRect.Contains(e.mousePosition))
            {
                if (e.button == 0)
                {
                    _selectedTagId = tag.id;
                    _selectedKeyIndex = key.index;
                    if (e.clickCount >= 2)
                    {
                        BeginRenameKey(key);
                    }

                    e.Use();
                }
                else if (e.button == 1)
                {
                    _selectedTagId = tag.id;
                    _selectedKeyIndex = key.index;
                    ShowKeyContextMenu(editor, tag, key);
                    e.Use();
                }
            }
        }

        private void DrawDataTypePopup(Rect rect, WorldKeyEditor editor, TagDefinition tag, KeyDefinition key)
        {
            if (EditorGUI.DropdownButton(rect, new GUIContent(key.DataType.ToString()), FocusType.Keyboard))
            {
                bool hasRefs = editor.IsReferenced(tag.id, key.index);
                var menu = new GenericMenu();
                EDataType[] values = (EDataType[])Enum.GetValues(typeof(EDataType));
                for (int i = 0; i < values.Length; i++)
                {
                    EDataType type = values[i];
                    bool on = type == key.DataType;
                    bool allowed = editor.CanChangeType(key.DataType, type, hasRefs);
                    if (!allowed)
                    {
                        menu.AddDisabledItem(new GUIContent(type.ToString()));
                        continue;
                    }

                    EDataType captured = type;
                    menu.AddItem(new GUIContent(type.ToString()), on, () =>
                    {
                        if (captured == key.DataType)
                        {
                            return;
                        }

                        if (editor.TryChangeDataType(tag.id, key.index, captured, out string error))
                        {
                            Persist(editor);
                            Status($"类型已改为 {captured}。");
                        }
                        else
                        {
                            Status(error ?? "类型修改失败。");
                        }
                    });
                }

                menu.DropDown(rect);
            }
        }

        private void HandleBlankContextMenu(WorldKeyEditor editor)
        {
            Event e = Event.current;
            if (_contextMenuHandled || e.type != EventType.ContextClick)
            {
                return;
            }

            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Add Tag"), false, () => AddTag(editor));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Refresh"), false, () => ForceRefresh(editor));
            menu.ShowAsContext();
            _contextMenuHandled = true;
            e.Use();
        }

        private void ShowTagContextMenu(WorldKeyEditor editor, TagDefinition tag)
        {
            editor.RefreshReferenceCache();
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Add Tag"), false, () => AddTag(editor));
            menu.AddItem(new GUIContent("Add WorldKey"), false, () => AddWorldKey(editor, tag));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Rename Tag"), false, () => BeginRenameTag(tag));

            if (CanDeleteTag(editor, tag, out int blockingRefs))
            {
                menu.AddItem(new GUIContent("Delete Tag"), false, () => DeleteTag(editor, tag));
            }
            else
            {
                menu.AddDisabledItem(new GUIContent($"Delete Tag ({blockingRefs} refs)"));
            }

            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Refresh"), false, () => ForceRefresh(editor));
            menu.ShowAsContext();
            _contextMenuHandled = true;
        }

        private void ShowKeyContextMenu(WorldKeyEditor editor, TagDefinition tag, KeyDefinition key)
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Rename"), false, () => BeginRenameKey(key));
            menu.AddItem(new GUIContent("Add WorldKey"), false, () => AddWorldKey(editor, tag));
            menu.AddItem(new GUIContent("Add Tag"), false, () => AddTag(editor));

            if (!editor.IsReferenced(tag.id, key.index))
            {
                menu.AddItem(new GUIContent("Delete"), false, () => DeleteKey(editor, tag, key));
            }
            else
            {
                int refs = editor.GetReferenceCount(tag.id, key.index);
                if (refs <= 0)
                {
                    refs = editor.FindReferences(tag.id, key.index).Count;
                }

                menu.AddDisabledItem(new GUIContent($"Delete ({refs} refs)"));
            }

            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Refresh"), false, () => ForceRefresh(editor));
            menu.ShowAsContext();
            _contextMenuHandled = true;
        }

        private void ForceRefresh(WorldKeyEditor editor)
        {
            WorldKeyLookup.Invalidate();
            editor.Load();
            editor.RefreshReferenceCache();
            _jsonStamp = ReadJsonStamp();
            _refsReady = true;
            Status("World Keys 已刷新。");
        }

        private static bool CanDeleteTag(WorldKeyEditor editor, TagDefinition tag, out int totalRefs)
        {
            totalRefs = 0;
            if (tag?.keys == null)
            {
                return true;
            }

            for (int i = 0; i < tag.keys.Length; i++)
            {
                KeyDefinition key = tag.keys[i];
                if (key == null)
                {
                    continue;
                }

                int refs = editor.GetReferenceCount(tag.id, key.index);
                if (refs <= 0 && editor.IsReferenced(tag.id, key.index))
                {
                    refs = editor.FindReferences(tag.id, key.index).Count;
                }

                totalRefs += refs;
            }

            return totalRefs == 0;
        }

        private void AddTag(WorldKeyEditor editor)
        {
            string baseName = "Tag";
            string name = baseName;
            int n = 1;
            while (FindTagByName(editor, name) != null)
            {
                name = baseName + n;
                n++;
            }

            if (editor.TryAddTag(name, out string error))
            {
                Persist(editor);
                TagDefinition created = FindTagByName(editor, name);
                if (created != null)
                {
                    _selectedTagId = created.id;
                    _selectedKeyIndex = -1;
                    SetTagFoldout(created.id, true);
                    BeginRenameTag(created);
                }

                Status($"已新增 Tag：{name}");
            }
            else
            {
                Status(error ?? "新增 Tag 失败。");
            }
        }

        private void DeleteTag(WorldKeyEditor editor, TagDefinition tag)
        {
            editor.RefreshReferenceCache();
            if (!CanDeleteTag(editor, tag, out int refs))
            {
                Status($"Tag \"{tag.name}\" 中仍有被引用的 WorldKey（{refs} 处），无法删除。");
                return;
            }

            if (!editor.TryRemoveTag(tag.id, out string error))
            {
                Status(error ?? "删除 Tag 失败。");
                return;
            }

            Persist(editor);
            if (_selectedTagId == tag.id)
            {
                _selectedTagId = -1;
                _selectedKeyIndex = -1;
                CancelRename();
            }

            Status($"已删除 Tag：{tag.name}");
        }

        private void BeginRenameTag(TagDefinition tag)
        {
            if (tag == null)
            {
                return;
            }

            _selectedTagId = tag.id;
            _selectedKeyIndex = -1;
            _renameKind = RenameKind.Tag;
            _renameBuffer = tag.name;
            _focusRename = true;
        }

        private void AddWorldKey(WorldKeyEditor editor, TagDefinition tag)
        {
            string baseName = "NewKey";
            string name = baseName;
            int n = 1;
            while (NameExists(tag, name))
            {
                name = baseName + n;
                n++;
            }

            if (editor.TryAddWorldKey(tag.id, name, EDataType.Int, out string error))
            {
                Persist(editor);
                KeyDefinition created = FindKeyByName(tag, name);
                if (created != null)
                {
                    _selectedTagId = tag.id;
                    _selectedKeyIndex = created.index;
                    BeginRenameKey(created);
                }

                Status($"已新增 WorldKey：{tag.name}.{name}");
            }
            else
            {
                Status(error ?? "新增失败。");
            }
        }

        private void DeleteSelectedKey(WorldKeyEditor editor)
        {
            TagDefinition tag = editor.FindTagById(_selectedTagId);
            KeyDefinition key = FindKeyByIndex(tag, _selectedKeyIndex);
            if (tag == null || key == null)
            {
                return;
            }

            DeleteKey(editor, tag, key);
        }

        private void DeleteKey(WorldKeyEditor editor, TagDefinition tag, KeyDefinition key)
        {
            editor.RefreshReferenceCache();
            if (!editor.TryRemoveWorldKey(tag.id, key.index, out string error))
            {
                Status(error ?? "删除失败。");
                return;
            }

            Persist(editor);
            if (_selectedTagId == tag.id && _selectedKeyIndex == key.index)
            {
                _selectedKeyIndex = -1;
                CancelRename();
            }

            Status($"已删除 WorldKey：{tag.name}.{key.name}");
        }

        private void BeginRenameKey(KeyDefinition key)
        {
            if (key == null)
            {
                return;
            }

            _renameKind = RenameKind.Key;
            _renameBuffer = key.name;
            _focusRename = true;
        }

        private void CancelRename()
        {
            _renameKind = RenameKind.None;
            _renameBuffer = string.Empty;
            _focusRename = false;
        }

        private void ApplyRename(WorldKeyEditor editor)
        {
            if (_renameKind == RenameKind.None)
            {
                return;
            }

            RenameKind kind = _renameKind;
            string name = (_renameBuffer ?? string.Empty).Trim();
            int tagId = _selectedTagId;
            int keyIndex = _selectedKeyIndex;
            CancelRename();

            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            if (kind == RenameKind.Tag)
            {
                TagDefinition tag = editor.FindTagById(tagId);
                if (tag == null || name == tag.name)
                {
                    return;
                }

                if (editor.TryRenameTag(tagId, name, out string error))
                {
                    Persist(editor);
                    Status($"已重命名 Tag：{name}");
                }
                else
                {
                    Status(error ?? "重命名 Tag 失败。");
                }

                return;
            }

            TagDefinition owner = editor.FindTagById(tagId);
            KeyDefinition key = FindKeyByIndex(owner, keyIndex);
            if (owner == null || key == null || name == key.name)
            {
                return;
            }

            if (editor.TryRenameWorldKey(tagId, keyIndex, name, out string keyError))
            {
                Persist(editor);
                Status($"已重命名：{owner.name}.{name}");
            }
            else
            {
                Status(keyError ?? "重命名失败。");
            }
        }

        private void DrawInlineRename(Rect rect)
        {
            _renameFieldRect = rect;
            GUI.SetNextControlName(InlineRenameControl);
            _renameBuffer = EditorGUI.TextField(rect, _renameBuffer);
            Event e = Event.current;
            if (e.type == EventType.KeyDown)
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                {
                    ApplyRename(WorldKeyLookup.Editor);
                    e.Use();
                    GUI.FocusControl(null);
                }
                else if (e.keyCode == KeyCode.Escape)
                {
                    CancelRename();
                    e.Use();
                    GUI.FocusControl(null);
                }
            }

            if (_focusRename)
            {
                EditorGUI.FocusTextInControl(InlineRenameControl);
                _focusRename = false;
            }
        }

        private void HandleOutsideRenameClick()
        {
            if (_renameKind == RenameKind.None)
            {
                return;
            }

            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && !_renameFieldRect.Contains(e.mousePosition))
            {
                ApplyRename(WorldKeyLookup.Editor);
                e.Use();
            }
        }

        private void DrawTagSplitter(int tagId)
        {
            Rect rect = GUILayoutUtility.GetRect(1f, SplitterH, GUILayout.ExpandWidth(true));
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
                _draggingTagId = tagId;
                e.Use();
            }
        }

        private void HandleSplitterDrag(Event e)
        {
            if (_draggingTagId < 0)
            {
                return;
            }

            if (e.type == EventType.MouseDrag)
            {
                float h = GetTagHeight(_draggingTagId) + e.delta.y;
                SetTagHeight(_draggingTagId, Mathf.Max(MinTagRegionH, h));
                e.Use();
            }
            else if (e.type == EventType.MouseUp)
            {
                EditorPrefs.SetFloat(TagHeightPrefsPrefix + _draggingTagId, GetTagHeight(_draggingTagId));
                _draggingTagId = -1;
                e.Use();
            }
        }

        private void Persist(WorldKeyEditor editor)
        {
            editor.Save();
            WorldKeyLookup.Invalidate();
            editor.RefreshReferenceCache();
            _jsonStamp = ReadJsonStamp();
            _refsReady = true;
        }

        private static TagDefinition FindTagByName(WorldKeyEditor editor, string name)
        {
            IReadOnlyList<TagDefinition> tags = editor.Tags;
            if (tags == null)
            {
                return null;
            }

            for (int i = 0; i < tags.Count; i++)
            {
                if (tags[i] != null && string.Equals(tags[i].name, name, StringComparison.Ordinal))
                {
                    return tags[i];
                }
            }

            return null;
        }

        private void Status(string message)
        {
            _setStatus?.Invoke(message);
        }

        private float GetTagHeight(int tagId)
        {
            if (_tagHeights.TryGetValue(tagId, out float h))
            {
                return h;
            }

            h = EditorPrefs.GetFloat(TagHeightPrefsPrefix + tagId, DefaultTagRegionH);
            _tagHeights[tagId] = h;
            return h;
        }

        private void SetTagHeight(int tagId, float height)
        {
            _tagHeights[tagId] = height;
        }

        private bool GetTagFoldout(int tagId, bool defaultValue)
        {
            if (_tagFoldouts.TryGetValue(tagId, out bool v))
            {
                return v;
            }

            v = EditorPrefs.GetBool(TagFoldPrefsPrefix + tagId, defaultValue);
            _tagFoldouts[tagId] = v;
            return v;
        }

        private void SetTagFoldout(int tagId, bool value)
        {
            if (_tagFoldouts.TryGetValue(tagId, out bool old) && old == value)
            {
                return;
            }

            _tagFoldouts[tagId] = value;
            EditorPrefs.SetBool(TagFoldPrefsPrefix + tagId, value);
        }

        private Vector2 GetTagScroll(int tagId)
        {
            return _tagScrolls.TryGetValue(tagId, out Vector2 s) ? s : Vector2.zero;
        }

        private void SetTagScroll(int tagId, Vector2 scroll)
        {
            _tagScrolls[tagId] = scroll;
        }

        private static bool NameExists(TagDefinition tag, string name)
        {
            return FindKeyByName(tag, name) != null;
        }

        private static KeyDefinition FindKeyByName(TagDefinition tag, string name)
        {
            if (tag?.keys == null)
            {
                return null;
            }

            for (int i = 0; i < tag.keys.Length; i++)
            {
                if (tag.keys[i] != null && string.Equals(tag.keys[i].name, name, StringComparison.Ordinal))
                {
                    return tag.keys[i];
                }
            }

            return null;
        }

        private static KeyDefinition FindKeyByIndex(TagDefinition tag, int index)
        {
            if (tag?.keys == null)
            {
                return null;
            }

            for (int i = 0; i < tag.keys.Length; i++)
            {
                if (tag.keys[i] != null && tag.keys[i].index == index)
                {
                    return tag.keys[i];
                }
            }

            return null;
        }
    }
}
