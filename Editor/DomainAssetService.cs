using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// Domain 资产路径、创建/删除子资产（Task / Sensor）。
    /// </summary>
    public static class DomainAssetService
    {
        private const string AssetRootPrefsKey = "UniHTN.Domain.AssetRoot";
        public const string DefaultAssetRoot = "Assets/Resources";

        public static string AssetRoot
        {
            get
            {
                string path = EditorPrefs.GetString(AssetRootPrefsKey, DefaultAssetRoot);
                return string.IsNullOrWhiteSpace(path) ? DefaultAssetRoot : path.Replace('\\', '/').TrimEnd('/');
            }
            set
            {
                string path = string.IsNullOrWhiteSpace(value) ? DefaultAssetRoot : value.Replace('\\', '/').TrimEnd('/');
                EditorPrefs.SetString(AssetRootPrefsKey, path);
            }
        }

        public static string BrowseAssetRoot()
        {
            string start = AssetRoot;
            if (!AssetDatabase.IsValidFolder(start))
            {
                start = "Assets";
            }

            string abs = EditorUtility.OpenFolderPanel("选择 Domain 资产存放目录", start, string.Empty);
            if (string.IsNullOrEmpty(abs))
            {
                return AssetRoot;
            }

            string projectRoot = Directory.GetParent(Application.dataPath)!.FullName.Replace('\\', '/');
            abs = abs.Replace('\\', '/');
            if (!abs.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase))
            {
                EditorUtility.DisplayDialog("无效路径", "请选择当前工程内的文件夹。", "确定");
                return AssetRoot;
            }

            string relative = abs.Substring(projectRoot.Length).TrimStart('/');
            if (!relative.StartsWith("Assets", StringComparison.OrdinalIgnoreCase))
            {
                EditorUtility.DisplayDialog("无效路径", "目录必须位于 Assets 下。", "确定");
                return AssetRoot;
            }

            AssetRoot = relative;
            EnsureFolder(AssetRoot);
            return AssetRoot;
        }

        public static void EnsureFolder(string assetFolder)
        {
            if (AssetDatabase.IsValidFolder(assetFolder))
            {
                return;
            }

            string[] parts = assetFolder.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(cur, parts[i]);
                }

                cur = next;
            }
        }

        public static Domain CreateDomain(string name)
        {
            EnsureFolder(AssetRoot);
            string safe = SanitizeFileName(name);
            string path = AssetDatabase.GenerateUniqueAssetPath($"{AssetRoot}/{safe}.asset");

            Undo.SetCurrentGroupName("Create Domain");
            int group = Undo.GetCurrentGroup();

            var domain = ScriptableObject.CreateInstance<Domain>();
            domain.name = Path.GetFileNameWithoutExtension(path);
            AssetDatabase.CreateAsset(domain, path);
            Undo.RegisterCreatedObjectUndo(domain, "Create Domain");
            UniHtnAssetIcons.ApplyIcon(domain);

            // 默认 Root：随 Domain 生命周期，不可替换 / 不可单独删除
            CompoundTask root = ScriptableObject.CreateInstance<CompoundTask>();
            root.name = "Root";
            root.methods = new List<ExecuteMethod>();
            Undo.RegisterCreatedObjectUndo(root, "Create Domain");
            AddSubAsset(domain, root);
            Undo.RecordObject(domain, "Create Domain");
            domain.root = root;
            EditorUtility.SetDirty(domain);

            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            return domain;
        }

        /// <summary>Root Task 不可单独删除，随 Domain 删除。</summary>
        public static bool IsRootTask(Domain domain, UnityEngine.Object obj)
        {
            return domain != null && obj != null && ReferenceEquals(domain.root, obj);
        }

        /// <summary>旧资产若无 Root，补建固定 CompoundTask Root。</summary>
        public static CompoundTask EnsureDefaultRoot(Domain domain)
        {
            if (domain == null)
            {
                return null;
            }

            if (domain.root is CompoundTask compound)
            {
                return compound;
            }

            if (domain.root != null)
            {
                // 已有非复合 Root：保留，仍视为受保护根节点
                return null;
            }

            Undo.SetCurrentGroupName("Ensure Domain Root");
            int group = Undo.GetCurrentGroup();
            CompoundTask root = ScriptableObject.CreateInstance<CompoundTask>();
            root.name = "Root";
            root.methods = new List<ExecuteMethod>();
            Undo.RegisterCreatedObjectUndo(root, "Ensure Domain Root");
            AddSubAsset(domain, root);
            Undo.RecordObject(domain, "Ensure Domain Root");
            domain.root = root;
            EditorUtility.SetDirty(domain);
            AssetDatabase.SaveAssets();
            Undo.CollapseUndoOperations(group);
            return root;
        }

        /// <summary>工程内全部 Domain 资产，按名称排序。</summary>
        public static List<Domain> FindAllDomains()
        {
            var list = new List<Domain>();
            string[] guids = AssetDatabase.FindAssets("t:Domain");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                Domain domain = AssetDatabase.LoadAssetAtPath<Domain>(path);
                if (domain != null)
                {
                    list.Add(domain);
                }
            }

            list.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return list;
        }

        public static CompoundTask CreateCompoundTask(Domain domain, string name, bool saveAssets = false)
        {
            var task = ScriptableObject.CreateInstance<CompoundTask>();
            task.name = SanitizeFileName(name);
            task.methods = new List<ExecuteMethod>();
            Undo.RegisterCreatedObjectUndo(task, "Create Compound Task");
            AddSubAsset(domain, task, saveAssets);
            return task;
        }

        public static List<Type> GetConcretePrimitiveTaskTypes()
        {
            return CollectConcreteScriptableTypes(typeof(PrimitiveTask));
        }

        public static List<Type> GetConcreteSensorTypes()
        {
            return CollectConcreteScriptableTypes(typeof(Sensor));
        }

        public static PrimitiveTask CreatePrimitiveTask(
            Domain domain,
            string name,
            Type concreteType,
            bool saveAssets = false)
        {
            if (concreteType == null
                || !typeof(PrimitiveTask).IsAssignableFrom(concreteType)
                || concreteType.IsAbstract)
            {
                throw new ArgumentException("需要可实例化的 PrimitiveTask 子类。", nameof(concreteType));
            }

            var task = (PrimitiveTask)ScriptableObject.CreateInstance(concreteType);
            task.name = SanitizeFileName(string.IsNullOrWhiteSpace(name) ? concreteType.Name : name);
            task.preconditions = new List<ulong>();
            task.effects = new List<Effect>();
            Undo.RegisterCreatedObjectUndo(task, "Create Primitive Task");
            AddSubAsset(domain, task, saveAssets);
            return task;
        }

        public static Sensor CreateSensor(Domain domain, string name, Type concreteType)
        {
            if (concreteType == null
                || !typeof(Sensor).IsAssignableFrom(concreteType)
                || concreteType.IsAbstract)
            {
                throw new ArgumentException("需要可实例化的 Sensor 子类。", nameof(concreteType));
            }

            var sensor = (Sensor)ScriptableObject.CreateInstance(concreteType);
            sensor.name = SanitizeFileName(string.IsNullOrWhiteSpace(name) ? concreteType.Name : name);
            sensor.worldKeys = new List<uint>();
            Undo.RegisterCreatedObjectUndo(sensor, "Create Sensor");
            AddSubAsset(domain, sensor);

            Undo.RecordObject(domain, "Create Sensor");
            if (domain.sensors == null)
            {
                domain.sensors = new List<Sensor>();
            }

            domain.sensors.Add(sensor);
            EditorUtility.SetDirty(domain);
            return sensor;
        }

        private static List<Type> CollectConcreteScriptableTypes(Type baseType)
        {
            var list = new List<Type>();
            TypeCache.TypeCollection types = TypeCache.GetTypesDerivedFrom(baseType);
            for (int i = 0; i < types.Count; i++)
            {
                Type type = types[i];
                if (type == null || type.IsAbstract || type.IsGenericTypeDefinition)
                {
                    continue;
                }

                if (!typeof(ScriptableObject).IsAssignableFrom(type))
                {
                    continue;
                }

                list.Add(type);
            }

            list.Sort((a, b) => string.Compare(a.FullName, b.FullName, StringComparison.Ordinal));
            return list;
        }

        /// <summary>仅允许在 Root 为空时设置；已有 Root 后不可更换。</summary>
        public static void SetRoot(Domain domain, BaseTask root)
        {
            if (domain == null || root == null)
            {
                return;
            }

            if (domain.root != null && !ReferenceEquals(domain.root, root))
            {
                Debug.LogWarning("Domain Root 已固定，不可更换。");
                return;
            }

            if (ReferenceEquals(domain.root, root))
            {
                return;
            }

            Undo.RecordObject(domain, "Set Domain Root");
            domain.root = root;
            EditorUtility.SetDirty(domain);
        }

        public static void RemoveSensor(Domain domain, Sensor sensor)
        {
            if (domain == null || sensor == null)
            {
                return;
            }

            Undo.SetCurrentGroupName("Delete Sensor");
            int group = Undo.GetCurrentGroup();
            if (domain.sensors != null)
            {
                Undo.RecordObject(domain, "Delete Sensor");
                domain.sensors.Remove(sensor);
                EditorUtility.SetDirty(domain);
            }

            DestroySubAsset(domain, sensor);
            Undo.CollapseUndoOperations(group);
        }

        public static void DestroySubAsset(Domain domain, ScriptableObject asset)
        {
            if (asset == null)
            {
                return;
            }

            if (IsRootTask(domain, asset))
            {
                Debug.LogWarning("Root Task 不可单独删除，请删除整个 Domain。");
                return;
            }

            Undo.SetCurrentGroupName("Delete Sub Asset");
            int group = Undo.GetCurrentGroup();
            DetachTaskReferences(domain, asset as BaseTask);
            if (asset != null)
            {
                Undo.DestroyObjectImmediate(asset);
            }

            if (domain != null)
            {
                EditorUtility.SetDirty(domain);
            }

            // 不在此处 SaveAssets，否则 Undo 删子资产经常无法还原
            Undo.CollapseUndoOperations(group);
        }

        public static void RenameTaskAsset(BaseTask task, string newName)
        {
            RenameObject(task, newName);
        }

        public static void RenameObject(UnityEngine.Object obj, string newName)
        {
            if (obj == null || string.IsNullOrWhiteSpace(newName))
            {
                return;
            }

            string safe = SanitizeFileName(newName);
            if (obj.name == safe)
            {
                return;
            }

            Undo.RecordObject(obj, "Rename");
            if (obj is Domain domain)
            {
                string path = AssetDatabase.GetAssetPath(domain);
                if (!string.IsNullOrEmpty(path))
                {
                    string err = AssetDatabase.RenameAsset(path, safe);
                    if (!string.IsNullOrEmpty(err))
                    {
                        Debug.LogWarning(err);
                        return;
                    }
                }
            }

            obj.name = safe;
            EditorUtility.SetDirty(obj);
            AssetDatabase.SaveAssets();
        }

        public static Domain DuplicateDomain(Domain domain)
        {
            if (domain == null)
            {
                return null;
            }

            string path = AssetDatabase.GetAssetPath(domain);
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            string dir = Path.GetDirectoryName(path)?.Replace('\\', '/') ?? AssetRoot;
            string newPath = AssetDatabase.GenerateUniqueAssetPath($"{dir}/{domain.name}.asset");
            if (!AssetDatabase.CopyAsset(path, newPath))
            {
                return null;
            }

            AssetDatabase.SaveAssets();
            Domain copy = AssetDatabase.LoadAssetAtPath<Domain>(newPath);
            if (copy != null)
            {
                Undo.RegisterCreatedObjectUndo(copy, "Duplicate Domain");
            }

            return copy;
        }

        public static BaseTask DuplicateTask(Domain domain, BaseTask task)
        {
            if (domain == null || task == null)
            {
                return null;
            }

            BaseTask copy = UnityEngine.Object.Instantiate(task);
            copy.name = SanitizeFileName(task.name + "_Copy");
            Undo.RegisterCreatedObjectUndo(copy, "Duplicate Task");
            AddSubAsset(domain, copy);
            return copy;
        }

        public static Sensor DuplicateSensor(Domain domain, Sensor sensor)
        {
            if (domain == null || sensor == null)
            {
                return null;
            }

            Sensor copy = UnityEngine.Object.Instantiate(sensor);
            copy.name = SanitizeFileName(sensor.name + "_Copy");
            Undo.RegisterCreatedObjectUndo(copy, "Duplicate Sensor");
            AddSubAsset(domain, copy);

            Undo.RecordObject(domain, "Duplicate Sensor");
            if (domain.sensors == null)
            {
                domain.sensors = new List<Sensor>();
            }

            domain.sensors.Add(copy);
            EditorUtility.SetDirty(domain);
            return copy;
        }

        public static void DeleteDomain(Domain domain)
        {
            if (domain == null)
            {
                return;
            }

            string path = AssetDatabase.GetAssetPath(domain);
            if (!string.IsNullOrEmpty(path))
            {
                // AssetDatabase.DeleteAsset 自带 Undo
                Undo.SetCurrentGroupName("Delete Domain");
                AssetDatabase.DeleteAsset(path);
            }
        }

        /// <summary>
        /// Domain 关注的 WorldKey：Sensor + 所有 Condition / Effect 去重汇总。
        /// </summary>
        public static List<uint> CollectWatchedWorldKeys(Domain domain)
        {
            var result = new List<uint>();
            var seen = new HashSet<uint>();
            if (domain == null)
            {
                return result;
            }

            void AddKey(uint key)
            {
                key &= 0xFFFFFFu;
                if (seen.Add(key))
                {
                    result.Add(key);
                }
            }

            if (domain.sensors != null)
            {
                for (int i = 0; i < domain.sensors.Count; i++)
                {
                    Sensor sensor = domain.sensors[i];
                    if (sensor?.worldKeys == null)
                    {
                        continue;
                    }

                    for (int k = 0; k < sensor.worldKeys.Count; k++)
                    {
                        AddKey(sensor.worldKeys[k]);
                    }
                }
            }

            List<BaseTask> tasks = CollectTasks(domain);
            for (int i = 0; i < tasks.Count; i++)
            {
                BaseTask task = tasks[i];
                if (task is PrimitiveTask primitive)
                {
                    AddConditionKeys(primitive.preconditions, AddKey);
                    if (primitive.effects != null)
                    {
                        for (int e = 0; e < primitive.effects.Count; e++)
                        {
                            Effect effect = primitive.effects[e];
                            if (effect != null)
                            {
                                AddKey(effect.worldKey);
                            }
                        }
                    }
                }
                else if (task is CompoundTask compound && compound.methods != null)
                {
                    for (int m = 0; m < compound.methods.Count; m++)
                    {
                        ExecuteMethod method = compound.methods[m];
                        if (method == null)
                        {
                            continue;
                        }

                        AddConditionKeys(method.preconditions, AddKey);
                    }
                }
            }

            return result;
        }

        private static void AddConditionKeys(List<ulong> conditions, Action<uint> addKey)
        {
            if (conditions == null || addKey == null)
            {
                return;
            }

            for (int i = 0; i < conditions.Count; i++)
            {
                Condition c = conditions[i];
                addKey(c.WorldKey);
            }
        }

        public static List<BaseTask> CollectTasks(Domain domain)
        {
            var list = new List<BaseTask>();
            if (domain == null)
            {
                return list;
            }

            string path = AssetDatabase.GetAssetPath(domain);
            if (string.IsNullOrEmpty(path))
            {
                return list;
            }

            UnityEngine.Object[] all = AssetDatabase.LoadAllAssetsAtPath(path);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] is BaseTask task)
                {
                    list.Add(task);
                }
            }

            return list;
        }

        /// <summary>
        /// 嵌套 methods/tasks 变更请用这个，RecordObject 对 Serializable 嵌套列表经常 Undo 无效。
        /// </summary>
        public static void RecordComplete(UnityEngine.Object obj, string undoName)
        {
            if (obj != null)
            {
                Undo.RegisterCompleteObjectUndo(obj, undoName);
            }
        }

        private static void AddSubAsset(Domain domain, ScriptableObject asset, bool saveAssets = true)
        {
            AssetDatabase.AddObjectToAsset(asset, domain);
            UniHtnAssetIcons.ApplyIcon(asset);
            if (domain != null)
            {
                EditorUtility.SetDirty(domain);
            }

            // 热路径里立刻 SaveAssets 会让随后的 Undo 对子资产无效；仅在明确要求时保存
            if (saveAssets)
            {
                AssetDatabase.SaveAssets();
            }
        }

        private static void DetachTaskReferences(Domain domain, BaseTask removed)
        {
            if (domain == null || removed == null)
            {
                return;
            }

            RecordComplete(domain, "Detach Task References");
            if (domain.root == removed)
            {
                domain.root = null;
            }

            List<BaseTask> tasks = CollectTasks(domain);
            for (int i = 0; i < tasks.Count; i++)
            {
                if (tasks[i] is CompoundTask compound && compound.methods != null)
                {
                    RecordComplete(compound, "Detach Task References");
                    for (int m = 0; m < compound.methods.Count; m++)
                    {
                        ExecuteMethod method = compound.methods[m];
                        if (method?.tasks == null)
                        {
                            continue;
                        }

                        for (int t = method.tasks.Count - 1; t >= 0; t--)
                        {
                            if (method.tasks[t] == removed)
                            {
                                method.tasks.RemoveAt(t);
                            }
                        }
                    }

                    EditorUtility.SetDirty(compound);
                }
            }

            EditorUtility.SetDirty(domain);
        }

        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "NewAsset";
            }

            foreach (char c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '_');
            }

            return name.Trim();
        }
    }
}
