using System.Reflection;
using Vortice.Direct3D11;

Console.WriteLine("== RenderTargetBlendDescription ==");
foreach (var f in typeof(RenderTargetBlendDescription).GetFields()) Console.WriteLine($"  {f.FieldType.Name} {f.Name}");
Console.WriteLine("== BlendDescription ==");
foreach (var f in typeof(BlendDescription).GetFields()) Console.WriteLine($"  {f.FieldType.Name} {f.Name}");
Console.WriteLine("== enums ==");
foreach (var t in typeof(BlendDescription).Assembly.GetTypes())
    if (t.IsEnum && (t.Name.Contains("Blend") || t.Name.Contains("ColorWrite")))
        Console.WriteLine($"  {t.FullName}: {string.Join(", ", Enum.GetNames(t))}");