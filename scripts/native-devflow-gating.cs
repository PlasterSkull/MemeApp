using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;

var project = GetNativeProject();
foreach (var (configuration, optIn) in new[] { ("Debug", false), ("Debug", true), ("Release", true) })
{
    var start = new ProcessStartInfo("dotnet")
    {
        UseShellExecute = false,
        RedirectStandardOutput = true,
        ArgumentList =
        {
            "msbuild",
            project,
            $"-p:Configuration={configuration}",
            $"-p:EnableMauiDevFlow={(optIn ? "true" : "false")}",
            "-p:NativeWindowsOnly=true",
            "-getItem:PackageReference",
            "-getProperty:DefineConstants",
        },
    };
    using var process = Process.Start(start)!;
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0)
    {
        Console.Error.WriteLine($"MSBuild evaluation failed ({configuration}, opt-in {optIn}): {output}");
        return process.ExitCode;
    }

    using var json = JsonDocument.Parse(output);
    var packages = json.RootElement
        .GetProperty("Items")
        .GetProperty("PackageReference")
        .EnumerateArray()
        .Select(item => item.GetProperty("Identity").GetString()!)
        .Where(name => name.StartsWith("Microsoft.Maui.DevFlow.", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal)
        .ToArray();
    var symbolDefined = json.RootElement
        .GetProperty("Properties")
        .GetProperty("DefineConstants")
        .GetString()!
        .Split(';')
        .Contains("MAUI_DEVFLOW");
    var expected = configuration == "Debug" && optIn;
    string[] expectedPackages = expected ? ["Microsoft.Maui.DevFlow.Agent", "Microsoft.Maui.DevFlow.Blazor"] : [];
    if (!packages.SequenceEqual(expectedPackages) || symbolDefined != expected)
    {
        Console.Error.WriteLine(
            $"FAIL {configuration}, opt-in {optIn}: packages=[{string.Join(", ", packages)}], MAUI_DEVFLOW={symbolDefined}");
        return 1;
    }

    Console.WriteLine($"PASS {configuration}, opt-in {optIn}");
}
return 0;

static string GetNativeProject([CallerFilePath] string script = "") =>
    Path.GetFullPath("../src/dotnet/Apps/MemeApp.Apps.NativeHost/MemeApp.Apps.NativeHost.csproj", Path.GetDirectoryName(script)!);
