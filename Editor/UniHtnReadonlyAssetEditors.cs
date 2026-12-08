using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    /// <summary>
    /// Domain / Task / Sensor 在 Unity Inspector 中只读，引导到 Domain Editor。
    /// Domain Editor 内通过 <see cref="UniHtnEditContext"/> 允许编辑。
    /// </summary>
    public static class UniHtnReadonlyInspectorUtil
    {
        public static void DrawOpenButton(Object target)
        {
            EditorGUILayout.Space(4f);
            EditorGUILayout.HelpBox(
                "该资源只能在 Domain Editor 中创建与修改。\n当前 Inspector 为只读预览。",
                MessageType.Info);
            EditorGUILayout.Space(4f);

            if (GUILayout.Button("Open Domain Editor", GUILayout.Height(28f)))
            {
                DomainEditorWindow.Open(ResolveDomain(target));
            }

            EditorGUILayout.Space(8f);
        }

        public static Domain ResolveDomain(Object target)
        {
            if (target is Domain domain)
            {
                return domain;
            }

            if (target == null)
            {
                return null;
            }

            string path = AssetDatabase.GetAssetPath(target);
            return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Domain>(path);
        }

        /// <summary>绘制除跳过字段外的其余可见属性（与 Domain Editor 一致）。</summary>
        public static void DrawRemainingProperties(Object target, params string[] skipNames)
        {
            if (target == null)
            {
                return;
            }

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
    }

    [CustomEditor(typeof(Domain))]
    [CanEditMultipleObjects]
    public sealed class DomainInspector : UnityEditor.Editor
    {
        private void OnEnable()
        {
            UniHtnAssetIcons.ApplyIcon(target);
            if (target is Domain domain)
            {
                UniHtnAssetIcons.ApplyIcon(domain.root);
                if (domain.sensors != null)
                {
                    for (int i = 0; i < domain.sensors.Count; i++)
                    {
                        UniHtnAssetIcons.ApplyIcon(domain.sensors[i]);
                    }
                }
            }
        }

        public override void OnInspectorGUI()
        {
            if (UniHtnEditContext.AllowEdit)
            {
                DrawDefaultInspector();
                return;
            }

            UniHtnReadonlyInspectorUtil.DrawOpenButton(target);

            var domain = (Domain)target;
            EditorGUI.BeginDisabledGroup(true);
            EditorGUILayout.ObjectField("Script", MonoScript.FromScriptableObject(domain), typeof(MonoScript), false);
            EditorGUILayout.ObjectField("Root", domain.root, typeof(BaseTask), false);

            EditorGUILayout.LabelField("Sensors", EditorStyles.boldLabel);
            var sensors = domain.sensors;
            if (sensors == null || sensors.Count == 0)
            {
                EditorGUILayout.LabelField("（空）", EditorStyles.miniLabel);
            }
            else
            {
                for (int i = 0; i < sensors.Count; i++)
                {
                    EditorGUILayout.ObjectField($"Element {i}", sensors[i], typeof(Sensor), false);
                }
            }

            EditorGUI.EndDisabledGroup();
        }
    }

    [CustomEditor(typeof(CompoundTask))]
    [CanEditMultipleObjects]
    public sealed class CompoundTaskEditor : UnityEditor.Editor
    {
        private void OnEnable() => UniHtnAssetIcons.ApplyIcon(target);

        public override void OnInspectorGUI()
        {
            if (UniHtnEditContext.AllowEdit)
            {
                DrawEditable();
                return;
            }

            UniHtnReadonlyInspectorUtil.DrawOpenButton(target);
            EditorGUI.BeginDisabledGroup(true);
            DrawEditable();
            EditorGUI.EndDisabledGroup();
        }

        private void DrawEditable()
        {
            serializedObject.Update();
            EditorGUILayout.Space(2);
            EditorGUILayout.LabelField("Compound Task", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(target.name, EditorStyles.miniLabel);
            EditorGUILayout.Space(6);

            SerializedProperty methods = serializedObject.FindProperty("methods");
            if (methods != null)
            {
                // 与 Domain Editor 相同：Method 内 Condition / Task 列表规则一致
                ExecuteMethodListGUI.DrawLayout(methods);
            }

            serializedObject.ApplyModifiedProperties();
        }
    }

    [CustomEditor(typeof(PrimitiveTask), true)]
    [CanEditMultipleObjects]
    public sealed class PrimitiveTaskEditor : UnityEditor.Editor
    {
        private void OnEnable() => UniHtnAssetIcons.ApplyIcon(target);

        public override void OnInspectorGUI()
        {
            if (!UniHtnEditContext.AllowEdit)
            {
                UniHtnReadonlyInspectorUtil.DrawOpenButton(target);
                EditorGUI.BeginDisabledGroup(true);
                DrawBody();
                EditorGUI.EndDisabledGroup();
                return;
            }

            DrawBody();
        }

        private void DrawBody()
        {
            if (target is ScriptableObject soTarget)
            {
                EditorGUI.BeginDisabledGroup(true);
                EditorGUILayout.ObjectField(
                    "Script",
                    MonoScript.FromScriptableObject(soTarget),
                    typeof(MonoScript),
                    false);
                EditorGUI.EndDisabledGroup();
            }

            serializedObject.Update();

            SerializedProperty pre = serializedObject.FindProperty("preconditions");
            if (pre != null)
            {
                ListConditionDrawer.DrawLayout(pre);
            }

            SerializedProperty effects = serializedObject.FindProperty("effects");
            if (effects != null)
            {
                EffectListDrawer.DrawLayout(effects);
            }

            serializedObject.ApplyModifiedProperties();

            EditorGUILayout.Space(6);
            UniHtnReadonlyInspectorUtil.DrawRemainingProperties(
                target,
                "m_Script",
                "preconditions",
                "effects");
        }
    }

    [CustomEditor(typeof(Sensor), true)]
    [CanEditMultipleObjects]
    public sealed class SensorEditor : UnityEditor.Editor
    {
        private void OnEnable() => UniHtnAssetIcons.ApplyIcon(target);

        public override void OnInspectorGUI()
        {
            if (!UniHtnEditContext.AllowEdit)
            {
                UniHtnReadonlyInspectorUtil.DrawOpenButton(target);
                EditorGUI.BeginDisabledGroup(true);
                DrawBody();
                EditorGUI.EndDisabledGroup();
                return;
            }

            DrawBody();
        }

        private void DrawBody()
        {
            if (target is ScriptableObject soTarget)
            {
                EditorGUI.BeginDisabledGroup(true);
                EditorGUILayout.ObjectField(
                    "Script",
                    MonoScript.FromScriptableObject(soTarget),
                    typeof(MonoScript),
                    false);
                EditorGUI.EndDisabledGroup();
            }

            serializedObject.Update();

            SerializedProperty keys = serializedObject.FindProperty("worldKeys");
            if (keys != null)
            {
                ListWorldKeyDrawer.DrawLayout(keys);
            }

            serializedObject.ApplyModifiedProperties();

            EditorGUILayout.Space(6);
            UniHtnReadonlyInspectorUtil.DrawRemainingProperties(
                target,
                "m_Script",
                "worldKeys");
        }
    }

    /// <summary>双击 Domain / 子资产时打开 Domain Editor。</summary>
    public static class UniHtnOpenAssetHandler
    {
        [UnityEditor.Callbacks.OnOpenAsset(0)]
        private static bool OnOpenAsset(int instanceId, int line)
        {
            Object obj = EditorUtility.InstanceIDToObject(instanceId);
            if (obj is Domain domain)
            {
                DomainEditorWindow.Open(domain);
                return true;
            }

            if (obj is BaseTask || obj is Sensor)
            {
                DomainEditorWindow.Open(UniHtnReadonlyInspectorUtil.ResolveDomain(obj));
                return true;
            }

            return false;
        }
    }
}
