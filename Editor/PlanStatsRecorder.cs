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

        public static string RowLabel(PlanStatsPlanEntry entry)
        {
            if (entry == null)
            {
                return "Failed";
            }

            string label = $"{ResultLabel(entry)}  {entry.elapsedMs} ms";
            if (IsFailed(entry))
            {
                if (!string.IsNullOrEmpty(entry.failedTask))
                {
                    label += "  " + entry.failedTask;
                }

                if (!string.IsNullOrEmpty(entry.failureReason))
                {
                    label += "  " + entry.failureReason;
                }

                return label;
            }

            string first = entry.tasks != null && entry.tasks.Count > 0 ? entry.tasks[0].name : "(empty)";
            return label + "  " + first;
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

            return JsonUtility.FromJson<PlanStatsDocument>(File.ReadAllText(path));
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
                        Condition condition = task.preconditions[p];
                        string key = WorldKeyLookup.GetDisplayName(condition.WorldKey);
                        recorded.preconditions.Add(
                            $"{key} {Condition.OperatorSymbol(condition.Operator)} {condition.FormatData()}");
                    }
                }

                if (task?.effects != null)
                {
                    for (int e = 0; e < task.effects.Count; e++)
                    {
                        string brief = EffectListDrawer.FormatBrief(task.effects[e]);
                        if (!string.IsNullOrEmpty(brief))
                        {
                            recorded.effects.Add(brief);
                        }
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

            EditorGUILayout.LabelField("Elapsed", $"{entry.elapsedMs} ms");
            DrawWorld(entry.world);
            DrawChain(entry.chain);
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

                EditorGUILayout.LabelField($"    {item.key}  {item.type}  {item.value}", EditorStyles.miniLabel);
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
                EditorGUILayout.LabelField("Preconditions", EditorStyles.miniBoldLabel);
                DrawLines(task.preconditions);
                EditorGUILayout.LabelField("Effects", EditorStyles.miniBoldLabel);
                DrawLines(task.effects);
                EditorGUILayout.EndVertical();
            }
        }

        private static void DrawLines(List<string> lines)
        {
            if (lines == null || lines.Count == 0)
            {
                EditorGUILayout.LabelField("(none)", EditorStyles.miniLabel);
                return;
            }

            for (int i = 0; i < lines.Count; i++)
            {
                EditorGUILayout.LabelField(lines[i], EditorStyles.miniLabel);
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
