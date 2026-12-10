using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UniHTN.Editor
{
    /// <summary>
    /// 悬浮 Inspector：支持图节点 / Domain / Task / Sensor。
    /// PrimitiveTask 与 Sensor 通过 CreateCachedEditor 绘制，尊重自定义 Editor 与全部序列化字段。
    /// </summary>
    public sealed class DomainNodeInspector
    {
        private HtnGraphNode _node;
        private Object _asset;
        private SerializedObject _serializedCompound;
        private UnityEditor.Editor _embeddedEditor;
        private Vector2 _scroll;
        private float _contentHeight = 200f;
        private string _methodNameBuffer = string.Empty;

        private const float ContentPad = 12f;

        public string Title
        {
            get
            {
                if (_node != null)
                {
                    return $"Inspector · {_node.title}";
                }

                if (_asset != null)
                {
                    return $"Inspector · {_asset.name}";
                }

                return "Inspector";
            }
        }

        public void Clear()
        {
            _node = null;
            _asset = null;
            _serializedCompound = null;
            DestroyEmbeddedEditor();
        }

        public void SetNode(HtnGraphNode node)
        {
            if (_node == node && _asset == null)
            {
                return;
            }

            _node = node;
            _asset = null;
            _serializedCompound = null;
            DestroyEmbeddedEditor();

            if (node is CompoundTaskNode c)
            {
                _serializedCompound = new SerializedObject(c.Task);
            }
            else if (node is PrimitiveTaskNode p)
            {
                EnsureEmbeddedEditor(p.Task);
            }
            else if (node is MethodNode m)
            {
                ExecuteMethod method = m.GetMethod();
                _methodNameBuffer = method?.name ?? string.Empty;
                if (m.Owner != null)
                {
                    _serializedCompound = new SerializedObject(m.Owner);
                }
            }
        }

        public void SetAsset(Object asset)
        {
            if (_asset == asset && _node == null)
            {
                return;
            }

            _node = null;
            _asset = asset;
            _serializedCompound = null;
            DestroyEmbeddedEditor();

            switch (asset)
            {
                case CompoundTask compound:
                    _serializedCompound = new SerializedObject(compound);
                    break;
                case PrimitiveTask primitive:
                    EnsureEmbeddedEditor(primitive);
                    break;
                case Sensor sensor:
                    EnsureEmbeddedEditor(sensor);
                    break;
                case Domain domain:
                    EnsureEmbeddedEditor(domain);
                    break;
            }
        }

        public void Dispose()
        {
            DestroyEmbeddedEditor();
        }

        public void OnGUI(Rect rect)
        {
            if (rect.width < 8f || rect.height < 8f)
            {
                return;
            }

            UniHtnEditContext.BeginAllowEdit();
            try
            {
                OnGUIAllowed(rect);
            }
            finally
            {
                UniHtnEditContext.EndAllowEdit();
            }
        }

        private void OnGUIAllowed(Rect rect)
        {
            float pad = ContentPad;
            float viewH = Mathf.Max(0f, rect.height - pad * 2f);
            float contentH = Mathf.Max(viewH, _contentHeight);
            bool needScroll = _contentHeight > viewH + 1f;
            float sbW = GetVerticalScrollbarWidth();

            // 无滚动条：左右等宽；有滚动条：贴右缘占满剩余宽度，内容只留左边距
            float leftPad = pad;
            float rightPad = needScroll ? 0f : pad;
            float layoutW = Mathf.Max(0f, rect.width - leftPad - rightPad - (needScroll ? sbW : 0f));
            float maxScroll = Mathf.Max(0f, contentH - viewH);
            _scroll.y = Mathf.Clamp(_scroll.y, 0f, maxScroll);

            Rect clip = new Rect(leftPad, pad, layoutW, viewH);

            float oldLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Clamp(layoutW * 0.33f, 80f, 120f);

            GUI.BeginGroup(clip);
            GUI.BeginGroup(new Rect(0f, -_scroll.y, layoutW, contentH));
            GUILayout.BeginArea(new Rect(0f, 0f, layoutW, contentH));
            EditorGUILayout.BeginVertical(GUILayout.Width(layoutW));

            if (_node == null && _asset == null)
            {
                EditorGUILayout.HelpBox("Select an asset or graph node to edit.", MessageType.Info);
            }
            else if (_node is MethodNode methodNode)
            {
                EditorGUILayout.LabelField("Type", "Method");
                DrawMethod(methodNode);
            }
            else if (_node is CompoundTaskNode compoundNode)
            {
                EditorGUILayout.LabelField("Type", "CompoundTask");
                DrawCompound(compoundNode.Task, compoundNode);
            }
            else if (_asset is CompoundTask compoundAsset)
            {
                EditorGUILayout.LabelField("Type", "CompoundTask");
                DrawCompound(compoundAsset, null);
            }
            else if (_node is PrimitiveTaskNode || _asset is PrimitiveTask)
            {
                PrimitiveTask task = _node is PrimitiveTaskNode pn ? pn.Task : (PrimitiveTask)_asset;
                DrawScriptableWithEmbeddedEditor(task, "PrimitiveTask", pnOrNull: _node as PrimitiveTaskNode);
            }
            else if (_asset is Sensor sensor)
            {
                DrawScriptableWithEmbeddedEditor(sensor, "Sensor", pnOrNull: null);
            }
            else if (_asset is Domain domain)
            {
                DrawDomain(domain);
            }

            EditorGUILayout.Space(6);
            EditorGUILayout.EndVertical();

            if (Event.current.type == EventType.Repaint)
            {
                _contentHeight = Mathf.Max(viewH, GUILayoutUtility.GetLastRect().yMax + 8f);
            }

            GUILayout.EndArea();
            GUI.EndGroup();
            GUI.EndGroup();

            if (needScroll)
            {
                Rect sbRect = new Rect(rect.width - sbW, pad, sbW, viewH);
                _scroll.y = GUI.VerticalScrollbar(sbRect, _scroll.y, viewH, 0f, contentH);
            }

            EditorGUIUtility.labelWidth = oldLabelWidth;
            HandleScrollWheel(clip, viewH);
        }

        private void HandleScrollWheel(Rect viewRect, float viewH)
        {
            Event e = Event.current;
            if (e.type != EventType.ScrollWheel || !viewRect.Contains(e.mousePosition))
            {
                return;
            }

            float maxY = Mathf.Max(0f, _contentHeight - viewH);
            _scroll.y = Mathf.Clamp(_scroll.y + e.delta.y * 15f, 0f, maxY);
            e.Use();
        }

        private static float GetVerticalScrollbarWidth()
        {
            float w = GUI.skin != null ? GUI.skin.verticalScrollbar.fixedWidth : 0f;
            return w > 0.5f ? w : 14f;
        }

        private void DrawDomain(Domain domain)
        {
            EditorGUILayout.LabelField("Type", "Domain");
            EditorGUI.BeginChangeCheck();
            string name = EditorGUILayout.TextField("Name", domain.name);
            if (EditorGUI.EndChangeCheck())
            {
                DomainAssetService.RenameObject(domain, name);
            }

            EditorGUILayout.ObjectField("Asset", domain, typeof(Domain), false);
            EditorGUI.BeginDisabledGroup(true);
            EditorGUILayout.ObjectField("Root", domain.root, typeof(BaseTask), false);
            EditorGUI.EndDisabledGroup();

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Watched WorldKeys", EditorStyles.boldLabel);
            List<uint> keys = DomainAssetService.CollectWatchedWorldKeys(domain);
            if (keys.Count == 0)
            {
                EditorGUILayout.HelpBox("尚无 Sensor 注册 WorldKey。", MessageType.None);
            }
            else
            {
                for (int i = 0; i < keys.Count; i++)
                {
                    EditorGUILayout.LabelField(WorldKeyLookup.GetDisplayName(keys[i]), EditorStyles.miniLabel);
                }
            }

            EditorGUILayout.Space(6);
            EnsureEmbeddedEditor(domain);
            if (_embeddedEditor != null)
            {
                EditorGUILayout.LabelField("Serialized", EditorStyles.boldLabel);
                _embeddedEditor.OnInspectorGUI();
            }
        }

        private void DrawScriptableWithEmbeddedEditor(Object target, string typeLabel, PrimitiveTaskNode pnOrNull)
        {
            if (target == null)
            {
                return;
            }

            EditorGUILayout.LabelField("Type", $"{typeLabel} ({target.GetType().Name})");

            EditorGUI.BeginChangeCheck();
            string name = EditorGUILayout.TextField("Name", target.name);
            if (EditorGUI.EndChangeCheck())
            {
                DomainAssetService.RenameObject(target, name);
                pnOrNull?.SetTitleText(target.name);
            }

            EditorGUILayout.Space(4);

            // PrimitiveTask：框架字段手动画（Condition 列表），其余字段交给默认/自定义 Editor
            if (target is PrimitiveTask)
            {
                var so = new SerializedObject(target);
                so.Update();
                SerializedProperty pre = so.FindProperty("preconditions");
                if (pre != null)
                {
                    ListConditionDrawer.DrawLayout(pre);
                }

                SerializedProperty effects = so.FindProperty("effects");
                if (effects != null)
                {
                    EffectListDrawer.DrawLayout(effects);
                }

                if (so.ApplyModifiedProperties() && pnOrNull is PrimitiveTaskNode primitiveNode)
                {
                    primitiveNode.RefreshBody();
                }

                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("Custom", EditorStyles.boldLabel);
                DrawRemainingProperties(target, "m_Script", "preconditions", "effects");
                return;
            }

            if (target is Sensor)
            {
                var so = new SerializedObject(target);
                so.Update();
                SerializedProperty keys = so.FindProperty("worldKeys");
                if (keys != null)
                {
                    ListWorldKeyDrawer.DrawLayout(keys);
                }

                so.ApplyModifiedProperties();

                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("Custom", EditorStyles.boldLabel);
                DrawRemainingProperties(target, "m_Script", "worldKeys");
                return;
            }

            EnsureEmbeddedEditor(target);
            if (_embeddedEditor != null)
            {
                _embeddedEditor.OnInspectorGUI();
            }
        }

        private static void DrawRemainingProperties(Object target, params string[] skipNames)
        {
            var so = new SerializedObject(target);
            so.Update();
            SerializedProperty iterator = so.GetIterator();
            bool enterChildren = true;
            while (iterator.NextVisible(enterChildren))
            {
                enterChildren = false;
                bool skip = false;
                for (int i = 0; i < skipNames.Length; i++)
                {
                    if (iterator.name == skipNames[i])
                    {
                        skip = true;
                        break;
                    }
                }

                if (skip)
                {
                    continue;
                }

                EditorGUILayout.PropertyField(iterator, true);
            }

            so.ApplyModifiedProperties();
        }

        private void DrawCompound(CompoundTask task, CompoundTaskNode node)
        {
            if (task == null)
            {
                return;
            }

            EditorGUI.BeginChangeCheck();
            string name = EditorGUILayout.TextField("Name", task.name);
            if (EditorGUI.EndChangeCheck())
            {
                DomainAssetService.RenameTaskAsset(task, name);
                node?.SetTitleText(task.name);
            }

            EditorGUILayout.Space(6);
            _serializedCompound ??= new SerializedObject(task);
            _serializedCompound.Update();
            SerializedProperty methods = _serializedCompound.FindProperty("methods");
            if (methods != null)
            {
                ExecuteMethodListGUI.DrawLayout(methods);
            }

            if (_serializedCompound.ApplyModifiedProperties())
            {
                // methods 增删/改名/tasks 变化 → 刷新图
                RequestGraphReload();
            }
        }

        private void DrawMethod(MethodNode node)
        {
            ExecuteMethod method = node.GetMethod();
            if (method == null || node.Owner == null)
            {
                EditorGUILayout.HelpBox("方法数据无效。", MessageType.Warning);
                return;
            }

            bool needGraphReload = false;
            bool needNodeRefresh = false;

            EditorGUI.BeginChangeCheck();
            _methodNameBuffer = EditorGUILayout.TextField("Name", _methodNameBuffer);
            if (EditorGUI.EndChangeCheck())
            {
                DomainAssetService.RecordComplete(node.Owner, "Rename Method");
                method.name = _methodNameBuffer;
                node.SetTitleText(method.name);
                EditorUtility.SetDirty(node.Owner);
                // 只刷新标题/复合出港标签，禁止整图 Rebuild（会丢掉当前选中）
                needNodeRefresh = true;
            }

            _serializedCompound ??= new SerializedObject(node.Owner);
            _serializedCompound.Update();
            SerializedProperty methods = _serializedCompound.FindProperty("methods");
            SerializedProperty methodProp = null;
            SerializedProperty tasksProp = null;
            if (methods != null && node.MethodIndex >= 0 && node.MethodIndex < methods.arraySize)
            {
                methodProp = methods.GetArrayElementAtIndex(node.MethodIndex);
                tasksProp = methodProp.FindPropertyRelative("tasks");
            }

            EditorGUILayout.Space(4);
            if (tasksProp != null)
            {
                if (ExecuteMethodListGUI.DrawTasksListLayout(tasksProp))
                {
                    needGraphReload = true;
                }
            }
            else
            {
                EditorGUILayout.HelpBox("无法读取 Tasks 列表。", MessageType.Warning);
            }

            if ((tasksProp?.arraySize ?? 0) < 1)
            {
                EditorGUILayout.HelpBox("Each method needs at least one task.", MessageType.Warning);
            }

            DrawAddTaskToMethod(node, method);

            EditorGUILayout.Space(6);
            if (methodProp != null)
            {
                SerializedProperty pre = methodProp.FindPropertyRelative("preconditions");
                if (pre != null)
                {
                    EditorGUI.BeginChangeCheck();
                    ListConditionDrawer.DrawLayout(pre);
                    if (EditorGUI.EndChangeCheck())
                    {
                        needNodeRefresh = true;
                    }
                }
            }

            if (_serializedCompound.ApplyModifiedProperties())
            {
                needGraphReload = true;
            }

            if (needGraphReload)
            {
                RequestGraphReload();
            }
            else if (needNodeRefresh)
            {
                node.RefreshBody();
                UpdateOwnerMethodPortLabel(node);
            }
        }

        private static void UpdateOwnerMethodPortLabel(MethodNode node)
        {
            if (node?.Owner == null)
            {
                return;
            }

            ExecuteMethod method = node.GetMethod();
            DomainEditorWindow[] windows = Resources.FindObjectsOfTypeAll<DomainEditorWindow>();
            for (int w = 0; w < windows.Length; w++)
            {
                DomainEditorWindow window = windows[w];
                if (window == null)
                {
                    continue;
                }

                window.UpdateCompoundMethodPortLabel(node.Owner, node.MethodIndex, method?.name);
                window.RefreshFloatingInspectorTitle();
                window.Repaint();
            }
        }

        private static void RequestGraphReload()
        {
            DomainEditorWindow[] windows = Resources.FindObjectsOfTypeAll<DomainEditorWindow>();
            for (int w = 0; w < windows.Length; w++)
            {
                windows[w].RequestReloadGraph();
            }
        }

        private void DrawAddTaskToMethod(MethodNode node, ExecuteMethod method)
        {
            string path = AssetDatabase.GetAssetPath(node.Owner);
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            // 直接从 Domain 资源路径收集，避免 LoadMainAsset 失败时下拉变空
            Object[] all = AssetDatabase.LoadAllAssetsAtPath(path);
            Domain domain = null;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] is Domain d)
                {
                    domain = d;
                    break;
                }
            }

            var labels = new List<string> { "(添加已有任务…)" };
            var candidates = new List<BaseTask>();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] is not BaseTask task)
                {
                    continue;
                }

                bool copyCompound = task is CompoundTask sharedCompound
                                    && DomainAssetService.IsCompoundReferenced(domain, sharedCompound);
                if (!copyCompound && !DomainAssetService.CanAddTaskToMethod(domain, node.Owner, task))
                {
                    continue;
                }

                bool already = false;
                if (method.tasks != null && task is not CompoundTask)
                {
                    for (int j = 0; j < method.tasks.Count; j++)
                    {
                        if (method.tasks[j] == task)
                        {
                            already = true;
                            break;
                        }
                    }
                }

                if (already)
                {
                    continue;
                }

                candidates.Add(task);
                string prefix = task is CompoundTask ? "C · " : "P · ";
                labels.Add(prefix + task.name);
            }

            EditorGUI.BeginChangeCheck();
            int pick = EditorGUILayout.Popup("Add Task", 0, labels.ToArray());
            if (EditorGUI.EndChangeCheck() && pick > 0 && pick <= candidates.Count)
            {
                DomainAssetService.RecordComplete(node.Owner, "Add Task To Method");
                method.tasks ??= new List<BaseTask>();
                BaseTask added = candidates[pick - 1];
                if (added is CompoundTask shared
                    && DomainAssetService.IsCompoundReferenced(domain, shared))
                {
                    CompoundTask copy = DomainAssetService.DuplicateCompound(domain, shared);
                    if (copy != null)
                    {
                        added = copy;
                    }
                }

                method.tasks.Add(added);
                EditorUtility.SetDirty(node.Owner);
                RequestGraphReload();
            }
        }

        /// <summary>Undo/Redo 后重建 SerializedObject，避免旧缓存写回把还原盖掉。</summary>
        public void OnUndoRedo()
        {
            if (_node != null)
            {
                HtnGraphNode node = _node;
                _node = null;
                SetNode(node);
                return;
            }

            if (_asset != null)
            {
                Object asset = _asset;
                _asset = null;
                SetAsset(asset);
            }
        }

        private void EnsureEmbeddedEditor(Object target)
        {
            if (target == null)
            {
                DestroyEmbeddedEditor();
                return;
            }

            UnityEditor.Editor.CreateCachedEditor(target, null, ref _embeddedEditor);
        }

        private void DestroyEmbeddedEditor()
        {
            if (_embeddedEditor != null)
            {
                Object.DestroyImmediate(_embeddedEditor);
                _embeddedEditor = null;
            }
        }
    }
}
