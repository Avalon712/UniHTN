using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    [Serializable]
    public sealed class HtnDocument
    {
        public string domain = string.Empty;
        public HtnWorldKeyDef[] worldKeys = Array.Empty<HtnWorldKeyDef>();
        public HtnPrimitiveDef[] primitives = Array.Empty<HtnPrimitiveDef>();
        public HtnSensorDef[] sensors = Array.Empty<HtnSensorDef>();
        public HtnCompoundDef[] compounds = Array.Empty<HtnCompoundDef>();
    }

    [Serializable]
    public sealed class HtnWorldKeyDef
    {
        public string tag = string.Empty;
        public string name = string.Empty;
        public string dataType = nameof(EDataType.Int);
        public string comment = string.Empty;
    }

    [Serializable]
    public sealed class HtnPrimitiveDef
    {
        public string name = string.Empty;
        public string summary = string.Empty;
        public HtnConditionDef[] preconditions = Array.Empty<HtnConditionDef>();
        public HtnEffectDef[] effects = Array.Empty<HtnEffectDef>();
    }

    [Serializable]
    public sealed class HtnSensorDef
    {
        public string name = string.Empty;
        public string summary = string.Empty;
        public string[] worldKeys = Array.Empty<string>();
    }

    [Serializable]
    public sealed class HtnCompoundDef
    {
        public string name = string.Empty;
        public HtnMethodDef[] methods = Array.Empty<HtnMethodDef>();
    }

    [Serializable]
    public sealed class HtnMethodDef
    {
        public string name = string.Empty;
        public HtnConditionDef[] preconditions = Array.Empty<HtnConditionDef>();
        public string[] tasks = Array.Empty<string>();
    }

    [Serializable]
    public sealed class HtnConditionDef
    {
        public string key = string.Empty;
        public string op = nameof(EOperator.Equal);
        public string value = string.Empty;
    }

    [Serializable]
    public sealed class HtnEffectDef
    {
        public string key = string.Empty;
        public string type = nameof(EEffectType.Set);
        public string value = string.Empty;
    }

    public static class HtnDocumentIO
    {
        public static bool TryLoad(string absolutePath, out HtnDocument document, out string error)
        {
            document = null;
            error = null;
            if (string.IsNullOrEmpty(absolutePath) || !File.Exists(absolutePath))
            {
                error = "找不到文件：" + absolutePath;
                return false;
            }

            if (!absolutePath.Replace('\\', '/').EndsWith(".htn.json", StringComparison.OrdinalIgnoreCase))
            {
                error = "文件名必须以 .htn.json 结尾。";
                return false;
            }

            try
            {
                document = JsonUtility.FromJson<HtnDocument>(File.ReadAllText(absolutePath));
            }
            catch (Exception exception)
            {
                error = "JSON 无法解析：" + exception.Message;
                return false;
            }

            if (document == null)
            {
                error = "JSON 内容为空。";
                return false;
            }

            document.domain ??= string.Empty;
            document.worldKeys ??= Array.Empty<HtnWorldKeyDef>();
            document.primitives ??= Array.Empty<HtnPrimitiveDef>();
            document.sensors ??= Array.Empty<HtnSensorDef>();
            document.compounds ??= Array.Empty<HtnCompoundDef>();
            Normalize(document);
            return true;
        }

        public static void Save(string absolutePath, HtnDocument document)
        {
            string directory = Path.GetDirectoryName(absolutePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(absolutePath, JsonUtility.ToJson(document, true), new UTF8Encoding(false));
        }

        private static void Normalize(HtnDocument document)
        {
            for (int i = 0; i < document.worldKeys.Length; i++)
            {
                document.worldKeys[i] ??= new HtnWorldKeyDef();
                document.worldKeys[i].comment ??= string.Empty;
            }

            for (int i = 0; i < document.primitives.Length; i++)
            {
                HtnPrimitiveDef primitive = document.primitives[i] ??= new HtnPrimitiveDef();
                primitive.summary ??= string.Empty;
                primitive.preconditions ??= Array.Empty<HtnConditionDef>();
                primitive.effects ??= Array.Empty<HtnEffectDef>();
                NormalizeConditions(primitive.preconditions);
                NormalizeEffects(primitive.effects);
            }

            for (int i = 0; i < document.sensors.Length; i++)
            {
                HtnSensorDef sensor = document.sensors[i] ??= new HtnSensorDef();
                sensor.summary ??= string.Empty;
                sensor.worldKeys ??= Array.Empty<string>();
            }

            for (int i = 0; i < document.compounds.Length; i++)
            {
                HtnCompoundDef compound = document.compounds[i] ??= new HtnCompoundDef();
                compound.methods ??= Array.Empty<HtnMethodDef>();
                for (int m = 0; m < compound.methods.Length; m++)
                {
                    HtnMethodDef method = compound.methods[m] ??= new HtnMethodDef();
                    method.preconditions ??= Array.Empty<HtnConditionDef>();
                    method.tasks ??= Array.Empty<string>();
                    NormalizeConditions(method.preconditions);
                }
            }
        }

        private static void NormalizeConditions(HtnConditionDef[] conditions)
        {
            for (int i = 0; i < conditions.Length; i++)
            {
                conditions[i] ??= new HtnConditionDef();
                conditions[i].value ??= string.Empty;
            }
        }

        private static void NormalizeEffects(HtnEffectDef[] effects)
        {
            for (int i = 0; i < effects.Length; i++)
            {
                effects[i] ??= new HtnEffectDef();
                effects[i].value ??= string.Empty;
            }
        }
    }

    /// <summary>
    /// 从全部 *.htn.json 收集 WorldKey。类型或备注冲突时不修改 WorldKeys.json。
    /// </summary>
    public static class HtnWorldKeyApply
    {
        private sealed class Pending
        {
            public string Tag;
            public string Name;
            public EDataType DataType;
            public string Comment;
            public string File;
        }

        public static bool TryValidate(out string report)
        {
            return TryCollect(out _, out report);
        }

        public static bool TryApply(out string report)
        {
            if (!TryCollect(out List<Pending> pending, out report))
            {
                return false;
            }

            WorldKeyEditor editor = WorldKeyEditor.Instance;
            var errors = new List<string>();
            if (!WriteMissing(editor, pending, errors))
            {
                editor.Load();
                report = Join(errors);
                return false;
            }

            editor.Save();
            WorldKeyLookup.Invalidate();
            report = $"已从 {HtnPaths.ListHtnDocuments().Length} 个 *.htn.json 写入 WorldKeys.json。";
            return true;
        }

        private static bool TryCollect(out List<Pending> pending, out string report)
        {
            pending = new List<Pending>();
            var errors = new List<string>();
            string[] files = HtnPaths.ListHtnDocuments();
            if (files.Length == 0)
            {
                report = "HTN 目录下没有 *.htn.json。";
                return false;
            }

            for (int i = 0; i < files.Length; i++)
            {
                if (!HtnDocumentIO.TryLoad(files[i], out HtnDocument document, out string error))
                {
                    errors.Add(Path.GetFileName(files[i]) + ": " + error);
                    continue;
                }

                Collect(document, Path.GetFileName(files[i]), pending, errors);
            }

            if (errors.Count > 0)
            {
                report = Join(errors);
                return false;
            }

            if (!CompatibleWithDatabase(WorldKeyEditor.Instance, pending, errors))
            {
                report = Join(errors);
                return false;
            }

            report = null;
            return true;
        }

        private static void Collect(HtnDocument document, string file, List<Pending> pending, List<string> errors)
        {
            HtnWorldKeyDef[] keys = document.worldKeys ?? Array.Empty<HtnWorldKeyDef>();
            for (int i = 0; i < keys.Length; i++)
            {
                HtnWorldKeyDef key = keys[i];
                string tag = key.tag?.Trim() ?? string.Empty;
                string name = key.name?.Trim() ?? string.Empty;
                string label = file + " worldKeys[" + i + "]";
                if (!IsIdentifier(tag) || !IsIdentifier(name))
                {
                    errors.Add(label + " 的 tag/name 不是合法 C# 标识符。");
                    continue;
                }

                string dataTypeText = key.dataType?.Trim() ?? string.Empty;
                if (!Enum.TryParse(dataTypeText, false, out EDataType dataType) || !Enum.IsDefined(typeof(EDataType), dataType))
                {
                    errors.Add(label + " 的 dataType 无效：" + key.dataType);
                    continue;
                }

                string comment = key.comment?.Trim() ?? string.Empty;
                Pending existing = FindExact(pending, tag, name);
                if (existing == null)
                {
                    Pending clash = FindIgnoreCase(pending, tag, name);
                    if (clash != null)
                    {
                        errors.Add($"{label} 的 {tag}.{name} 与 {clash.File} 的 {clash.Tag}.{clash.Name} 仅大小写不同。请改名，不要自动合并。");
                        continue;
                    }

                    pending.Add(new Pending
                    {
                        Tag = tag,
                        Name = name,
                        DataType = dataType,
                        Comment = comment,
                        File = file
                    });
                    continue;
                }

                if (existing.DataType != dataType)
                {
                    errors.Add($"{label} 的 {tag}.{name} 类型是 {dataType}，与 {existing.File} 的 {existing.DataType} 冲突。请改名。");
                    continue;
                }

                if (!string.IsNullOrEmpty(existing.Comment)
                    && !string.IsNullOrEmpty(comment)
                    && !string.Equals(existing.Comment, comment, StringComparison.Ordinal))
                {
                    errors.Add($"{label} 的 {tag}.{name} 备注与 {existing.File} 不一致。请改名或改成同一备注。");
                    continue;
                }

                if (string.IsNullOrEmpty(existing.Comment))
                {
                    existing.Comment = comment;
                }
            }
        }

        private static bool CompatibleWithDatabase(WorldKeyEditor editor, List<Pending> pending, List<string> errors)
        {
            bool ok = true;
            IReadOnlyList<TagDefinition> tags = editor.Tags;
            for (int i = 0; i < pending.Count; i++)
            {
                Pending key = pending[i];
                TagDefinition tag = FindTag(tags, key.Tag, ignoreCase: false);
                TagDefinition caseTag = FindTag(tags, key.Tag, ignoreCase: true);
                if (caseTag != null && tag == null)
                {
                    errors.Add($"{key.File} 的 Tag {key.Tag} 与已有 Tag {caseTag.name} 仅大小写不同。请改名。");
                    ok = false;
                    continue;
                }

                if (tag == null)
                {
                    continue;
                }

                KeyDefinition exact = FindKey(tag, key.Name, ignoreCase: false);
                KeyDefinition caseKey = FindKey(tag, key.Name, ignoreCase: true);
                if (caseKey != null && exact == null)
                {
                    errors.Add($"{key.File} 的 {key.Tag}.{key.Name} 与已有 {tag.name}.{caseKey.name} 仅大小写不同。请改名。");
                    ok = false;
                    continue;
                }

                if (exact == null)
                {
                    continue;
                }

                if (exact.DataType != key.DataType)
                {
                    errors.Add($"{key.File} 的 {key.Tag}.{key.Name} 类型是 {key.DataType}，已有定义是 {exact.DataType}。请改名。");
                    ok = false;
                    continue;
                }

                string oldComment = exact.comment?.Trim() ?? string.Empty;
                if (!string.IsNullOrEmpty(oldComment)
                    && !string.IsNullOrEmpty(key.Comment)
                    && !string.Equals(oldComment, key.Comment, StringComparison.Ordinal))
                {
                    errors.Add($"{key.File} 的 {key.Tag}.{key.Name} 备注与 WorldKeys.json 不一致。请改名或改成同一备注。");
                    ok = false;
                }
            }

            return ok;
        }

        private static bool WriteMissing(WorldKeyEditor editor, List<Pending> pending, List<string> errors)
        {
            for (int i = 0; i < pending.Count; i++)
            {
                Pending key = pending[i];
                TagDefinition tag = FindTag(editor.Tags, key.Tag, ignoreCase: false);
                if (tag == null)
                {
                    if (!editor.TryAddTag(key.Tag, out string tagError))
                    {
                        errors.Add(tagError);
                        return false;
                    }

                    tag = FindTag(editor.Tags, key.Tag, ignoreCase: false);
                }

                KeyDefinition existing = FindKey(tag, key.Name, ignoreCase: false);
                if (existing == null)
                {
                    if (!editor.TryAddWorldKey(tag.id, key.Name, key.DataType, out string keyError))
                    {
                        errors.Add(keyError);
                        return false;
                    }

                    existing = FindKey(FindTag(editor.Tags, key.Tag, ignoreCase: false), key.Name, ignoreCase: false);
                }

                if (existing != null && string.IsNullOrEmpty(existing.comment) && !string.IsNullOrEmpty(key.Comment))
                {
                    existing.comment = key.Comment;
                }
            }

            return true;
        }

        private static Pending FindExact(List<Pending> pending, string tag, string name)
        {
            for (int i = 0; i < pending.Count; i++)
            {
                if (pending[i].Tag == tag && pending[i].Name == name)
                {
                    return pending[i];
                }
            }

            return null;
        }

        private static Pending FindIgnoreCase(List<Pending> pending, string tag, string name)
        {
            for (int i = 0; i < pending.Count; i++)
            {
                if (string.Equals(pending[i].Tag, tag, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(pending[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return pending[i];
                }
            }

            return null;
        }

        private static TagDefinition FindTag(IReadOnlyList<TagDefinition> tags, string name, bool ignoreCase)
        {
            StringComparison comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            for (int i = 0; i < tags.Count; i++)
            {
                if (string.Equals(tags[i].name, name, comparison))
                {
                    return tags[i];
                }
            }

            return null;
        }

        private static KeyDefinition FindKey(TagDefinition tag, string name, bool ignoreCase)
        {
            if (tag?.keys == null)
            {
                return null;
            }

            StringComparison comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            for (int i = 0; i < tag.keys.Length; i++)
            {
                if (string.Equals(tag.keys[i].name, name, comparison))
                {
                    return tag.keys[i];
                }
            }

            return null;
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

        private static string Join(List<string> errors)
        {
            return string.Join("\n", errors);
        }
    }

    public static class HtnDomainTransfer
    {
        public static bool TryImport(string absolutePath, out Domain domain, out string error)
        {
            domain = null;
            if (!HtnDocumentIO.TryLoad(absolutePath, out HtnDocument document, out error))
            {
                return false;
            }

            var errors = new List<string>();
            var primitiveTypes = new Dictionary<string, Type>(StringComparer.Ordinal);
            var sensorTypes = new Dictionary<string, Type>(StringComparer.Ordinal);
            Validate(document, errors);
            ResolveTypes(document, primitiveTypes, sensorTypes, errors);
            if (errors.Count > 0)
            {
                error = string.Join("\n", errors);
                return false;
            }

            domain = DomainAssetService.CreateDomain(document.domain);
            var tasks = new Dictionary<string, BaseTask>(StringComparer.Ordinal);
            CompoundTask root = domain.root as CompoundTask;
            tasks.Add("Root", root);

            for (int i = 0; i < document.compounds.Length; i++)
            {
                HtnCompoundDef compound = document.compounds[i];
                if (compound.name == "Root")
                {
                    continue;
                }

                tasks.Add(compound.name, DomainAssetService.CreateCompoundTask(domain, compound.name));
            }

            for (int i = 0; i < document.primitives.Length; i++)
            {
                HtnPrimitiveDef primitive = document.primitives[i];
                PrimitiveTask task = DomainAssetService.CreatePrimitiveTask(domain, primitive.name, primitiveTypes[primitive.name]);
                task.preconditions = PackConditions(primitive.preconditions, errors);
                task.effects = PackEffects(primitive.effects, errors);
                EditorUtility.SetDirty(task);
                tasks.Add(primitive.name, task);
            }

            for (int i = 0; i < document.sensors.Length; i++)
            {
                HtnSensorDef sensorDef = document.sensors[i];
                Sensor sensor = DomainAssetService.CreateSensor(domain, sensorDef.name, sensorTypes[sensorDef.name]);
                sensor.worldKeys = PackKeys(sensorDef.worldKeys);
                EditorUtility.SetDirty(sensor);
            }

            for (int i = 0; i < document.compounds.Length; i++)
            {
                HtnCompoundDef compound = document.compounds[i];
                var task = (CompoundTask)tasks[compound.name];
                task.methods = BuildMethods(compound, tasks, errors);
                EditorUtility.SetDirty(task);
            }

            if (errors.Count > 0)
            {
                error = string.Join("\n", errors);
                return false;
            }

            DomainAssetService.SeparateSharedCompounds(domain);
            EditorUtility.SetDirty(domain);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            error = null;
            return true;
        }

        public static bool TryExport(Domain domain, string absolutePath, out string error)
        {
            error = null;
            if (domain == null)
            {
                error = "没有打开的 Domain。";
                return false;
            }

            if (!absolutePath.Replace('\\', '/').EndsWith(".htn.json", StringComparison.OrdinalIgnoreCase))
            {
                error = "导出文件名必须以 .htn.json 结尾。";
                return false;
            }

            var errors = new List<string>();
            HtnDocument document = Capture(domain, errors);
            if (errors.Count > 0)
            {
                error = string.Join("\n", errors);
                return false;
            }

            HtnDocumentIO.Save(absolutePath, document);
            return true;
        }

        private static bool Validate(HtnDocument document, List<string> errors)
        {
            if (!IsIdentifier(document.domain))
            {
                errors.Add("domain 不是合法的 C# 标识符。");
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            bool hasRoot = false;
            for (int i = 0; i < document.compounds.Length; i++)
            {
                string name = document.compounds[i].name?.Trim() ?? string.Empty;
                document.compounds[i].name = name;
                if (!IsIdentifier(name) || !names.Add(name))
                {
                    errors.Add("Compound 名称无效或重复：" + name);
                }

                if (name == "Root")
                {
                    hasRoot = true;
                }

                ValidateMethods(document.compounds[i], errors);
            }

            if (!hasRoot)
            {
                errors.Add("compounds 里必须有名为 Root 的复合任务。");
            }

            for (int i = 0; i < document.primitives.Length; i++)
            {
                string name = document.primitives[i].name?.Trim() ?? string.Empty;
                document.primitives[i].name = name;
                if (!IsIdentifier(name) || !names.Add(name))
                {
                    errors.Add("原子任务名称无效或与其他任务重复：" + name);
                }
            }

            var sensorNames = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < document.sensors.Length; i++)
            {
                string name = document.sensors[i].name?.Trim() ?? string.Empty;
                document.sensors[i].name = name;
                if (!IsIdentifier(name) || !sensorNames.Add(name) || names.Contains(name))
                {
                    errors.Add("Sensor 名称无效，或与任务/其他 Sensor 重复：" + name);
                }
            }

            var defined = new HashSet<string>(names);
            for (int i = 0; i < document.compounds.Length; i++)
            {
                HtnMethodDef[] methods = document.compounds[i].methods ?? Array.Empty<HtnMethodDef>();
                for (int m = 0; m < methods.Length; m++)
                {
                    string[] refs = methods[m].tasks ?? Array.Empty<string>();
                    for (int t = 0; t < refs.Length; t++)
                    {
                        string taskName = refs[t]?.Trim() ?? string.Empty;
                        refs[t] = taskName;
                        if (!defined.Contains(taskName))
                        {
                            errors.Add($"{document.compounds[i].name}/{methods[m].name} 引用了不存在的任务 {taskName}。");
                        }
                    }
                }
            }

            if (HasCycle(document))
            {
                errors.Add("Compound 的 Method 分解形成了环。");
            }

            WorldKeyLookup.EnsureLoaded(true);
            ValidateDeclaredKeys(document, errors);
            return errors.Count == 0;
        }

        private static void ValidateMethods(HtnCompoundDef compound, List<string> errors)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            HtnMethodDef[] methods = compound.methods ?? Array.Empty<HtnMethodDef>();
            for (int i = 0; i < methods.Length; i++)
            {
                string name = methods[i].name?.Trim() ?? string.Empty;
                methods[i].name = name;
                if (!IsIdentifier(name) || !names.Add(name))
                {
                    errors.Add(compound.name + " 的 Method 名称无效或重复：" + name);
                }
            }
        }

        private static void ValidateDeclaredKeys(HtnDocument document, List<string> errors)
        {
            var declared = new Dictionary<string, EDataType>(StringComparer.Ordinal);
            for (int i = 0; i < document.worldKeys.Length; i++)
            {
                HtnWorldKeyDef key = document.worldKeys[i];
                string id = (key.tag ?? string.Empty).Trim() + "." + (key.name ?? string.Empty).Trim();
                if (!Enum.TryParse(key.dataType, false, out EDataType dataType))
                {
                    errors.Add("worldKeys 类型无效：" + id);
                    continue;
                }

                if (!declared.ContainsKey(id))
                {
                    declared.Add(id, dataType);
                }

                if (!TryMatchKey(id, dataType, out string error))
                {
                    errors.Add(error);
                }
            }

            CollectUsedKeys(document, declared, errors);
        }

        private static void CollectUsedKeys(HtnDocument document, Dictionary<string, EDataType> declared, List<string> errors)
        {
            for (int i = 0; i < document.primitives.Length; i++)
            {
                CheckConditions(document.primitives[i].preconditions, declared, errors);
                CheckEffects(document.primitives[i].effects, declared, errors);
            }

            for (int i = 0; i < document.sensors.Length; i++)
            {
                CheckKeyList(document.sensors[i].worldKeys, declared, errors);
            }

            for (int i = 0; i < document.compounds.Length; i++)
            {
                HtnMethodDef[] methods = document.compounds[i].methods ?? Array.Empty<HtnMethodDef>();
                for (int m = 0; m < methods.Length; m++)
                {
                    CheckConditions(methods[m].preconditions, declared, errors);
                }
            }
        }

        private static void CheckKeyList(string[] keys, Dictionary<string, EDataType> declared, List<string> errors)
        {
            if (keys == null)
            {
                return;
            }

            for (int i = 0; i < keys.Length; i++)
            {
                string id = keys[i]?.Trim() ?? string.Empty;
                keys[i] = id;
                if (!declared.TryGetValue(id, out EDataType dataType))
                {
                    errors.Add("使用了未在 worldKeys 中声明的 key：" + id);
                    continue;
                }

                if (!TryMatchKey(id, dataType, out string error))
                {
                    errors.Add(error);
                }
            }
        }

        private static void CheckConditions(HtnConditionDef[] conditions, Dictionary<string, EDataType> declared, List<string> errors)
        {
            if (conditions == null)
            {
                return;
            }

            for (int i = 0; i < conditions.Length; i++)
            {
                string id = conditions[i].key?.Trim() ?? string.Empty;
                conditions[i].key = id;
                if (!declared.TryGetValue(id, out EDataType dataType))
                {
                    errors.Add("条件使用了未声明的 key：" + id);
                    continue;
                }

                if (!Enum.TryParse(conditions[i].op, false, out EOperator _))
                {
                    errors.Add(id + " 的运算符无效：" + conditions[i].op);
                }

                if (!TryEncode(dataType, conditions[i].value, out _, out string error))
                {
                    errors.Add(id + " 的条件值无效：" + error);
                }
            }
        }

        private static void CheckEffects(HtnEffectDef[] effects, Dictionary<string, EDataType> declared, List<string> errors)
        {
            if (effects == null)
            {
                return;
            }

            for (int i = 0; i < effects.Length; i++)
            {
                string id = effects[i].key?.Trim() ?? string.Empty;
                effects[i].key = id;
                if (!declared.TryGetValue(id, out EDataType dataType))
                {
                    errors.Add("Effect 使用了未声明的 key：" + id);
                    continue;
                }

                if (!Enum.TryParse(effects[i].type, false, out EEffectType effectType))
                {
                    errors.Add(id + " 的 Effect 类型无效：" + effects[i].type);
                    continue;
                }

                if (effectType == EEffectType.Invert || effectType == EEffectType.Unsatisfy || effectType == EEffectType.Custom)
                {
                    continue;
                }

                if (!TryEncode(dataType, effects[i].value, out int raw, out string error))
                {
                    errors.Add(id + " 的 Effect 值无效：" + error);
                    continue;
                }

                if ((effectType == EEffectType.Divide || effectType == EEffectType.Modulo) && raw == 0)
                {
                    errors.Add(id + " 的除法或取模操作数不能为 0。");
                }
            }
        }

        private static bool TryMatchKey(string id, EDataType expected, out string error)
        {
            error = null;
            List<WorldKeyLookup.WorldKeyOption> options = WorldKeyLookup.GetAllOptions();
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].DisplayName != id)
                {
                    continue;
                }

                if (options[i].DataType != expected)
                {
                    error = id + " 在 WorldKeys.json 中的类型是 " + options[i].DataType + "，htn.json 中是 " + expected + "。";
                    return false;
                }

                return true;
            }

            error = "WorldKeys.json 中还没有 " + id + "。请先在 World Keys Generator 执行 HTN Keys。";
            return false;
        }

        private static bool ResolveTypes(
            HtnDocument document,
            Dictionary<string, Type> primitives,
            Dictionary<string, Type> sensors,
            List<string> errors)
        {
            for (int i = 0; i < document.primitives.Length; i++)
            {
                Type type = FindConcrete(typeof(PrimitiveTask), document.primitives[i].name, errors);
                if (type != null)
                {
                    primitives.Add(document.primitives[i].name, type);
                }
            }

            for (int i = 0; i < document.sensors.Length; i++)
            {
                Type type = FindConcrete(typeof(Sensor), document.sensors[i].name, errors);
                if (type != null)
                {
                    sensors.Add(document.sensors[i].name, type);
                }
            }

            return errors.Count == 0;
        }

        internal static Type FindConcreteType(Type baseType, string name, List<string> errors)
        {
            return FindConcrete(baseType, name, errors);
        }

        private static Type FindConcrete(Type baseType, string name, List<string> errors)
        {
            TypeCache.TypeCollection types = TypeCache.GetTypesDerivedFrom(baseType);
            Type found = null;
            var fullNames = new List<string>();
            for (int i = 0; i < types.Count; i++)
            {
                Type type = types[i];
                if (type == null || type.IsAbstract || type.IsGenericTypeDefinition || type.Name != name)
                {
                    continue;
                }

                if (!typeof(ScriptableObject).IsAssignableFrom(type))
                {
                    continue;
                }

                fullNames.Add(type.FullName);
                found = type;
            }

            if (fullNames.Count == 1)
            {
                return found;
            }

            if (fullNames.Count == 0)
            {
                errors.Add($"找不到类名严格等于 {name} 的 {baseType.Name} 子类。");
            }
            else
            {
                errors.Add($"类名 {name} 对应多个 {baseType.Name}：{string.Join(", ", fullNames)}。");
            }

            return null;
        }

        private static List<ulong> PackConditions(HtnConditionDef[] conditions, List<string> errors)
        {
            var list = new List<ulong>();
            if (conditions == null)
            {
                return list;
            }

            for (int i = 0; i < conditions.Length; i++)
            {
                if (TryPackCondition(conditions[i], out ulong packed, out string error))
                {
                    list.Add(packed);
                }
                else
                {
                    errors.Add(error);
                }
            }

            return list;
        }

        private static List<ulong> PackEffects(HtnEffectDef[] effects, List<string> errors)
        {
            var list = new List<ulong>();
            if (effects == null)
            {
                return list;
            }

            for (int i = 0; i < effects.Length; i++)
            {
                if (TryPackEffect(effects[i], out ulong packed, out string error))
                {
                    list.Add(packed);
                }
                else
                {
                    errors.Add(error);
                }
            }

            return list;
        }

        private static List<uint> PackKeys(string[] keys)
        {
            var list = new List<uint>();
            if (keys == null)
            {
                return list;
            }

            List<WorldKeyLookup.WorldKeyOption> options = WorldKeyLookup.GetAllOptions();
            for (int i = 0; i < keys.Length; i++)
            {
                for (int n = 0; n < options.Count; n++)
                {
                    if (options[n].DisplayName == keys[i])
                    {
                        list.Add(options[n].Packed);
                        break;
                    }
                }
            }

            return list;
        }

        private static List<ExecuteMethod> BuildMethods(
            HtnCompoundDef compound,
            Dictionary<string, BaseTask> tasks,
            List<string> errors)
        {
            var list = new List<ExecuteMethod>();
            HtnMethodDef[] methods = compound.methods ?? Array.Empty<HtnMethodDef>();
            for (int i = 0; i < methods.Length; i++)
            {
                var method = new ExecuteMethod
                {
                    name = methods[i].name,
                    preconditions = PackConditions(methods[i].preconditions, errors),
                    tasks = new List<BaseTask>()
                };
                string[] refs = methods[i].tasks ?? Array.Empty<string>();
                for (int t = 0; t < refs.Length; t++)
                {
                    if (tasks.TryGetValue(refs[t], out BaseTask task))
                    {
                        method.tasks.Add(task);
                    }
                }

                list.Add(method);
            }

            return list;
        }

        private static bool TryPackCondition(HtnConditionDef condition, out ulong packed, out string error)
        {
            packed = 0;
            if (!TryFindKey(condition.key, out WorldKeyLookup.WorldKeyOption option, out error))
            {
                return false;
            }

            if (!Enum.TryParse(condition.op, false, out EOperator op))
            {
                error = condition.key + " 的运算符无效。";
                return false;
            }

            if (!TryEncode(option.DataType, condition.value, out int raw, out error))
            {
                return false;
            }

            packed = Condition.Pack(option.Packed, op, raw);
            return true;
        }

        private static bool TryPackEffect(HtnEffectDef effect, out ulong packed, out string error)
        {
            packed = 0;
            error = null;
            if (!TryFindKey(effect.key, out WorldKeyLookup.WorldKeyOption option, out error))
            {
                return false;
            }

            if (!Enum.TryParse(effect.type, false, out EEffectType type))
            {
                error = effect.key + " 的 Effect 类型无效。";
                return false;
            }

            int raw = 0;
            if (type != EEffectType.Invert && type != EEffectType.Unsatisfy && type != EEffectType.Custom)
            {
                if (!TryEncode(option.DataType, effect.value, out raw, out error))
                {
                    return false;
                }
            }

            packed = Effect.Pack(option.Packed, type, raw);
            return true;
        }

        private static bool TryFindKey(string id, out WorldKeyLookup.WorldKeyOption option, out string error)
        {
            List<WorldKeyLookup.WorldKeyOption> options = WorldKeyLookup.GetAllOptions();
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].DisplayName == id)
                {
                    option = options[i];
                    error = null;
                    return true;
                }
            }

            option = default;
            error = "找不到 WorldKey " + id;
            return false;
        }

        private static bool TryEncode(EDataType type, string text, out int raw, out string error)
        {
            raw = 0;
            error = null;
            text = text?.Trim() ?? string.Empty;
            switch (type)
            {
                case EDataType.Bool:
                    if (text == "1" || string.Equals(text, "true", StringComparison.OrdinalIgnoreCase))
                    {
                        raw = 1;
                        return true;
                    }

                    if (text == "0" || string.Equals(text, "false", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    error = "布尔值只能是 true 或 false。";
                    return false;
                case EDataType.Int:
                    if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out raw))
                    {
                        return true;
                    }

                    break;
                case EDataType.UInt:
                    if (uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint unsigned))
                    {
                        raw = unchecked((int)unsigned);
                        return true;
                    }

                    break;
                case EDataType.Float:
                    if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number))
                    {
                        raw = BitConverter.SingleToInt32Bits(number);
                        return true;
                    }

                    break;
                case EDataType.Short:
                    if (short.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out short signed))
                    {
                        raw = (ushort)signed;
                        return true;
                    }

                    break;
                case EDataType.UShort:
                    if (ushort.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort wide))
                    {
                        raw = wide;
                        return true;
                    }

                    break;
                case EDataType.Byte:
                    if (byte.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte small))
                    {
                        raw = small;
                        return true;
                    }

                    break;
            }

            error = "无法按 " + type + " 解析 \"" + text + "\"。";
            return false;
        }

        private static string FormatRaw(EDataType type, int raw)
        {
            switch (type)
            {
                case EDataType.Bool:
                    return (raw & 0xFF) != 0 ? "true" : "false";
                case EDataType.Int:
                    return raw.ToString(CultureInfo.InvariantCulture);
                case EDataType.UInt:
                    return unchecked((uint)raw).ToString(CultureInfo.InvariantCulture);
                case EDataType.Float:
                    return BitConverter.Int32BitsToSingle(raw).ToString("R", CultureInfo.InvariantCulture);
                case EDataType.Short:
                    return ((short)(ushort)raw).ToString(CultureInfo.InvariantCulture);
                case EDataType.UShort:
                    return ((ushort)raw).ToString(CultureInfo.InvariantCulture);
                case EDataType.Byte:
                    return ((byte)raw).ToString(CultureInfo.InvariantCulture);
                default:
                    return raw.ToString(CultureInfo.InvariantCulture);
            }
        }

        private static HtnDocument Capture(Domain domain, List<string> errors)
        {
            var document = new HtnDocument
            {
                domain = domain.name
            };
            var keySet = new Dictionary<string, EDataType>(StringComparer.Ordinal);
            var primitives = new List<HtnPrimitiveDef>();
            var sensors = new List<HtnSensorDef>();
            var compounds = new List<HtnCompoundDef>();
            var primitiveClasses = new HashSet<string>(StringComparer.Ordinal);
            var sensorClasses = new HashSet<string>(StringComparer.Ordinal);
            bool hasRoot = false;

            foreach (BaseTask task in DomainAssetService.CollectTasks(domain))
            {
                if (task is PrimitiveTask primitive)
                {
                    string className = primitive.GetType().Name;
                    if (!primitiveClasses.Add(className))
                    {
                        errors.Add("原子任务类 " + className + " 在 Domain 里出现了多次，无法按名称唯一对应。");
                    }

                    primitives.Add(CapturePrimitive(primitive, keySet, errors));
                }
                else if (task is CompoundTask compound)
                {
                    if (compound.name == "Root")
                    {
                        hasRoot = true;
                    }

                    compounds.Add(CaptureCompound(compound, keySet, errors));
                }
            }

            if (!hasRoot)
            {
                errors.Add("Domain 的 Root 复合任务名称必须是 Root。");
            }

            if (domain.sensors != null)
            {
                for (int i = 0; i < domain.sensors.Count; i++)
                {
                    Sensor sensor = domain.sensors[i];
                    if (sensor == null)
                    {
                        continue;
                    }

                    string className = sensor.GetType().Name;
                    if (!sensorClasses.Add(className))
                    {
                        errors.Add("Sensor 类 " + className + " 在 Domain 里出现了多次，无法按名称唯一对应。");
                    }

                    sensors.Add(CaptureSensor(sensor, keySet, errors));
                }
            }

            var keys = new List<HtnWorldKeyDef>();
            foreach (KeyValuePair<string, EDataType> pair in keySet)
            {
                SplitKey(pair.Key, out string tag, out string name);
                keys.Add(new HtnWorldKeyDef
                {
                    tag = tag,
                    name = name,
                    dataType = pair.Value.ToString(),
                    comment = FindComment(tag, name)
                });
            }

            keys.Sort((a, b) => string.CompareOrdinal(a.tag + "." + a.name, b.tag + "." + b.name));
            primitives.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            sensors.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            compounds.Sort((a, b) => string.CompareOrdinal(a.name == "Root" ? string.Empty : a.name, b.name == "Root" ? string.Empty : b.name));
            document.worldKeys = keys.ToArray();
            document.primitives = primitives.ToArray();
            document.sensors = sensors.ToArray();
            document.compounds = compounds.ToArray();
            return document;
        }

        private static HtnPrimitiveDef CapturePrimitive(PrimitiveTask task, Dictionary<string, EDataType> keys, List<string> errors)
        {
            return new HtnPrimitiveDef
            {
                name = task.GetType().Name,
                summary = string.Empty,
                preconditions = CaptureConditions(task.preconditions, keys, errors),
                effects = CaptureEffects(task.effects, keys, errors)
            };
        }

        private static HtnSensorDef CaptureSensor(Sensor sensor, Dictionary<string, EDataType> keys, List<string> errors)
        {
            var names = new List<string>();
            if (sensor.worldKeys != null)
            {
                for (int i = 0; i < sensor.worldKeys.Count; i++)
                {
                    if (WorldKeyLookup.TryResolve(sensor.worldKeys[i], out string display, out EDataType dataType))
                    {
                        names.Add(display);
                        keys[display] = dataType;
                    }
                    else
                    {
                        errors.Add(sensor.GetType().Name + " 含有无法解析的 WorldKey。");
                    }
                }
            }

            return new HtnSensorDef
            {
                name = sensor.GetType().Name,
                summary = string.Empty,
                worldKeys = names.ToArray()
            };
        }

        private static HtnCompoundDef CaptureCompound(CompoundTask task, Dictionary<string, EDataType> keys, List<string> errors)
        {
            var methods = new List<HtnMethodDef>();
            if (task.methods != null)
            {
                for (int i = 0; i < task.methods.Count; i++)
                {
                    ExecuteMethod method = task.methods[i];
                    if (method == null)
                    {
                        continue;
                    }

                    var taskNames = new List<string>();
                    if (method.tasks != null)
                    {
                        for (int t = 0; t < method.tasks.Count; t++)
                        {
                            BaseTask child = method.tasks[t];
                            if (child == null)
                            {
                                errors.Add(task.name + "/" + method.name + " 含有空的子任务。");
                                continue;
                            }

                            taskNames.Add(child is PrimitiveTask ? child.GetType().Name : child.name);
                        }
                    }

                    methods.Add(new HtnMethodDef
                    {
                        name = method.name,
                        preconditions = CaptureConditions(method.preconditions, keys, errors),
                        tasks = taskNames.ToArray()
                    });
                }
            }

            return new HtnCompoundDef
            {
                name = task.name,
                methods = methods.ToArray()
            };
        }

        private static HtnConditionDef[] CaptureConditions(List<ulong> source, Dictionary<string, EDataType> keys, List<string> errors)
        {
            var list = new List<HtnConditionDef>();
            if (source == null)
            {
                return Array.Empty<HtnConditionDef>();
            }

            for (int i = 0; i < source.Count; i++)
            {
                Condition condition = source[i];
                if (!WorldKeyLookup.TryResolve(condition.WorldKey, out string display, out EDataType dataType))
                {
                    errors.Add("条件里有无法解析的 WorldKey。");
                    continue;
                }

                keys[display] = dataType;
                list.Add(new HtnConditionDef
                {
                    key = display,
                    op = condition.Operator.ToString(),
                    value = FormatRaw(dataType, unchecked((int)condition.RawData))
                });
            }

            return list.ToArray();
        }

        private static HtnEffectDef[] CaptureEffects(List<ulong> source, Dictionary<string, EDataType> keys, List<string> errors)
        {
            var list = new List<HtnEffectDef>();
            if (source == null)
            {
                return Array.Empty<HtnEffectDef>();
            }

            for (int i = 0; i < source.Count; i++)
            {
                Effect effect = source[i];
                if (!WorldKeyLookup.TryResolve(effect.WorldKey, out string display, out EDataType dataType))
                {
                    errors.Add("Effect 里有无法解析的 WorldKey。");
                    continue;
                }

                keys[display] = dataType;
                string value = string.Empty;
                if (effect.Type != EEffectType.Invert
                    && effect.Type != EEffectType.Unsatisfy
                    && effect.Type != EEffectType.Custom)
                {
                    value = FormatRaw(dataType, effect.Raw);
                }

                list.Add(new HtnEffectDef
                {
                    key = display,
                    type = effect.Type.ToString(),
                    value = value
                });
            }

            return list.ToArray();
        }

        private static string FindComment(string tag, string name)
        {
            IReadOnlyList<TagDefinition> tags = WorldKeyEditor.Instance.Tags;
            for (int i = 0; i < tags.Count; i++)
            {
                if (tags[i].name != tag || tags[i].keys == null)
                {
                    continue;
                }

                for (int k = 0; k < tags[i].keys.Length; k++)
                {
                    if (tags[i].keys[k].name == name)
                    {
                        return tags[i].keys[k].comment ?? string.Empty;
                    }
                }
            }

            return string.Empty;
        }

        private static void SplitKey(string id, out string tag, out string name)
        {
            int dot = id.IndexOf('.');
            tag = dot < 0 ? string.Empty : id.Substring(0, dot);
            name = dot < 0 ? id : id.Substring(dot + 1);
        }

        private static bool HasCycle(HtnDocument document)
        {
            var compounds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < document.compounds.Length; i++)
            {
                compounds.Add(document.compounds[i].name);
            }

            var visiting = new HashSet<string>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < document.compounds.Length; i++)
            {
                if (Visit(document.compounds[i].name, document, compounds, visiting, visited))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool Visit(
            string name,
            HtnDocument document,
            HashSet<string> compounds,
            HashSet<string> visiting,
            HashSet<string> visited)
        {
            if (!compounds.Contains(name) || visited.Contains(name))
            {
                return false;
            }

            if (!visiting.Add(name))
            {
                return true;
            }

            HtnCompoundDef compound = null;
            for (int i = 0; i < document.compounds.Length; i++)
            {
                if (document.compounds[i].name == name)
                {
                    compound = document.compounds[i];
                    break;
                }
            }

            HtnMethodDef[] methods = compound?.methods ?? Array.Empty<HtnMethodDef>();
            for (int m = 0; m < methods.Length; m++)
            {
                string[] tasks = methods[m].tasks ?? Array.Empty<string>();
                for (int t = 0; t < tasks.Length; t++)
                {
                    if (Visit(tasks[t], document, compounds, visiting, visited))
                    {
                        return true;
                    }
                }
            }

            visiting.Remove(name);
            visited.Add(name);
            return false;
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
    }
}
