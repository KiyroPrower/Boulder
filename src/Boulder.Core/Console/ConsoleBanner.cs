using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Boulder.Core.Configuration;
using Microsoft.Extensions.Logging;

namespace Boulder.Core.Console;

public static class ConsoleBanner
{
    private static bool _cancelHooked;

    private static readonly string[] LogoLines =
    [
        "\x1b[0;97m█▀\x1b[0;96m▀\x1b[0;36m▀\x1b[0;96m▀\x1b[0;36m▀\x1b[0;94m▀\x1b[0;36m▀\x1b[0;94m▀▀▄\x1b[0;37m   \x1b[0;97m▄\x1b[0;96m▀\x1b[0;36m▀\x1b[0;96m▀\x1b[0;36m▀\x1b[0;94m▀\x1b[0;36m▀\x1b[0;94m▀▀▄\x1b[0;37m  \x1b[0;97m█▀\x1b[0;96m▀\x1b[0;36m▀\x1b[0;96m▀\x1b[0;94m█\x1b[0;37m \x1b[0;94m▓▀▀▀█\x1b[0;37m \x1b[0;94m█\x1b[0;36m▀\x1b[0;96m▀\x1b[0;36m▀\x1b[0;96m▀█\x1b[0;37m       \x1b[0;97m█▀\x1b[0;96m▀\x1b[0;36m▀\x1b[0;96m▀\x1b[0;36m▀\x1b[0;94m▀\x1b[0;36m▀\x1b[0;94m▀▀▄\x1b[0;37m   \x1b[0;94m▄▀▀▀\x1b[0;36m▀\x1b[0;94m▀\x1b[0;36m▀\x1b[0;96m▀\x1b[0;36m▀\x1b[0;96m▀█\x1b[0;37m \x1b[0;97m█▀\x1b[0;96m▀\x1b[0;36m▀\x1b[0;96m▀\x1b[0;94m▀▀▀▀▀▄\x1b[0;37m \x1b[0m",
        "\x1b[0;96;46m▀\x1b[0;37m    \x1b[0;94m▄▄\x1b[0;37m \x1b[0;97m.\x1b[0;37m  \x1b[0;94m█\x1b[0;37m \x1b[0;96;46m▀\x1b[0;37m    \x1b[0;94m▄▄\x1b[0;37m \x1b[0;97m.\x1b[0;37m  \x1b[0;94m█\x1b[0;37m \x1b[0;96;46m▀\x1b[0;37m    \x1b[0;94m▓\x1b[0;37m \x1b[0;94m▒\x1b[0;97m.\x1b[0;37m  \x1b[0;94m█\x1b[0;37m \x1b[0;94m█\x1b[0;97m·\x1b[0;37m   \x1b[0;36m█\x1b[0;37m       \x1b[0;96;46m▀\x1b[0;37m    \x1b[0;94m▄▄\x1b[0;37m \x1b[0;97m.\x1b[0;37m  \x1b[0;94m█\x1b[0;37m \x1b[0;94m█\x1b[0;97m·\x1b[0;37m   \x1b[0;94m▄▄▄▄▄\x1b[0;36m▄█\x1b[0;37m \x1b[0;96;46m▀\x1b[0;37m    \x1b[0;94m▄▄\x1b[0;37m  \x1b[0;97m∙\x1b[0;37m \x1b[0;94m█\x1b[0m",
        "\x1b[0;94;44m▓\x1b[0;37m    \x1b[0;94;44m▓\x1b[0;37m \x1b[0;94m▌\x1b[0;37m   \x1b[0;94;44m▓\x1b[0;37m \x1b[0;94;44m▓\x1b[0;37m    \x1b[0;94;44m▓\x1b[0;37m \x1b[0;94m▌\x1b[0;37m   \x1b[0;94;44m▓\x1b[0;37m \x1b[0;94;44m▓\x1b[0;37m    \x1b[0;94;44m▓\x1b[0;37m \x1b[0;94m▒\x1b[0;37m   \x1b[0;94;44m▓\x1b[0;37m \x1b[0;94;44m▓\x1b[0;37m  \x1b[0;97m.\x1b[0;37m \x1b[0;94;44m▓\x1b[0;37m       \x1b[0;94;44m▓\x1b[0;37m    \x1b[0;94;44m▓\x1b[0;37m \x1b[0;94m▌\x1b[0;37m   \x1b[0;94;44m▓\x1b[0;37m \x1b[0;94;44m▓\x1b[0;37m  \x1b[0;97m.\x1b[0;37m \x1b[0;94;44m▓\x1b[0;94m▄▄▄▄▄▄\x1b[0;37m \x1b[0;94;44m▓\x1b[0;37m    \x1b[0;94;44m▓\x1b[0;94m▄▌\x1b[0;37m   \x1b[0;94;44m▓\x1b[0m",
        "\x1b[0;94;44m▒\x1b[0;37m  \x1b[0;97m·\x1b[0;37m \x1b[0;94m▀▀▀\x1b[0;37m \x1b[0;34m▀▄\x1b[0;37m  \x1b[0;94;44m▒\x1b[0;37m  \x1b[0;97m·\x1b[0;37m \x1b[0;94;44m▒\x1b[0;37m \x1b[0;94;44m▓\x1b[0;37m   \x1b[0;94;44m▒\x1b[0;37m \x1b[0;94;44m▒\x1b[0;37m  \x1b[0;97m·\x1b[0;37m \x1b[0;94;44m▒\x1b[0;37m \x1b[0;94;44m▓\x1b[0;37m   \x1b[0;94;44m▒\x1b[0;37m \x1b[0;94;44m▒\x1b[0;37m ∙  \x1b[0;94;44m▒\x1b[0;37m       \x1b[0;94;44m▒\x1b[0;37m  \x1b[0;97m·\x1b[0;37m \x1b[0;94;44m▒\x1b[0;34m▄\x1b[0;94;44m▓\x1b[0;37m   \x1b[0;94;44m▒\x1b[0;37m \x1b[0;94;44m▒\x1b[0;37m ∙  \x1b[0;34m▄▄▄▄▄▄\x1b[0;94;44m▒\x1b[0;37m \x1b[0;94;44m▒\x1b[0;37m   \x1b[0;97m·\x1b[0;34m▄▄▄\x1b[0;37m  \x1b[0;34m▀▄\x1b[0m",
        "\x1b[0;94;44m░\x1b[0;37m    \x1b[0;34m█▀▄\x1b[0;90m·\x1b[0;97m.\x1b[0;37m \x1b[0;94;44m░\x1b[0;37m \x1b[0;94;44m░\x1b[0;37m    \x1b[0;94;44m░\x1b[0;34m▄\x1b[0;94;44m░\x1b[0;90m·\x1b[0;97m.\x1b[0;37m \x1b[0;94;44m░\x1b[0;37m \x1b[0;94;44m░\x1b[0;37m    \x1b[0;94;44m░\x1b[0;34m▄\x1b[0;94;44m░\x1b[0;90m·\x1b[0;97m.\x1b[0;37m \x1b[0;94;44m░\x1b[0;37m \x1b[0;94;44m░\x1b[0;37m    \x1b[0;94;44m░\x1b[0;34m▄▄▄▄▄▄\x1b[0;37m \x1b[0;94;44m░\x1b[0;37m       \x1b[0;90m·\x1b[0;97m.\x1b[0;37m \x1b[0;94;44m░\x1b[0;37m \x1b[0;94;44m░\x1b[0;37m    \x1b[0;94;44m░\x1b[0;34m▄▄▄▄▄▄\x1b[0;37m \x1b[0;94;44m░\x1b[0;37m \x1b[0;97m.\x1b[0;37m  \x1b[0;94;44m░\x1b[0;37m \x1b[0;94;44m░\x1b[0;37m  \x1b[0;97m.\x1b[0;94;44m░\x1b[0m",
        "\x1b[0;34m█\x1b[0;37m   .\x1b[0;34m▓▄▓\x1b[0;37m   \x1b[0;34m█\x1b[0;37m \x1b[0;34m█\x1b[0;37m   .      \x1b[0;34m█\x1b[0;37m \x1b[0;34m█\x1b[0;37m   .      \x1b[0;34m█\x1b[0;37m \x1b[0;34m█\x1b[0;37m    \x1b[0;97m.\x1b[0;37m    \x1b[0;97m·\x1b[0;34m█\x1b[0;37m \x1b[0;34m█\x1b[0;37m   .      \x1b[0;34m█\x1b[0;37m \x1b[0;34m█\x1b[0;37m    \x1b[0;97m.\x1b[0;37m    \x1b[0;97m·\x1b[0;34m█\x1b[0;37m \x1b[0;34m█\x1b[0;37m    \x1b[0;34m█\x1b[0;37m \x1b[0;34m█\x1b[0;97m∙\x1b[0;37m  \x1b[0;34m█\x1b[0m",
        "\x1b[0;34m█▄▄▄▄▄▄▄▄▄▄█\x1b[0;37m  \x1b[0;34m▀▄▄▄▄▄▄▄▄▀\x1b[0;37m  \x1b[0;34m█▄▄▄▄▄▄▄▄▄▄█\x1b[0;37m \x1b[0;34m█▄▄▄▄▄▄▄▄▄▄█\x1b[0;37m \x1b[0;34m█▄▄▄▄▄▄▄▄▄▄█\x1b[0;37m \x1b[0;34m█▄▄▄▄▄▄▄▄▄▄█\x1b[0;37m \x1b[0;34m█▄▄▄▄█\x1b[0;37m \x1b[0;34m█▄▄▄█\x1b[0m"
    ];

