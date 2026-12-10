using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// 给自动化调用的三个入口：从 *.htn.json 写入 WorldKey、导出 WorldKeys.g.cs、生成 Domain。
    /// 冲突时不改 WorldKeys.json，也不写出 WorldKeys.g.cs。
    /// 生成 Domain 时，缺少的原子任务和 Sensor 会先写成 Assets/Scripts 下的同名脚本。
    /// </summary>
    public static class HtnBuild
    {
        public const string ScriptRoot = "Assets/Scripts";
        public const string WaitCompilePrefix = "WAIT_COMPILE: ";

        internal const string PendingKey = "UniHTN.HtnBuild.PendingScripts";
        internal const string FinishedKey = "UniHTN.HtnBuild.CompileFinished";

        private static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const",
            "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern",
            "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface",
            "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override",
            "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
            "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof",
            "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while"
        };

        /// <summary>
        /// 把全部 *.htn.json 里的 WorldKey 写入 WorldKeys.json。类型、备注或大小写冲突时失败，且不修改文件。
        /// </summary>
        public static bool TryApplyWorldKeys(out string report)
        {
            WorldKeyEditor.Instance.Load();
            return HtnWorldKeyApply.TryApply(out report);
        }

        /// <summary>
        /// 按磁盘上的 WorldKeys.json 导出 WorldKeys.g.cs。*.htn.json 与现有定义冲突时失败，不写 cs 文件。
        /// </summary>
        public static bool TryExportWorldKeys(out string report)
        {
            WorldKeyEditor.Instance.Load();
            return ExportLoadedWorldKeys(out report);
        }

        /// <summary>
        /// 导出当前内存中的 WorldKey。冲突时失败，不写 cs 文件。
        /// </summary>
        public static bool ExportLoadedWorldKeys(out string report)
        {
            if (HtnPaths.ListHtnDocuments().Length > 0 && !HtnWorldKeyApply.TryValidate(out report))
            {
                return false;
            }

            WorldKeyEditor editor = WorldKeyEditor.Instance;
            if (!editor.TryExport(out string error))
            {
                report = error;
                return false;
            }

            editor.Save();
            WorldKeyLookup.Invalidate();
            report = "已导出 " + editor.ExportPath;
            return true;
        }

        /// <summary>
        /// 从一份 *.htn.json 生成 Domain 资产。原子任务或 Sensor 还没有同名脚本时，先写入 Assets/Scripts。
        /// 新脚本要等编译结束后再调用一次本方法。报告以 <see cref="WaitCompilePrefix"/> 开头时表示正在等待编译。
        /// </summary>
        public static bool TryGenerateDomain(string htnJsonPath, out string report)
        {
            report = null;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                report = WaitCompilePrefix + "Unity 正在编译，完成后再调用 TryGenerateDomain。";
                return false;
            }

            if (!HtnDocumentIO.TryLoad(htnJsonPath, out HtnDocument document, out string error))
            {
                report = error;
                return false;
            }

            var created = new List<ScriptDraft>();
            var blocked = new List<string>();
            var waiting = new List<string>();
            HtnPrimitiveDef[] primitives = document.primitives ?? Array.Empty<HtnPrimitiveDef>();
            for (int i = 0; i < primitives.Length; i++)
            {
                Consider(primitives[i].name, primitives[i].summary, typeof(PrimitiveTask), primitive: true, created, blocked, waiting);
            }

            HtnSensorDef[] sensors = document.sensors ?? Array.Empty<HtnSensorDef>();
            for (int i = 0; i < sensors.Length; i++)
            {
                Consider(sensors[i].name, sensors[i].summary, typeof(Sensor), primitive: false, created, blocked, waiting);
            }

            if (blocked.Count > 0)
            {
                report = string.Join("\n", blocked);
                return false;
            }

            if (created.Count > 0)
            {
                if (!EnsureScriptFolder(out report))
                {
                    return false;
                }

                var paths = new List<string>();
                for (int i = 0; i < created.Count; i++)
                {
                    File.WriteAllText(Absolute(created[i].RelativePath), created[i].Source, new UTF8Encoding(false));
                    paths.Add(created[i].RelativePath);
                }

                RememberPending(paths);
                ScheduleRefresh();
                report = WaitCompilePrefix + "已生成 " + string.Join(", ", paths) + "。编译完成后再调用 TryGenerateDomain。";
                return false;
            }

            if (waiting.Count > 0)
            {
                ScheduleRefresh();
                report = WaitCompilePrefix + "等待编译：" + string.Join(", ", waiting) + "。编译完成后再调用 TryGenerateDomain。";
                return false;
            }

            SessionState.SetString(PendingKey, string.Empty);
            SessionState.SetBool(FinishedKey, false);
            if (!HtnDomainTransfer.TryImport(htnJsonPath, out Domain domain, out error))
            {
                report = error;
                return false;
            }

            report = "已生成 Domain：" + AssetDatabase.GetAssetPath(domain);
            return true;
        }

        private static void Consider(
            string name,
            string summary,
            Type baseType,
            bool primitive,
            List<ScriptDraft> created,
            List<string> blocked,
            List<string> waiting)
        {
            name = name?.Trim() ?? string.Empty;
            if (!IsIdentifier(name) || Keywords.Contains(name))
            {
                blocked.Add((string.IsNullOrEmpty(name) ? "空名称" : name) + " 不能作为类名。");
                return;
            }

            for (int i = 0; i < created.Count; i++)
            {
                if (created[i].ClassName == name)
                {
                    blocked.Add(name + " 重复定义，无法生成脚本。");
                    return;
                }
            }

            var errors = new List<string>();
            Type type = HtnDomainTransfer.FindConcreteType(baseType, name, errors);
            if (type != null)
            {
                return;
            }

            string foundError = errors.Count > 0 ? errors[0] : string.Empty;
            if (foundError.StartsWith("类名 ", StringComparison.Ordinal))
            {
                blocked.Add(foundError);
                return;
            }

            string relative = ScriptRoot + "/" + name + ".cs";
            if (File.Exists(Absolute(relative)))
            {
                if (IsPending(relative) && !SessionState.GetBool(FinishedKey, false))
                {
                    waiting.Add(relative);
                }
                else
                {
                    blocked.Add(relative + " 已存在，但没有编译出名为 " + name + " 的 " + baseType.Name + "。");
                }

                return;
            }

            created.Add(new ScriptDraft
            {
                ClassName = name,
                RelativePath = relative,
                Source = primitive ? BuildPrimitive(name, summary) : BuildSensor(name, summary)
            });
        }

        private static string BuildPrimitive(string name, string summary)
        {
            var sb = new StringBuilder();
            sb.AppendLine("using UniHTN;");
            sb.AppendLine();
            AppendSummary(sb, summary);
            sb.Append("public class ").Append(name).AppendLine(" : PrimitiveTask");
            sb.AppendLine("{");
            sb.AppendLine("    protected override ETaskExecuteStatus OnExecute(PlanAgent agent)");
            sb.AppendLine("    {");
            sb.AppendLine("        throw new System.NotImplementedException();");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static string BuildSensor(string name, string summary)
        {
            var sb = new StringBuilder();
            sb.AppendLine("using UniHTN;");
            sb.AppendLine();
            AppendSummary(sb, summary);
            sb.Append("public class ").Append(name).AppendLine(" : Sensor");
            sb.AppendLine("{");
            sb.AppendLine("    protected override void OnUpdateWorldState(in SensorAgent agent)");
            sb.AppendLine("    {");
            sb.AppendLine("        throw new System.NotImplementedException();");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static void AppendSummary(StringBuilder sb, string summary)
        {
            if (string.IsNullOrWhiteSpace(summary))
            {
                return;
            }

            string[] lines = summary.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            sb.AppendLine("/// <summary>");
            for (int i = 0; i < lines.Length; i++)
            {
                sb.Append("/// ");
                sb.AppendLine(EscapeXml(lines[i]));
            }

            sb.AppendLine("/// </summary>");
        }

        private static string EscapeXml(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        private static bool EnsureScriptFolder(out string error)
        {
            error = null;
            if (AssetDatabase.IsValidFolder(ScriptRoot))
            {
                return true;
            }

            if (string.IsNullOrEmpty(AssetDatabase.CreateFolder("Assets", "Scripts"))
                && !Directory.Exists(Absolute(ScriptRoot)))
            {
                error = "无法创建 Assets/Scripts。";
                return false;
            }

            return true;
        }

        private static string Absolute(string relativePath)
        {
            string root = Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static void RememberPending(List<string> paths)
        {
            var all = new List<string>();
            string raw = SessionState.GetString(PendingKey, string.Empty);
            if (!string.IsNullOrEmpty(raw))
            {
                string[] lines = raw.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    if (!string.IsNullOrEmpty(lines[i]))
                    {
                        all.Add(lines[i]);
                    }
                }
            }

            for (int i = 0; i < paths.Count; i++)
            {
                bool exists = false;
                for (int n = 0; n < all.Count; n++)
                {
                    if (string.Equals(all[n], paths[i], StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }

                if (!exists)
                {
                    all.Add(paths[i]);
                }
            }

            SessionState.SetString(PendingKey, string.Join("\n", all));
            SessionState.SetBool(FinishedKey, false);
        }

        private static void ScheduleRefresh()
        {
            EditorApplication.delayCall -= RefreshScripts;
            EditorApplication.delayCall += RefreshScripts;
        }

        private static bool IsPending(string relativePath)
        {
            string raw = SessionState.GetString(PendingKey, string.Empty);
            if (string.IsNullOrEmpty(raw))
            {
                return false;
            }

            string[] lines = raw.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (string.Equals(lines[i], relativePath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static void RefreshScripts()
        {
            AssetDatabase.Refresh();
            CompilationPipeline.RequestScriptCompilation();
        }

        private static bool IsIdentifier(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            if (!char.IsLetter(name[0]) && name[0] != '_')
            {
                return false;
            }

            for (int i = 1; i < name.Length; i++)
            {
                if (!char.IsLetterOrDigit(name[i]) && name[i] != '_')
                {
                    return false;
                }
            }

            return true;
        }

        private sealed class ScriptDraft
        {
            public string ClassName;
            public string RelativePath;
            public string Source;
        }
    }

    [InitializeOnLoad]
    internal static class HtnBuildCompileWatch
    {
        static HtnBuildCompileWatch()
        {
            CompilationPipeline.compilationFinished -= OnFinished;
            CompilationPipeline.compilationFinished += OnFinished;
        }

        private static void OnFinished(object context)
        {
            if (!string.IsNullOrEmpty(SessionState.GetString(HtnBuild.PendingKey, string.Empty)))
            {
                SessionState.SetBool(HtnBuild.FinishedKey, true);
            }
        }
    }
}
