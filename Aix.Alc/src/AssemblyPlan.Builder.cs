namespace Aix.Alc;

public sealed partial class AssemblyPlan
{
    // 从同一份程序集集合生成多个入口计划。
    // 说明：共享导出只索引一次，每个计划独立选择依赖。
    internal sealed class Builder
    {
        private readonly Assemblies _assemblies;
        private readonly IReadOnlyDictionary<string, (AssemblyExport Export, AssemblyImage? Image)> _contracts;

        internal Builder(Assemblies assemblies, IEnumerable<AssemblyExport> shared)
        {
            _assemblies = assemblies;
            _contracts = Index(shared, assemblies);
        }

        // 按简单名生成私有入口的装载计划，拒绝把共享程序集当成私有入口。
        internal AssemblyPlan Plan(string assemblyName)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(assemblyName);
            return Plan(_assemblies.Find(assemblyName));
        }

        // 创建已经按名称查到的私有入口计划。
        internal AssemblyPlan Plan(AssemblyImage root)
        {
            var entry = root.Identity.Name;
            var plan = Build([root]);
            if (!plan.IsPrivate(entry)) throw new FileLoadException($"Entry must be a private assembly: {entry}");
            return plan;
        }

        // 从一个或多个入口选择下行依赖，遇到共享项后由提供方负责它的依赖。
        internal AssemblyPlan Build(IEnumerable<AssemblyImage> roots)
        {
            var plan = new AssemblyPlan(_contracts);
            var queue = new Queue<AssemblyImage>();
            foreach (var root in roots) Select(root, plan, queue);
            while (queue.TryDequeue(out var image))
            {
                foreach (var reference in image.Refs)
                {
                    var name = reference.Name;
                    if (_assemblies.Get(name) is { } dependency)
                        Select(dependency, plan, queue);
                    else if (_contracts.TryGetValue(name, out var contract))
                        plan._shared.TryAdd(name, contract.Export);
                    else if (!IsDefault(name))
                        throw new FileLoadException($"Missing dependency '{name}' of '{image.Identity.Name}'");
                }
            }
            plan.Validate();
            return plan;
        }

        // 将首次选中的私有程序集加入待查队列。只有实际引用的导出才需要校验内容。
        private void Select(AssemblyImage image, AssemblyPlan plan, Queue<AssemblyImage> queue)
        {
            var name = image.Identity.Name;
            if (_contracts.TryGetValue(name, out var contract))
            {
                if (plan._shared.TryAdd(name, contract.Export)) contract.Export.Validate(image);
                return;
            }
            if (IsDefault(name))
            {
                if (!Defaults.Taken(image.Dll) || LoadDefault(image.Name).ManifestModule.ModuleVersionId != image.Mvid)
                    throw new FileLoadException($"Default assembly mismatch: {image.Dll}");
                return;
            }
            if (plan.IsPrivate(name)) return;
            plan.Add(image);
            queue.Enqueue(image);
        }
    }

    // 按简单名登记可用的导出。同名程序集只能指定一个提供方，即使内容完全相同。
    private static Dictionary<string, (AssemblyExport Export, AssemblyImage? Image)> Index(
        IEnumerable<AssemblyExport> shared, Assemblies? assemblies)
    {
        ArgumentNullException.ThrowIfNull(shared);
        var exports = new Dictionary<string, (AssemblyExport Export, AssemblyImage? Image)>(NoCase);
        foreach (var export in shared)
        {
            ArgumentNullException.ThrowIfNull(export);
            var name = export.Name.Name ?? throw new FileLoadException("Missing shared assembly name");
            if (exports.TryGetValue(name, out var old))
            {
                if (old.Export.ContextId != export.ContextId || old.Export.Mvid != export.Mvid)
                    throw new FileLoadException($"Conflicting shared assembly: {name}");
                continue;
            }
            exports.Add(name, (export, assemblies?.Get(name) ?? export.Image));
        }
        return exports;
    }

    // 读取显式文件清单。
    // 说明：此形式允许以共享程序集为入口，不按单个私有入口裁剪。
    internal static AssemblyPlan FromFiles(IEnumerable<string> files, params AssemblyExport[] shared)
    {
        var plan = new AssemblyPlan(Index(shared, null));
        foreach (var pair in plan._contracts) plan._shared.Add(pair.Key, pair.Value.Export);
        foreach (var file in files)
        {
            var path = Path.GetFullPath(file);
            if (plan._names.ContainsKey(path)) continue;
            var image = AssemblyImage.Read(path);
            var name = image.Identity.Name;
            if (IsDefault(name) || plan._shared.ContainsKey(name))
                throw new FileLoadException($"Assembly cannot be private: {name}");
            plan.Add(image);
        }
        plan.Validate();
        return plan;
    }

    // 从集合中按文件路径选取入口及其下行依赖，不重新读取磁盘。
    internal static AssemblyPlan FromSnapshot(Assemblies assemblies, IEnumerable<string> files,
        params AssemblyExport[] shared)
    {
        return new Builder(assemblies, shared).Build(files.Select(file =>
            assemblies.GetByFile(Path.GetFullPath(file))
            ?? throw new FileLoadException($"assembly metadata not loaded: '{file}'")));
    }

    // 记录私有程序集及其路径，拒绝同名的不同文件。
    private void Add(AssemblyImage image)
    {
        var name = image.Identity.Name;
        if (!_private.TryAdd(name, image)) throw new FileLoadException($"Duplicate private assembly: {name}");
        _names.Add(image.Dll, name);
    }
}
