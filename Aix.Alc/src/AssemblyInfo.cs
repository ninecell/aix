using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Alc;

// 名册条目: 现役程序集 + 它的 ALC + 装载路径(上行依赖组内没换的上层按原路径重装)
//           + 元数据引用表(算上行依赖用)
public sealed record AssemblyInfo(
    // 基本信息
    Meta Meta,

    // Assembly 的 ALC,系统持有的为空
    AssemblyContext Alc,

    // 对应 Assembly 对象,系统持有的为空
    Assembly Assembly
);
