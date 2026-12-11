using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// 显示包内 README.md。项目里还没有 HTN/EditorSettings.json 时，导入后自动打开一次。
    /// </summary>
    public sealed class ReadmeWindow : EditorWindow
    {
        private static readonly Regex LinkRegex = new Regex(@"\[([^\]]+)\]\([^)]+\)", RegexOptions.Compiled);
        private static readonly Regex BoldRegex = new Regex(@"\*\*(.+?)\*\*", RegexOptions.Compiled);
        private static readonly Regex CodeRegex = new Regex(@"`([^`]+)`", RegexOptions.Compiled);

        private string _markdown = string.Empty;
        private Vector2 _scroll;
        private bool _stylesReady;
        private GUIStyle _body;
        private GUIStyle _h1;
        private GUIStyle _h2;
        private GUIStyle _h3;
        private GUIStyle _bullet;
        private GUIStyle _code;

        [InitializeOnLoadMethod]
        private static void ScheduleFirstImport()
        {
            EditorApplication.delayCall += OpenOnFirstImport;
        }

        [MenuItem("UniHTN/README", false, 1100)]
        public static void Open()
        {
            var window = GetWindow<ReadmeWindow>("UniHTN README");
            window.minSize = new Vector2(720f, 480f);
            window.Show();
        }

        private static void OpenOnFirstImport()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += OpenOnFirstImport;
                return;
            }

            if (Application.isBatchMode)
            {
                return;
            }

            HtnEditorSettings.Data data = HtnEditorSettings.Current;
            if (!data.readmePending)
            {
                return;
            }

            data.readmePending = false;
            HtnEditorSettings.Save();
            Open();
        }

        private void OnEnable()
        {
            titleContent = new GUIContent("UniHTN README");
            _markdown = LoadReadme();
            _stylesReady = false;
        }

        private void OnGUI()
        {
            EnsureStyles();
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(12f);
            EditorGUILayout.BeginVertical();
            EditorGUILayout.Space(8f);
            DrawMarkdown(_markdown);
            EditorGUILayout.Space(16f);
            EditorGUILayout.EndVertical();
            GUILayout.Space(12f);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndScrollView();
        }

        private static string LoadReadme()
        {
            UnityEditor.PackageManager.PackageInfo info =
                UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ReadmeWindow).Assembly);
            if (info == null || string.IsNullOrEmpty(info.resolvedPath))
            {
                return "找不到 UniHTN 包目录，无法读取 README.md。";
            }

            string path = Path.Combine(info.resolvedPath, "README.md");
            if (!File.Exists(path))
            {
                return "包内没有 README.md。";
            }

            return File.ReadAllText(path);
        }

        private void DrawMarkdown(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                EditorGUILayout.HelpBox("README 是空的。", MessageType.Info);
                return;
            }

            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var code = new StringBuilder();
            bool inCode = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.StartsWith("```", StringComparison.Ordinal))
                {
                    if (inCode)
                    {
                        DrawCode(code.ToString().TrimEnd('\n'));
                        code.Length = 0;
                        inCode = false;
                    }
                    else
                    {
                        inCode = true;
                    }

                    continue;
                }

                if (inCode)
                {
                    if (code.Length > 0)
                    {
                        code.Append('\n');
                    }

                    code.Append(line);
                    continue;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    EditorGUILayout.Space(6f);
                    continue;
                }

                if (line.StartsWith("|", StringComparison.Ordinal))
                {
                    if (IsTableRule(line))
                    {
                        continue;
                    }

                    GUILayout.Label(Rich(FormatTableRow(line)), _body);
                    continue;
                }

                if (line.StartsWith("### ", StringComparison.Ordinal))
                {
                    GUILayout.Label(Rich(line.Substring(4)), _h3);
                    continue;
                }

                if (line.StartsWith("## ", StringComparison.Ordinal))
                {
                    EditorGUILayout.Space(8f);
                    GUILayout.Label(Rich(line.Substring(3)), _h2);
                    continue;
                }

                if (line.StartsWith("# ", StringComparison.Ordinal))
                {
                    GUILayout.Label(Rich(line.Substring(2)), _h1);
                    continue;
                }

                if (line.Trim() == "---")
                {
                    EditorGUILayout.Space(8f);
                    continue;
                }

                if (line.StartsWith("- ", StringComparison.Ordinal))
                {
                    GUILayout.Label("•  " + Rich(line.Substring(2)), _bullet);
                    continue;
                }

                int numberLength = NumberPrefixLength(line);
                if (numberLength > 0)
                {
                    GUILayout.Label(Rich(line), _bullet);
                    continue;
                }

                GUILayout.Label(Rich(line), _body);
            }

            if (inCode && code.Length > 0)
            {
                DrawCode(code.ToString());
            }
        }

        private void DrawCode(string source)
        {
            if (string.IsNullOrEmpty(source))
            {
                return;
            }

            float width = Mathf.Max(position.width - 48f, 200f);
            float height = _code.CalcHeight(new GUIContent(source), width);
            EditorGUILayout.SelectableLabel(source, _code, GUILayout.Height(height + 8f));
        }

        private static string FormatTableRow(string line)
        {
            string[] cells = line.Split('|');
            var text = new StringBuilder();
            for (int i = 0; i < cells.Length; i++)
            {
                string cell = cells[i].Trim();
                if (cell.Length == 0)
                {
                    continue;
                }

                if (text.Length > 0)
                {
                    text.Append("    ");
                }

                text.Append(cell);
            }

            return text.ToString();
        }

        private static bool IsTableRule(string line)
        {
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c != '|' && c != '-' && c != ':' && c != ' ')
                {
                    return false;
                }
            }

            return line.IndexOf('-') >= 0;
        }

        private static int NumberPrefixLength(string line)
        {
            int i = 0;
            while (i < line.Length && char.IsDigit(line[i]))
            {
                i++;
            }

            if (i == 0 || i + 1 >= line.Length || line[i] != '.' || line[i + 1] != ' ')
            {
                return 0;
            }

            return i + 2;
        }

        private static string Rich(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            text = LinkRegex.Replace(text, "$1");
            text = text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
            text = BoldRegex.Replace(text, "<b>$1</b>");
            text = CodeRegex.Replace(text, "<color=#d7e3ea>$1</color>");
            return text;
        }

        private void EnsureStyles()
        {
            if (_stylesReady)
            {
                return;
            }

            _h1 = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 18,
                wordWrap = true,
                richText = true
            };
            _h2 = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 14,
                wordWrap = true,
                richText = true
            };
            _h3 = new GUIStyle(EditorStyles.boldLabel)
            {
                wordWrap = true,
                richText = true
            };
            _body = new GUIStyle(EditorStyles.label)
            {
                wordWrap = true,
                richText = true
            };
            _bullet = new GUIStyle(_body) { margin = new RectOffset(12, 4, 1, 1) };
            _code = new GUIStyle(EditorStyles.textArea)
            {
                wordWrap = false,
                richText = false,
                stretchWidth = true
            };
            _stylesReady = true;
        }
    }
}