    public static void ConfigureDefaults()
    {
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        System.Console.OutputEncoding = utf8;
        if (!System.Console.IsInputRedirected)
        {
            System.Console.InputEncoding = utf8;
        }

        if (!_cancelHooked)
        {
            _cancelHooked = true;
            System.Console.CancelKeyPress += (_, e) => e.Cancel = true;
        }

        if (OperatingSystem.IsWindows())
        {
            NativeConsole.ConfigureUtf8AndSelection();
        }
    }

    public static void WaitForEnter()
    {
        System.Console.WriteLine();
        System.Console.ForegroundColor = ConsoleColor.DarkCyan;
        System.Console.Write("Press Enter to close...");
        System.Console.ResetColor();
        System.Console.ReadLine();
    }

    public static void Print(ILogger logger, BoulderConfig config, bool headless, Assembly entryAssembly)
    {
        ConfigureDefaults();
        string version = GetDisplayVersion(entryAssembly);
        string mode = headless
            ? "Headless Control Plane"
            : $"Dedicated OTAPI (:{config.Server.Port}, max {config.Server.MaxPlayers})";
        string web = config.WebAdmin.Enabled
            ? $"http://{config.WebAdmin.BindHost}:{config.WebAdmin.Port}"
            : "Disabled";
        string tiles = config.Engine.TileStorage.Provider;

        if (System.Console.IsOutputRedirected)
        {
            logger.LogInformation(
                "BOULDER v{Version} (.NET {Runtime}) — Mode: {Mode} | Tiles: {Tiles} | WebAdmin: {Web}",
                version, Environment.Version, mode, tiles, web);
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            System.Console.Title = $"Boulder v{version} — {config.Server.Name} (:{config.Server.Port})";
        }

        System.Console.WriteLine();
        foreach (string line in LogoLines)
        {
            System.Console.WriteLine($"  {line}");
        }

        System.Console.ForegroundColor = ConsoleColor.DarkGray;
        System.Console.WriteLine("  ╭──────────────────────────────────────────────────────────────────────────────╮");
        WriteRow("Version", $"v{version}  (.NET {Environment.Version} · Terraria 1.4.6.1)", ConsoleColor.White);
        WriteRow("Engine", $"OTAPI 3.3.15 · TileStorage={tiles} · SQLite WAL · Collectible ALC", ConsoleColor.Green);
        WriteRow("Mode", mode, ConsoleColor.Yellow);
        WriteRow("WebAdmin", web, config.WebAdmin.Enabled ? ConsoleColor.Cyan : ConsoleColor.DarkGray);
        System.Console.ForegroundColor = ConsoleColor.DarkGray;
        System.Console.WriteLine("  ╰──────────────────────────────────────────────────────────────────────────────╯");
        System.Console.ResetColor();
        System.Console.WriteLine();
    }

