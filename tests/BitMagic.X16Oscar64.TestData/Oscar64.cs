using System.Diagnostics;
using System.IO.Compression;

namespace BitMagic.X16Oscar64.TestData;

/// <summary>Finds (or fetches) the pinned Oscar64 and compiles with it.</summary>
internal static class Oscar64
{
    /// <summary>
    /// OSCAR64 if it's set, otherwise the pinned release from a cache in local app data, downloaded
    /// from GitHub the first time. The release is a Windows build; elsewhere set OSCAR64 to one built
    /// from source.
    /// </summary>
    public static string Find()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("OSCAR64");
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            if (!File.Exists(fromEnvironment))
                throw new ToolException($"OSCAR64 is set to '{fromEnvironment}', which doesn't exist.");
            return fromEnvironment;
        }

        var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BitMagic", "Oscar64", TestPrograms.Oscar64Version);
        var exe = Path.Combine(cache, "oscar64", "bin", "oscar64.exe");
        if (File.Exists(exe))
            return exe;

        if (!OperatingSystem.IsWindows())
            throw new ToolException($"Set OSCAR64 to an Oscar64 {TestPrograms.Oscar64Version} built from source: the release is Windows only.");

        Download(cache);
        if (!File.Exists(exe))
            throw new ToolException($"The Oscar64 {TestPrograms.Oscar64Version} release didn't have '{exe}'.");
        return exe;
    }

    private static void Download(string cache)
    {
        var url = $"https://github.com/drmortalwombat/oscar64/releases/download/{TestPrograms.Oscar64Version}/oscar64.zip";
        Console.WriteLine($"Downloading Oscar64 {TestPrograms.Oscar64Version} into {cache}");

        var temp = cache + ".download";
        if (Directory.Exists(temp))
            Directory.Delete(temp, true);
        Directory.CreateDirectory(temp);

        using (var http = new HttpClient())
        using (var zip = http.GetStreamAsync(url).GetAwaiter().GetResult())
            ZipFile.ExtractToDirectory(zip, temp);

        Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
        if (Directory.Exists(cache))
            Directory.Delete(cache, true);
        Directory.Move(temp, cache);
    }

    public static void Compile(string oscar64, string folder, ProgramBuild build)
    {
        var psi = new ProcessStartInfo(oscar64)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var option in build.Options.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            psi.ArgumentList.Add(option);
        psi.ArgumentList.Add($"-o=out/{build.Name}.prg");
        psi.ArgumentList.Add(build.Source);

        using var process = Process.Start(psi) ?? throw new ToolException("Couldn't start Oscar64.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();

        if (process.ExitCode != 0)
            throw new ToolException($"Oscar64 failed on {build.Source} ({build.Options}):\n{output.Result}{error.Result}");
    }
}

internal sealed class ToolException(string message) : Exception(message);
