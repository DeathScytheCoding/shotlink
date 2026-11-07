using System;
using System.Linq;
using System.Reflection;

var asm = Assembly.LoadFrom(@"C:\Users\popcheese\.nuget\packages\zstdsharp.port\0.8.8\lib\net8.0\ZstdSharp.dll");
foreach (var t in asm.GetTypes().Where(t => !t.IsInterface && typeof(IDisposable).IsAssignableFrom(t)))
{
    Console.WriteLine($"TYPE: {t.FullName}");
    foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
    {
        var ps = string.Join(", ", m.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}{(p.HasDefaultValue ? $" = {p.DefaultValue}" : "")}"));
        Console.WriteLine($"  {(m.IsStatic ? "static " : "")}{m.ReturnType.Name} {m.Name}({ps})");
    }
}
