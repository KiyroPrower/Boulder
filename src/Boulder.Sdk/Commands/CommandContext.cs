using Boulder.Sdk.Models;

namespace Boulder.Sdk.Commands;

public sealed class CommandContext
{
    public CommandContext(
        ICommandSender sender,
        string commandName,
        IReadOnlyList<string> args,
        string rawInput,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        Sender = sender;
        CommandName = commandName;
        Args = args;
        RawInput = rawInput;
        Services = services;
        CancellationToken = cancellationToken;
    }

    public ICommandSender Sender { get; }
    public IBoulderPlayer? Player => Sender as IBoulderPlayer;
    public string CommandName { get; }
    public IReadOnlyList<string> Args { get; }
    public string RawInput { get; }
    public IServiceProvider Services { get; }
    public CancellationToken CancellationToken { get; }

    public string ArgOrDefault(int index, string fallback = "") =>
        index >= 0 && index < Args.Count ? Args[index] : fallback;

    public string JoinArgs(int startIndex = 0) =>
        startIndex >= Args.Count ? string.Empty : string.Join(' ', Args.Skip(startIndex));

    public void Reply(string message, RgbaColor? color = null) => Sender.SendMessage(message, color);
    public void ReplySuccess(string message) => Sender.SendSuccess(message);
    public void ReplyInfo(string message) => Sender.SendInfo(message);
    public void ReplyWarning(string message) => Sender.SendWarning(message);
    public void ReplyError(string message) => Sender.SendError(message);
}
