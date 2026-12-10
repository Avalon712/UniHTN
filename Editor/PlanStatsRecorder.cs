using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;

namespace UniHTN.Editor
{
    public enum PlanStatsDomainState
    {
        Unchanged,
        Modified,
        Deleted,
        Obsolete,
    }

    [Serializable]
    public sealed class PlanStatsWorldEntry
    {
        public string tag;
        public string key;
        public string type;
        public int raw;
        public string value;
    }

    [Serializable]
    public sealed class PlanStatsChainEntry
    {
        public string compound;
        public int methodIndex;
        public string method;
    }

    [Serializable]
    public sealed class PlanStatsTaskEntry
    {
        public string name;
        public List<string> preconditions = new List<string>();
        public List<string> effects = new List<string>();
        public List<string> conditionPacks = new List<string>();
        public List<string> effectPacks = new List<string>();
    }

    [Serializable]
    public sealed class PlanStatsPlanEntry
    {
        public bool success;
        public string elapsedMs;

        /// <summary>0 执行中，1 执行成功，2 失败。</summary>
        public int outcome;

        public string failedTask;
        public string failureReason;
        public string plannedAtMs;
        public List<PlanStatsWorldEntry> world = new List<PlanStatsWorldEntry>();
        public List<PlanStatsChainEntry> chain = new List<PlanStatsChainEntry>();
        public List<PlanStatsTaskEntry> tasks = new List<PlanStatsTaskEntry>();
    }

    [Serializable]
    public sealed class PlanStatsDocument
    {
        public string name;
        public string domainName;
        public string domainGuid;
        public string domainHash;
        public string gameObject;
        public List<PlanStatsPlanEntry> plans = new List<PlanStatsPlanEntry>();
    }

    /// <summary>
    /// 编辑器播放期间，每个 Agent 保留最近 50 次规划快照。
    /// </summary>
    [InitializeOnLoad]
    public static class PlanStatsRecorder
    {
        public const int Capacity = 50;

        private static readonly Dictionary<PlanAgent, List<PlanStatsPlanEntry>> PlansByAgent =
            new Dictionary<PlanAgent, List<PlanStatsPlanEntry>>();

        static PlanStatsRecorder()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        public static void Clear()
        {
            PlansByAgent.Clear();
        }

        public static IReadOnlyList<PlanStatsPlanEntry> GetPlans(PlanAgent agent)
        {
            if (agent != null && PlansByAgent.TryGetValue(agent, out List<PlanStatsPlanEntry> plans))
            {
                return plans;
            }

            return Array.Empty<PlanStatsPlanEntry>();
        }

        internal static void Record(
            PlanAgent agent,
            bool success,
            double elapsedMs,
            List<PrimitiveTask> tasks,
            List<MethodPlanStep> methods)
        {
            if (agent == null)
            {
                return;
            }

            if (!PlansByAgent.TryGetValue(agent, out List<PlanStatsPlanEntry> plans))
            {
                plans = new List<PlanStatsPlanEntry>(Capacity);
                PlansByAgent.Add(agent, plans);
            }

            var entry = new PlanStatsPlanEntry
            {
                success = success,
                elapsedMs = elapsedMs.ToString("0.000", CultureInfo.InvariantCulture),
                outcome = success ? 0 : 2,
                failureReason = success ? string.Empty : "Planning failed",
                failedTask = string.Empty,
                plannedAtMs = NowMs().ToString("0.000", CultureInfo.InvariantCulture),
            };
            CaptureWorld(agent, entry);
            CaptureChain(methods, entry);
            CaptureTasks(tasks, entry);

            if (plans.Count >= Capacity)
            {
                plans.RemoveAt(0);
            }

            plans.Add(entry);
        }

