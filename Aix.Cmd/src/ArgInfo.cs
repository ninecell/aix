namespace Aix.Cmd;

// 描述一个命令行选项的名称、类型、用法和默认值。
// 说明：Name 将参数名的首字母转为小写。Type 和 Default 是帮助页显示的文本。
// Repeatable 表示同一选项可以多次指定。
public sealed record ArgInfo(string Name, string Desc, string Type, bool Required, string Default, bool Repeatable = false);
