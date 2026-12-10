using System;
using System.IO;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// 框架数据唯一根目录：项目根下的 <c>HTN/</c>（与 Assets 分离）。
    /// </summary>
    public static class HtnPaths
    {
        public const string FolderName = "HTN";

        public static string ProjectRoot
        {
            get
            {
                DirectoryInfo parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName.Replace('\\', '/') : Application.dataPath.Replace('\\', '/');
            }
        }

        /// <summary>绝对路径，例如 <c>D:/Proj/HTN</c>。</summary>
        public static string Folder
        {
            get
            {
                string folder = Path.Combine(ProjectRoot, FolderName).Replace('\\', '/');
                if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                return folder;
            }
        }

        public static string WorldKeysJson => Path.Combine(Folder, "WorldKeys.json").Replace('\\', '/');

        public static string EditorSettingsJson => Path.Combine(Folder, "EditorSettings.json").Replace('\\', '/');

        public static string DomainGraphLayoutsJson =>
            Path.Combine(Folder, "DomainGraphLayouts.json").Replace('\\', '/');

        /// <summary>规划快照导出目录，例如 <c>D:/Proj/HTN/Stats</c>。</summary>
        public static string StatsFolder
        {
            get
            {
                string folder = Path.Combine(Folder, "Stats").Replace('\\', '/');
                if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                return folder;
            }
        }

        /// <summary>项目 HTN 目录下的 <c>*.htn.json</c>，不含子目录。</summary>
        public static string[] ListHtnDocuments()
        {
            string folder = Folder;
            if (!Directory.Exists(folder))
            {
                return Array.Empty<string>();
            }

            string[] files = Directory.GetFiles(folder, "*.htn.json", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            return files;
        }

        /// <summary>相对项目展示用，例如 <c>HTN/WorldKeys.json</c>。</summary>
        public static string ToDisplayPath(string absolutePath)
        {
            if (string.IsNullOrEmpty(absolutePath))
            {
                return string.Empty;
            }

            absolutePath = absolutePath.Replace('\\', '/');
            string folder = Folder;
            if (absolutePath.StartsWith(folder, System.StringComparison.OrdinalIgnoreCase))
            {
                return FolderName + "/" + absolutePath.Substring(folder.Length).TrimStart('/');
            }

            if (absolutePath.StartsWith(ProjectRoot, System.StringComparison.OrdinalIgnoreCase))
            {
                return absolutePath.Substring(ProjectRoot.Length).TrimStart('/');
            }

            return absolutePath;
        }
    }
}