        /// <summary>reason：0 全部任务执行成功，1 前置条件不满足，2 任务返回失败。</summary>
        internal static void Report(PlanAgent agent, string taskName, int reason)
        {
            if (agent == null || !PlansByAgent.TryGetValue(agent, out List<PlanStatsPlanEntry> plans) || plans.Count == 0)
            {
                return;
            }

            PlanStatsPlanEntry entry = plans[plans.Count - 1];
            if (entry.outcome != 0)
            {
                return;
            }

            if (reason == 0)
            {
                entry.outcome = 1;
                return;
            }

            entry.outcome = 2;
            entry.failedTask = taskName ?? string.Empty;
            entry.failureReason = reason == 1 ? "Precondition not satisfied" : "Task returned failure";
        }

        public static bool IsFailed(PlanStatsPlanEntry entry)
        {
            return entry != null && (entry.outcome == 2 || !entry.success);
        }

        public static string ResultLabel(PlanStatsPlanEntry entry)
        {
            if (entry == null || IsFailed(entry))
            {
                return "Failed";
            }

            return entry.outcome == 1 ? "Succeeded" : "Running";
        }

        private const string OkMark = "<b>[<color=#3ecf6e>√</color>]</b>";
        private const string FailMark = "<b>[<color=#ff5c5c>×</color>]</b>";
        private const string RunMark = "<b>[<color=#f0c14a>~</color>]</b>";

        public const string SymbolTips =
            OkMark + " succeeded    " + FailMark + " failed    <b>[P]</b> precondition not satisfied    <b>[F]</b> task returned failure    " + RunMark + " running";

        private static GUIStyle _richLabel;
        private static GUIStyle _richMini;

        public static string RowLabel(PlanStatsPlanEntry entry)
        {
            if (entry == null)
            {
                return FailMark;
            }

            string time = CompactElapsed(entry.elapsedMs);
            if (IsFailed(entry))
            {
                string code = FailureCode(entry.failureReason);
                string task = string.IsNullOrEmpty(entry.failedTask) ? "Planning failed" : entry.failedTask;
                return string.IsNullOrEmpty(code)
                    ? $"{FailMark} {task} {time}"
                    : $"{FailMark} {code} {task} {time}";
            }

            string mark = entry.outcome == 1 ? OkMark : RunMark;
            string first = entry.tasks != null && entry.tasks.Count > 0 ? entry.tasks[0].name : "(empty)";
            return $"{mark} {first} {time}";
        }

        public static void DrawSymbolTips()
        {
            DrawRichTip(SymbolTips);
        }

        public static void DrawWindowTips()
        {
            DrawRichTip("<b>M</b>  modified    <b>D</b>  deleted    <b>O</b>  obsolete    " + SymbolTips);
        }

        private static void DrawRichTip(string text)
        {
            EditorGUILayout.LabelField(text, RichMini());
        }

        public static void PaintPlanRow(Rect row, PlanStatsPlanEntry entry, int stripe, bool selected)
        {
            if (Event.current.type == EventType.Repaint)
            {
                if (selected)
                {
                    EditorGUI.DrawRect(row, new Color(0.17f, 0.36f, 0.53f, 1f));
                }
                else if ((stripe & 1) == 1)
                {
                    EditorGUI.DrawRect(row, EditorGUIUtility.isProSkin
                        ? new Color(1f, 1f, 1f, 0.045f)
                        : new Color(0f, 0f, 0f, 0.045f));
                }
            }

            GUI.Label(new Rect(row.x + 4f, row.y, Mathf.Max(0f, row.width - 8f), row.height), RowLabel(entry), RichLabel());
        }

        private static GUIStyle RichLabel()
        {
            if (_richLabel == null)
            {
                _richLabel = new GUIStyle(EditorStyles.label) { richText = true };
            }

            return _richLabel;
        }

        private static GUIStyle RichMini()
        {
            if (_richMini == null)
            {
                _richMini = new GUIStyle(EditorStyles.wordWrappedMiniLabel) { richText = true };
            }

            return _richMini;
        }

        private static string FailureCode(string reason)
        {
            if (reason == "Precondition not satisfied")
            {
                return "<b>[P]</b>";
            }

            if (reason == "Task returned failure")
            {
                return "<b>[F]</b>";
            }

            return string.Empty;
        }

