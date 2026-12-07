using System;
using System.Collections.Generic;

namespace UniHTN.Editor
{
    /// <summary>
    /// 抽象 HTN 设计文档（与 Domain 资产无关，JSON 存盘，便于 AI 生成）。
    /// </summary>
    [Serializable]
    public sealed class HtnDesignDocument
    {
        public int version = 1;
        public string name = "NewDesign";
        public List<HtnDesignTag> worldKeyTags = new List<HtnDesignTag>();
        public List<HtnDesignPrimitive> primitives = new List<HtnDesignPrimitive>();
        public List<HtnDesignCompound> compounds = new List<HtnDesignCompound>();
        public string rootId = string.Empty;

        public static HtnDesignDocument CreateEmpty(string domainName)
        {
            string id = NewId("c");
            return new HtnDesignDocument
            {
                name = string.IsNullOrWhiteSpace(domainName) ? "NewDesign" : domainName.Trim(),
                rootId = id,
                compounds = new List<HtnDesignCompound>
                {
                    new HtnDesignCompound
                    {
                        id = id,
                        name = "Root",
                        methods = new List<HtnDesignMethod>
                        {
                            new HtnDesignMethod
                            {
                                name = "Method0",
                                preconditions = new List<HtnDesignCondition>(),
                                tasks = new List<string>()
                            }
                        }
                    }
                }
            };
        }

        public static string NewId(string prefix) =>
            $"{prefix}_{Guid.NewGuid().ToString("N").Substring(0, 8)}";

        /// <summary>补全空集合，保证读写 / 编辑器稳定。</summary>
        public void Normalize()
        {
            if (version <= 0)
            {
                version = 1;
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                name = "NewDesign";
            }

            worldKeyTags ??= new List<HtnDesignTag>();
            primitives ??= new List<HtnDesignPrimitive>();
            compounds ??= new List<HtnDesignCompound>();
            rootId ??= string.Empty;

            for (int t = 0; t < worldKeyTags.Count; t++)
            {
                HtnDesignTag tag = worldKeyTags[t] ??= new HtnDesignTag();
                if (string.IsNullOrWhiteSpace(tag.name))
                {
                    tag.name = "Tag" + t;
                }

                tag.keys ??= new List<HtnDesignWorldKey>();
                for (int k = 0; k < tag.keys.Count; k++)
                {
                    HtnDesignWorldKey key = tag.keys[k] ??= new HtnDesignWorldKey();
                    if (string.IsNullOrWhiteSpace(key.name))
                    {
                        key.name = "Key" + k;
                    }

                    if (string.IsNullOrWhiteSpace(key.dataType))
                    {
                        key.dataType = nameof(EDataType.Int);
                    }
                }
            }

            for (int i = 0; i < primitives.Count; i++)
            {
                HtnDesignPrimitive p = primitives[i] ??= new HtnDesignPrimitive();
                if (string.IsNullOrEmpty(p.id))
                {
                    p.id = NewId("p");
                }

                if (string.IsNullOrWhiteSpace(p.name))
                {
                    p.name = "Primitive" + i;
                }

                p.preconditions ??= new List<HtnDesignCondition>();
                p.effects ??= new List<HtnDesignEffect>();
            }

            for (int i = 0; i < compounds.Count; i++)
            {
                HtnDesignCompound c = compounds[i] ??= new HtnDesignCompound();
                if (string.IsNullOrEmpty(c.id))
                {
                    c.id = NewId("c");
                }

                if (string.IsNullOrWhiteSpace(c.name))
                {
                    c.name = "Compound" + i;
                }

                c.methods ??= new List<HtnDesignMethod>();
                for (int m = 0; m < c.methods.Count; m++)
                {
                    HtnDesignMethod method = c.methods[m] ??= new HtnDesignMethod();
                    if (string.IsNullOrWhiteSpace(method.name))
                    {
                        method.name = "Method" + m;
                    }

                    method.preconditions ??= new List<HtnDesignCondition>();
                    method.tasks ??= new List<string>();
                }
            }

            if (string.IsNullOrEmpty(rootId) || FindCompound(rootId) == null)
            {
                if (compounds.Count == 0)
                {
                    string id = NewId("c");
                    compounds.Add(new HtnDesignCompound
                    {
                        id = id,
                        name = "Root",
                        methods = new List<HtnDesignMethod>
                        {
                            new HtnDesignMethod { name = "Method0" }
                        }
                    });
                    rootId = id;
                }
                else
                {
                    rootId = compounds[0].id;
                }
            }
        }

        public HtnDesignCompound FindCompound(string id)
        {
            if (string.IsNullOrEmpty(id) || compounds == null)
            {
                return null;
            }

            for (int i = 0; i < compounds.Count; i++)
            {
                if (compounds[i] != null && compounds[i].id == id)
                {
                    return compounds[i];
                }
            }

            return null;
        }

        public HtnDesignPrimitive FindPrimitive(string id)
        {
            if (string.IsNullOrEmpty(id) || primitives == null)
            {
                return null;
            }

            for (int i = 0; i < primitives.Count; i++)
            {
                if (primitives[i] != null && primitives[i].id == id)
                {
                    return primitives[i];
                }
            }

            return null;
        }

        /// <summary>给 AI / 外部工具参考的 JSON 结构说明（非磁盘字段）。</summary>
        public const string SchemaHelp =
            "HtnDesignDocument JSON v1\n" +
            "{\n" +
            "  version: 1,\n" +
            "  name: string,\n" +
            "  worldKeyTags: [ { name, keys: [ { name, dataType } ] } ],\n" +
            "  primitives: [ { id, name, preconditions:[{key,op,value}], effects:[{key,type,value}] } ],\n" +
            "  compounds: [ { id, name, methods: [ { name, preconditions, tasks:[id...] } ] } ],\n" +
            "  rootId: compound id\n" +
            "}\n" +
            "key = Tag.Key; op in ==,!=,<,<=,>,>=; type = EEffectType name; tasks 顺序即 Method 子任务序列。";
    }

    [Serializable]
    public sealed class HtnDesignTag
    {
        public string name = "Default";
        public List<HtnDesignWorldKey> keys = new List<HtnDesignWorldKey>();
    }

    [Serializable]
    public sealed class HtnDesignWorldKey
    {
        public string name = "NewKey";
        public string dataType = nameof(EDataType.Int);
    }

    [Serializable]
    public sealed class HtnDesignCondition
    {
        public string key = string.Empty; // Tag.Key
        public string op = "==";
        public string value = "0";
    }

    [Serializable]
    public sealed class HtnDesignEffect
    {
        public string key = string.Empty;
        public string type = nameof(EEffectType.Set);
        public string value = "0";
    }

    [Serializable]
    public sealed class HtnDesignPrimitive
    {
        public string id = string.Empty;
        public string name = "Primitive";
        public List<HtnDesignCondition> preconditions = new List<HtnDesignCondition>();
        public List<HtnDesignEffect> effects = new List<HtnDesignEffect>();
    }

    [Serializable]
    public sealed class HtnDesignMethod
    {
        public string name = "Method0";
        public List<HtnDesignCondition> preconditions = new List<HtnDesignCondition>();
        public List<string> tasks = new List<string>(); // primitive/compound ids
    }

    [Serializable]
    public sealed class HtnDesignCompound
    {
        public string id = string.Empty;
        public string name = "Compound";
        public List<HtnDesignMethod> methods = new List<HtnDesignMethod>();
    }
}
