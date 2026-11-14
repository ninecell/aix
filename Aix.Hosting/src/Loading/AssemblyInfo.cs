namespace Aix.Hosting.Loading;

// 一个 dll 的元数据事实: 叫什么(Name)、文件在哪(File)、引用了谁(Refs)
// Name 是身份键(名册、装载顺序、上行闭包全按它); File 只是装载入口, 文件改名身份不变;
// Refs 是元数据引用表原样(含名单外的环境件), 装载对账(Audit)拿它判缺没缺
internal sealed record AssemblyInfo(string Name, string File, string[] Refs);