        private static string CompactElapsed(string elapsedMs)
        {
            if (double.TryParse(elapsedMs, NumberStyles.Float, CultureInfo.InvariantCulture, out double ms))
            {
                if (ms >= 1000d)
                {
                    return FormatDuration(ms);
                }

                return (elapsedMs ?? "0") + "ms";
            }

            return (elapsedMs ?? "0") + "ms";
        }

        public static void DrawSummary(IReadOnlyList<PlanStatsPlanEntry> plans)
        {
            int finished = 0;
            int failed = 0;
            double intervalSum = 0d;
            int intervals = 0;
            double previous = 0d;
            bool hasPrevious = false;
            if (plans != null)
            {
                for (int i = 0; i < plans.Count; i++)
                {
                    PlanStatsPlanEntry entry = plans[i];
                    if (entry == null)
                    {
                        continue;
                    }

                    if (entry.outcome != 0 || !entry.success)
                    {
                        finished++;
                        if (IsFailed(entry))
                        {
                            failed++;
                        }
                    }

                    if (double.TryParse(entry.plannedAtMs, NumberStyles.Float, CultureInfo.InvariantCulture, out double at))
                    {
                        if (hasPrevious)
                        {
                            intervalSum += at - previous;
                            intervals++;
                        }

                        previous = at;
                        hasPrevious = true;
                    }
                }
            }

            string rate = finished == 0
                ? "-"
                : $"{(failed * 100d / finished).ToString("0.000", CultureInfo.InvariantCulture)}% ({failed}/{finished})";
            string interval = intervals == 0 ? "-" : FormatDuration(intervalSum / intervals);
            EditorGUILayout.LabelField("Failure Rate", rate);
            EditorGUILayout.LabelField("Average Interval", interval);
        }

        public static string FormatDuration(double milliseconds)
        {
            if (double.IsNaN(milliseconds) || milliseconds < 0d)
            {
                milliseconds = 0d;
            }

            long totalMs = (long)Math.Round(milliseconds, MidpointRounding.AwayFromZero);
            if (totalMs < 1000L)
            {
                return totalMs.ToString(CultureInfo.InvariantCulture) + "ms";
            }

            long hours = totalMs / 3600000L;
            long remain = totalMs % 3600000L;
            long minutes = remain / 60000L;
            remain %= 60000L;
            long seconds = remain / 1000L;
            long ms = remain % 1000L;
            if (hours > 0L)
            {
                return $"{hours}h{minutes}m{seconds}s{ms}ms";
            }

            if (minutes > 0L)
            {
                return $"{minutes}m{seconds}s{ms}ms";
            }

            return $"{seconds}s{ms}ms";
        }

        public static string DefaultName(PlanAgent agent)
        {
            string stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture);
            string domain = Sanitize(agent != null && agent.domain != null ? agent.domain.name : "Domain");
            string name = stamp + " " + domain;
            if (agent != null && agent.go != null)
            {
                name += " " + Sanitize(agent.go.name);
            }

            return name;
        }

        public static string Dump(PlanAgent agent, string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                name = DefaultName(agent);
            }

            name = Sanitize(name);
            IReadOnlyList<PlanStatsPlanEntry> source = GetPlans(agent);
            var document = new PlanStatsDocument
            {
                name = name,
                plans = new List<PlanStatsPlanEntry>(source.Count),
            };
            for (int i = 0; i < source.Count; i++)
            {
                document.plans.Add(source[i]);
            }

            if (agent != null && agent.go != null)
            {
                document.gameObject = agent.go.name;
            }