    private static void WriteRow(string label, string value, ConsoleColor valueColor)
    {
        System.Console.ForegroundColor = ConsoleColor.DarkGray;
        System.Console.Write("  │ ");
        System.Console.ForegroundColor = ConsoleColor.DarkCyan;
        System.Console.Write($"{label,-9}");
        System.Console.ForegroundColor = valueColor;
        System.Console.Write($"{value,-67}");
        System.Console.ForegroundColor = ConsoleColor.DarkGray;
        System.Console.WriteLine(" │");
    }

    private static string GetDisplayVersion(Assembly entryAssembly)
    {
        string? info = entryAssembly
            .GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false)
            .OfType<AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(info))
        {
            return entryAssembly.GetName().Version?.ToString(3) ?? "0.6.0";
        }

        int plus = info.IndexOf('+');
        return plus > 0 ? info[..plus] : info;
    }
}

internal static class NativeConsole
{
    private const uint Utf8CodePage = 65001;
    private const int StdInputHandle = -10;
    private const int StdOutputHandle = -11;
    private const uint EnableVirtualTerminalProcessing = 0x0004;
    private const uint EnableMouseInput = 0x0010;
    private const uint EnableQuickEditMode = 0x0040;
    private const uint EnableExtendedFlags = 0x0080;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetConsoleCP(uint wCodePageId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetConsoleOutputCP(uint wCodePageId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetConsoleMode(IntPtr hConsoleHandle, out uint lpMode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetConsoleMode(IntPtr hConsoleHandle, uint dwMode);

    public static void ConfigureUtf8AndSelection()
    {
        SetConsoleCP(Utf8CodePage);
        SetConsoleOutputCP(Utf8CodePage);

        IntPtr outHandle = GetStdHandle(StdOutputHandle);
        if (outHandle != IntPtr.Zero && GetConsoleMode(outHandle, out uint outMode))
        {
            SetConsoleMode(outHandle, outMode | EnableVirtualTerminalProcessing);
        }

        IntPtr inHandle = GetStdHandle(StdInputHandle);
        if (inHandle != IntPtr.Zero && GetConsoleMode(inHandle, out uint inMode))
        {
            uint updated = (inMode & ~EnableMouseInput) | EnableQuickEditMode | EnableExtendedFlags;
            SetConsoleMode(inHandle, updated);
        }
    }
}
