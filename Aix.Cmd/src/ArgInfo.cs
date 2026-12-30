namespace Aix.Cmd;

// 描述帮助页中一个命令行选项的写法、取值类型和默认值。
// 说明：选项名 Name 取自参数名，首字母改为小写。Type 和 Default 只用于显示，不参与参数绑定。
// Repeatable 表示同一选项可以多次指定。
public sealed record ArgInfo(string Name, string Desc, string Type, bool Required, string Default, bool Repeatable = false);
