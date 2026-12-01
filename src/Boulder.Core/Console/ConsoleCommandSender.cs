using Boulder.Sdk;
using Boulder.Sdk.Models;

namespace Boulder.Core.Console;

/// <summary>
/// Server/Web console command sender with full owner permissions and optional response buffering.
/// </summary>
public sealed class ConsoleCommandSender : ICommandSender
{
    private readonly LiveConsoleHub? _hub;
    private readonly List<string>? _capturedLines;

    public ConsoleCommandSender(string name = "Console", LiveConsoleHub? hub = null, bool captureOutput = false)
    {
        Name = name;
        _hub = hub;
        _capturedLines = captureOutput ? new List<string>() : null;
    }

    public string Name { get; }
    public bool IsConsole => true;
    public string GroupName => "owner";

    public IReadOnlyList<string> CapturedOutput =>
        _capturedLines is null ? Array.Empty<string>() : _capturedLines;

    public bool HasPermission(string permission) => true;

    public void SendMessage(string message, RgbaColor? color = null)
    {
        _capturedLines?.Add(message);
        _hub?.Publish("INFO", Name, message);
        if (_capturedLines is null)
        {
            System.Console.WriteLine($"[Boulder] {message}");
        }
    }
}
