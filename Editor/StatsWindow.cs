using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// 浏览 HTN/Stats 里导出的规划快照。
    /// </summary>
    public sealed class StatsWindow : EditorWindow
    {
        private readonly List<Row> _rows = new List<Row>();
        private Vector2 _leftScroll;
        private Vector2 _midScroll;
        private Vector2 _rightScroll;
        private float _leftWidth = 240f;
        private float _midWidth = 280f;
        private int _drag;
        private int _rowIndex = -1;
        private int _planIndex = -1;
        private bool _renaming;
        private bool _renameFocus;
        private string _renameBuffer = string.Empty;

        [MenuItem("UniHTN/Stats")]
        public static void Open()
        {
            var window = GetWindow<StatsWindow>();
            window.titleContent = new GUIContent("HTN Stats", UniHtnAssetIcons.StatsIcon);
            window.minSize = new Vector2(860f, 420f);
            window.Show();
        }

        private void OnEnable()
        {
            titleContent = new GUIContent("HTN Stats", UniHtnAssetIcons.StatsIcon);
            RefreshRows(true);
        }

        private void OnFocus()
        {
            RefreshRows(false);
        }

        private void OnGUI()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            if (GUILayout.Button("Refresh", EditorStyles.toolbarButton, GUILayout.Width(70f)))
            {
                RefreshRows(true);
            }

            Row selected = SelectedRow();
            using (new EditorGUI.DisabledScope(selected == null))
            {
                if (GUILayout.Button("Delete", EditorStyles.toolbarButton, GUILayout.Width(58f)))
                {
                    DeleteRow(selected);
                }

                if (GUILayout.Button("Rename", EditorStyles.toolbarButton, GUILayout.Width(64f)))
                {
                    BeginRename();
                }
            }

            using (new EditorGUI.DisabledScope(CountState(PlanStatsDomainState.Obsolete) == 0))
            {
                if (GUILayout.Button("Delete O", EditorStyles.toolbarButton, GUILayout.Width(68f)))
                {
                    DeleteState(PlanStatsDomainState.Obsolete);
                }
            }

            using (new EditorGUI.DisabledScope(CountState(PlanStatsDomainState.Modified) == 0))
            {
                if (GUILayout.Button("Delete M", EditorStyles.toolbarButton, GUILayout.Width(68f)))
                {
                    DeleteState(PlanStatsDomainState.Modified);
                }
            }

            using (new EditorGUI.DisabledScope(CountState(PlanStatsDomainState.Deleted) == 0))
            {
                if (GUILayout.Button("Delete D", EditorStyles.toolbarButton, GUILayout.Width(68f)))
                {
                    DeleteState(PlanStatsDomainState.Deleted);
                }
            }

            using (new EditorGUI.DisabledScope(_rows.Count == 0))
            {
                if (GUILayout.Button("Delete All", EditorStyles.toolbarButton, GUILayout.Width(76f)))
                {
                    DeleteAll();
                }
            }

            EditorGUILayout.EndHorizontal();

            Rect body = EditorGUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            DrawFiles();
            DrawSplitter(1, body);
            DrawPlans();
            DrawSplitter(2, body);
            DrawDetail();
            EditorGUILayout.EndHorizontal();
            PlanStatsRecorder.DrawWindowTips();
            HandleDrag(body);
        }

        private void DrawFiles()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(_leftWidth), GUILayout.ExpandHeight(true));
            EditorGUILayout.LabelField($"Dumps ({_rows.Count})", EditorStyles.boldLabel);
            _leftScroll = EditorGUILayout.BeginScrollView(_leftScroll);
            if (_rows.Count == 0)
            {
                EditorGUILayout.HelpBox("No dumped stats in HTN/Stats.", MessageType.Info);
            }

            for (int i = 0; i < _rows.Count; i++)
            {
                DrawFileRow(_rows[i], i);
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawFileRow(Row row, int index)
        {
            bool selected = index == _rowIndex;
            Rect rect = GUILayoutUtility.GetRect(1f, 22f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                if (selected)
                {
                    EditorGUI.DrawRect(rect, new Color(0.17f, 0.36f, 0.53f, 1f));
                }
                else if ((index & 1) == 1)
                {
                    EditorGUI.DrawRect(rect, new Color(1f, 1f, 1f, 0.04f));
                }
            }

            const float iconSize = 16f;
            var iconRect = new Rect(rect.x + 4f, rect.y + (rect.height - iconSize) * 0.5f, iconSize, iconSize);
            Texture icon = PlanStatsRecorder.DomainIcon(row.Domain);
            if (icon != null)
            {
                GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit);
            }

            string badge = row.State == PlanStatsDomainState.Deleted
                ? "D"
                : row.State == PlanStatsDomainState.Modified
                    ? "M"
                    : row.State == PlanStatsDomainState.Obsolete ? "O" : string.Empty;
            string label = string.IsNullOrEmpty(badge) ? row.Name : badge + "  " + row.Name;
            var content = new Rect(iconRect.xMax + 4f, rect.y, Mathf.Max(0f, rect.xMax - iconRect.xMax - 8f), rect.height);
            Color previous = GUI.color;
            if (row.State == PlanStatsDomainState.Deleted)
            {
                GUI.color = new Color(0.95f, 0.4f, 0.36f, 1f);
            }
            else if (row.State == PlanStatsDomainState.Modified)
            {
                GUI.color = new Color(0.95f, 0.78f, 0.28f, 1f);
            }
            else if (row.State == PlanStatsDomainState.Obsolete)
            {
                GUI.color = new Color(0.62f, 0.62f, 0.66f, 1f);
            }

            if (_renaming && selected)
            {
                GUI.color = Color.white;
                Event key = Event.current;
                if (key.type == EventType.KeyDown && GUI.GetNameOfFocusedControl() == "StatsRename")
                {
                    if (key.keyCode == KeyCode.Return || key.keyCode == KeyCode.KeypadEnter)
                    {
                        ApplyRename(row);
                        key.Use();
                    }
                    else if (key.keyCode == KeyCode.Escape)
                    {
                        _renaming = false;
                        key.Use();
                        Repaint();
                    }
                }

                GUI.SetNextControlName("StatsRename");
                if (_renameFocus)
                {
                    EditorGUI.FocusTextInControl("StatsRename");
                    _renameFocus = false;
                }

                _renameBuffer = EditorGUI.TextField(content, _renameBuffer);
            }
            else
            {
                GUI.Label(content, label);
            }

            GUI.color = previous;
            if (Event.current.type == EventType.MouseDown
                && Event.current.button == 0
                && rect.Contains(Event.current.mousePosition)
                && !(_renaming && selected))
            {
                _renaming = false;
                _rowIndex = index;
                _planIndex = row.Document?.plans != null ? row.Document.plans.Count - 1 : -1;
                Event.current.Use();
                Repaint();
            }

            if (Event.current.type == EventType.ContextClick && rect.Contains(Event.current.mousePosition))
            {
                _rowIndex = index;
                _planIndex = row.Document?.plans != null ? row.Document.plans.Count - 1 : -1;
                ShowRowMenu(row);
                Event.current.Use();
                Repaint();
            }
        }

        private void DrawPlans()
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(_midWidth), GUILayout.ExpandHeight(true));
            PlanStatsDocument document = SelectedDocument();
            int count = document?.plans != null ? document.plans.Count : 0;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField($"Plans ({count})", EditorStyles.boldLabel);
            if (document?.plans != null)
            {
                PlanStatsRecorder.DrawSummary(document.plans);
            }
            else if (SelectedRow()?.State == PlanStatsDomainState.Obsolete)
            {
                EditorGUILayout.LabelField("This dump is obsolete.", EditorStyles.miniLabel);
            }
            else
            {
                EditorGUILayout.LabelField("Select a dump on the left.", EditorStyles.miniLabel);
            }

            EditorGUILayout.EndVertical();
            _midScroll = EditorGUILayout.BeginScrollView(_midScroll, EditorStyles.helpBox);
            if (document != null && count == 0)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.miniLabel);
            }
            else if (document != null)
            {
                int stripe = 0;
                for (int i = count - 1; i >= 0; i--)
                {
                    Rect row = GUILayoutUtility.GetRect(1f, 20f, GUILayout.ExpandWidth(true));
                    PlanStatsRecorder.PaintPlanRow(row, document.plans[i], stripe, i == _planIndex);
                    stripe++;
                    if (Event.current.type == EventType.MouseDown
                        && Event.current.button == 0
                        && row.Contains(Event.current.mousePosition))
                    {
                        _planIndex = i;
                        Event.current.Use();
                        Repaint();
                    }
                }
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawDetail()
        {
            EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            _rightScroll = EditorGUILayout.BeginScrollView(_rightScroll);
            Row row = SelectedRow();
            PlanStatsDocument document = row?.Document;
            if (document == null)
            {
                string message = row != null && row.State == PlanStatsDomainState.Obsolete
                    ? "This dump is obsolete and could not be parsed."
                    : "Select a plan.";
                EditorGUILayout.HelpBox(message, MessageType.Info);
                EditorGUILayout.EndScrollView();
                EditorGUILayout.EndVertical();
                return;
            }

            if (row.State == PlanStatsDomainState.Deleted)
            {
                EditorGUILayout.HelpBox("The linked Domain has been deleted and is unavailable.", MessageType.Warning);
            }
            else
            {
                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.ObjectField("Domain", row.Domain, typeof(Domain), false);
                }

                if (row.State == PlanStatsDomainState.Modified)
                {
                    EditorGUILayout.HelpBox("The Domain asset has been modified.", MessageType.Warning);
                }
            }

            if (document.plans == null || _planIndex < 0 || _planIndex >= document.plans.Count)
            {
                EditorGUILayout.LabelField("Select a plan in the middle.", EditorStyles.miniLabel);
            }
            else
            {
                PlanStatsRecorder.DrawDetail(document.plans[_planIndex]);
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        private void DrawSplitter(int id, Rect _)
        {
            Rect rect = GUILayoutUtility.GetRect(6f, 1f, GUILayout.ExpandHeight(true), GUILayout.Width(6f));
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.ResizeHorizontal);
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(
                    new Rect(rect.center.x, rect.y, 1f, rect.height),
                    new Color(1f, 1f, 1f, 0.16f));
            }

            if (Event.current.type == EventType.MouseDown
                && Event.current.button == 0
                && rect.Contains(Event.current.mousePosition))
            {
                _drag = id;
                Event.current.Use();
            }
        }

        private void HandleDrag(Rect _)
        {
            if (_drag == 0)
            {
                return;
            }

            if (Event.current.type == EventType.MouseDrag)
            {
                if (_drag == 1)
                {
                    _leftWidth = Mathf.Clamp(_leftWidth + Event.current.delta.x, 160f, position.width - 420f);
                }
                else
                {
                    _midWidth = Mathf.Clamp(_midWidth + Event.current.delta.x, 180f, position.width - _leftWidth - 240f);
                }

                Event.current.Use();
                Repaint();
            }
            else if (Event.current.type == EventType.MouseUp)
            {
                _drag = 0;
                Event.current.Use();
            }
        }

        private Row SelectedRow()
        {
            if (_rowIndex < 0 || _rowIndex >= _rows.Count)
            {
                return null;
            }

            return _rows[_rowIndex];
        }

        private PlanStatsDocument SelectedDocument()
        {
            return SelectedRow()?.Document;
        }

        private int CountState(PlanStatsDomainState state)
        {
            int count = 0;
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].State == state)
                {
                    count++;
                }
            }

            return count;
        }

        private void ShowRowMenu(Row row)
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Delete"), false, () => DeleteRow(row));
            menu.AddItem(new GUIContent("Rename"), false, BeginRename);
            menu.AddSeparator(string.Empty);
            AddStateItem(menu, "Delete O", PlanStatsDomainState.Obsolete);
            AddStateItem(menu, "Delete M", PlanStatsDomainState.Modified);
            AddStateItem(menu, "Delete D", PlanStatsDomainState.Deleted);
            if (_rows.Count == 0)
            {
                menu.AddDisabledItem(new GUIContent("Delete All"));
            }
            else
            {
                menu.AddItem(new GUIContent("Delete All"), false, DeleteAll);
            }

            menu.ShowAsContext();
        }

        private void AddStateItem(GenericMenu menu, string label, PlanStatsDomainState state)
        {
            if (CountState(state) == 0)
            {
                menu.AddDisabledItem(new GUIContent(label));
                return;
            }

            menu.AddItem(new GUIContent(label), false, () => DeleteState(state));
        }

        private void BeginRename()
        {
            Row row = SelectedRow();
            if (row == null)
            {
                return;
            }

            _renaming = true;
            _renameFocus = true;
            _renameBuffer = row.Name;
            Repaint();
        }

        private void ApplyRename(Row row)
        {
            if (row == null || string.IsNullOrEmpty(row.Path))
            {
                _renaming = false;
                return;
            }

            string source = row.Path;
            string name = _renameBuffer;
            _renaming = false;
            EditorApplication.delayCall += () =>
            {
                string path = PlanStatsRecorder.Rename(source, name);
                if (this == null)
                {
                    return;
                }

                RefreshRows(true, path);
                Repaint();
            };
        }

        private void DeleteRow(Row row)
        {
            if (row == null || string.IsNullOrEmpty(row.Path))
            {
                return;
            }

            DeletePaths(new[] { row.Path });
        }

        private void DeleteState(PlanStatsDomainState state)
        {
            var paths = new List<string>();
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].State == state)
                {
                    paths.Add(_rows[i].Path);
                }
            }

            DeletePaths(paths);
        }

        private void DeleteAll()
        {
            var paths = new List<string>(_rows.Count);
            for (int i = 0; i < _rows.Count; i++)
            {
                paths.Add(_rows[i].Path);
            }

            DeletePaths(paths);
        }

        private void DeletePaths(IReadOnlyList<string> paths)
        {
            _renaming = false;
            var copy = new List<string>(paths);
            EditorApplication.delayCall += () =>
            {
                for (int i = 0; i < copy.Count; i++)
                {
                    string path = copy[i];
                    if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }

                if (this == null)
                {
                    return;
                }

                RefreshRows(true);
                Repaint();
            };
        }

        private void RefreshRows(bool force, string selectPath = null)
        {
            if (string.IsNullOrEmpty(selectPath) && _rowIndex >= 0 && _rowIndex < _rows.Count)
            {
                selectPath = _rows[_rowIndex].Path;
            }
            string[] files = PlanStatsRecorder.ListFiles();
            var alive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Length; i++)
            {
                alive.Add(files[i]);
            }

            for (int i = _rows.Count - 1; i >= 0; i--)
            {
                if (!alive.Contains(_rows[i].Path))
                {
                    _rows.RemoveAt(i);
                }
            }

            for (int i = 0; i < files.Length; i++)
            {
                string path = files[i];
                long ticks = File.GetLastWriteTimeUtc(path).Ticks;
                Row row = FindRow(path);
                if (row == null)
                {
                    row = new Row { Path = path };
                    _rows.Add(row);
                }

                if (!force && row.Ticks == ticks && (row.Document != null || row.State == PlanStatsDomainState.Obsolete))
                {
                    if (row.Document != null)
                    {
                        row.State = PlanStatsRecorder.Evaluate(row.Document, out row.Domain);
                    }

                    continue;
                }

                row.Ticks = ticks;
                row.Name = Path.GetFileNameWithoutExtension(path);
                row.Document = PlanStatsRecorder.Load(path);
                if (row.Document == null)
                {
                    row.Domain = null;
                    row.State = PlanStatsDomainState.Obsolete;
                }
                else
                {
                    row.State = PlanStatsRecorder.Evaluate(row.Document, out row.Domain);
                }
            }

            _rows.Sort((left, right) => string.Compare(right.Name, left.Name, StringComparison.OrdinalIgnoreCase));
            _rowIndex = -1;
            if (!string.IsNullOrEmpty(selectPath))
            {
                for (int i = 0; i < _rows.Count; i++)
                {
                    if (SamePath(_rows[i].Path, selectPath))
                    {
                        _rowIndex = i;
                        break;
                    }
                }
            }

            if (_rowIndex >= _rows.Count)
            {
                _rowIndex = _rows.Count - 1;
            }
        }

        private Row FindRow(string path)
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                if (SamePath(_rows[i].Path, path))
                {
                    return _rows[i];
                }
            }

            return null;
        }

        private static bool SamePath(string left, string right)
        {
            if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right))
            {
                return false;
            }

            return string.Equals(NormalizePath(left), NormalizePath(right), StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizePath(string path)
        {
            try
            {
                return Path.GetFullPath(path).Replace('\\', '/');
            }
            catch (Exception)
            {
                return path.Replace('\\', '/');
            }
        }

        private sealed class Row
        {
            public string Path;
            public string Name;
            public long Ticks;
            public PlanStatsDocument Document;
            public PlanStatsDomainState State;
            public Domain Domain;
        }
    }
}
