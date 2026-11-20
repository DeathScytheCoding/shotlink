using System;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

var ctx = new AssemblyLoadContext("isolated", isCollectible: true);

var avaloniaPath = @"C:\Users\popcheese\.nuget\packages\avalonia\12.1.3\lib\net10.0\Avalonia.dll";
var controlsPath = @"C:\Users\popcheese\.nuget\packages\avalonia.controls\12.1.3\lib\net10.0\Avalonia.Controls.dll";

foreach (var (name, path) in new (string, string)[] { ("Avalonia", avaloniaPath), ("Avalonia.Controls", controlsPath) })
{
    if (System.IO.File.Exists(path))
        Console.WriteLine("Exists: " + name + " -> " + path);
    else
        Console.WriteLine("MISSING: " + name + " -> " + path);
}

// Load Avalonia into the isolated context with a resolver that redirects Avalonia.* to 12.1.3
ctx.Resolving += (c, an) =>
{
    if (an.Name.StartsWith("Avalonia"))
    {
        var dir = @"C:\Users\popcheese\.nuget\packages";
        if (an.Name == "Avalonia")
            return c.LoadFromAssemblyPath(avaloniaPath);
        // e.g. Avalonia.Controls, Avalonia.Interactivity etc — find in matching package
        var pkgDir = System.IO.Path.Combine(dir, "avalonia.controls");
        var dll = System.IO.Path.Combine(pkgDir, "12.1.3", "lib", "net10.0", an.Name + ".dll");
        if (System.IO.File.Exists(dll))
            return c.LoadFromAssemblyPath(dll);
    }
    return null;
};

var asm = ctx.LoadFromAssemblyPath(avaloniaPath);
var controls = ctx.LoadFromAssemblyPath(controlsPath);

var ns = controls.GetType("Avalonia.Controls.NameScopeExtensions");
Console.WriteLine("NameScopeExtensions: " + (ns?.FullName ?? "NOT FOUND"));
if (ns != null)
{
    foreach (var m in ns.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == "Find"))
    {
        Console.WriteLine("STATIC Find generic=" + m.IsGenericMethodDefinition + " return=" + m.ReturnType.Name);
        foreach (var p in m.GetParameters())
            Console.WriteLine("   param: " + p.ParameterType.Name + " " + p.Name);
        if (m.IsGenericMethodDefinition)
            Console.WriteLine("   genericParams: " + m.GetGenericArguments().Length);
    }
}
