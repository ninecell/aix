namespace Aix.Cli.Tests;

// SampleBroken 只按路径读取，不把它引进正常启动会扫描的测试输出目录。
internal static class BrokenSample
{
    internal static string DllPath => SampleFiles.Dll("SampleBroken");

    // 以完整类型名为键，Resolve / Scan / CLI 三层对照同一份独立的契约清单。
    internal static readonly IReadOnlyDictionary<string, string> Contracts = new Dictionary<string, string>
    {
        ["SampleBroken.Broken"] = "SampleBroken.Broken.Run: parameter 'address' type System.Uri is not supported",
        ["SampleBroken.SpaceName"] = "command name 'has space' (SampleBroken.SpaceName) must not contain whitespace",
        ["SampleBroken.EmptyName"] = "command name '' (SampleBroken.EmptyName) must not be empty",
        ["SampleBroken.RootA+Conflict"] = "SampleBroken.RootA+Conflict: nested in 'SampleBroken.RootA' but Parent points to 'SampleBroken.RootA+RootB'",
        ["SampleBroken.AbstractDemo"] = "command 'abstract-demo' (SampleBroken.AbstractDemo) is abstract and cannot run actions",
        ["SampleBroken.OpenGeneric`1"] = "command 'generic-demo' (SampleBroken.OpenGeneric`1) is an open generic type and cannot run actions",
        ["SampleBroken.GenericHolder`1+NestedGeneric"] = "command 'nested-generic-demo' (SampleBroken.GenericHolder`1+NestedGeneric) is an open generic type and cannot run actions",
        ["SampleBroken.NotCommand"] = "command 'orphan-demo' (SampleBroken.NotCommand) does not inherit from Command",
        ["SampleBroken.WrongCtor"] = "command 'no-ctor-demo' (SampleBroken.WrongCtor) must have a public constructor taking a Context",
        ["SampleBroken.GenericAction"] = "SampleBroken.GenericAction.Run: action must be a non-generic method",
        ["SampleBroken.VoidAction"] = "SampleBroken.VoidAction.Run: action must return int or Task<int>",
        ["SampleBroken.RawType"] = "SampleBroken.RawType.Run: raw action must take exactly one string[] parameter",
        ["SampleBroken.RawExtra"] = "SampleBroken.RawExtra.Run: raw action must take exactly one string[] parameter",
        ["SampleBroken.DupActions"] = "command 'dup-action-demo' (SampleBroken.DupActions) has duplicate action 'Run' and 'Run'",
        ["SampleBroken.DupCaseActions"] = "command 'dup-case-action-demo' (SampleBroken.DupCaseActions) has duplicate action 'RUN' and 'Run'",
        ["SampleBroken.TwoDefaults"] = "command 'two-defaults-demo' (SampleBroken.TwoDefaults) has multiple default actions: Alpha, Beta",
        ["SampleBroken.OverloadedDefaults"] = "command 'overloaded-defaults-demo' (SampleBroken.OverloadedDefaults) has multiple default actions: Run, Run",
        ["SampleBroken.DupParams"] = "SampleBroken.DupParams.Run: duplicate parameter 'x' and 'X'",
        ["SampleBroken.GridAction"] = "SampleBroken.GridAction.Run: parameter 'grid' type System.Int32[,] is not supported",
        ["SampleBroken.JaggedAction"] = "SampleBroken.JaggedAction.Run: parameter 'grid' type System.Int32[][] is not supported"
    };
}