            CaptureDomain(agent != null ? agent.domain : null, document);
            string path = UniquePath(name);
            File.WriteAllText(path, JsonUtility.ToJson(document, true));
            return path;
        }

        public static string[] ListFiles()
        {
            string folder = HtnPaths.StatsFolder;
            if (!Directory.Exists(folder))
            {
                return Array.Empty<string>();
            }

            string[] files = Directory.GetFiles(folder, "*.json", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            return files;
        }

        public static PlanStatsDocument Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }

            try
            {
                return JsonUtility.FromJson<PlanStatsDocument>(File.ReadAllText(path));
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static PlanStatsDomainState Evaluate(PlanStatsDocument document, out Domain domain)
        {
            domain = null;
            if (document == null || string.IsNullOrEmpty(document.domainGuid))
            {
                return PlanStatsDomainState.Deleted;
            }

            string path = AssetDatabase.GUIDToAssetPath(document.domainGuid);
            if (string.IsNullOrEmpty(path))
            {
                return PlanStatsDomainState.Deleted;
            }

            domain = AssetDatabase.LoadAssetAtPath<Domain>(path);
            if (domain == null)
            {
                return PlanStatsDomainState.Deleted;
            }

            string hash = HashAsset(path);
            if (!string.Equals(hash, document.domainHash, StringComparison.OrdinalIgnoreCase))
            {
                return PlanStatsDomainState.Modified;
            }

            return PlanStatsDomainState.Unchanged;
        }

        public static Texture DomainIcon(Domain domain)
        {
            if (domain != null)
            {
                Texture custom = EditorGUIUtility.GetIconForObject(domain);
                if (custom != null)
                {
                    return custom;
                }
            }

            return UniHtnAssetIcons.DomainIcon;
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode)
            {
                Clear();
            }
        }

        private static void CaptureWorld(PlanAgent agent, PlanStatsPlanEntry entry)
        {
            if (agent?.world == null)
            {
                return;
            }

            var raw = new List<KeyValuePair<WorldKey, int>>();
            agent.world.CopyTo(raw);
            WorldKeyLookup.EnsureLoaded();
            for (int i = 0; i < raw.Count; i++)
            {
                WorldKey key = raw[i].Key;
                Describe(key, out string tag, out string keyName);
                entry.world.Add(new PlanStatsWorldEntry
                {
                    tag = tag,
                    key = keyName,
                    type = key.Type.ToString(),
                    raw = raw[i].Value,
                    value = FormatRaw(key.Type, raw[i].Value),
                });
            }

            entry.world.Sort(CompareWorld);
        }

        private static void CaptureChain(List<MethodPlanStep> methods, PlanStatsPlanEntry entry)
        {
            if (methods == null)
            {
                return;
            }

            for (int i = 0; i < methods.Count; i++)
            {
                MethodPlanStep step = methods[i];
                CompoundTask compound = step.Compound;
                string methodName = string.Empty;
                if (compound?.methods != null
                    && step.MethodIndex >= 0
                    && step.MethodIndex < compound.methods.Count
                    && compound.methods[step.MethodIndex] != null)
                {
                    methodName = compound.methods[step.MethodIndex].name;
                }

                entry.chain.Add(new PlanStatsChainEntry
                {
                    compound = compound != null ? compound.name : "(null)",
                    methodIndex = step.MethodIndex,
                    method = methodName ?? string.Empty,
                });
            }
        }

        private static void CaptureTasks(List<PrimitiveTask> tasks, PlanStatsPlanEntry entry)
        {
            if (tasks == null)
            {
                return;
            }

            for (int i = 0; i < tasks.Count; i++)
            {
                PrimitiveTask task = tasks[i];
                var recorded = new PlanStatsTaskEntry
                {
                    name = task != null ? task.name : "(null)",
                };
                if (task?.preconditions != null)
                {
                    for (int p = 0; p < task.preconditions.Count; p++)
                    {
                        ulong packed = task.preconditions[p];
                        recorded.conditionPacks.Add(packed.ToString(CultureInfo.InvariantCulture));
                    }
                }

                if (task?.effects != null)
                {
                    for (int e = 0; e < task.effects.Count; e++)
                    {
                        recorded.effectPacks.Add(task.effects[e].ToString(CultureInfo.InvariantCulture));
                    }
                }

                entry.tasks.Add(recorded);
            }
        }

        private static void CaptureDomain(Domain domain, PlanStatsDocument document)
        {
            document.domainName = domain != null ? domain.name : string.Empty;
            if (domain == null)
            {
                return;
            }

            string path = AssetDatabase.GetAssetPath(domain);
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            document.domainGuid = AssetDatabase.AssetPathToGUID(path);
            document.domainHash = HashAsset(path);
        }

        private static string HashAsset(string assetPath)
        {
            string absolute = Path.GetFullPath(Path.Combine(HtnPaths.ProjectRoot, assetPath));
            if (!File.Exists(absolute))
            {
                return string.Empty;
            }

            using SHA256 sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(File.ReadAllBytes(absolute));
            return BitConverter.ToString(hash).Replace("-", string.Empty);
        }

        public static string Rename(string path, string newName)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return path;
            }

            newName = Sanitize(newName);
            string currentName = Path.GetFileNameWithoutExtension(path);
            if (string.Equals(currentName, newName, StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }

            string target = Path.Combine(Path.GetDirectoryName(path) ?? HtnPaths.StatsFolder, newName + ".json");
            if (File.Exists(target)
                && !string.Equals(Path.GetFullPath(target), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
            {
                target = UniquePath(newName);
            }

            if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }

            File.Move(path, target);
            return target;
        }

        private static string UniquePath(string name)
        {
            string folder = HtnPaths.StatsFolder;
            string path = Path.Combine(folder, name + ".json");
            if (!File.Exists(path))
            {
                return path;
            }

            for (int i = 2; i < 1000; i++)
            {
                path = Path.Combine(folder, name + " " + i.ToString(CultureInfo.InvariantCulture) + ".json");
                if (!File.Exists(path))
                {
                    return path;
                }
            }

            return Path.Combine(folder, name + " " + Guid.NewGuid().ToString("N") + ".json");
        }

        private static string Sanitize(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "Unnamed";
            }

            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < invalid.Length; i++)
            {
                value = value.Replace(invalid[i], '_');
            }

            return value.Trim();
        }

        private static void Describe(WorldKey key, out string tagName, out string keyName)
        {
            TagDefinition tag = WorldKeyLookup.Editor.FindTagById(key.Tag);
            if (tag == null)
            {
                tagName = $"Unknown ({key.Tag})";
                keyName = WorldKeyLookup.GetDisplayName(key.key);
                return;
            }

            tagName = string.IsNullOrEmpty(tag.name) ? $"Tag {tag.id}" : tag.name;
            KeyDefinition[] keys = tag.keys ?? Array.Empty<KeyDefinition>();
            for (int i = 0; i < keys.Length; i++)
            {
                KeyDefinition definition = keys[i];
                if (definition == null || definition.index != key.Index)
                {
                    continue;
                }

                keyName = string.IsNullOrEmpty(definition.name) ? $"#{key.Index}" : definition.name;
                return;
            }

            keyName = $"#{key.Index}";
        }

        private static int CompareWorld(PlanStatsWorldEntry left, PlanStatsWorldEntry right)
        {
            int tag = string.CompareOrdinal(left.tag, right.tag);
            if (tag != 0)
            {
                return tag;
            }

            return string.CompareOrdinal(left.key, right.key);
        }

        public static void DrawDetail(PlanStatsPlanEntry entry)
        {
            if (entry == null)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.miniLabel);
                return;
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Result", ResultLabel(entry), EditorStyles.boldLabel);
            if (IsFailed(entry))
            {
                if (!string.IsNullOrEmpty(entry.failedTask))
                {
                    EditorGUILayout.LabelField("Failed Task", entry.failedTask);
                }

                if (!string.IsNullOrEmpty(entry.failureReason))
                {
                    EditorGUILayout.LabelField("Failure Reason", entry.failureReason);
                }
            }

            EditorGUILayout.LabelField("Elapsed", CompactElapsed(entry.elapsedMs));
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(4f);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            DrawWorld(entry.world);
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(4f);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            DrawChain(entry.chain);
            EditorGUILayout.EndVertical();
            EditorGUILayout.Space(4f);
            DrawTasks(entry.tasks);
        }

        private static void DrawWorld(List<PlanStatsWorldEntry> world)
        {
            EditorGUILayout.LabelField($"World State ({(world != null ? world.Count : 0)})", EditorStyles.boldLabel);
            if (world == null || world.Count == 0)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.miniLabel);
                return;
            }

            string tag = null;
            for (int i = 0; i < world.Count; i++)
            {
                PlanStatsWorldEntry item = world[i];
                if (item.tag != tag)
                {
                    tag = item.tag;
                    EditorGUILayout.LabelField(tag, EditorStyles.miniBoldLabel);
                }

                DrawWorldRow(item);
            }
        }

        private static void DrawWorldRow(PlanStatsWorldEntry item)
        {
            Rect row = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
            const float typeWidth = 58f;
            float labelWidth = Mathf.Clamp(row.width * 0.42f, 96f, 200f);
            var label = new Rect(row.x, row.y, labelWidth, row.height);
            var typeRect = new Rect(label.xMax + 4f, row.y, typeWidth, row.height);
            var field = new Rect(typeRect.xMax + 6f, row.y, Mathf.Max(40f, row.xMax - typeRect.xMax - 6f), row.height);
            if (!Enum.TryParse(item.type, out EDataType dataType))
            {
                dataType = EDataType.Int;
            }

            EditorGUI.LabelField(label, item.key);
            Event current = Event.current;
            if (current.type == EventType.MouseDown && row.Contains(current.mousePosition))
            {
                current.Use();
            }

            EditorGUI.EnumPopup(typeRect, dataType);
            DrawWorldValue(field, dataType, item.raw);
        }

        private static void DrawWorldValue(Rect rect, EDataType type, int raw)
        {
            switch (type)
            {
                case EDataType.Bool:
                    EditorGUI.Toggle(rect, raw != 0);
                    break;
                case EDataType.Float:
                    EditorGUI.FloatField(rect, BitConverter.Int32BitsToSingle(raw));
                    break;
                case EDataType.UInt:
                    EditorGUI.LongField(rect, (uint)raw);
                    break;
                case EDataType.Short:
                    EditorGUI.IntField(rect, (short)raw);
                    break;
                case EDataType.UShort:
                    EditorGUI.IntField(rect, (ushort)raw);
                    break;
                case EDataType.Byte:
                    EditorGUI.IntField(rect, (byte)raw);
                    break;
                default:
                    EditorGUI.IntField(rect, raw);
                    break;
            }
        }

        private static void DrawChain(List<PlanStatsChainEntry> chain)
        {
            EditorGUILayout.LabelField($"Chain ({(chain != null ? chain.Count : 0)})", EditorStyles.boldLabel);
            if (chain == null || chain.Count == 0)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.miniLabel);
                return;
            }

            for (int i = 0; i < chain.Count; i++)
            {
                PlanStatsChainEntry step = chain[i];
                string method = string.IsNullOrEmpty(step.method) ? $"#{step.methodIndex}" : step.method;
                EditorGUILayout.LabelField($"{i}  {step.compound} / {method}", EditorStyles.miniLabel);
            }
        }

        private static void DrawTasks(List<PlanStatsTaskEntry> tasks)
        {
            EditorGUILayout.LabelField($"Tasks ({(tasks != null ? tasks.Count : 0)})", EditorStyles.boldLabel);
            if (tasks == null || tasks.Count == 0)
            {
                EditorGUILayout.LabelField("(empty)", EditorStyles.miniLabel);
                return;
            }

            for (int i = 0; i < tasks.Count; i++)
            {
                PlanStatsTaskEntry task = tasks[i];
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField($"{i}  {task.name}", EditorStyles.boldLabel);
                if (task.conditionPacks != null && task.conditionPacks.Count > 0)
                {
                    ListConditionDrawer.DrawReadonlyLayout(ParsePacks(task.conditionPacks));
                }
                else if (TryRebuildConditions(task.preconditions, out List<ulong> conditions))
                {
                    ListConditionDrawer.DrawReadonlyLayout(conditions);
                }
                else
                {
                    ListConditionDrawer.DrawReadonlyLayout(null);
                }

                if (task.effectPacks != null && task.effectPacks.Count > 0)
                {
                    EffectListDrawer.DrawReadonlyLayout(ParsePacks(task.effectPacks));
                }
                else if (TryRebuildEffects(task.effects, out List<ulong> effects))
                {
                    EffectListDrawer.DrawReadonlyLayout(effects);
                }
                else
                {
                    EffectListDrawer.DrawReadonlyLayout(null);
                }
                EditorGUILayout.EndVertical();
            }
        }

        private static List<ulong> ParsePacks(List<string> packs)
        {
            var values = new List<ulong>();
            if (packs == null)
            {
                return values;
            }

            for (int i = 0; i < packs.Count; i++)
            {
                if (ulong.TryParse(packs[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong packed))
                {
                    values.Add(packed);
                }
            }

            return values;
        }

        private static bool TryRebuildConditions(List<string> lines, out List<ulong> packed)
        {
            packed = null;
            if (lines == null || lines.Count == 0)
            {
                return false;
            }

            List<WorldKeyLookup.WorldKeyOption> options = WorldKeyLookup.GetAllOptions();
            var values = new List<ulong>(lines.Count);
            for (int i = 0; i < lines.Count; i++)
            {
                if (!TryParseConditionLine(lines[i], options, out ulong value))
                {
                    return false;
                }

                values.Add(value);
            }

            packed = values;
            return true;
        }

        private static bool TryParseConditionLine(string line, List<WorldKeyLookup.WorldKeyOption> options, out ulong packed)
        {
            packed = 0;
            if (string.IsNullOrEmpty(line))
            {
                return false;
            }

            string[] symbols = { "<=", ">=", "==", "!=", "<", ">" };
            int split = -1;
            string symbol = null;
            for (int i = 0; i < symbols.Length; i++)
            {
                int index = line.IndexOf(" " + symbols[i] + " ", StringComparison.Ordinal);
                if (index >= 0 && (split < 0 || index < split))
                {
                    split = index;
                    symbol = symbols[i];
                }
            }

            if (split < 0)
            {
                return false;
            }

            string name = line.Substring(0, split);
            string data = line.Substring(split + symbol.Length + 2);
            WorldKeyLookup.WorldKeyOption option = default;
            bool found = false;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].DisplayName == name)
                {
                    option = options[i];
                    found = true;
                    break;
                }
            }

            if (!found || !TryParseRaw(option.DataType, data, out int raw) || !TryParseOperator(symbol, out EOperator op))
            {
                return false;
            }

            packed = Condition.Pack(option.Packed, op, raw);
            return true;
        }

        private static bool TryRebuildEffects(List<string> lines, out List<ulong> packed)
        {
            packed = null;
            if (lines == null || lines.Count == 0)
            {
                return false;
            }

            List<WorldKeyLookup.WorldKeyOption> options = WorldKeyLookup.GetAllOptions();
            var values = new List<ulong>(lines.Count);
            for (int i = 0; i < lines.Count; i++)
            {
                if (!TryParseEffectLine(lines[i], options, out ulong value))
                {
                    return false;
                }

                values.Add(value);
            }

            packed = values;
            return true;
        }

        private static bool TryParseEffectLine(string line, List<WorldKeyLookup.WorldKeyOption> options, out ulong packed)
        {
            packed = 0;
            if (string.IsNullOrEmpty(line))
            {
                return false;
            }

            EEffectType type = EEffectType.Set;
            string keyName = line;
            string data = "0";
            int custom = line.IndexOf(" (Custom) ", StringComparison.Ordinal);
            if (custom >= 0)
            {
                type = EEffectType.Custom;
                keyName = line.Substring(0, custom);
                data = line.Substring(custom + " (Custom) ".Length);
            }
            else if (line.EndsWith(" unsatisfy", StringComparison.Ordinal))
            {
                type = EEffectType.Unsatisfy;
                keyName = line.Substring(0, line.Length - " unsatisfy".Length);
            }
            else if (line.EndsWith(" !", StringComparison.Ordinal))
            {
                type = EEffectType.Invert;
                keyName = line.Substring(0, line.Length - 2);
            }
            else
            {
                int space = line.LastIndexOf(' ');
                if (space > 0)
                {
                    string tail = line.Substring(space + 1);
                    if (tail.Length > 1 && (tail[0] == '+' || tail[0] == '-' || tail[0] == '*' || tail[0] == '/' || tail[0] == '%'))
                    {
                        keyName = line.Substring(0, space);
                        data = tail.Substring(1);
                        type = tail[0] == '+' ? EEffectType.Add
                            : tail[0] == '-' ? EEffectType.Subtract
                            : tail[0] == '*' ? EEffectType.Multiply
                            : tail[0] == '/' ? EEffectType.Divide
                            : EEffectType.Modulo;
                    }
                    else
                    {
                        keyName = line.Substring(0, space);
                        data = tail;
                        type = EEffectType.Set;
                    }
                }
            }

            WorldKeyLookup.WorldKeyOption option = default;
            bool found = false;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].KeyName == keyName || options[i].DisplayName == keyName)
                {
                    option = options[i];
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return false;
            }

            int raw = 0;
            if (type != EEffectType.Invert && type != EEffectType.Unsatisfy && !TryParseRaw(option.DataType, data, out raw))
            {
                return false;
            }

            packed = Effect.Pack(option.Packed, type, raw);
            return true;
        }

        private static bool TryParseOperator(string symbol, out EOperator op)
        {
            switch (symbol)
            {
                case "==":
                    op = EOperator.Equal;
                    return true;
                case "!=":
                    op = EOperator.NotEqual;
                    return true;
                case "<":
                    op = EOperator.Less;
                    return true;
                case "<=":
                    op = EOperator.LessOrEqual;
                    return true;
                case ">":
                    op = EOperator.Greater;
                    return true;
                case ">=":
                    op = EOperator.GreaterOrEqual;
                    return true;
                default:
                    op = EOperator.Equal;
                    return false;
            }
        }

        private static bool TryParseRaw(EDataType type, string text, out int raw)
        {
            raw = 0;
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            switch (type)
            {
                case EDataType.Bool:
                    if (text == "true")
                    {
                        raw = 1;
                        return true;
                    }

                    if (text == "false")
                    {
                        raw = 0;
                        return true;
                    }

                    return false;
                case EDataType.Float:
                    if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
                        && !float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out number))
                    {
                        return false;
                    }

                    raw = BitConverter.SingleToInt32Bits(number);
                    return true;
                case EDataType.UInt:
                    if (!uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint unsigned))
                    {
                        return false;
                    }

                    raw = (int)unsigned;
                    return true;
                case EDataType.Short:
                    if (!short.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out short signed))
                    {
                        return false;
                    }

                    raw = signed;
                    return true;
                case EDataType.UShort:
                    if (!ushort.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort wide))
                    {
                        return false;
                    }

                    raw = wide;
                    return true;
                case EDataType.Byte:
                    if (!byte.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte small))
                    {
                        return false;
                    }

                    raw = small;
                    return true;
                default:
                    return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out raw);
            }
        }

        private static double NowMs()
        {
            return System.Diagnostics.Stopwatch.GetTimestamp() * 1000d / System.Diagnostics.Stopwatch.Frequency;
        }

        private static string FormatRaw(EDataType type, int raw)
        {
            switch (type)
            {
                case EDataType.Bool:
                    return raw != 0 ? "true" : "false";
                case EDataType.Float:
                    return BitConverter.Int32BitsToSingle(raw).ToString(CultureInfo.InvariantCulture);
                case EDataType.UInt:
                    return ((uint)raw).ToString(CultureInfo.InvariantCulture);
                case EDataType.Short:
                    return ((short)raw).ToString(CultureInfo.InvariantCulture);
                case EDataType.UShort:
                    return ((ushort)raw).ToString(CultureInfo.InvariantCulture);
                case EDataType.Byte:
                    return ((byte)raw).ToString(CultureInfo.InvariantCulture);
                default:
                    return raw.ToString(CultureInfo.InvariantCulture);
            }
        }
    }
}
