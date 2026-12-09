# UniHTN

Unity 分层任务网络（HTN）框架。用 **WorldKey / Domain / Primitive / Compound / Method** 描述可规划的任务网络，并提供编辑器完成定义、可视化编辑与运行调试。

- **Unity**：2022.3+
- **包名**：`org.avalon712.unihtn`
- **仓库**：[https://github.com/Avalon712/UniHTN.git](https://github.com/Avalon712/UniHTN.git)
- **数据根目录**（与 Assets 分离）：项目根下的 `HTN/`（框架相关数据唯一目录，不使用 EditorPrefs）
  - `HTN/WorldKeys.json` — 全局 WorldKey 定义
  - `HTN/EditorSettings.json` — 编辑器 UI / Domain 资产目录等工程设置
  - `HTN/DomainGraphLayouts.json` — Domain 图布局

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
| **Runtime Debugger**     | Play 模式下查看 Agent / World / Plan         |

**资源创建约束**：Domain / Compound / Primitive / Sensor **只能**在 Domain Editor 中创建；Project 的 `Assets/Create` 与 `CreateAssetMenu` 已关闭。Unity 默认 Inspector 对这些资产为**只读**，请点 “Open Domain Editor” 编辑。

---

## 3. World Keys Generator

**菜单**：`UniHTN/World Keys Generator`

1. 左侧管理 **Tag**，右侧管理该 Tag 下的 **WorldKey**。
2. 每个 Key 有：`name`、`dataType`（`Bool/Int/UInt/Float/Short/UShort/Byte`）、`comment`（备注，导出时写到枚举字段的 `/// <summary>`）。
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
- 同一 Domain 下 Task 与 Sensor **名称唯一**；冲突时自动追加 `_1`、`_2`…。

---

## 5. Runtime Debugger

**菜单**：`UniHTN/Runtime Debugger`（Play 模式）

- 列出注册的 HTN Agent。
- 查看 WorldState、当前 Plan、任务详情。
- 可 Ping / 聚焦对应 GameObject。

运行时入口概念：`PlanAgent` + `Domain` → `HtnSystem` 驱动 Sensor 更新、规划与执行。

---

## 6. 推荐工作流

```
① World Keys Generator     定义全局会复用的 Tag/Key
② Domain Editor            创建 Domain、搭任务网、补 Sensor、挂具体 Primitive 子类逻辑
③ Play + Runtime Debugger  运行期观察
```

---

## 7. 目录速览

```
Packages/org.avalon712.unihtn@x.y.z/
  package.json
  README.md                 ← 本文件
  Runtime/                  ← Domain / Planner / WorldState / Task
  Editor/
    WorldKeysGeneratorWindow.cs
    DomainEditorWindow.cs
    RuntimeDebugWindow.cs
    Icon/                   ← Domain / Primitive / Compound / Method 图标
```

项目数据（包外）：

```
{ProjectRoot}/
  HTN/
    WorldKeys.json
    EditorSettings.json
    DomainGraphLayouts.json
```

---

## License

MIT — Avalon712
