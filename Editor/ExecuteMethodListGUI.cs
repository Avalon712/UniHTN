using System.Collections.Generic;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UniHTN.Editor
{
    /// <summary>
    /// List&lt;ExecuteMethod&gt;：使用 Unity 原生 ReorderableList 风格（外层 List + 元素边框）。
    /// </summary>
    public static class ExecuteMethodListGUI
    {
        private static readonly Dictionary<string, ReorderableList> MethodLists = new Dictionary<string, ReorderableList>();
        private static readonly Dictionary<string, ReorderableList> TaskLists = new Dictionary<string, ReorderableList>();
        private static readonly Dictionary<string, bool> Foldouts = new Dictionary<string, bool>();

        private const float HeaderRow = 21f;
        private const float MethodsHeaderH = 26f;
        private const float BodyPad = 4f;

        public static void DrawLayout(SerializedProperty methodsProp)
        {
            if (methodsProp == null || !methodsProp.isArray)
            {
                return;
            }

            string rootKey = CacheKey(methodsProp) + ":root";
            bool expanded = GetFoldout(rootKey, true);
            expanded = DrawMethodsHeader(expanded, methodsProp.arraySize);
            SetFoldout(rootKey, expanded);

            if (expanded)
            {
                GetOrCreateMethodsList(methodsProp).DoLayoutList();
            }
        }

        /// <summary>
        /// 常驻底色的 Methods 标题栏（折叠时也可见），比默认 FoldoutHeader 更高。
        /// </summary>
        private static bool DrawMethodsHeader(bool expanded, int count)
        {
            Rect rect = GUILayoutUtility.GetRect(0f, MethodsHeaderH, GUILayout.ExpandWidth(true));

            if (Event.current.type == EventType.Repaint)
            {
                // 恢复 Unity List 标题底样式；不再额外画底部分隔黑线
                if (ReorderableList.defaultBehaviours != null)
                {
                    ReorderableList.defaultBehaviours.DrawHeaderBackground(rect);
                }
                else
                {
                    EditorGUI.DrawRect(rect, EditorGUIUtility.isProSkin
                        ? new Color(0.25f, 0.25f, 0.25f, 1f)
                        : new Color(0.65f, 0.65f, 0.65f, 1f));
                }
            }

            Rect foldRect = new Rect(rect.x + 4f, rect.y, rect.width - 8f, rect.height);
            return EditorGUI.Foldout(foldRect, expanded, $"Methods ({count})", true, EditorStyles.foldoutHeader);
        }

        private static string CacheKey(SerializedProperty property)
        {
            Object target = property.serializedObject != null ? property.serializedObject.targetObject : null;
            int id = target != null ? target.GetInstanceID() : 0;
            return id + ":" + property.propertyPath;
        }

        private static ReorderableList GetOrCreateMethodsList(SerializedProperty property)
        {
            string key = CacheKey(property);
            if (MethodLists.TryGetValue(key, out ReorderableList existing) && existing != null)
            {
                existing.serializedProperty = property;
                return existing;
            }

            // displayHeader=false：外层已用 FoldoutHeaderGroup 显示 Methods 标题
            ReorderableList list = null;
            list = new ReorderableList(property.serializedObject, property, true, false, true, true)
            {
                elementHeightCallback = index =>
                {
                    SerializedProperty methods = list.serializedProperty;
                    if (methods == null || index < 0 || index >= methods.arraySize)
                    {
                        return HeaderRow + 4f;
                    }

                    string foldKey = FoldKey(methods, index);
                    if (!GetFoldout(foldKey, index == 0))
                    {
                        return HeaderRow + 2f;
                    }

                    SerializedProperty method = methods.GetArrayElementAtIndex(index);
                    SerializedProperty pre = method.FindPropertyRelative("preconditions");
                    SerializedProperty tasks = method.FindPropertyRelative("tasks");

                    float h = HeaderRow + BodyPad * 2f;
                    h += EditorGUIUtility.singleLineHeight + 2f; // Name
                    h += 4f;
                    if (pre != null)
                    {
                        h += ListConditionDrawer.GetHeight(pre);
                    }

                    h += 4f + EditorGUIUtility.singleLineHeight; // Tasks label spacing via list header
                    if (tasks != null)
                    {
                        h += GetOrCreateTasksList(tasks).GetHeight();
                    }

                    SerializedProperty tasksProp = tasks;
                    int taskCount = tasksProp != null ? tasksProp.arraySize : 0;
                    if (taskCount < 1)
                    {
                        h += EditorGUIUtility.singleLineHeight * 2.2f + 4f; // helpbox
                    }

                    h += BodyPad;
                    return h;
                },
                drawElementCallback = (rect, index, active, focused) =>
                {
                    SerializedProperty methods = list.serializedProperty;
                    if (methods == null || index < 0 || index >= methods.arraySize)
                    {
                        return;
                    }

                    DrawMethodElement(rect, methods, index);
                },
                onAddCallback = l =>
                {
                    SerializedProperty methods = l.serializedProperty;
                    methods.arraySize++;
                    SerializedProperty created = methods.GetArrayElementAtIndex(methods.arraySize - 1);
                    created.FindPropertyRelative("name").stringValue = $"Method{methods.arraySize - 1}";
                    created.FindPropertyRelative("preconditions").arraySize = 0;
                    created.FindPropertyRelative("tasks").arraySize = 0;
                    methods.serializedObject.ApplyModifiedProperties();
                }
            };

            MethodLists[key] = list;
            return list;
        }

        private static void DrawMethodElement(Rect rect, SerializedProperty methods, int index)
        {
            SerializedProperty method = methods.GetArrayElementAtIndex(index);
            SerializedProperty nameProp = method.FindPropertyRelative("name");
            SerializedProperty pre = method.FindPropertyRelative("preconditions");
            SerializedProperty tasks = method.FindPropertyRelative("tasks");

            string methodName = nameProp != null && !string.IsNullOrEmpty(nameProp.stringValue)
                ? nameProp.stringValue
                : $"Method{index}";
            int preCount = pre != null ? pre.arraySize : 0;
            int taskCount = tasks != null ? tasks.arraySize : 0;

            string foldKey = FoldKey(methods, index);
            bool expanded = GetFoldout(foldKey, index == 0);

            // 顶行：无额外高亮底，只用 Unity 元素默认底 + foldout
            Rect row = new Rect(rect.x, rect.y, rect.width, HeaderRow);
            Rect foldRect = new Rect(row.x, row.y, 16f, row.height);
            expanded = EditorGUI.Foldout(foldRect, expanded, GUIContent.none, true);
            SetFoldout(foldKey, expanded);

            Texture icon = UniHtnAssetIcons.MethodIcon;
            float x = row.x + 16f;
            if (icon != null)
            {
                GUI.DrawTexture(new Rect(x, row.y + 2f, 16f, 16f), icon, ScaleMode.ScaleToFit);
                x += 18f;
            }

            EditorGUI.LabelField(
                new Rect(x, row.y, row.width - (x - row.x) - 110f, row.height),
                $"Element {index}:  {methodName}",
                EditorStyles.boldLabel);

            EditorGUI.LabelField(
                new Rect(row.xMax - 108f, row.y, 108f, row.height),
                $"pre {preCount} · tasks {taskCount}",
                EditorStyles.miniLabel);

            if (!expanded)
            {
                return;
            }

            float y = row.yMax + BodyPad;
            float labelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 50f;

            Rect nameRect = new Rect(rect.x, y, rect.width, EditorGUIUtility.singleLineHeight);
            if (nameProp != null)
            {
                EditorGUI.BeginChangeCheck();
                string n = EditorGUI.TextField(nameRect, "Name", nameProp.stringValue);
                if (EditorGUI.EndChangeCheck())
                {
                    nameProp.stringValue = n;
                }
            }

            y = nameRect.yMax + 4f;

            if (pre != null)
            {
                float preH = ListConditionDrawer.GetHeight(pre);
                ListConditionDrawer.Draw(new Rect(rect.x, y, rect.width, preH), pre);
                y += preH + 4f;
            }

            if (tasks != null)
            {
                ReorderableList taskList = GetOrCreateTasksList(tasks);
                float taskH = taskList.GetHeight();
                taskList.DoList(new Rect(rect.x, y, rect.width, taskH));
                y += taskH + 2f;
            }

            if (taskCount < 1)
            {
                Rect help = new Rect(rect.x, y, rect.width, EditorGUIUtility.singleLineHeight * 2.1f);
                EditorGUI.HelpBox(help, "Each method needs at least one task.", MessageType.Warning);
            }

            EditorGUIUtility.labelWidth = labelWidth;
        }

        /// <summary>Method Inspector：可拖拽排序的 Tasks 列表。</summary>
        public static bool DrawTasksListLayout(SerializedProperty tasksProp)
        {
            if (tasksProp == null || !tasksProp.isArray)
            {
                return false;
            }

            ReorderableList list = GetOrCreateTasksList(tasksProp);
            Rect rect = GUILayoutUtility.GetRect(1f, list.GetHeight(), GUILayout.ExpandWidth(true));
            EditorGUI.BeginChangeCheck();
            list.DoList(rect);
            return EditorGUI.EndChangeCheck();
        }

        private static ReorderableList GetOrCreateTasksList(SerializedProperty tasksProp)
        {
            string key = CacheKey(tasksProp);
            if (TaskLists.TryGetValue(key, out ReorderableList existing) && existing != null)
            {
                existing.serializedProperty = tasksProp;
                return existing;
            }

            ReorderableList list = null;
            list = new ReorderableList(tasksProp.serializedObject, tasksProp, true, true, true, true)
            {
                drawHeaderCallback = rect => EditorGUI.LabelField(rect, $"Tasks  ({list.serializedProperty.arraySize})"),
                elementHeight = EditorGUIUtility.singleLineHeight + 4f,
                drawElementCallback = (rect, index, active, focused) =>
                {
                    SerializedProperty tasks = list.serializedProperty;
                    if (tasks == null || index < 0 || index >= tasks.arraySize)
                    {
                        return;
                    }

                    SerializedProperty element = tasks.GetArrayElementAtIndex(index);
                    rect.y += 2f;
                    rect.height = EditorGUIUtility.singleLineHeight;
                    float indexW = 22f;
                    EditorGUI.LabelField(new Rect(rect.x, rect.y, indexW, rect.height), index.ToString(), EditorStyles.miniLabel);

                    Object current = element.objectReferenceValue;
                    Object next = EditorGUI.ObjectField(
                        new Rect(rect.x + indexW, rect.y, rect.width - indexW, rect.height),
                        current,
                        typeof(BaseTask),
                        false);
                    if (next != current)
                    {
                        var owner = tasks.serializedObject.targetObject as CompoundTask;
                        Domain domain = FindDomainOf(owner);
                        if (next is CompoundTask shared
                            && shared != current
                            && DomainAssetService.IsCompoundReferenced(domain, shared))
                        {
                            CompoundTask copy = DomainAssetService.DuplicateCompound(domain, shared);
                            if (copy != null)
                            {
                                next = copy;
                            }
                        }

                        if (next == null
                            || (next is BaseTask task
                                && DomainAssetService.CanAddTaskToMethod(domain, owner, task)))
                        {
                            element.objectReferenceValue = next;
                        }
                    }
                },
                onAddCallback = l =>
                {
                    SerializedProperty tasks = l.serializedProperty;
                    tasks.arraySize++;
                    tasks.GetArrayElementAtIndex(tasks.arraySize - 1).objectReferenceValue = null;
                    tasks.serializedObject.ApplyModifiedProperties();
                },
                onReorderCallback = _ =>
                {
                    // 顺序变化由调用方 ApplyModifiedProperties 后 ReloadGraph
                }
            };

            TaskLists[key] = list;
            return list;
        }

        private static Domain FindDomainOf(CompoundTask owner)
        {
            if (owner == null)
            {
                return null;
            }

            string path = AssetDatabase.GetAssetPath(owner);
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            return AssetDatabase.LoadAssetAtPath<Domain>(path);
        }

        private static string FoldKey(SerializedProperty methodsProp, int index)
        {
            Object target = methodsProp.serializedObject.targetObject;
            int id = target != null ? target.GetInstanceID() : 0;
            return id + ":method:" + index;
        }

        private static bool GetFoldout(string key, bool defaultValue)
        {
            if (Foldouts.TryGetValue(key, out bool v))
            {
                return v;
            }

            Foldouts[key] = defaultValue;
            return defaultValue;
        }

        private static void SetFoldout(string key, bool value)
        {
            Foldouts[key] = value;
        }
    }
}
