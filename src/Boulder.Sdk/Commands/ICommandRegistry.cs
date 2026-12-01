namespace Boulder.Sdk.Commands;

public sealed record RegisteredCommandInfo(
    string OwnerId,
    string Name,
    IReadOnlyList<string> Aliases,
    string Permission,
    string Description,
    string Usage,
    bool PlayerOnly);

public interface ICommandRegistry
{
    void RegisterModule(string ownerId, object moduleInstance);
    int UnregisterOwner(string ownerId);
    bool HasCommand(string commandNameOrRawInput);
    ValueTask<bool> DispatchAsync(ICommandSender sender, string rawInput, CancellationToken cancellationToken = default);
    IReadOnlyList<RegisteredCommandInfo> GetAllCommands();
}
