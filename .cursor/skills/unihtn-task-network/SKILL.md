---
name: unihtn-task-network
description: >-
  Authors UniHTN behavior as HTN/*.htn.json, then WorldKeys, primitive task
  and sensor code, then Domain assets. Use when the user mentions htn.json,
  task network, WorldKeys.g.cs, HTN Keys, Import HTN, Export HTN, or asks an
  LLM to design UniHTN domains, primitive tasks, or sensors.
---

# UniHTN 任务网络

任务网络是唯一设计稿。后面的步骤只执行这份稿，不另行发明 WorldKey、类名或分解顺序。

文件放在项目根 `HTN/`（与 `Assets` 同级），文件名以 `.htn.json` 结尾。字段顺序固定：`worldKeys`、`primitives`、`sensors`、`compounds`。

## 工作流

1. 写完整的 `*.htn.json`。先列出全部 WorldKey、原子任务和 Sensor，最后写 `compounds`。
2. 停下来，让人在 **World Keys Generator** 点 **HTN Keys**。
   - 成功：人再点 **Export**，得到 `WorldKeys.g.cs`。
   - 失败：不要改类型、不要自动改名、不要改 `WorldKeys.json`。按报错里的 `Tag.Key` 在 json 中重新命名，然后从头再走这一步。
3. 等 `WorldKeys.g.cs` 存在后，再编写原子任务和 Sensor。类名与 json 的 `name` 严格一致。
4. 停下来，让人在 **Domain Editor** 点 **Import HTN**。导入按类名找已编译的子类；找不到或同名有多个类时失败，不要改 json 里的类名去迁就临时名字。

人参与第 2 步和第 4 步。不要自己点 Unity 菜单，也不要手改 Domain 资产或 `WorldKeys.json`。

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
- 条件、Effect、Sensor 用到的 key 必须先出现在 `worldKeys`。

冲突指同一 `Tag.Key` 的类型不同、备注不同，或仅大小写不同。同一份定义重复出现不算冲突。

## 编写原子任务和 Sensor

只在第 2 步成功并导出 `WorldKeys.g.cs` 之后写代码。

- 类名等于 json 的 `name`。类是具体的 `PrimitiveTask` 或 `Sensor` 子类，并且是 `ScriptableObject`。每个类单独放在与类名相同的 `.cs` 文件里。多个类写在同一个文件时，Unity 只给其中一个写脚本引用，导入出的资产会显示 Missing Script。
- 行为以 `summary` 为准。WorldKey 使用生成的枚举，不在代码里新造 key，也不把 Blackboard 的 key 写进条件。
- `OnExecute` 成功返回后，框架会把资产上的 Effect 写入世界状态。非 `Custom` 的 Effect 不要在代码里再写一遍。
- `Custom` Effect 的结果由代码写入。
- Sensor 只更新自己 `worldKeys` 里的 key。
