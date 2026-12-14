# UniHTN

Unity 的分层任务网络（HTN，Hierarchical Task Network）。你用 WorldKey 描述世界状态，用 Domain 把任务拆成复合任务、方法和原子任务，运行时由 Sensor 写状态、Planner 按 SHOP 风格从上往下分解，再逐个执行原子任务。

读完这一份就可以开始用。菜单在 **UniHTN** 下。项目第一次导入本框架时，会自动打开 **UniHTN → README**，内容和本文件相同。

- **Unity**：2022.3+
- **包名**：`org.avalon712.unihtn`
- **仓库**：[https://github.com/Avalon712/UniHTN.git](https://github.com/Avalon712/UniHTN.git)
- **数据目录**：项目根下的 `HTN/`（与 `Assets` 同级）。框架设置都写在这里，不使用 EditorPrefs。

---

## 安装

任选一种：

1. Package Manager → **Add package from git URL**，填写 `https://github.com/Avalon712/UniHTN.git`。
2. 把仓库下载到本地，**Add package from disk**，选中其中的 `package.json`。
3. 在项目的 `Packages` 下新建目录 `org.avalon712.unihtn@0.0.1`，把仓库内容放进去。

导入完成后菜单里有：

| 菜单 | 什么时候用 |
| --- | --- |
| **README** | 看这份使用说明 |
| **World Keys Generator** | 定义世界状态的槽位，并导出 `WorldKeys.g.cs` |
| **Domain Editor** | 创建和编辑 Domain、任务、Sensor |
| **Runtime Debugger** | Play 时看 Agent、世界状态和当前计划 |
| **Stats** | 回看导出的规划记录 |

Domain、Compound、Primitive、Sensor **不能**从 Project 窗口的 Create 菜单新建。Unity 默认 Inspector 对这些资产是只读的，编辑请打开 Domain Editor。

---

## 从 Domain Editor 开始

日常使用从 **UniHTN → Domain Editor** 开始。下面用一个血量大于 0 就攻击的角色走一遍。不用手写 json。

### 1. 新建 Domain

打开 Domain Editor，点 **New Domain**，把名字改成 `Npc`。窗口会放上一个固定的 Root，这个 Root 不能换掉，也不能单独删掉。

### 2. 加 WorldKey，再导出代码

条件、Effect 和 Sensor 都要先有 Key。在 Domain Editor 左栏切到 **WorldKeys**，或者打开 **UniHTN → World Keys Generator**：

1. 左侧 `+` 一个 Tag，名字 `Npc`。
2. 右侧 `+` 一个 Key，名字 `Hp`，类型 `Int`，备注写「当前生命」。
3. 在 World Keys Generator 里点 **Export**。默认生成 `Assets/Scripts/WorldKeys.g.cs`，命名空间是 `Game`。路径和命名空间在 **Settings** 里改。

名称必须是合法 C# 标识符。类型只能是 `Bool`、`Int`、`UInt`、`Float`、`Short`、`UShort`、`Byte`。备注会写到生成枚举的注释里。代码里用 `WorldKeys.Npc.Hp`。

### 3. 写原子任务和 Sensor

原子任务和 Sensor 的行为在 C# 里。**一个类一个文件**，文件名等于类名。多个类写在同一个 `.cs` 里时，Unity 只给其中一个写脚本引用，创建出来的资产会显示 Missing Script。

`Assets/Scripts/Attack.cs`：

```csharp
using UniHTN;

public class Attack : PrimitiveTask
{
    protected override ETaskExecuteStatus OnExecute(AIAgent agent)
    {
        return ETaskExecuteStatus.Succeeded;
    }
}
```

`Assets/Scripts/NpcVitals.cs`：

```csharp
using Game;
using UniHTN;

public class NpcVitals : Sensor
{
    protected override void OnUpdateWorldState(in SensorAgent agent)
    {
        int hp = agent.go.GetComponent<Health>().Current;
        agent.TrySet((WorldKey)WorldKeys.Npc.Hp, hp);
    }
}
```

`WorldKeys.Npc.Hp` 来自上一步导出的枚举。Settings 里改过命名空间的话，`using` 改成那个命名空间。写完等脚本编译完，Domain Editor 里才能选到这两个类。

`OnExecute` 返回值：

| 返回值 | 运行时做什么 |
| --- | --- |
| `Succeeded` | 这个原子任务完成，出队。资产上非 Custom 的 Effect 写入世界状态。 |
| `Failed` | 整份计划作废，下一帧重新规划。Effect 不写入。 |
| `Running` | 留在队列头，下一帧继续调用 `OnExecute`。 |

非 `Custom` 的 Effect 不要在代码里再算一遍，框架会在成功返回后写入。`Custom` 的结果由你在 `OnExecute` 里自己写进世界状态。Sensor 只更新检查器里登记过的那些 Key，`TrySet` 对没登记的 Key 会失败。

Blackboard 是给代码放临时对象的，不要把 Blackboard 的 key 写进条件。条件只认 WorldKey。

### 4. 在图上把任务接起来

回到 Domain Editor，打开刚才的 `Npc`。

1. 左栏空白处右键 **Create Task → Primitive Task → Attack**。同样右键 **Create Sensor → NpcVitals**。图的空白处右键也能创建任务。
2. 选中 Root，在浮动检查器里给它加一个 Method，名字用 `Fight`。
3. 从 Method 的输出口拖到 `Attack` 的输入口。任务多于一个时，用任务右侧的顺序口从前一个拖到后一个，从左到右就是执行顺序。
4. 在 `Attack` 节点上加前置条件：Key 选 `Npc.Hp`，运算符选大于，值填 `0`。再加一条 Effect：`Npc.Hp`，类型 `Subtract`，值 `5`。
5. 选中 `NpcVitals`，在检查器里把它关注的 Key 设成 `Npc.Hp`。

原子任务上的条件和 Effect 直接在节点里改。同一份原子任务被多个 Method 用到时，改的是同一份数据。复合任务不能共享：再接到别处时会复制出一个新对象，里面的原子任务仍然共用原来的引用。

### 5. 挂到角色上并运行

```csharp
using UniHTN;
using UnityEngine;

public class NpcAgent : AIAgent
{
}

public class NpcBrain : MonoBehaviour
{
    public Domain domain;

    private void Start()
    {
        HtnSystem.CreateAgent<NpcAgent>(domain, gameObject);
    }

    private void OnDestroy()
    {
        HtnSystem.DestroyAgent(gameObject);
    }
}
```

把 Domain 资产拖到 `domain`。进入 Play。资产默认在 `Assets/Resources`。

`HtnSystem` 在 `LateUpdate` 里驱动全部 Agent，不需要你再写 Update：

1. 每个 Sensor 先写世界状态。新建的 Agent 世界状态是空的，Key 在 Sensor 写入之前不满足任何条件。
2. Agent 处于启用状态、并且当前没有计划时，从 Domain 的 Root 开始规划。
3. 规划得到的原子任务逐个执行。`Running` 会留到下一帧；`Failed` 或执行期前置条件失败会清空计划，下一帧重规划。

`CreateAgent<T>` 的 `T` 必须是 `AIAgent` 的子类，并且有无参构造。创建后 Agent 会立刻启用。`DisableAgent` 只暂停规划和执行，`EnableAgent` 再打开。`DestroyAgent` 在对象销毁时调用。同一个 GameObject 不要创建第二个 Agent。

---

## 规划时实际发生的事

1. 从 Root 这个复合任务开始。
2. 它的 Method **按列表从上到下**尝试。Method 的前置条件全满足，才采用这一条。
3. Method 里的子任务 **按数组顺序** 分解和执行，不是偏序。
4. 子任务若是复合任务，用同样的规则继续拆，直到全部变成原子任务。拆出环则这条分解失败。
5. 原子任务的前置条件在**执行那一刻**再检查一次。规划阶段已经用 Effect 更新过一份工作副本，用来判断后面的条件。
6. 一条 Method 走不通就换下一条。全部走不通则这次规划失败。

Effect 类型：`Custom`、`Add`、`Subtract`、`Multiply`、`Divide`、`Modulo`、`Invert`、`Set`、`Unsatisfy`。`Invert`、`Unsatisfy`、`Custom` 不带操作数。除法和取模的操作数不能是 0。

条件运算符：`Equal`、`NotEqual`、`Less`、`LessOrEqual`、`Greater`、`GreaterOrEqual`。Bool 只用等于和不等于。数值在节点上的条件行里填。

---

## World Keys Generator

**菜单**：`UniHTN → World Keys Generator`

这是全局世界状态的字典。条件、Effect、Sensor 和运行时代码都引用这里的 `Tag.Key`。数据写在 `HTN/WorldKeys.json`。窗口打开时会扫描一次引用，所以右侧 Refs 列一进来就是当前计数，不用先手点刷新。

### 工具栏

| 按钮 | 作用 |
| --- | --- |
| **Reload** | 从 `WorldKeys.json` 重新读入。磁盘上的内容和窗口里未保存的修改不一致时，以文件为准 |
| **Refresh Refs** | 重新扫描资产，更新每个 Key 的引用次数 |
| **Find Refs** | 打开当前选中 Key 的引用列表：哪些条件、Effect、Sensor 用了它。列表里可以 Select Asset 或 Ping |
| **Save** | 把窗口里的 Tag / Key 写入 `WorldKeys.json` |
| **Export** | 生成 `WorldKeys.g.cs`。和任一 `*.htn.json` 冲突时失败，cs 文件不会被写出 |
| **HTN Keys** | 从 `*.htn.json` 收集 Key。日常在编辑器里加 Key 时不用它，见文末 |
| **Auto Save** | 勾上后，关闭窗口时自动 Save |
| **Settings** | 导出路径和命名空间。路径必须在 `Assets/` 下。默认 `Assets/Scripts/WorldKeys.g.cs`，命名空间 `Game`。这里也能在资源管理器中打开 json，或复制它的路径 |

### 左右两栏

- 左栏是 Tag。上方搜索框按正则过滤。`+` 新建，`-` 删除。双击名字可以改名。
- 点中一个 Tag，右栏列出它的 Key。列是 Index、Name、Type、Refs、Comment。
- Key 同样可以搜索、`+` / `-`、双击改名。Type 用下拉修改。Comment 直接在格子里改，Export 时写到枚举字段的注释。
- Refs 是引用次数。点那一列的图标等同于 **Find Refs**。
- 仍被引用的 Tag 或 Key 删不掉，状态栏会写出原因。已被引用时，类型只能改成兼容的更宽类型，不能随便换成另一种。

搜索框接受正则。正则不合法时输入框变红，并在旁边显示警告图标。

底部状态栏显示刚才那次操作的结果，例如导出路径、冲突原因、引用条数。

生成出来的代码是 `命名空间.WorldKeys.Tag.Key`，值是打包好的 `uint`。业务代码里把它转成 `WorldKey` 再交给 `TryGet` / `TrySet`。

---

## Domain Editor

**菜单**：`UniHTN → Domain Editor`

这是编辑真实 Domain 资产的地方。图上看到的 Compound、Method、Primitive、Sensor 就是资产里的对象，不是另一份草稿。Project 窗口里这些资产的默认 Inspector 是只读的，改内容用这个窗口。

### 工具栏

| 按钮 | 作用 |
| --- | --- |
| **New Domain** | 新建 Domain，并自动放上不能替换、不能单独删除的 Root |
| **Open** | 打开已有 `.asset` |
| **Save** | 保存当前资产 |
| **Import HTN** | 从 `*.htn.json` 新建 Domain。给人用的流程不从这里开始，见文末 |
| **Export HTN** | 把当前 Domain 写成 `*.htn.json`。给人用的流程不从这里开始，见文末 |
| **Refresh Graph** | 按资产重新画图。连线或复制复合任务后，图和资产不一致时用它 |
| **Auto Layout** | 从左到右自动排布节点 |
| **Inspector** | 显示或收起图上的浮动检查器 |
| **Background** | 旁边的色块改图的背景色。刷新图标把颜色恢复默认 |
| **Validate** | 立刻做一次 Method 静态检查 |
| **Auto** | 打开后大约每 10 秒在后台再查一次 |
| **Asset Folder** | 显示 Domain 资产目录，默认 `Assets/Resources` |
| **Set Path** | 改这个目录。之后 New Domain 和 Import HTN 都写到新目录 |

窗口最底下是状态栏：当前操作结果、正在编辑的资产路径。Validate 发现问题时，状态栏下面逐条列出，格式是 `复合任务.Method → 任务` 加上原因。

### 左栏三个页签

**Inspector** 分成 Domain、Task、Sensor 三块，块与块之间的横条可以拖高度。

- Domain 里 **Current** 显示名字、只读的 Root，以及这份 Domain 用到的 WorldKey（Sensor、条件、Effect 的并集）。**All** 列出工程里全部 Domain，选中后点 **Edit**，或双击，就切换成正在编辑的那一份。
- Task 用 **All / Primitive / Compound** 过滤。点一行，图上会选中对应节点。
- Sensor 列出挂在这份 Domain 上的 Sensor。点一行同样会在图上定位。

**WorldKeys** 不离开 Domain Editor 也能改全局 Key：按 Tag 分组，可以新增、删除、改类型和备注。改的是同一份 `WorldKeys.json`。

**Simulate** 用一份临时世界状态试跑，不碰正在 Play 的 Agent。

1. 上面给每个相关 Key 填值。
2. **Plan** 从 Root 规划一次。成功的话，图上高亮这条路径，下面的 Plan Queue 列出原子任务。
3. **Reset** 清掉临时状态。
4. **Execute Plan** 按队列把这份计划走完。**Clear** 只清队列。

### 图上怎么改任务

- 空白处右键 **Create Task**。可以新建复合任务，或按已经编译好的子类新建原子任务。
- 每个复合任务下面挂着它的 Method。从 Method 的输出口拖到任务输入口，任务就进入这个 Method。
- 任务右侧的顺序口再拖到下一个任务。这条链从左到右就是执行顺序。
- 原子任务节点上直接改前置条件和 Effect：WorldKey、运算符、数值都能改，也可以加减行。数据在原子任务资产上，多个 Method 引用同一个原子任务时，改的是同一份。
- 复合任务不能共享。把已经用过的复合任务再接到别处，会复制出一个新对象；里面的原子任务仍然共用原来的引用。
- 同一 Domain 里任务和 Sensor 的名字唯一。重名时自动加上 `_1`、`_2`。

浮动检查器用来改名字、Method 列表，以及 Sensor 关注哪些 Key。选中图上的节点后，检查器跟着变。

---

## Runtime Debugger

**菜单**：`UniHTN → Runtime Debugger`

用来看 Play 模式下每个 Agent 的世界状态、黑板、正在执行的计划，以及最近若干次规划。没有进入 Play、也没有 `CreateAgent` 时，左栏是空的。

### 工具栏

| 按钮 | 作用 |
| --- | --- |
| **Refresh** | 重新收集当前 Agent |
| **Disable All** | 停用全部存活 Agent。只在 Play 且至少有一个存活 Agent 时可用 |
| **Enable All** | 重新启用它们 |
| **Play / Pause / Step** | 和 Unity 自己的播放控制相同，放在这条工具栏中间。Pause 暂停整场 Play，Step 在暂停时向前走一帧 |

停用之后 Sensor 仍会写世界状态，但不再规划、也不再执行。这和代码里的 `DisableAgent` 一样。

### 左栏

**Alive** 是还活着的 Agent，**Dead** 是窗口打开期间见过、后来被 `DestroyAgent` 或对象销毁掉的 Agent。Dead 只读，不能改 Enabled，也不显示 GameObject 字段。

点一行，右边显示它的详情。

### 右栏

先是 Agent 头：Domain、Enabled、GameObject。Domain 和 GameObject 不能在这里改。双击 GameObject 那一行，会在 Hierarchy 里选中它、Ping，并让 Scene 视图对准它。

| 页签 | 作用 |
| --- | --- |
| **All** | 下面三项叠在一起 |
| **World State** | 按 Tag 分组的世界状态。上方搜索框过滤。存活 Agent 可以改值，Dead 只读 |
| **Blackboard** | 代码放进来的临时数据。存活 Agent 可以改，Dead 只读 |
| **Plan** | 当前队列里的原子任务。每条任务的前置条件和 Effect 用和编辑器相同的控件画出来，但是只读 |
| **Stats** | 这个 Agent 最近 50 次规划 |

**Stats** 页上面是导出名字和 **Dump**。Dump 把这份记录写成 `HTN/Stats` 里的 json，不会打开文件夹。左边是统计和计划列表，右边是选中那次规划的详情。

统计有两项：

- **Failure Rate**：已结束计划里失败的比例。还在跑的计划不计入分母。
- **Average Interval**：相邻两次规划开始时间的平均间隔。

计划行上的记号：

| 记号 | 意思 |
| --- | --- |
| `[√]` | 成功。绿色 |
| `[×]` | 失败。红色 |
| `[~]` | 还在执行。黄色 |
| `[P]` | 失败原因是前置条件不满足 |
| `[F]` | 失败原因是任务返回了 `Failed` |

失败行会带上停住的那个任务名和耗时。这一页底部有同样的图例。切到别的页签时，图例不占地方。

---

## Stats

**菜单**：`UniHTN → Stats`

用来回看 **Dump** 出去的规划记录，不需要再进 Play。记录都在项目根的 `HTN/Stats`，不在 `Assets` 里。

窗口分成三栏。

**左栏**是导出文件。每一行是一份 Dump。右边的字母表示这份记录和现在工程的关系：

| 标记 | 意思 |
| --- | --- |
| **M** | Domain 还在，但内容和导出时不一致 |
| **D** | 导出时那个 Domain 已经找不到了 |
| **O** | json 解析不了，这份记录过时了 |

没有字母就是和导出时一致。点一行会选中它。右键菜单，以及顶上工具栏，都能做这些事：

| 按钮 | 作用 |
| --- | --- |
| **Refresh** | 重新读 `HTN/Stats` |
| **Delete** | 删除当前选中的那一份 |
| **Rename** | 在这一行里改名。Enter 确认，Esc 取消。确认后仍然选中改名后的文件 |
| **Delete O** | 删掉全部过时记录 |
| **Delete M** | 删掉全部 Domain 已变化的记录 |
| **Delete D** | 删掉全部 Domain 已丢失的记录 |
| **Delete All** | 清空列表 |

对应种类一张都没有时，那个批量按钮是灰的。

**中栏**标题是 Plans。上面是这一份 Dump 的 Failure Rate 和 Average Interval，下面是每次规划，记号和 Runtime Debugger 的 Stats 页相同。点一行，右栏显示这次规划。

**右栏**是详情：Domain 引用、当时的世界状态、任务上的前置条件和 Effect。控件和编辑时一样，但只读，颜色不会变成 Unity 的禁用灰。M 会提示 Domain 已修改，D 会提示 Domain 已删除，O 会说明这份 json 无法解析。

三栏底下有一条贯穿窗口的图例：`M` modified、`D` deleted、`O` obsolete，再加上 `[√]` `[×]` `[~]` `[P]` `[F]`。

---

## 编写时不要踩的约束

- 先有 WorldKey，再在节点上选它。没有导出过的 Key，代码里没有对应枚举。
- 一个 `.cs` 文件只放一个具体的 `PrimitiveTask` 或 `Sensor` 子类，文件名等于类名。
- 复合任务的每一处使用都是独立对象。原子任务可以共用。
- 同一 Domain 里任务和 Sensor 的名字唯一。重名时自动加上 `_1`、`_2`。
- Domain 的 Root 不能替换，也不能单独删除。
- 分解不能成环。一条 Method 走回自己的复合任务时，这条分解失败。

---

## 目录

```
Packages/org.avalon712.unihtn/
  package.json
  README.md                 本文件，也是教程窗口的内容
  SKILL.md                  给 Agent 的任务网络约束
  Runtime/                  Domain、Planner、WorldState、Task
  Editor/
    ReadmeWindow.cs
    WorldKeysGeneratorWindow.cs
    DomainEditorWindow.cs
    RuntimeDebugWindow.cs
    HtnBuild.cs             TryApplyWorldKeys / TryExportWorldKeys / TryGenerateDomain
```

项目里由框架写下的数据：

```
{项目根}/HTN/
  *.htn.json                任务网络稿
  WorldKeys.json            全部 Tag 和 Key
  EditorSettings.json       编辑器布局、Domain 资产目录
  DomainGraphLayouts.json   图的节点位置
  Stats/                    Dump 出来的规划记录
```

代码里生成的文件默认是 `Assets/Scripts/WorldKeys.g.cs`，以及你自己的原子任务和 Sensor。

---

## 给 LLM

人从 Domain Editor 里加 Key、建任务、连线。这一节是给 Agent 的另一条路：先写 `HTN/*.htn.json`，再调用接口生成 Key、代码和 Domain。不要点菜单，也不要手改 `WorldKeys.json` 或 Domain 资产。完整约束在同目录 `SKILL.md`。

稿放在项目根的 `HTN/`，不要放进 `Assets`。文件名以 `.htn.json` 结尾。字段顺序固定为 `worldKeys`、`primitives`、`sensors`、`compounds`。`compounds` 里必须有名为 `Root` 的复合任务。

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

`tag`、`name`、`domain`、Method 名都是 C# 标识符。Key 写成 `Tag.Name`。条件 `op` 和 Effect `type` 用前面列出的名字，`value` 用字符串。`Invert`、`Unsatisfy`、`Custom` 的 `value` 留空。除法和取模不能是 0。原子任务、Sensor、复合任务的名字互不重复。Method 的 `tasks` 只能引用这些名字。条件、Effect、Sensor 用到的 Key 必须先出现在 `worldKeys` 里。

同一个 `Tag.Key` 类型不同、备注不同，或只是大小写不同，都算冲突。同一份定义重复出现不算冲突。冲突时不要改类型、不要自动改名、不要改 `WorldKeys.json`，按报错里的名字改 json 再重试。

在已连接的 Unity 编辑器里用 `execute_code` 调用 `UniHTN.Editor.HtnBuild`，并用 `return` 把结果带回。顺序固定为：

1. `TryApplyWorldKeys`：把全部 `*.htn.json` 的 Key 写入 `WorldKeys.json`。冲突则失败，文件保持原样。
2. `TryExportWorldKeys`：导出 `WorldKeys.g.cs`。冲突则失败，cs 文件不会被写出。
3. `TryGenerateDomain`：从一份 `*.htn.json` 生成 Domain。缺原子任务或 Sensor 时，先在 `Assets/Scripts/{类名}.cs` 生成同名类，方法体抛出 `NotImplementedException`。报告以 `WAIT_COMPILE:` 开头，或这次调用被域重载打断时，等编译结束再调用一次。不要另写一个同名类。生成出来的 Domain 是新资产，不覆盖已有的那份。

同一个复合任务名字出现在多处 `tasks` 里时，每一处都会复制成独立对象。方法里的原子任务仍然共用原来的对象。

---

## License

MIT — Avalon712
