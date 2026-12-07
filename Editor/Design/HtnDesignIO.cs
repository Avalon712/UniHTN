using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// 设计文档读写：与 WorldKeys.json 同目录（项目根下 HTN/）。
    /// </summary>
    public static class HtnDesignIO
    {
        /// <summary>与 <see cref="WorldKeyEditor.JsonPath"/> 同目录。</summary>
        public static string DesignFolder
        {
            get
            {
                string folder = Path.GetDirectoryName(WorldKeyEditor.JsonPath);
                if (string.IsNullOrEmpty(folder))
                {
                    string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
                    folder = Path.Combine(projectRoot, "HTN");
                }

                if (!Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                return folder.Replace('\\', '/');
            }
        }

        public static string MakeUniquePath(string domainName)
        {
            string safe = Sanitize(domainName);
            string path = $"{DesignFolder}/{safe}.htn.json";
            int i = 1;
            while (File.Exists(path))
            {
                path = $"{DesignFolder}/{safe}_{i}.htn.json";
                i++;
            }

            return path;
        }

        public static void Save(HtnDesignDocument doc, string absolutePath)
        {
            if (doc == null || string.IsNullOrEmpty(absolutePath))
            {
                return;
            }

            absolutePath = absolutePath.Replace('\\', '/');
            string dir = Path.GetDirectoryName(absolutePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            doc.Normalize();
            string json = JsonUtility.ToJson(doc, true);
            File.WriteAllText(absolutePath, json);
        }

        public static HtnDesignDocument Load(string absolutePath)
        {
            if (string.IsNullOrEmpty(absolutePath) || !File.Exists(absolutePath))
            {
                return null;
            }

            string json = File.ReadAllText(absolutePath);
            HtnDesignDocument doc = JsonUtility.FromJson<HtnDesignDocument>(json);
            doc?.Normalize();
            return doc;
        }

        public static string OpenFilePanel()
        {
            string abs = EditorUtility.OpenFilePanel("Open HTN Design", DesignFolder, "json");
            if (string.IsNullOrEmpty(abs))
            {
                return null;
            }

            return abs.Replace('\\', '/');
        }

        public static string DisplayPath(string absolutePath)
        {
            if (string.IsNullOrEmpty(absolutePath))
            {
                return "(unsaved)";
            }

            absolutePath = absolutePath.Replace('\\', '/');
            string folder = DesignFolder;
            if (absolutePath.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
            {
                return "HTN/" + absolutePath.Substring(folder.Length).TrimStart('/');
            }

            string project = Directory.GetParent(Application.dataPath)!.FullName.Replace('\\', '/');
            if (absolutePath.StartsWith(project, StringComparison.OrdinalIgnoreCase))
            {
                return absolutePath.Substring(project.Length).TrimStart('/');
            }

            return absolutePath;
        }

        private static string Sanitize(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "NewDesign";
            }

            foreach (char c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '_');
            }

            return name.Trim();
        }
    }
}
