---
name: unihtn-task-network
description: >-
  Authors UniHTN behavior as HTN/*.htn.json, then calls UniHTN.Editor.HtnBuild
  to apply WorldKeys, export WorldKeys.g.cs, and generate Domain assets.
  Use when the user mentions htn.json, task network, WorldKeys.g.cs, HTN Keys,
  Import HTN, Export HTN, or asks an LLM to design UniHTN domains, primitive
  tasks, or sensors.
---

# UniHTN 任务网络

任务网络是唯一设计稿。后面的步骤只执行这份稿，不另行发明 WorldKey、类名或分解顺序。

文件放在项目根 `HTN/`（与 `Assets` 同级），文件名以 `.htn.json` 结尾。字段顺序固定：`worldKeys`、`primitives`、`sensors`、`compounds`。

## 工作流

1. 写完整的 `*.htn.json`。先列出全部 WorldKey、原子任务和 Sensor，最后写 `compounds`。
2. 在已连接的 Unity 编辑器里调用 `UniHTN.Editor.HtnBuild`，不要点菜单，也不要手改 `WorldKeys.json` 或 Domain 资产。用 Unity 的 `execute_code` 执行，并用 `return` 把结果带回：

```csharp
bool ok = UniHTN.Editor.HtnBuild.TryApplyWorldKeys(out string report);
return ok + "\n" + report;
```

```csharp
bool ok = UniHTN.Editor.HtnBuild.TryExportWorldKeys(out string report);
return ok + "\n" + report;
```

```csharp
bool ok = UniHTN.Editor.HtnBuild.TryGenerateDomain(@"绝对路径/HTN/Npc.htn.json", out string report);
return ok + "\n" + report;
```

3. 顺序固定为 `TryApplyWorldKeys`，然后 `TryExportWorldKeys`，最后 `TryGenerateDomain`。
   - WorldKey 冲突（类型不同、备注不同，或仅大小写不同）时，两步都失败。`WorldKeys.json` 保持原样，`WorldKeys.g.cs` 不会被写出。不要改类型，不要自动改名。按报错里的 `Tag.Key` 改 `*.htn.json`，再从 `TryApplyWorldKeys` 重跑。
   - `TryGenerateDomain` 发现原子任务或 Sensor 还没有同名的已编译子类时，会先在 `Assets/Scripts/{名称}.cs` 生成脚本。类名与 json 的 `name` 一致，已有文件不会被覆盖。
   - 报告以 `WAIT_COMPILE:` 开头，或这次调用被域重载打断时：等编译结束，再调用同一次 `TryGenerateDomain`。不要另写一个同名类。
4. Domain 资产生成后，行为仍写在刚才生成的那个文件里。`summary` 是行为说明。非 `Custom` 的 Effect 不要在代码里再写一遍。

## JSON

```json
{
  "domain": "Npc",
  "worldKeys": [
    { "tag": "Npc", "name": "Hp", "dataType": "Int", "comment": "当前生命" }
  ],
  "primitives": [
    {
      "name": "Attack",
      "summary": "攻击。成功后由资产上的 Effect 扣血。",
      "preconditions": [{ "key": "Npc.Hp", "op": "Greater", "value": "0" }],
      "effects": [{ "key": "Npc.Hp", "type": "Subtract", "value": "5" }]
    }
  ],
  "sensors": [
    {
      "name": "NpcVitals",
      "summary": "读取角色生命，写回 Npc.Hp。",
      "worldKeys": ["Npc.Hp"]
    }
  ],
  "compounds": [
    {
      "name": "Root",
      "methods": [
        { "name": "Fight", "preconditions": [], "tasks": ["Attack"] }
      ]
    }
  ]
}
```

- `tag`、`name`、`domain`、Method 名都是 C# 标识符。key 写成 `Tag.Name`。
- `dataType` 只能是 `Bool`、`Int`、`UInt`、`Float`、`Short`、`UShort`、`Byte`。
- 条件 `op`：`Equal`、`NotEqual`、`Less`、`LessOrEqual`、`Greater`、`GreaterOrEqual`。`value` 用字符串。
- Effect `type`：`Custom`、`Add`、`Subtract`、`Multiply`、`Divide`、`Modulo`、`Invert`、`Set`、`Unsatisfy`。`Invert`、`Unsatisfy`、`Custom` 的 `value` 留空。除法和取模的值不能是 0。
- `compounds` 必须包含名为 `Root` 的复合任务。Method 按数组顺序尝试，`tasks` 按数组顺序分解。
- 原子任务、Sensor、Compound 的名字互不重复。Method 的 `tasks` 只能引用这些名字。分解不能成环。
- 同一个复合任务名字出现在多处 `tasks` 里时，生成的 Domain 会把每一处复制成独立对象。方法里的原子任务仍然共用原来的对象。
- 条件、Effect、Sensor 用到的 key 必须先出现在 `worldKeys`。

冲突指同一 `Tag.Key` 的类型不同、备注不同，或仅大小写不同。同一份定义重复出现不算冲突。

## 编写原子任务和 Sensor

`TryGenerateDomain` 会先放下同名空类。只改这个文件，不要再新建同名类。

- 类名等于 json 的 `name`，文件名也是这个名字。类是具体的 `PrimitiveTask` 或 `Sensor` 子类。一个文件只放一个类。多个类写在同一个文件时，Unity 只给其中一个写脚本引用，导入出的资产会显示 Missing Script。
- 行为以 `summary` 为准。WorldKey 使用生成的枚举，不在代码里新造 key，也不把 Blackboard 的 key 写进条件。
- `OnExecute` 成功返回后，框架会把资产上的 Effect 写入世界状态。非 `Custom` 的 Effect 不要在代码里再写一遍。
- `Custom` Effect 的结果由代码写入。
- Sensor 只更新自己 `worldKeys` 里的 key。
