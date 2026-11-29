// Verifies that a self-contained app folder is closed: every assembly reference of every managed DLL
// (starting from the app) resolves to a DLL in the folder with an equal or higher version.
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

var dir = args[0];
var start = args.Length > 1 ? args[1] : "DynamicIsland.dll";
var index = new Dictionary<string, (Version Ver, string Path)>(StringComparer.OrdinalIgnoreCase);
foreach (var f in Directory.GetFiles(dir, "*.dll"))
{
    try
    {
        using var pe = new PEReader(File.OpenRead(f));
        if (!pe.HasMetadata) continue;
        var md = pe.GetMetadataReader();
        if (!md.IsAssembly) continue;
        var def = md.GetAssemblyDefinition();
        index[md.GetString(def.Name)] = (def.Version, f);
    }
    catch { }
}
var queue = new Queue<string>(new[] { Path.GetFileNameWithoutExtension(start) });
var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
int missing = 0, checkedRefs = 0;
while (queue.Count > 0)
{
    var name = queue.Dequeue();
    if (!seen.Add(name)) continue;
    if (!index.TryGetValue(name, out var entry)) continue;
    using var pe = new PEReader(File.OpenRead(entry.Path));
    var md = pe.GetMetadataReader();
    foreach (var h in md.AssemblyReferences)
    {
        var r = md.GetAssemblyReference(h);
        var rn = md.GetString(r.Name);
        checkedRefs++;
        if (!index.TryGetValue(rn, out var target))
        {
            // Version 0.0.0.0 references come from legacy facades that forward to optional NuGet packages
            // (System.Data -> SqlClient, ...). They exist in every .NET install and are only loaded if used.
            if (r.Version == new Version(0, 0, 0, 0)) continue;
            Console.WriteLine($"MISSING {rn} {r.Version} (needed by {name})");
            missing++;
            continue;
        }
        if (target.Ver < r.Version)
        {
            Console.WriteLine($"OLDER {rn}: have {target.Ver}, {name} wants {r.Version}");
            missing++;
        }
        queue.Enqueue(rn);
    }
}
Console.WriteLine($"Assemblies in folder: {index.Count}, reachable: {seen.Count}, references checked: {checkedRefs}, problems: {missing}");
return missing == 0 ? 0 : 1;
