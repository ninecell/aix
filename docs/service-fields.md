# Service 实例字段准入清单

> 状态:2026-10-19 热更话题结论的沉淀,随讨论修订。
>
> 背景:service 类非静态,数据住字段;热更时把整个实例 MemoryPack 打包成字节,再用新版本类还原。
> 一个字段能不能进,就看它能不能活过「打包 → 换版本 → 还原」这一遭。

## 判据:三问

1. **它是纯值吗?**——还原出来还是原来那个意思 → 能进。
2. **它是登记/连接吗?**——定时器、订阅、连接,还原出来是个假句柄 → 禁,交给框架。
3. **它是进程内的位置或指向代码的引用吗?**——指针、句柄、Type、委托,换个版本就无意义或钉住旧代码 → 禁。

## 能进:纯值

| 类型 | 说明 |
|---|---|
| 数字、`bool`、`char`、`string` | string 虽是引用类型,但按值打包,放心用 |
| `decimal`、`Guid`、`DateTime`、`DateTimeOffset`、`TimeSpan`、`DateOnly`、`TimeOnly` | |
| enum | 有纪律,见「换版纪律」 |
| `Nullable<T>` | |
| 数组(到四维)、`byte[]`、`Memory<>`/`ReadOnlyMemory<>`/`ArraySegment<>` | |
| `List<>`、`Dictionary<,>`、`HashSet<>`、`Queue<>`、`Stack<>`、`LinkedList<>`、`SortedSet<>`、`PriorityQueue<,>`、Tuple、`KeyValuePair`、不可变集合(`ImmutableList<>` 等) | 元素类型逐个过本清单 |
| 自定义 `[MemoryPackable(VT)]` 数据类型 | 整张对象图,每个成员递归过审 |
| `Reference` | 当「名字」用:可靠的部分是 kind + identity;PID 只是缓存,还原后丢弃、首次使用重查 |

## 禁入:三类

| 类别 | 例子 | 正确去处 |
|---|---|---|
| **登记/连接**(还原 = 假句柄) | 定时器句柄、事件订阅、`CancellationToken`/注册、`Stream`/`Socket`/`HttpClient`/数据库连接、`GCHandle` | 框架按服务身份键控持有;需要重建的逻辑放还原钩子 |
| **物理地址**(跨版本无意义) | 指针(`int*` 等)、`IntPtr`/`UIntPtr`、`SafeHandle`/native 句柄 | 冷侧工具层(interop、共享内存);数据搬运用 `byte[]`/`Memory<T>` |
| **代码引用**(无法序列化/钉住旧版本) | `Type`/`MethodInfo`、委托与事件字段、**别的 service 的实例** | 跨服务只存 `Reference`;回调改走消息;类型信息走冷契约 |

「别的 service 的实例」单独说明:既破坏单写者(两个 actor 同时改一份数据),还原时还会把对方的状态拷贝一份进自己,两头都是错的。跨服务想要对方,只有 `Reference` 一条路。

注意区分:**对象引用不是指针**。`List<Item>` 这类字段是 GC 认识的引用,正常深度打包,没问题。

## 有条件进

| 场景 | 要求 |
|---|---|
| 派生缓存(可重算的索引、查表) | `[MemoryPackIgnore]` 排除出打包 + 还原钩子里重建;丢了只是重算一遍 |
| 多态字段(接口/抽象类类型) | 类型上标 `[MemoryPackUnion(tag, typeof(实现))]` 逐个登记实现;能写具体类型就写具体类型;`object` 字段一律禁 |
| 循环引用 | 用 `[MemoryPackable(GenerateType.CircularReference)]`(行为近似版本容忍、需无参构造);普通字段默认写成树状 |
| static | 换版后是新版本类的新 static(默认值),当状态用必丢,且多实例共享;只许 `static readonly` 常量数据 |

## 换版纪律(跨版本)

- Day-1 就 `[MemoryPackable(GenerateType.VersionTolerant)]`,每个成员显式 `[MemoryPackOrder]`;顺序号只加、删掉的不复用。
- 新增字段要能接受默认值(旧版本数据里没有它)。
- enum 数值显式写死,只加不删、不改已有数值。
- 私有字段默认不序列化,要存就 `[MemoryPackInclude]`。
- 不含引用类型的裸 unmanaged struct 走内存直拷,换版后**不能再改布局**——会演化的状态别用它,用带注解的普通类。

## 执法:两道闸

1. **编译期**:MemoryPack 源生成器对不支持的成员直接报错。
2. **装模校验**:反射扫描 service 类字段——指针、`IntPtr`、`Type`、委托、`object`、未过审的公共成员,查到拒绝装载。

配套:`Reference`/`Identity`/`PID` 需在框架里配好 MemoryPack formatter,一次性写完。
