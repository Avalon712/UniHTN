using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UniHTN.Attributes;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// WorldKey 数据管理：JSON 持久化、CRUD、引用扫描、类型兼容、导出 WorldKeys.g.cs。
    /// 进程内单例，Domain / Generator / Drawer 共用同一份内存数据。
    /// </summary>
    public sealed class WorldKeyEditor
    {
        public const int MaxTagCount = (1 << 6) - 1;      // 63
        public const int MaxKeysPerTag = (1 << 10) - 1;   // 1023
        public const string DefaultExportPath = "Assets/Scripts/WorldKeys.g.cs";
        public const string DefaultNamespace = "Game";

        private static readonly Regex IdentifierRegex = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);
        private static WorldKeyEditor _instance;

        private WorldKeyDatabase _database = new WorldKeyDatabase();
        private Dictionary<uint, int> _referenceCache;
        private bool _referenceCacheDirty = true;
        private string _loadedJson;

        public static WorldKeyEditor Instance => _instance ??= new WorldKeyEditor();

        private WorldKeyEditor()
        {
        }

        public string ExportPath
        {
            get => string.IsNullOrEmpty(_database.exportPath) ? DefaultExportPath : _database.exportPath;
            set => _database.exportPath = string.IsNullOrEmpty(value) ? DefaultExportPath : value.Replace('\\', '/');
        }

        public string ExportNamespace
        {
            get => string.IsNullOrWhiteSpace(_database.exportNamespace) ? DefaultNamespace : _database.exportNamespace.Trim();
            set
            {
                string ns = string.IsNullOrWhiteSpace(value) ? DefaultNamespace : value.Trim();
                _database.exportNamespace = ns;
            }
        }

        public IReadOnlyList<TagDefinition> Tags => _database.Tags;

        public static string JsonPath => HtnPaths.WorldKeysJson;

        public static uint Pack(int tag, int index, EDataType dataType)
        {
            return ((uint)(tag & 0x3F) << 18) | ((uint)(index & 0x3FF) << 8) | (byte)dataType;
        }

        public static int UnpackTag(uint key) => (int)((key >> 18) & 0x3F);

        public static int UnpackIndex(uint key) => (int)((key >> 8) & 0x3FF);

        public static EDataType UnpackType(uint key) => (EDataType)(key & 0xFF);

        /// <summary>引用缓存是否可直接用于绘制（脏时 GetReferenceCount 会返回 0）。</summary>
        public bool IsReferenceCacheReady => !_referenceCacheDirty && _referenceCache != null;

        public void Load()
        {
            string path = JsonPath;
            if (!File.Exists(path))
            {
                bool hadContent = !string.IsNullOrEmpty(_loadedJson) || (_database.tags != null && _database.tags.Length > 0);
                _database = new WorldKeyDatabase
                {
                    exportPath = DefaultExportPath,
                    exportNamespace = DefaultNamespace,
                    tags = Array.Empty<TagDefinition>()
                };
                _loadedJson = null;
                if (hadContent)
                {
                    InvalidateReferenceCache();
                }

                return;
            }

            string json = File.ReadAllText(path, Encoding.UTF8);
            // 内容未变则保留引用缓存，避免无意义标脏
            if (string.Equals(json, _loadedJson, StringComparison.Ordinal))
            {
                return;
            }

            _loadedJson = json;
            WorldKeyDatabase loaded = JsonUtility.FromJson<WorldKeyDatabase>(json);
            _database = loaded ?? new WorldKeyDatabase();
            if (_database.tags == null)
            {
                _database.tags = Array.Empty<TagDefinition>();
            }

            if (string.IsNullOrEmpty(_database.exportPath))
            {
                _database.exportPath = DefaultExportPath;
            }

            if (string.IsNullOrWhiteSpace(_database.exportNamespace))
            {
                _database.exportNamespace = DefaultNamespace;
            }

            for (int i = 0; i < _database.tags.Length; i++)
            {
                if (_database.tags[i].keys == null)
                {
                    _database.tags[i].keys = Array.Empty<KeyDefinition>();
                }
            }

            InvalidateReferenceCache();
        }

        public void Save()
        {
            string path = JsonPath;
            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string json = JsonUtility.ToJson(_database, true);
            File.WriteAllText(path, json, Encoding.UTF8);
            _loadedJson = json;
        }

        public bool TryAddTag(string name, out string error)
        {
            error = null;
            if (!ValidateIdentifier(name, out error))
            {
                return false;
            }

            if (_database.Tags.Count >= MaxTagCount)
            {
                error = $"Tag 数量已达上限 {MaxTagCount}。";
                return false;
            }

            if (FindTagByName(name) != null)
            {
                error = $"Tag 名称 \"{name}\" 已存在。";
                return false;
            }

            int tagId = AllocateTagId();
            if (tagId < 0)
            {
                error = "没有可用的 Tag Id。";
                return false;
            }

            var list = new List<TagDefinition>(_database.Tags)
            {
                new TagDefinition
                {
                    id = tagId,
                    name = name,
                    keys = Array.Empty<KeyDefinition>()
                }
            };
            _database.tags = list.ToArray();
            return true;
        }

        public bool TryRenameTag(int tagId, string newName, out string error)
        {
            error = null;
            if (!ValidateIdentifier(newName, out error))
            {
                return false;
            }

            TagDefinition tag = FindTagById(tagId);
            if (tag == null)
            {
                error = $"找不到 Tag Id={tagId}。";
                return false;
            }

            TagDefinition conflict = FindTagByName(newName);
            if (conflict != null && conflict.id != tagId)
            {
                error = $"Tag 名称 \"{newName}\" 已存在。";
                return false;
            }

            tag.name = newName;
            return true;
        }

        public bool TryRemoveTag(int tagId, out string error)
        {
            error = null;
            TagDefinition tag = FindTagById(tagId);
            if (tag == null)
            {
                error = $"找不到 Tag Id={tagId}。";
                return false;
            }

            EnsureReferenceCache();
            KeyDefinition[] tagKeys = tag.keys ?? Array.Empty<KeyDefinition>();
            for (int i = 0; i < tagKeys.Length; i++)
            {
                uint packed = Pack(tag.id, tagKeys[i].index, tagKeys[i].DataType);
                if (GetReferenceCount(packed) > 0)
                {
                    error = $"Tag \"{tag.name}\" 中仍有被引用的 WorldKey，无法删除。";
                    return false;
                }
            }

            var list = new List<TagDefinition>(_database.Tags);
            list.RemoveAll(t => t.id == tagId);
            _database.tags = list.ToArray();
            return true;
        }

        public bool TryAddWorldKey(int tagId, string name, EDataType dataType, out string error)
        {
            error = null;
            if (!ValidateIdentifier(name, out error))
            {
                return false;
            }

            TagDefinition tag = FindTagById(tagId);
            if (tag == null)
            {
                error = $"找不到 Tag Id={tagId}。";
                return false;
            }

            if (tag.keys == null)
            {
                tag.keys = Array.Empty<KeyDefinition>();
            }

            if (tag.keys.Length >= MaxKeysPerTag)
            {
                error = $"每个 Tag 最多定义 {MaxKeysPerTag} 个 WorldKey。";
                return false;
            }

            if (FindKeyByName(tag, name) != null)
            {
                error = $"WorldKey 名称 \"{name}\" 在 Tag \"{tag.name}\" 中已存在。";
                return false;
            }

            int index = AllocateKeyIndex(tag);
            if (index < 0)
            {
                error = "没有可用的 WorldKey Index。";
                return false;
            }

            var keys = new List<KeyDefinition>(tag.keys)
            {
                new KeyDefinition
                {
                    index = index,
                    name = name,
                    dataType = dataType.ToString()
                }
            };
            keys.Sort((a, b) => a.index.CompareTo(b.index));
            tag.keys = keys.ToArray();
            InvalidateReferenceCache();
            return true;
        }

        public bool TryRenameWorldKey(int tagId, int index, string newName, out string error)
        {
            error = null;
            if (!ValidateIdentifier(newName, out error))
            {
                return false;
            }

            TagDefinition tag = FindTagById(tagId);
            if (tag == null)
            {
                error = $"找不到 Tag Id={tagId}。";
                return false;
            }

            KeyDefinition key = FindKeyByIndex(tag, index);
            if (key == null)
            {
                error = $"找不到 Index={index} 的 WorldKey。";
                return false;
            }

            KeyDefinition conflict = FindKeyByName(tag, newName);
            if (conflict != null && conflict.index != index)
            {
                error = $"WorldKey 名称 \"{newName}\" 在 Tag \"{tag.name}\" 中已存在。";
                return false;
            }

            key.name = newName;
            return true;
        }

        public bool TryChangeDataType(int tagId, int index, EDataType newType, out string error)
        {
            error = null;
            TagDefinition tag = FindTagById(tagId);
            if (tag == null)
            {
                error = $"找不到 Tag Id={tagId}。";
                return false;
            }

            KeyDefinition key = FindKeyByIndex(tag, index);
            if (key == null)
            {
                error = $"找不到 Index={index} 的 WorldKey。";
                return false;
            }

            EDataType oldType = key.DataType;
            if (oldType == newType)
            {
                return true;
            }

            uint oldPacked = Pack(tag.id, key.index, oldType);
            EnsureReferenceCache();
            int refs = GetReferenceCount(oldPacked);
            if (refs > 0 && !IsCompatibleTypeChange(oldType, newType))
            {
                error = $"类型 {oldType} 不能改为 {newType}（存在 {refs} 处引用）。";
                return false;
            }

            uint newPacked = Pack(tag.id, key.index, newType);
            key.dataType = newType.ToString();

            if (refs > 0 && oldPacked != newPacked)
            {
                RewriteReferences(oldPacked, newPacked);
            }

            InvalidateReferenceCache();
            return true;
        }

        public bool TryRemoveWorldKey(int tagId, int index, out string error)
        {
            error = null;
            TagDefinition tag = FindTagById(tagId);
            if (tag == null)
            {
                error = $"找不到 Tag Id={tagId}。";
                return false;
            }

            KeyDefinition key = FindKeyByIndex(tag, index);
            if (key == null)
            {
                error = $"找不到 Index={index} 的 WorldKey。";
                return false;
            }

            uint packed = Pack(tag.id, key.index, key.DataType);
            EnsureReferenceCache();
            int refs = GetReferenceCount(packed);
            if (refs > 0)
            {
                error = $"WorldKey \"{key.name}\" 仍有 {refs} 处引用，无法删除。";
                return false;
            }

            var keys = new List<KeyDefinition>(tag.keys);
            keys.RemoveAll(k => k.index == index);
            tag.keys = keys.ToArray();
            InvalidateReferenceCache();
            return true;
        }

        public bool IsReferenced(int tagId, int index)
        {
            EnsureReferenceCache();
            TagDefinition tag = FindTagById(tagId);
            if (tag == null)
            {
                return false;
            }

            KeyDefinition key = FindKeyByIndex(tag, index);
            if (key == null)
            {
                return false;
            }

            return GetReferenceCount(Pack(tag.id, key.index, key.DataType)) > 0;
        }

        public int GetReferenceCount(int tagId, int index)
        {
            TagDefinition tag = FindTagById(tagId);
            if (tag == null)
            {
                return 0;
            }

            KeyDefinition key = FindKeyByIndex(tag, index);
            if (key == null)
            {
                return 0;
            }

            // 绘制阶段不强制全量扫描，避免 OnGUI 中触发 SerializedProperty / 场景对象错误
            if (_referenceCacheDirty || _referenceCache == null)
            {
                return 0;
            }

            return GetReferenceCount(Pack(tag.id, key.index, key.DataType));
        }

        public bool CanChangeType(EDataType from, EDataType to, bool hasReferences)
        {
            if (from == to)
            {
                return true;
            }

            if (!hasReferences)
            {
                return true;
            }

            return IsCompatibleTypeChange(from, to);
        }

        public static bool IsCompatibleTypeChange(EDataType from, EDataType to)
        {
            if (from == to)
            {
                return true;
            }

            if (from == EDataType.Bool || to == EDataType.Bool)
            {
                return false;
            }

            // Float 只能保持 Float，或作为整数拓宽的终点（低→高）
            if (from == EDataType.Float)
            {
                return false;
            }

            if (to == EDataType.Float)
            {
                return IsIntegerType(from);
            }

            int fromRank = GetWidenRank(from);
            int toRank = GetWidenRank(to);
            if (fromRank < 0 || toRank < 0)
            {
                return false;
            }

            // 有符号 / 无符号互斥，仅允许同族低精度 → 高精度
            return GetSignedness(from) == GetSignedness(to) && toRank >= fromRank;
        }

        public bool TryExport(out string error)
        {
            error = null;
            string exportPath = ExportPath;
            if (string.IsNullOrEmpty(exportPath))
            {
                error = "导出路径为空。";
                return false;
            }

            if (!exportPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)
                && !exportPath.StartsWith("Assets\\", StringComparison.OrdinalIgnoreCase))
            {
                error = "导出路径必须位于 Assets 目录下。";
                return false;
            }

            if (!ValidateNamespace(ExportNamespace, out error))
            {
                return false;
            }

            string absolute = Path.GetFullPath(Path.Combine(Directory.GetParent(Application.dataPath)!.FullName, exportPath));
            string directory = Path.GetDirectoryName(absolute);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string source = GenerateSource();
            File.WriteAllText(absolute, source, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            AssetDatabase.Refresh();
            return true;
        }

        public string GenerateSource()
        {
            string ns = ExportNamespace;
            if (!ValidateNamespace(ns, out _))
            {
                ns = DefaultNamespace;
            }

            var sb = new StringBuilder(2048);
            sb.AppendLine("// <auto-generated>");
            sb.AppendLine("// Generated by UniHTN WorldKeysGenerator. Do not edit manually.");
            sb.AppendLine("// </auto-generated>");
            sb.AppendLine();
            sb.Append("namespace ");
            sb.AppendLine(ns);
            sb.AppendLine("{");
            sb.AppendLine("    public static class WorldKeys");
            sb.AppendLine("    {");

            List<TagDefinition> tags = new List<TagDefinition>(_database.Tags);
            tags.Sort((a, b) => a.id.CompareTo(b.id));

            for (int t = 0; t < tags.Count; t++)
            {
                TagDefinition tag = tags[t];
                if (t > 0)
                {
                    sb.AppendLine();
                }

                sb.Append("        public enum ");
                sb.Append(tag.name);
                sb.AppendLine(" : uint");
                sb.AppendLine("        {");

                List<KeyDefinition> keys = new List<KeyDefinition>(tag.keys ?? Array.Empty<KeyDefinition>());
                keys.Sort((a, b) => a.index.CompareTo(b.index));

                for (int k = 0; k < keys.Count; k++)
                {
                    KeyDefinition key = keys[k];
                    AppendXmlSummary(sb, key.comment, "            ");
                    uint packed = Pack(tag.id, key.index, key.DataType);
                    sb.Append("            ");
                    sb.Append(key.name);
                    sb.Append(" = 0x");
                    sb.Append(packed.ToString("X6"));
                    sb.Append("u");
                    if (k < keys.Count - 1)
                    {
                        sb.Append(',');
                    }

                    sb.AppendLine();
                }

                sb.AppendLine("        }");
            }

            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static void AppendXmlSummary(StringBuilder sb, string comment, string indent)
        {
            if (string.IsNullOrWhiteSpace(comment))
            {
                return;
            }

            string[] lines = comment.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            sb.Append(indent);
            sb.AppendLine("/// <summary>");
            for (int i = 0; i < lines.Length; i++)
            {
                sb.Append(indent);
                sb.Append("/// ");
                sb.AppendLine(EscapeXml(lines[i]));
            }

            sb.Append(indent);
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

        public TagDefinition FindTagById(int tagId)
        {
            for (int i = 0; i < _database.Tags.Count; i++)
            {
                if (_database.Tags[i].id == tagId)
                {
                    return _database.Tags[i];
                }
            }

            return null;
        }

        public void InvalidateReferenceCache()
        {
            _referenceCacheDirty = true;
        }

        public void RefreshReferenceCache()
        {
            RebuildReferenceCache();
        }

        /// <summary>
        /// 查找指定 WorldKey 的全部引用（Condition / Effect / Sensor）。
        /// </summary>
        public List<WorldKeyReference> FindReferences(int tagId, int index)
        {
            TagDefinition tag = FindTagById(tagId);
            if (tag == null)
            {
                return new List<WorldKeyReference>();
            }

            KeyDefinition key = FindKeyByIndex(tag, index);
            if (key == null)
            {
                return new List<WorldKeyReference>();
            }

            return FindReferences(Pack(tag.id, key.index, key.DataType));
        }

        public List<WorldKeyReference> FindReferences(uint packedKey)
        {
            packedKey &= 0xFFFFFFu;
            var results = new List<WorldKeyReference>();
            ForEachWorldKeyHostAsset(asset => CollectReferencesInObject(asset, packedKey, results));
            results.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.KindLabel, b.KindLabel);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.HostType, b.HostType);
                if (c != 0) return c;
                return string.CompareOrdinal(a.AssetPath, b.AssetPath);
            });
            return results;
        }

        private void EnsureReferenceCache()
        {
            if (!_referenceCacheDirty && _referenceCache != null)
            {
                return;
            }

            RebuildReferenceCache();
        }

        private void RebuildReferenceCache()
        {
            _referenceCache = new Dictionary<uint, int>();
            ForEachWorldKeyHostAsset(CountReferencesInObject);
            _referenceCacheDirty = false;
        }

        /// <summary>
        /// 只遍历可能持有 WorldKey 的资产：Sensor、BaseTask（Primitive/Compound）。
        /// Domain 内 Task/Sensor 是子资源，必须 LoadAllAssetsAtPath，不能只用 MainAsset。
        /// </summary>
        private static void ForEachWorldKeyHostAsset(Action<UnityEngine.Object> action)
        {
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenObjects = new HashSet<int>();
            CollectAssetsByFilter("t:Sensor", seenPaths, seenObjects, action);
            CollectAssetsByFilter("t:BaseTask", seenPaths, seenObjects, action);
            // Domain 主资源本身不是 host，但子资源挂在其上；兜底扫一遍确保不漏
            CollectAssetsByFilter("t:Domain", seenPaths, seenObjects, action);
        }

        private static void CollectAssetsByFilter(
            string filter,
            HashSet<string> seenPaths,
            HashSet<int> seenObjects,
            Action<UnityEngine.Object> action)
        {
            string[] guids = AssetDatabase.FindAssets(filter, new[] { "Assets" });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrEmpty(path)
                    || !path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)
                    || !seenPaths.Add(path))
                {
                    continue;
                }

                UnityEngine.Object[] all = AssetDatabase.LoadAllAssetsAtPath(path);
                if (all == null)
                {
                    continue;
                }

                for (int j = 0; j < all.Length; j++)
                {
                    UnityEngine.Object asset = all[j];
                    if (asset == null || !IsWorldKeyHostAsset(asset) || !seenObjects.Add(asset.GetInstanceID()))
                    {
                        continue;
                    }

                    action(asset);
                }
            }
        }

        private static bool IsWorldKeyHostAsset(UnityEngine.Object asset)
        {
            return asset is Sensor || asset is BaseTask;
        }

        private void CountReferencesInObject(UnityEngine.Object asset)
        {
            VisitObjectProperties(asset, (property, so) => CollectFromProperty(property, so));
        }

        private void CollectReferencesInObject(UnityEngine.Object asset, uint targetKey, List<WorldKeyReference> results)
        {
            VisitObjectProperties(asset, (property, so) => CollectDetailedFromProperty(property, so, asset, targetKey, results));
        }

        private static void VisitObjectProperties(UnityEngine.Object asset, Action<SerializedProperty, SerializedObject> visitor)
        {
            SerializedObject so;
            try
            {
                so = new SerializedObject(asset);
            }
            catch
            {
                return;
            }

            SerializedProperty iterator = so.GetIterator();
            // enterChildren=true：进入 methods 等嵌套，才能看到 Condition / Effect 打包值
            bool enterChildren = true;
            while (iterator.Next(enterChildren))
            {
                visitor(iterator, so);

                // 已在 visitor 内完整处理的数组，不再下钻，避免重复计数
                bool handledArray = IsPackedKeyArray(so, iterator);
                enterChildren = !handledArray;
            }
        }

        private void CollectFromProperty(SerializedProperty property, SerializedObject so)
        {
            if (property.isArray && property.propertyType != SerializedPropertyType.String)
            {
                if (HasAttributeOnField(so, property, typeof(ListConditionAttribute))
                    || HasAttributeOnField(so, property, typeof(ListEffectAttribute)))
                {
                    for (int i = 0; i < property.arraySize; i++)
                    {
                        if (TryReadPackedKey(property.GetArrayElementAtIndex(i), out uint key))
                        {
                            AddReference(key);
                        }
                    }

                    return;
                }

                if (HasAttributeOnField(so, property, typeof(ListWorldKeyAttribute)))
                {
                    for (int i = 0; i < property.arraySize; i++)
                    {
                        SerializedProperty element = property.GetArrayElementAtIndex(i);
                        if (element.propertyType == SerializedPropertyType.Integer)
                        {
                            AddReference(UncheckedUInt(element.longValue));
                        }
                    }

                    return;
                }
            }

            if (property.name == "worldKey" && property.propertyType == SerializedPropertyType.Integer)
            {
                AddReference(UncheckedUInt(property.longValue));
            }
        }

        private static void CollectDetailedFromProperty(
            SerializedProperty property,
            SerializedObject so,
            UnityEngine.Object asset,
            uint targetKey,
            List<WorldKeyReference> results)
        {
            if (property.isArray && property.propertyType != SerializedPropertyType.String)
            {
                if (HasAttributeOnField(so, property, typeof(ListConditionAttribute))
                    || HasAttributeOnField(so, property, typeof(ListEffectAttribute)))
                {
                    WorldKeyRefKind kind = HasAttributeOnField(so, property, typeof(ListEffectAttribute))
                        ? WorldKeyRefKind.Effect
                        : WorldKeyRefKind.Condition;
                    for (int i = 0; i < property.arraySize; i++)
                    {
                        if (!TryReadPackedKey(property.GetArrayElementAtIndex(i), out uint key) || key != targetKey)
                        {
                            continue;
                        }

                        results.Add(CreateReference(
                            kind,
                            asset,
                            $"{property.propertyPath}[{i}]"));
                    }

                    return;
                }

                if (HasAttributeOnField(so, property, typeof(ListWorldKeyAttribute)))
                {
                    for (int i = 0; i < property.arraySize; i++)
                    {
                        SerializedProperty element = property.GetArrayElementAtIndex(i);
                        if (element.propertyType != SerializedPropertyType.Integer)
                        {
                            continue;
                        }

                        uint key = UncheckedUInt(element.longValue);
                        if (key != targetKey)
                        {
                            continue;
                        }

                        results.Add(CreateReference(
                            WorldKeyRefKind.Sensor,
                            asset,
                            $"{property.propertyPath}[{i}]"));
                    }

                    return;
                }
            }

            if (property.name == "worldKey" && property.propertyType == SerializedPropertyType.Integer)
            {
                uint key = UncheckedUInt(property.longValue);
                if (key != targetKey)
                {
                    return;
                }

                results.Add(CreateReference(WorldKeyRefKind.Effect, asset, property.propertyPath));
            }
        }

        private static WorldKeyReference CreateReference(WorldKeyRefKind kind, UnityEngine.Object asset, string propertyPath)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            return new WorldKeyReference
            {
                Kind = kind,
                HostType = ResolveHostType(asset),
                Asset = asset,
                AssetName = asset.name,
                AssetPath = path,
                PropertyPath = propertyPath
            };
        }

        private static string ResolveHostType(UnityEngine.Object asset)
        {
            if (asset is Sensor)
            {
                return "Sensor";
            }

            if (asset is BaseTask)
            {
                return "Task";
            }

            if (asset is Domain)
            {
                return "Domain";
            }

            return asset.GetType().Name;
        }

        private void RewriteReferences(uint oldKey, uint newKey)
        {
            ForEachWorldKeyHostAsset(asset => RewriteObject(asset, oldKey, newKey));
            AssetDatabase.SaveAssets();
            InvalidateReferenceCache();
        }

        private static bool RewriteObject(UnityEngine.Object asset, uint oldKey, uint newKey)
        {
            SerializedObject so;
            try
            {
                so = new SerializedObject(asset);
            }
            catch
            {
                return false;
            }

            SerializedProperty iterator = so.GetIterator();
            bool enterChildren = true;
            bool changed = false;
            while (iterator.Next(enterChildren))
            {
                if (RewriteProperty(iterator, so, oldKey, newKey))
                {
                    changed = true;
                }

                bool handledArray = IsPackedKeyArray(so, iterator);
                enterChildren = !handledArray;
            }

            if (changed)
            {
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(asset);
            }

            return changed;
        }

        private static bool RewriteProperty(SerializedProperty property, SerializedObject so, uint oldKey, uint newKey)
        {
            bool changed = false;
            if (property.isArray && property.propertyType != SerializedPropertyType.String)
            {
                if (HasAttributeOnField(so, property, typeof(ListConditionAttribute))
                    || HasAttributeOnField(so, property, typeof(ListEffectAttribute)))
                {
                    for (int i = 0; i < property.arraySize; i++)
                    {
                        SerializedProperty element = property.GetArrayElementAtIndex(i);
                        if (!TryReadPackedKey(element, out uint key) || key != oldKey)
                        {
                            continue;
                        }

                        ulong packed = ReadULong(element);
                        ulong rewritten = (packed & 0xFFFFFFFFFFUL) | ((ulong)newKey << 40);
                        WriteULong(element, rewritten);
                        changed = true;
                    }

                    return changed;
                }

                if (HasAttributeOnField(so, property, typeof(ListWorldKeyAttribute)))
                {
                    for (int i = 0; i < property.arraySize; i++)
                    {
                        SerializedProperty element = property.GetArrayElementAtIndex(i);
                        if (element.propertyType == SerializedPropertyType.Integer
                            && UncheckedUInt(element.longValue) == oldKey)
                        {
                            element.longValue = newKey;
                            changed = true;
                        }
                    }

                    return changed;
                }
            }

            if (property.name == "worldKey"
                && property.propertyType == SerializedPropertyType.Integer
                && UncheckedUInt(property.longValue) == oldKey)
            {
                property.longValue = newKey;
                changed = true;
            }

            return changed;
        }

        private void AddReference(uint key)
        {
            key &= 0xFFFFFFu;
            // 未赋值的 0 以及未在数据库中定义的值一律忽略
            if (!IsKnownPackedKey(key))
            {
                return;
            }

            _referenceCache.TryGetValue(key, out int count);
            _referenceCache[key] = count + 1;
        }

        private bool IsKnownPackedKey(uint key)
        {
            int tagId = UnpackTag(key);
            int index = UnpackIndex(key);
            EDataType type = UnpackType(key);
            TagDefinition tag = FindTagById(tagId);
            if (tag == null)
            {
                return false;
            }

            KeyDefinition def = FindKeyByIndex(tag, index);
            return def != null && def.DataType == type;
        }

        private int GetReferenceCount(uint packed)
        {
            if (_referenceCache != null && _referenceCache.TryGetValue(packed & 0xFFFFFFu, out int count))
            {
                return count;
            }

            return 0;
        }

        private static bool HasAttributeOnField(SerializedObject so, SerializedProperty property, Type attributeType)
        {
            FieldInfo field = ResolveField(so.targetObject.GetType(), property.propertyPath);
            return field != null && Attribute.IsDefined(field, attributeType);
        }

        /// <summary>
        /// 按 SerializedProperty 路径解析字段，支持 methods.Array.data[i].preconditions 这类嵌套。
        /// </summary>
        private static FieldInfo ResolveField(Type rootType, string propertyPath)
        {
            if (rootType == null || string.IsNullOrEmpty(propertyPath))
            {
                return null;
            }

            Type currentType = rootType;
            FieldInfo field = null;
            string[] segments = propertyPath.Split('.');
            for (int i = 0; i < segments.Length; i++)
            {
                string segment = segments[i];
                if (segment == "Array")
                {
                    continue;
                }

                if (segment.StartsWith("data[", StringComparison.Ordinal))
                {
                    if (field == null)
                    {
                        return null;
                    }

                    currentType = GetCollectionElementType(field.FieldType);
                    field = null;
                    if (currentType == null)
                    {
                        return null;
                    }

                    continue;
                }

                field = FindField(currentType, segment);
                if (field == null)
                {
                    return null;
                }

                currentType = field.FieldType;
            }

            return field;
        }

        private static FieldInfo FindField(Type type, string name)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            while (type != null)
            {
                FieldInfo field = type.GetField(name, flags);
                if (field != null)
                {
                    return field;
                }

                type = type.BaseType;
            }

            return null;
        }

        private static Type GetCollectionElementType(Type type)
        {
            if (type == null)
            {
                return null;
            }

            if (type.IsArray)
            {
                return type.GetElementType();
            }

            if (type.IsGenericType)
            {
                Type[] args = type.GetGenericArguments();
                if (args.Length == 1)
                {
                    return args[0];
                }
            }

            return null;
        }

        private static bool IsPackedKeyArray(SerializedObject so, SerializedProperty property)
        {
            return property.isArray
                && property.propertyType != SerializedPropertyType.String
                && (HasAttributeOnField(so, property, typeof(ListConditionAttribute))
                    || HasAttributeOnField(so, property, typeof(ListEffectAttribute))
                    || HasAttributeOnField(so, property, typeof(ListWorldKeyAttribute)));
        }

        private static bool TryReadPackedKey(SerializedProperty element, out uint key)
        {
            key = 0;
            if (element == null
                || (element.propertyType != SerializedPropertyType.Integer && !IsULongProperty(element)))
            {
                return false;
            }

            key = (uint)(ReadULong(element) >> 40) & 0xFFFFFFu;
            return true;
        }

        private static bool IsULongProperty(SerializedProperty property)
        {
            // Unity 把 ulong 显示为 Integer，type 仍可能是 Integer
            return property.type == "ulong" || property.propertyType == SerializedPropertyType.Integer;
        }

        private static ulong ReadULong(SerializedProperty property)
        {
            // SerializedProperty 对 ulong 使用 longValue 位模式
            return unchecked((ulong)property.longValue);
        }

        private static void WriteULong(SerializedProperty property, ulong value)
        {
            property.longValue = unchecked((long)value);
        }

        private static uint UncheckedUInt(long value) => unchecked((uint)value) & 0xFFFFFFu;

        private int AllocateTagId()
        {
            bool[] used = new bool[MaxTagCount];
            for (int i = 0; i < _database.Tags.Count; i++)
            {
                int id = _database.Tags[i].id;
                if (id >= 0 && id < MaxTagCount)
                {
                    used[id] = true;
                }
            }

            for (int i = 0; i < MaxTagCount; i++)
            {
                if (!used[i])
                {
                    return i;
                }
            }

            return -1;
        }

        private static int AllocateKeyIndex(TagDefinition tag)
        {
            bool[] used = new bool[MaxKeysPerTag];
            KeyDefinition[] keys = tag.keys ?? Array.Empty<KeyDefinition>();
            for (int i = 0; i < keys.Length; i++)
            {
                int index = keys[i].index;
                if (index >= 0 && index < MaxKeysPerTag)
                {
                    used[index] = true;
                }
            }

            for (int i = 0; i < MaxKeysPerTag; i++)
            {
                if (!used[i])
                {
                    return i;
                }
            }

            return -1;
        }

        private TagDefinition FindTagByName(string name)
        {
            for (int i = 0; i < _database.Tags.Count; i++)
            {
                if (string.Equals(_database.Tags[i].name, name, StringComparison.Ordinal))
                {
                    return _database.Tags[i];
                }
            }

            return null;
        }

        private static KeyDefinition FindKeyByName(TagDefinition tag, string name)
        {
            if (tag.keys == null)
            {
                return null;
            }

            for (int i = 0; i < tag.keys.Length; i++)
            {
                if (string.Equals(tag.keys[i].name, name, StringComparison.Ordinal))
                {
                    return tag.keys[i];
                }
            }

            return null;
        }

        private static KeyDefinition FindKeyByIndex(TagDefinition tag, int index)
        {
            if (tag.keys == null)
            {
                return null;
            }

            for (int i = 0; i < tag.keys.Length; i++)
            {
                if (tag.keys[i].index == index)
                {
                    return tag.keys[i];
                }
            }

            return null;
        }

        private static bool ValidateIdentifier(string name, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(name))
            {
                error = "名称不能为空。";
                return false;
            }

            if (!IdentifierRegex.IsMatch(name))
            {
                error = $"\"{name}\" 不是合法的 C# 标识符。";
                return false;
            }

            return true;
        }

        public static bool ValidateNamespace(string ns, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(ns))
            {
                error = "命名空间不能为空。";
                return false;
            }

            string[] parts = ns.Trim().Split('.');
            if (parts.Length == 0)
            {
                error = "命名空间不能为空。";
                return false;
            }

            for (int i = 0; i < parts.Length; i++)
            {
                if (!ValidateIdentifier(parts[i], out string partError))
                {
                    error = $"命名空间无效：{partError}";
                    return false;
                }
            }

            return true;
        }

        private static bool IsIntegerType(EDataType type)
        {
            switch (type)
            {
                case EDataType.Byte:
                case EDataType.UShort:
                case EDataType.UInt:
                case EDataType.Short:
                case EDataType.Int:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>有符号族 = 1，无符号族 = 2。</summary>
        private static int GetSignedness(EDataType type)
        {
            switch (type)
            {
                case EDataType.Byte:
                case EDataType.UShort:
                case EDataType.UInt:
                    return 2;
                case EDataType.Short:
                case EDataType.Int:
                    return 1;
                default:
                    return -1;
            }
        }

        private static int GetWidenRank(EDataType type)
        {
            switch (type)
            {
                case EDataType.Byte: return 0;
                case EDataType.UShort: return 1;
                case EDataType.UInt: return 2;
                case EDataType.Short: return 0;
                case EDataType.Int: return 1;
                case EDataType.Float: return 3;
                default: return -1;
            }
        }
    }

    public enum WorldKeyRefKind
    {
        Condition,
        Effect,
        Sensor
    }

    public sealed class WorldKeyReference
    {
        public WorldKeyRefKind Kind;
        public string HostType = string.Empty;
        public string AssetName = string.Empty;
        public string AssetPath = string.Empty;
        public string PropertyPath = string.Empty;
        public UnityEngine.Object Asset;

        /// <summary>
        /// Assets 下路径；Domain 子资产显示为 <c>Assets/.../Domain.asset/SubName</c>。
        /// </summary>
        public string DisplayAssetPath
        {
            get
            {
                if (string.IsNullOrEmpty(AssetPath))
                {
                    return AssetName ?? string.Empty;
                }

                if (Asset != null && AssetDatabase.IsMainAsset(Asset))
                {
                    return AssetPath;
                }

                if (!string.IsNullOrEmpty(AssetName))
                {
                    return $"{AssetPath}/{AssetName}";
                }

                return AssetPath;
            }
        }

        public string KindLabel
        {
            get
            {
                switch (Kind)
                {
                    case WorldKeyRefKind.Condition: return "Condition";
                    case WorldKeyRefKind.Effect: return "Effect";
                    case WorldKeyRefKind.Sensor: return "Sensor";
                    default: return Kind.ToString();
                }
            }
        }
    }

    [Serializable]
    public sealed class WorldKeyDatabase
    {
        public string exportPath = WorldKeyEditor.DefaultExportPath;
        public string exportNamespace = WorldKeyEditor.DefaultNamespace;
        public TagDefinition[] tags = Array.Empty<TagDefinition>();

        public IReadOnlyList<TagDefinition> Tags => tags ?? Array.Empty<TagDefinition>();
    }

    [Serializable]
    public sealed class TagDefinition
    {
        public int id;
        public string name = string.Empty;
        public KeyDefinition[] keys = Array.Empty<KeyDefinition>();
    }

    [Serializable]
    public sealed class KeyDefinition
    {
        public int index;
        public string name = string.Empty;
        public string dataType = nameof(EDataType.Int);
        public string comment = string.Empty;

        public EDataType DataType
        {
            get
            {
                if (Enum.TryParse(dataType, true, out EDataType parsed))
                {
                    return parsed;
                }

                return EDataType.Int;
            }
        }
    }
}
