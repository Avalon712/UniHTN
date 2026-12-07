using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// 持久化 Domain GraphView 视口与节点位置/尺寸/折叠，文件与 WorldKeys.json 同目录。
    /// </summary>
    internal static class DomainGraphLayoutStore
    {
        [Serializable]
        private sealed class LayoutFile
        {
            public DomainEntry[] domains = Array.Empty<DomainEntry>();
        }

        [Serializable]
        private sealed class DomainEntry
        {
            public string assetPath = string.Empty;
            public float viewX;
            public float viewY;
            public float scale = 1f;
            public NodeEntry[] nodes = Array.Empty<NodeEntry>();
        }

        [Serializable]
        private sealed class NodeEntry
        {
            public string id = string.Empty;
            public float x;
            public float y;
            public float w;
            public float h;
            public bool expanded = true;
        }

        public readonly struct NodeLayout
        {
            public readonly Rect Rect;
            public readonly bool Expanded;

            public NodeLayout(Rect rect, bool expanded)
            {
                Rect = rect;
                Expanded = expanded;
            }
        }

        public static string JsonPath
        {
            get
            {
                string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
                return Path.Combine(projectRoot, "HTN", "DomainGraphLayouts.json");
            }
        }

        public static bool TryLoad(
            string domainAssetPath,
            out Vector2 viewPosition,
            out float scale,
            out Dictionary<string, NodeLayout> nodeLayouts)
        {
            viewPosition = Vector2.zero;
            scale = 1f;
            nodeLayouts = new Dictionary<string, NodeLayout>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(domainAssetPath))
            {
                return false;
            }

            LayoutFile file = ReadFile();
            DomainEntry entry = FindEntry(file, domainAssetPath);
            if (entry == null)
            {
                return false;
            }

            viewPosition = new Vector2(entry.viewX, entry.viewY);
            scale = entry.scale > 0.01f ? entry.scale : 1f;
            if (entry.nodes != null)
            {
                for (int i = 0; i < entry.nodes.Length; i++)
                {
                    NodeEntry node = entry.nodes[i];
                    if (node == null || string.IsNullOrEmpty(node.id))
                    {
                        continue;
                    }

                    float w = node.w > 1f ? node.w : 0f;
                    float h = node.h > 1f ? node.h : 0f;
                    nodeLayouts[node.id] = new NodeLayout(new Rect(node.x, node.y, w, h), node.expanded);
                }
            }

            return true;
        }

        public static void Save(
            string domainAssetPath,
            Vector2 viewPosition,
            float scale,
            IReadOnlyDictionary<string, NodeLayout> nodeLayouts)
        {
            if (string.IsNullOrEmpty(domainAssetPath))
            {
                return;
            }

            LayoutFile file = ReadFile();
            var list = new List<DomainEntry>();
            if (file.domains != null)
            {
                for (int i = 0; i < file.domains.Length; i++)
                {
                    DomainEntry existing = file.domains[i];
                    if (existing == null || string.IsNullOrEmpty(existing.assetPath))
                    {
                        continue;
                    }

                    if (!string.Equals(existing.assetPath, domainAssetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        list.Add(existing);
                    }
                }
            }

            var nodes = new List<NodeEntry>();
            if (nodeLayouts != null)
            {
                foreach (KeyValuePair<string, NodeLayout> kv in nodeLayouts)
                {
                    if (string.IsNullOrEmpty(kv.Key))
                    {
                        continue;
                    }

                    nodes.Add(new NodeEntry
                    {
                        id = kv.Key,
                        x = kv.Value.Rect.x,
                        y = kv.Value.Rect.y,
                        w = kv.Value.Rect.width,
                        h = kv.Value.Rect.height,
                        expanded = kv.Value.Expanded
                    });
                }
            }

            list.Add(new DomainEntry
            {
                assetPath = domainAssetPath.Replace('\\', '/'),
                viewX = viewPosition.x,
                viewY = viewPosition.y,
                scale = scale > 0.01f ? scale : 1f,
                nodes = nodes.ToArray()
            });

            file.domains = list.ToArray();
            WriteFile(file);
        }

        public static string StableNodeId(HtnGraphNode node)
        {
            if (node == null)
            {
                return null;
            }

            switch (node)
            {
                case CompoundTaskNode compound:
                    return StableAssetId(compound.Task);
                case PrimitiveTaskNode primitive:
                    // Method 链上的引用节点：按槽位存布局，同一资产可有多份位置
                    if (primitive.IsMethodUsage)
                    {
                        string owner = StableAssetId(primitive.UsageOwner);
                        return string.IsNullOrEmpty(owner)
                            ? null
                            : $"{owner}:method:{primitive.UsageMethodIndex}:task:{primitive.UsageSlot}";
                    }

                    return StableAssetId(primitive.Task);
                case MethodNode method:
                {
                    string owner = StableAssetId(method.Owner);
                    return string.IsNullOrEmpty(owner) ? null : $"{owner}:method:{method.MethodIndex}";
                }
                default:
                    return node.NodeId;
            }
        }

        public static string StableAssetId(UnityEngine.Object obj)
        {
            if (obj == null)
            {
                return null;
            }

            if (AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj, out string guid, out long localId))
            {
                return $"asset:{guid}:{localId}";
            }

            string path = AssetDatabase.GetAssetPath(obj);
            return string.IsNullOrEmpty(path) ? null : $"path:{path.Replace('\\', '/')}:{obj.name}";
        }

        private static DomainEntry FindEntry(LayoutFile file, string domainAssetPath)
        {
            if (file?.domains == null)
            {
                return null;
            }

            string normalized = domainAssetPath.Replace('\\', '/');
            for (int i = 0; i < file.domains.Length; i++)
            {
                DomainEntry entry = file.domains[i];
                if (entry != null
                    && string.Equals(entry.assetPath, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }
            }

            return null;
        }

        private static LayoutFile ReadFile()
        {
            string path = JsonPath;
            if (!File.Exists(path))
            {
                return new LayoutFile();
            }

            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                LayoutFile loaded = JsonUtility.FromJson<LayoutFile>(json);
                return loaded ?? new LayoutFile();
            }
            catch
            {
                return new LayoutFile();
            }
        }

        private static void WriteFile(LayoutFile file)
        {
            string path = JsonPath;
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = JsonUtility.ToJson(file, true);
            File.WriteAllText(path, json, Encoding.UTF8);
        }
    }
}
