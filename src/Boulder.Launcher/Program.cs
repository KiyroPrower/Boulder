using System.Diagnostics;

namespace Boulder.Launcher;

internal static class Program
{
    private static int Main(string[] args)
    {
        string baseDir = AppContext.BaseDirectory;
        string serverDll = Path.Combine(baseDir, "Boulder.Server.dll");
        if (!File.Exists(serverDll))
        {
            Console.Error.WriteLine($"[Boulder Launcher] Could not find '{serverDll}'.");
            return 1;
        }

        string bundledDotnetDir = Path.Combine(baseDir, "dotnet");
        string bundledDotnet = Path.Combine(bundledDotnetDir, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        string bundledNet10Root = Path.Combine(bundledDotnetDir, "shared", "Microsoft.NETCore.App");
        bool hasBundledNet10 = File.Exists(bundledDotnet) &&
            Directory.Exists(bundledNet10Root) &&
            Directory.EnumerateDirectories(bundledNet10Root, "10.*").Any();

        string userLocalDotnetDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "dotnet");
        string userLocalDotnet = Path.Combine(userLocalDotnetDir, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        string userLocalNet10Root = Path.Combine(userLocalDotnetDir, "shared", "Microsoft.NETCore.App");
        bool hasUserLocalNet10 = !hasBundledNet10 &&
            File.Exists(userLocalDotnet) &&
            Directory.Exists(userLocalNet10Root) &&
            Directory.EnumerateDirectories(userLocalNet10Root, "10.*").Any();

        string dotnetExe = hasBundledNet10
            ? bundledDotnet
            : hasUserLocalNet10 ? userLocalDotnet : "dotnet";

        var psi = new ProcessStartInfo
        {
            FileName = dotnetExe,
            WorkingDirectory = baseDir,
            UseShellExecute = false
        };

        if (hasBundledNet10)
        {
            psi.Environment["DOTNET_ROOT"] = bundledDotnetDir;
        }
        else if (hasUserLocalNet10)
        {
            psi.Environment["DOTNET_ROOT"] = userLocalDotnetDir;
        }

        // OTAPI wraps recursive WorldGen flood-fills (e.g. nextCount) in double frames;
        // a 4 MB default thread stack prevents StackOverflowException on ThreadPool workers.
        if (!psi.Environment.ContainsKey("DOTNET_DefaultStackSize"))
        {
            psi.Environment["DOTNET_DefaultStackSize"] = "400000";
        }

        psi.ArgumentList.Add(serverDll);
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using Process? proc = Process.Start(psi);
        if (proc is null)
        {
            Console.Error.WriteLine("[Boulder Launcher] Failed to start Boulder.Server process.");
            return 1;
        }

        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: false);
                }
            }
            catch { }
        };

        proc.WaitForExit();
        return proc.ExitCode;
    }
}
