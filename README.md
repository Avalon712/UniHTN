# UniHTN

Unity 分层任务网络（HTN）框架。用 **WorldKey / Domain / Primitive / Compound / Method** 描述可规划的任务网络，并提供编辑器完成定义、可视化编辑、抽象设计、导出与运行调试。

- **Unity**：2022.3+
- **包名**：`org.avalon712.unihtn`
- **仓库**：[https://github.com/Avalon712/UniHTN.git](https://github.com/Avalon712/UniHTN.git)
- **数据根目录**（与 Assets 分离）：项目根下的 `HTN/`（框架相关数据唯一目录，不使用 EditorPrefs）
  - `HTN/WorldKeys.json` — 全局 WorldKey 定义
  - `HTN/EditorSettings.json` — 编辑器 UI / Domain 资产目录等工程设置
  - `HTN/DomainGraphLayouts.json` — Domain 图布局
  - `HTN/*.htn.json` — HTN Design 抽象设计文档（可给 AI 生成）

---

## 安装

### 一、方式一

通过 Package Manager 的 **Add package from git URL** 添加，填写下面的 URL：

```text
https://github.com/Avalon712/UniHTN.git
```

### 二、方式二

把仓库下载到本地，然后通过 Package Manager 的 **Add package from disk**，选中该目录下的 `package.json`。

### 三、方式三

在项目的 `Packages` 目录下创建一个子目录，名称取 **org.avalon712.unihtn@0.0.1**，把仓库内容放进这个目录。Unity 会识别其中的 `package.json`，并把包加入项目。

安装后可在菜单中找到：

- `UniHTN` → `World Keys Generator`
- `UniHTN` → `Domain Editor`
- `UniHTN` → `HTN Design`
- `UniHTN` → `Runtime Debugger`

---

## 1. 核心概念

| 概念                 | 说明                                                      |
| ------------------ | ------------------------------------------------------- |
| **WorldKey**       | 世界状态槽位，按 **Tag → Key** 组织。条件 / Effect / Sensor 都引用它。    |
| **Domain**         | 一份任务域资产（ScriptableObject），含固定 Root、子任务、Sensor。          |
| **Primitive Task** | 原子任务：带前置条件与 Effect，规划成功后进入执行队列。                         |
| **Compound Task**  | 复合任务：含多个 **Method**，规划时按 Method 分解。                     |
| **Method**         | 复合任务的一种分解方案：前置条件 + **有序**子任务列表（Primitive 或其它 Compound）。 |
| **Sensor**         | 运行时把场景/逻辑写回 WorldState。                                 |
| **Planner**        | 从 Domain.Root 向下分解，直到得到 Primitive 序列。                   |

规划语义（简化）：

1. 复合任务按 Method **从前到后**尝试；Method 前置条件不满足则换下一个。
2. Method 的 `tasks` **按列表顺序**分解/执行（SHOP 风格，非偏序）。
3. 原子任务前置条件不满足则当前分支失败并回溯。
4. Effect 在规划过程中写入**工作副本**世界状态，用于后续条件判断。

---

## 2. 编辑器入口

菜单均在 **UniHTN/** 下：

| 菜单                       | 用途                                      |
| ------------------------ | --------------------------------------- |
| **World Keys Generator** | 定义全局 Tag / WorldKey，导出 `WorldKeys.g.cs` |
| **Domain Editor**        | 可视化编辑真实 Domain 资产（GraphView）            |
| **HTN Design**           | **脱离资产**的抽象设计器：写 JSON、模拟、导出 Domain      |
| **Runtime Debugger**     | Play 模式下查看 Agent / World / Plan         |

**资源创建约束**：Domain / Compound / Primitive / Sensor **只能**在 Domain Editor（或 HTN Design 导出）中创建；Project 的 `Assets/Create` 与 `CreateAssetMenu` 已关闭。Unity 默认 Inspector 对这些资产为**只读**，请点 “Open Domain Editor” 编辑。

---

## 3. World Keys Generator

**菜单**：`UniHTN/World Keys Generator`

1. 左侧管理 **Tag**，右侧管理该 Tag 下的 **WorldKey**。
2. 每个 Key 有：`name`、`dataType`（`Bool/Int/UInt/Float/Short/UShort/Byte`）。
3. 名称必须是合法 **C# 标识符**（用于代码生成）。
4. 数据固定写入：`{ProjectRoot}/HTN/WorldKeys.json`。
5. 可导出生成类文件（默认 `Assets/Scripts/WorldKeys.g.cs`，路径/命名空间可在设置中改）。

Domain Editor / 运行时条件里显示名为 `Tag.Key`。

---

## 4. Domain Editor

**菜单**：`UniHTN/Domain Editor`

面向**真实 Domain 资产**的图编辑器。

### 常用操作

- 工具栏 **New Domain** / 打开已有 Domain；可设置 Domain 资产存放目录（默认 `Assets/Resources`）。
- **GraphView**：在图中创建 Compound / Method / Primitive（这是唯一的创建入口）。
  - Method 的子任务顺序 = 连线顺序（从左到右 / Method→任务链）。
  - 同一 Primitive **实例**可被多个 Method 引用；图上按 Method 槽位画独立引用节点。
- 左侧/Inspector：编辑前置条件、Effect、Method 列表。
- **Simulate** 页：编辑临时 WorldState → Plan → 计划队列；图上高亮计划路径。
- **Validity**：Method 静态合法性检测（定时异步）。

### 约束

- 每个 Domain 有一个**固定 Root**（Compound），不可替换、不可单独删除。
- Primitive 必须是项目中可实例化的 `PrimitiveTask` 子类。

---

## 5. HTN Design（抽象设计器）— AI 重点阅读

**菜单**：`UniHTN/HTN Design`

在**不创建 Domain 资产**的情况下设计整张任务网：

1. 定义本设计独立的 WorldKey（仅存在于设计 JSON，导出时再合并进全局）。
2. 定义 Primitive / Compound / Method 树。
3. 抽象模拟（Plan / Execute）。
4. **Export Domain** → 生成真实 Domain，并安全合并 WorldKey。
5. 存盘为 `HTN/{Name}.htn.json`（与 `WorldKeys.json` 同目录）。

### 5.1 设计文档格式（给 AI）

文件：`*.htn.json`  
序列化类型：`HtnDesignDocument`（Unity `JsonUtility`）

```json
{
  "version": 1,
  "name": "CombatAI",
  "worldKeyTags": [
    {
      "name": "Combat",
      "keys": [
        { "name": "HasTarget", "dataType": "Bool" },
        { "name": "Ammo", "dataType": "Int" },
        { "name": "InCover", "dataType": "Bool" }
      ]
    }
  ],
  "primitives": [
    {
      "id": "p_find",
      "name": "FindTarget",
      "preconditions": [],
      "effects": [
        { "key": "Combat.HasTarget", "type": "Set", "value": "1" }
      ]
    },
    {
      "id": "p_reload",
      "name": "Reload",
      "preconditions": [
        { "key": "Combat.Ammo", "op": "==", "value": "0" }
      ],
      "effects": [
        { "key": "Combat.Ammo", "type": "Set", "value": "30" }
      ]
    },
    {
      "id": "p_shoot",
      "name": "Shoot",
      "preconditions": [
        { "key": "Combat.HasTarget", "op": "==", "value": "1" },
        { "key": "Combat.Ammo", "op": ">", "value": "0" }
      ],
      "effects": [
        { "key": "Combat.Ammo", "type": "Subtract", "value": "1" }
      ]
    },
    {
      "id": "p_cover",
      "name": "TakeCover",
      "preconditions": [],
      "effects": [
        { "key": "Combat.InCover", "type": "Set", "value": "1" }
      ]
    }
  ],
  "compounds": [
    {
      "id": "c_root",
      "name": "Root",
      "methods": [
        {
          "name": "Engage",
          "preconditions": [],
          "tasks": ["c_acquire", "c_attack"]
        }
      ]
    },
    {
      "id": "c_acquire",
      "name": "AcquireTarget",
      "methods": [
        {
          "name": "AlreadyHave",
          "preconditions": [
            { "key": "Combat.HasTarget", "op": "==", "value": "1" }
          ],
          "tasks": []
        },
        {
          "name": "Search",
          "preconditions": [],
          "tasks": ["p_find"]
        }
      ]
    },
    {
      "id": "c_attack",
      "name": "Attack",
      "methods": [
        {
          "name": "NeedReload",
          "preconditions": [
            { "key": "Combat.Ammo", "op": "==", "value": "0" }
          ],
          "tasks": ["p_reload", "p_shoot"]
        },
        {
          "name": "Fire",
          "preconditions": [
            { "key": "Combat.Ammo", "op": ">", "value": "0" }
          ],
          "tasks": ["p_shoot"]
        },
        {
          "name": "FallbackCover",
          "preconditions": [],
          "tasks": ["p_cover"]
        }
      ]
    }
  ],
  "rootId": "c_root"
}
```

### 5.2 字段规范（必须遵守）

#### 顶层

| 字段             | 类型     | 规则                      |
| -------------- | ------ | ----------------------- |
| `version`      | int    | 固定 `1`                  |
| `name`         | string | Domain / 文件名语义名         |
| `worldKeyTags` | array  | 本设计用到的 Tag/Key（可空，但不推荐） |
| `primitives`   | array  | 全部原子任务                  |
| `compounds`    | array  | 全部复合任务（含 Root）          |
| `rootId`       | string | 必须等于某个 `compounds[].id` |

#### WorldKey

- `worldKeyTags[].name`：Tag 名；建议合法 C# 标识符。
- `keys[].name`：Key 名；建议合法 C# 标识符。
- `keys[].dataType`：`Bool` \| `Int` \| `UInt` \| `Float` \| `Short` \| `UShort` \| `Byte`
- 引用路径统一写成：**`Tag.Key`**（例：`Combat.Ammo`）
- **不要**在设计 JSON 里写 packed int；导出时由工具打包。

#### Primitive

| 字段              | 规则                          |
| --------------- | --------------------------- |
| `id`            | 全局唯一；建议 `p_` 前缀，如 `p_shoot` |
| `name`          | 显示名 / 导出资产名                 |
| `preconditions` | 条件数组，见下                     |
| `effects`       | 效果数组，见下                     |

#### Compound / Method

| 字段                        | 规则                                                        |
| ------------------------- | --------------------------------------------------------- |
| `id`                      | 全局唯一；建议 `c_` 前缀                                           |
| `methods`                 | 至少一个 Method（可空任务列表表示“成功但不做事”）                             |
| `methods[].name`          | Method 名                                                  |
| `methods[].preconditions` | Method 选用条件                                               |
| `methods[].tasks`         | **有序** id 列表：元素必须是已有 `primitives[].id` 或 `compounds[].id` |
| 禁止                        | Method 任务引用不存在的 id；禁止无意义自环（Root→自身无限递归）                   |

> Method 列表顺序 = 规划尝试顺序（越靠前优先级越高）。  
> `tasks` 顺序 = 分解/执行顺序。

#### Condition

```json
{ "key": "Combat.Ammo", "op": ">", "value": "0" }
```

| 字段      | 允许值                                                  |
| ------- | ---------------------------------------------------- |
| `key`   | `Tag.Key`                                            |
| `op`    | `==` `!=` `<` `<=` `>` `>=`                          |
| `value` | 字符串；Bool 用 `"0"`/`"1"` 或 `"true"`/`"false"`；数值用十进制文本 |

#### Effect

```json
{ "key": "Combat.Ammo", "type": "Subtract", "value": "1" }
```

| 字段      | 允许值                                                                               |
| ------- | --------------------------------------------------------------------------------- |
| `key`   | `Tag.Key`                                                                         |
| `type`  | `Set` `Add` `Subtract` `Multiply` `Divide` `Modulo` `Invert` `Custom` `Unsatisfy` |
| `value` | 与 Condition 相同的文本数值；`Invert` 可忽略具体值                                               |

常用：`Set` 赋值，`Add`/`Subtract` 增减。

### 5.3 AI 设计检查清单

写完 JSON 后请自检：

1. `rootId` 指向存在的 compound。
2. 每个 `tasks[]` 元素都能在 `primitives` 或 `compounds` 中找到。
3. 所有 `key` 都能在 `worldKeyTags` 中拼出 `Tag.Key`。
4. Method 按「特殊情况在前、兜底在后」排序。
5. 原子任务 Effect 要能推动后续条件成立，避免永假环。
6. id 唯一；`name` 可读；`version === 1`。
7. 文件保存到：`{ProjectRoot}/HTN/{SafeName}.htn.json`。

### 5.4 导出规则（Export Domain）

点击 **Export** 时：

1. **WorldKey 合并**（写入全局 `HTN/WorldKeys.json`）  
   - 已有同名 Tag → 在该 Tag 下追加 Key。  
   - 无此 Tag → 新建 Tag。  
   - Tag 内已有同名 Key → 名称后加序号：`Ammo` → `Ammo1` → `Ammo2` …  
   - 设计里的 `Tag.Key` 会映射到最终 packed key（含重命名后的名字）。
2. **创建 Domain 资产**（在 Domain AssetRoot，默认 `Assets/Resources`）  
   - 使用已有 `PrimitiveTask` 具体子类实例化原子任务。  
   - Root 复用 Domain 默认 Root Compound，填入文档中 `rootId` 对应内容。  
   - Compound / Method / 条件 / Effect 一并写入。

---

## 6. Runtime Debugger

**菜单**：`UniHTN/Runtime Debugger`（Play 模式）

- 列出注册的 HTN Agent。
- 查看 WorldState、当前 Plan、任务详情。
- 可 Ping / 聚焦对应 GameObject。

运行时入口概念：`PlanAgent` + `Domain` → `HtnSystem` 驱动 Sensor 更新、规划与执行。

---

## 7. 推荐工作流

```
① World Keys Generator     定义全局会复用的 Tag/Key（可选，Design 也能自带）
② HTN Design               用 JSON 抽象设计整网，Simulate 验证
③ Export Domain            合并 WorldKey + 生成 Domain 资产
④ Domain Editor            微调图结构、补 Sensor、挂具体 Primitive 子类逻辑
⑤ Play + Runtime Debugger  运行期观察
```

若已有 Domain，可直接开 Domain Editor；Design 更适合 **AI 生成 / 纯文本迭代**。

---

## 8. 给 AI 的最短指令模板

复制下列说明即可让模型产出合法设计文件：

```
你是 UniHTN 设计器。请输出一份完整的 HtnDesignDocument JSON（version=1）。

规则：
- worldKeyTags: Tag + keys(name, dataType)
- primitives: id(p_*), name, preconditions[{key,op,value}], effects[{key,type,value}]
- compounds: id(c_*), methods[{name, preconditions, tasks:[id...]}]
- rootId = 某个 compound id
- key 写法必须是 Tag.Key
- op ∈ ==,!=,<,<=,>,>=
- effect type ∈ Set,Add,Subtract,Multiply,Divide,Modulo,Invert,Custom,Unsatisfy
- Method.tasks 顺序即执行顺序；methods 数组顺序即尝试优先级
- 不要输出注释；不要省略字段；空数组用 []

目标领域：（在此描述玩法/AI目标）
```

---

## 9. 目录速览

```
Packages/org.avalon712.unihtn@x.y.z/
  package.json
  README.md                 ← 本文件
  Runtime/                  ← Domain / Planner / WorldState / Task
  Editor/
    WorldKeysGeneratorWindow.cs
    DomainEditorWindow.cs
    HTNDesignWindow.cs
    RuntimeDebugWindow.cs
    Design/                 ← HtnDesignDocument / IO / Exporter
    Icon/                   ← Domain / Primitive / Compound / Method 图标
```

项目数据（包外）：

```
{ProjectRoot}/
  HTN/
    WorldKeys.json
    YourDesign.htn.json
```

---

## License

MIT — Avalon712
