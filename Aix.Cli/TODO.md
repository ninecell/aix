# Aix.Cli TODO

## `aix check <root>` — 部署期检查器(等拍板排期)

打包发版一致性的程序保障:把"什么该进哪里"的规则写成检查,deploy/发布流水线最后一步跑,不绿不发。
可复用 `Commands.Scan` 使用的 `Assemblies.CreateTypeInspector()`，只读类型声明，不执行业务代码。

- **同名查重**:树里程序集简单名必须唯一,撞了列出两份路径(MetadataLoadContext.dll 根+libs 两份这类当场暴露);
- **引用闭合**:逐 dll 读引用表,被引用的名字要么在树上、要么在框架清单(TPA)里,缺谁列谁——
  部署机上才会炸的缺件,提前在打包机上报;
- 与机器体检(doctor:dotnet 版本/manifest 完整性)可合并成同一条命令两个动作,一起设计。

2026-11-02 记录,源自 demo 观察场的重复 dll 发现与打包一致性讨论。

## 命令行顺序

先写命令路径，再写动作，最后写该动作的参数。例如 `aix server start --name=game` 合法，`aix server --name=game start` 不合法。无参数运行 `aix` 显示根帮助。默认动作没有动作词：`aix version` 会调用 `Print()`，`aix version Print` 则是多给了一个参数。只有非默认动作按方法名点选。一旦开始填写参数，就不再回头选择其他动作或子命令。

普通动作按方法签名绑定选项，重复的键可绑定数组。选项名取参数名，首字母大写的转成小写：参数 `Source` 对应 `--source`，帮助页和用法报错里印的 `--选项` 都是小写开头的写法（敲错的键原样回显）；敲的时候不分大小写。若动作只收一个标有 `[Options]` 的 class 或 struct，选项改由它唯一的公开实例构造函数声明（至少一个参数）。参数名、`[Desc]`、必填与默认值规则不变；不递归展开嵌套对象。帮助页读声明，只有真正执行动作时才创建对象。

例如，业务命令可以这样声明选项对象，调用时写 `--source=game --force`，不写 `--options.source`：

```csharp
[Options]
public sealed record CopyOptions([Desc("source name")] string Source, bool Force = false);

// 命令类中：
// [Action("copy files")] public int Copy(CopyOptions options) { ... }
```

`[Action(Raw = true)]` 的动作声明一个 `string[]` 参数，接收动作词之后未经转换的所有参数。原样动作若标为默认，必须是唯一动作且没有子命令。`aix help server start` 中的 `server start` 就是 Help 的原始输入。

## `aix build`（已实现）

从业务源码目录执行 `aix build`；没给目标时由 dotnet 在当前目录选择工程或解决方案。示例：

```powershell
aix help build
aix build --target="My Game.slnx" --configuration=Release --noRestore --property=BuildNumber=37
```

`--property=Name=Value` 可重复，每项转为一个 MSBuild 属性。Build 只转译已声明的选项，不接受裸项目路径、`-c`、`-p:`、`--help` 或其他 dotnet 开关；需要原生语法时直接使用 `dotnet build`。命令分发前仍扫描 DLL；源码目录中残留的损坏文件或重复程序集会导致扫描失败。

子进程未设置 `BuildNumber` 时，aix 取启动构建时的本地小时、分钟和秒相加作为默认值（0–141，可以重复）。项目可以读取 `$(BuildNumber)`；已有非空环境值保留，显式 `--property=BuildNumber=37` 优先。子进程退出码原样返回。

## `release / patch / watch` 及构建属性检查（待研究）

主要目的:编译、发版、打补丁、开发时监视都走 aix 自己的命令,先检查必要的编译属性有没有设对,再去调 dotnet。
设错了往往不报错,要到运行时才露出来,比如:

- `<DebugType>embedded</DebugType>`:业务 dll 读进内存装载时,异常堆栈要靠它才有行号;
- 开发环境原地更新要求业务工程用 Debug 编译,进程启动前设好 `DOTNET_MODIFIABLE_ASSEMBLIES=debug`;
- 写在 Directory.Build.props 里、带 `IsPackable` 条件的属性组不会生效(条件求值时 `IsPackable` 还没有默认值),
  现在仓库里那组打包元数据就是这样,没有任何报错。

要研究的:

- **必要性**:哪些检查用 dotnet 自带的办法就够(Directory.Build.props 统一设、Directory.Build.targets 里加一个不满足就报错的检查),
  哪些非得 aix 命令来做;
- **读最终生效值的办法**:`dotnet msbuild <项目> -getProperty:<名字>` 只求值不编译,能拿到每个项目最终生效的属性值;
- 四个命令各自做什么、和 `dotnet build/publish/watch` 是什么关系(包一层还是自己实现);patch 依赖热更工具链,见仓库根目录 TODO.md;
- 和上面的 `aix check` 一起设计:一个检查编译设置,一个检查部署产物。

2026-11-24 记录,源自热更方案探究与 Directory.Build.props 调整。
