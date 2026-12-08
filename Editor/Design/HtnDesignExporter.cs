using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// 将抽象设计文档导出为真实 Domain 资产，并安全合并 WorldKey。
    /// </summary>
    public static class HtnDesignExporter
    {
        public sealed class ExportResult
        {
            public Domain Domain;
            public string Message;
            public Dictionary<string, uint> KeyMap = new Dictionary<string, uint>(StringComparer.Ordinal);
        }

        public static ExportResult Export(HtnDesignDocument doc)
        {
            var result = new ExportResult();
            if (doc == null)
            {
                result.Message = "Document is null.";
                return result;
            }

            doc.Normalize();

            WorldKeyEditor wk = WorldKeyLookup.Editor;
            wk.Load();

            // 1) 合并 WorldKeys
            if (doc.worldKeyTags != null)
            {
                for (int t = 0; t < doc.worldKeyTags.Count; t++)
                {
                    HtnDesignTag tag = doc.worldKeyTags[t];
                    if (tag == null || string.IsNullOrWhiteSpace(tag.name))
                    {
                        continue;
                    }

                    // 优先按设计文档原始 Tag 名复用；没有则用合法标识符新建
                    TagDefinition existing = FindTagByName(wk, tag.name);
                    string tagName = existing != null ? existing.name : SanitizeIdentifier(tag.name, "Tag");
                    if (existing == null)
                    {
                        if (!wk.TryAddTag(tagName, out string tagErr))
                        {
                            result.Message = $"Add tag failed: {tagErr}";
                            return result;
                        }

                        existing = FindTagByName(wk, tagName);
                    }

                    if (existing == null || tag.keys == null)
                    {
                        continue;
                    }

                    for (int k = 0; k < tag.keys.Count; k++)
                    {
                        HtnDesignWorldKey key = tag.keys[k];
                        if (key == null || string.IsNullOrWhiteSpace(key.name))
                        {
                            continue;
                        }

                        string desiredName = SanitizeIdentifier(key.name, "Key");
                        string uniqueName = MakeUniqueKeyName(existing, desiredName);
                        if (!Enum.TryParse(key.dataType, true, out EDataType dataType))
                        {
                            dataType = EDataType.Int;
                        }

                        if (!wk.TryAddWorldKey(existing.id, uniqueName, dataType, out string keyErr))
                        {
                            result.Message = $"Add WorldKey failed: {keyErr}";
                            return result;
                        }

                        // TryAddWorldKey 原地改 TagDefinition.keys
                        KeyDefinition added = FindKeyByName(existing, uniqueName);
                        if (added != null)
                        {
                            uint packed = WorldKeyEditor.Pack(existing.id, added.index, dataType);
                            // 设计文档里的路径仍按原始 Tag.Key 映射
                            string designPath = $"{tag.name}.{key.name}";
                            result.KeyMap[designPath] = packed;
                            result.KeyMap[$"{tagName}.{uniqueName}"] = packed;
                        }
                    }
                }
            }

            wk.Save();
            WorldKeyLookup.Invalidate();

            // 2) 创建 Domain 与任务
            Domain domain = DomainAssetService.CreateDomain(doc.name);
            if (domain == null)
            {
                result.Message = "Create Domain failed.";
                return result;
            }

            // 清空默认 root，后面按文档重建
            CompoundTask defaultRoot = domain.root as CompoundTask;
            var idToTask = new Dictionary<string, BaseTask>(StringComparer.Ordinal);

            if (doc.primitives != null)
            {
                List<Type> types = DomainAssetService.GetConcretePrimitiveTaskTypes();
                Type primType = types.Count > 0 ? types[0] : null;
                if (primType == null)
                {
                    result.Message = "No concrete PrimitiveTask type in project.";
                    return result;
                }

                for (int i = 0; i < doc.primitives.Count; i++)
                {
                    HtnDesignPrimitive p = doc.primitives[i];
                    if (p == null || string.IsNullOrEmpty(p.id))
                    {
                        continue;
                    }

                    string primName = string.IsNullOrWhiteSpace(p.name) ? p.id : p.name;
                    PrimitiveTask task = DomainAssetService.CreatePrimitiveTask(
                        domain,
                        primName,
                        primType,
                        saveAssets: false);
                    task.preconditions = PackConditions(p.preconditions, result.KeyMap);
                    task.effects = PackEffects(p.effects, result.KeyMap);
                    idToTask[p.id] = task;
                    EditorUtility.SetDirty(task);
                }
            }

            if (doc.compounds != null)
            {
                for (int i = 0; i < doc.compounds.Count; i++)
                {
                    HtnDesignCompound c = doc.compounds[i];
                    if (c == null || string.IsNullOrEmpty(c.id))
                    {
                        continue;
                    }

                    CompoundTask compound;
                    if (defaultRoot != null && c.id == doc.rootId)
                    {
                        compound = defaultRoot;
                        string rootName = string.IsNullOrWhiteSpace(c.name) ? "Root" : c.name;
                        compound.name = DomainAssetService.MakeUniqueSubAssetName(
                            domain,
                            rootName,
                            exclude: compound);
                        EditorUtility.SetDirty(compound);
                    }
                    else
                    {
                        compound = DomainAssetService.CreateCompoundTask(
                            domain,
                            string.IsNullOrWhiteSpace(c.name) ? c.id : c.name,
                            saveAssets: false);
                    }

                    idToTask[c.id] = compound;
                }

                // 第二遍填 methods（此时 id 都已建好）
                for (int i = 0; i < doc.compounds.Count; i++)
                {
                    HtnDesignCompound c = doc.compounds[i];
                    if (c == null || !idToTask.TryGetValue(c.id, out BaseTask baseTask) || baseTask is not CompoundTask compound)
                    {
                        continue;
                    }

                    compound.methods = new List<ExecuteMethod>();
                    if (c.methods == null)
                    {
                        continue;
                    }

                    for (int m = 0; m < c.methods.Count; m++)
                    {
                        HtnDesignMethod dm = c.methods[m];
                        if (dm == null)
                        {
                            continue;
                        }

                        var method = new ExecuteMethod
                        {
                            name = string.IsNullOrWhiteSpace(dm.name) ? $"Method{m}" : dm.name,
                            preconditions = PackConditions(dm.preconditions, result.KeyMap),
                            tasks = new List<BaseTask>()
                        };

                        if (dm.tasks != null)
                        {
                            for (int t = 0; t < dm.tasks.Count; t++)
                            {
                                string tid = dm.tasks[t];
                                if (!string.IsNullOrEmpty(tid) && idToTask.TryGetValue(tid, out BaseTask child))
                                {
                                    method.tasks.Add(child);
                                }
                            }
                        }

                        compound.methods.Add(method);
                    }

                    EditorUtility.SetDirty(compound);
                }
            }

            if (!string.IsNullOrEmpty(doc.rootId) && idToTask.TryGetValue(doc.rootId, out BaseTask root))
            {
                DomainAssetService.SetRoot(domain, root);
            }

            AssetDatabase.SaveAssets();
            result.Domain = domain;
            result.Message = $"Exported Domain: {AssetDatabase.GetAssetPath(domain)}";
            return result;
        }

        private static string MakeUniqueKeyName(TagDefinition tag, string desired)
        {
            if (FindKeyByName(tag, desired) == null)
            {
                return desired;
            }

            for (int i = 1; i < 1000; i++)
            {
                string candidate = desired + i;
                if (FindKeyByName(tag, candidate) == null)
                {
                    return candidate;
                }
            }

            return desired + Guid.NewGuid().ToString("N").Substring(0, 4);
        }

        /// <summary>导出时保证 WorldKey/Tag 名称是合法 C# 标识符。</summary>
        private static string SanitizeIdentifier(string name, string fallback)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return fallback;
            }

            name = name.Trim();
            var chars = new char[name.Length];
            int n = 0;
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (char.IsLetterOrDigit(c) || c == '_')
                {
                    chars[n++] = c;
                }
                else if (n > 0 && chars[n - 1] != '_')
                {
                    chars[n++] = '_';
                }
            }

            if (n == 0)
            {
                return fallback;
            }

            string cleaned = new string(chars, 0, n);
            if (char.IsDigit(cleaned[0]))
            {
                cleaned = "_" + cleaned;
            }

            return cleaned;
        }

        private static TagDefinition FindTagByName(WorldKeyEditor editor, string name)
        {
            IReadOnlyList<TagDefinition> tags = editor.Tags;
            for (int i = 0; i < tags.Count; i++)
            {
                if (string.Equals(tags[i].name, name, StringComparison.Ordinal))
                {
                    return tags[i];
                }
            }

            return null;
        }

        private static KeyDefinition FindKeyByName(TagDefinition tag, string name)
        {
            KeyDefinition[] keys = tag.keys ?? Array.Empty<KeyDefinition>();
            for (int i = 0; i < keys.Length; i++)
            {
                if (string.Equals(keys[i].name, name, StringComparison.Ordinal))
                {
                    return keys[i];
                }
            }

            return null;
        }

        private static List<ulong> PackConditions(List<HtnDesignCondition> list, Dictionary<string, uint> keyMap)
        {
            var result = new List<ulong>();
            if (list == null)
            {
                return result;
            }

            for (int i = 0; i < list.Count; i++)
            {
                HtnDesignCondition c = list[i];
                if (c == null || !keyMap.TryGetValue(c.key, out uint packed))
                {
                    continue;
                }

                EOperator op = ParseOp(c.op);
                WorldKey wk = packed;
                ulong u = PackConditionValue(packed, wk.Type, op, c.value);
                result.Add(u);
            }

            return result;
        }

        private static List<Effect> PackEffects(List<HtnDesignEffect> list, Dictionary<string, uint> keyMap)
        {
            var result = new List<Effect>();
            if (list == null)
            {
                return result;
            }

            for (int i = 0; i < list.Count; i++)
            {
                HtnDesignEffect e = list[i];
                if (e == null || !keyMap.TryGetValue(e.key, out uint packed))
                {
                    continue;
                }

                if (!Enum.TryParse(e.type, true, out EEffectType type))
                {
                    type = EEffectType.Set;
                }

                WorldKey wk = packed;
                result.Add(new Effect
                {
                    worldKey = packed,
                    type = type,
                    effect = ParseRaw(wk.Type, e.value)
                });
            }

            return result;
        }

        private static EOperator ParseOp(string op)
        {
            switch (op)
            {
                case "!=": return EOperator.NotEqual;
                case "<": return EOperator.Less;
                case "<=": return EOperator.LessOrEqual;
                case ">": return EOperator.Greater;
                case ">=": return EOperator.GreaterOrEqual;
                default: return EOperator.Equal;
            }
        }

        private static ulong PackConditionValue(uint packedKey, EDataType type, EOperator op, string value)
        {
            switch (type)
            {
                case EDataType.Bool:
                    bool b = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
                    return Condition.PackBool(packedKey, op, b);
                case EDataType.Float:
                    float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float f);
                    return Condition.PackFloat(packedKey, op, f);
                case EDataType.UInt:
                    uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint u);
                    return Condition.PackUInt(packedKey, op, u);
                case EDataType.Short:
                    short.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out short s);
                    return Condition.PackShort(packedKey, op, s);
                case EDataType.UShort:
                    ushort.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort us);
                    return Condition.PackUShort(packedKey, op, us);
                case EDataType.Byte:
                    byte.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte by);
                    return Condition.PackByte(packedKey, op, by);
                default:
                    int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n);
                    return Condition.PackInt(packedKey, op, n);
            }
        }

        private static int ParseRaw(EDataType type, string value)
        {
            switch (type)
            {
                case EDataType.Bool:
                    return value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                case EDataType.Float:
                    float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float f);
                    return BitConverter.SingleToInt32Bits(f);
                case EDataType.UInt:
                    uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint u);
                    return (int)u;
                default:
                    int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n);
                    return n;
            }
        }
    }
}
