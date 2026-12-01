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
        string dotnetExe = File.Exists(bundledDotnet) ? bundledDotnet : "dotnet";

        var psi = new ProcessStartInfo
        {
            FileName = dotnetExe,
            WorkingDirectory = baseDir,
            UseShellExecute = false
        };

        if (File.Exists(bundledDotnet))
        {
            psi.Environment["DOTNET_ROOT"] = bundledDotnetDir;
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
