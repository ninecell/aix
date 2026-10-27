using System.Globalization;
using System.Reflection;

namespace Aix.Cli.Commands;

// 执行器:扫描只读元数据,这里才真加载命令 dll、造实例、灌参数、执行。
// 从扫描世界带过来的行李只有 CommandInfo 里的 DllPath+TypeName 两个字符串
public static class Runner
{
    // cmd+options 是造实例的原料(造哪个类型、往 [Option] 属性灌什么),灌完即弃;
    // ctx 才是实例跑起来后的把手,贯穿 Execute。命令只见绑好的属性,不见这份原始字典
    // 命令类契约:public 无参构造 + 实现 ICommand
    public static int Execute(CommandInfo cmd, Dictionary<string, string> options, Context ctx)
    {
        // 冷件命令进 Default ALC;热件命令将来换一次性 ALC,缝就在 LoadFrom 这一行
        var asm = Assembly.LoadFrom(cmd.DllPath);
        var type = asm.GetType(cmd.TypeName)
                   ?? throw new InvalidOperationException(
                       $"type '{cmd.TypeName}' not found in {cmd.DllPath}");
        if (Activator.CreateInstance(type) is not ICommand instance)
            throw new InvalidOperationException($"'{cmd.TypeName}' does not implement ICommand");

        BindOptions(instance, type, options);
        return instance.Execute(ctx);
    }

    // 运行时参数不走构造函数,走属性注入:[Option] 属性按名字收值,按属性类型转换,
    // 命令行没给的选项保持属性初始化器里的默认值。
    // 执行侧手里是真 Type,可以直接和 typeof(int) 比,不像扫描侧只能比全名字符串
    private static void BindOptions(object instance, Type type, Dictionary<string, string> options)
    {
        foreach (var prop in type.GetProperties())
        {
            var attr = prop.GetCustomAttribute<OptionAttribute>();
            if (attr is null) continue;
            if (!options.TryGetValue(attr.Name, out var raw)) continue;

            // 数字按不变文化解析,不跟系统区域走
            object value =
                prop.PropertyType == typeof(int) ? int.Parse(raw, CultureInfo.InvariantCulture)
                : prop.PropertyType == typeof(float) ? float.Parse(raw, CultureInfo.InvariantCulture)
                : prop.PropertyType == typeof(bool) ? bool.Parse(raw)
                : raw;
            prop.SetValue(instance, value);
        }
    }
}
