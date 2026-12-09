namespace Aix.Cmd;

// 动作的一个命令行选项。Type 是展示名（如 int、Debug|Release 或 string[]），
// Default 是默认值的文本；Repeatable 表示同一个选项可以给多次。
public sealed record ArgInfo(string Name, string Desc, string Type, bool Required, string Default, bool Repeatable = false);
