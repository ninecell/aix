using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Hosting.Assemblies;

// 名册条目: 现役程序集 + 它的 ALC + 装载路径(闭包内没换的上层按原路径重装)
//           + 元数据引用表(算上行闭包用)
internal sealed record AssemblyInfo(
    // 基本信息
    Meta Meta,

    // Assembly 的 ALC,系统持有的为空
    AppAssemblyContext Alc,

    // 对应 Assembly 对象,系统持有的为空
    Assembly Assembly
);
