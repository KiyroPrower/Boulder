using System.Reflection;
using System.Text;
using Boulder.Sdk;
using Boulder.Sdk.Commands;
using Boulder.Sdk.Extensibility;
using Microsoft.Extensions.Logging;

namespace Boulder.Core.Commands;

/// <summary>
/// Attribute-driven, async-first, owner-scoped command registry supporting quoted arguments,
/// aliases, RBAC permissions, and clean hot-unloading.
/// </summary>
public sealed class CommandRegistry : ICommandRegistry
{
    private readonly IServiceProvider _services;
    private readonly ILogger<CommandRegistry> _logger;
    private readonly object _sync = new();
    private readonly List<CommandEntry> _entries = new();
    private readonly Dictionary<string, CommandEntry> _lookup = new(StringComparer.OrdinalIgnoreCase);

    private sealed class CommandEntry
    {
        public required RegisteredCommandInfo Info { get; init; }
        public required Func<CommandContext, ValueTask> Invoker { get; init; }
    }

    public CommandRegistry(IServiceProvider services, ILogger<CommandRegistry> logger)
    {
        _services = services;
        _logger = logger;
    }

    /// <summary>Source of <see cref="ICommandProvider"/> commands, consulted after attribute commands.</summary>
    public IExtensibilityRegistry? Extensibility { get; set; }

    private ICommandProvider? FindProvider(string name) =>
        Extensibility?.GetProviders<ICommandProvider>()
            .FirstOrDefault(p => p.CommandNames.Contains(name, StringComparer.OrdinalIgnoreCase));

    public bool IsProviderCommand(string name) => FindProvider(name) is not null;

    public void RegisterModule(string ownerId, object moduleInstance)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerId);
        ArgumentNullException.ThrowIfNull(moduleInstance);

        MethodInfo[] methods = moduleInstance.GetType().GetMethods(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        lock (_sync)
        {
            foreach (MethodInfo method in methods)
            {
                CommandAttribute? attr = method.GetCustomAttribute<CommandAttribute>();
                if (attr is null)
                {
                    continue;
                }

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != 1 || parameters[0].ParameterType != typeof(CommandContext))
                {
                    throw new InvalidOperationException(
                        $"Command method '{method.DeclaringType?.Name}.{method.Name}' must accept exactly one CommandContext parameter.");
                }

                Func<CommandContext, ValueTask> invoker = BuildInvoker(moduleInstance, method);
                var info = new RegisteredCommandInfo(
                    ownerId,
                    attr.Name.Trim().ToLowerInvariant(),
                    attr.Aliases.Select(a => a.Trim().ToLowerInvariant()).Where(a => a.Length > 0).ToArray(),
                    attr.Permission.Trim(),
                    attr.Description,
                    string.IsNullOrWhiteSpace(attr.Usage) ? $"/{attr.Name}" : attr.Usage,
                    attr.PlayerOnly);

                var entry = new CommandEntry { Info = info, Invoker = invoker };
                _entries.Add(entry);
                _lookup[info.Name] = entry;

                foreach (string alias in info.Aliases)
                {
                    _lookup[alias] = entry;
                }
            }
        }
    }

    public int UnregisterOwner(string ownerId)
    {
        if (string.IsNullOrWhiteSpace(ownerId))
        {
            return 0;
        }

        lock (_sync)
        {
            int removed = _entries.RemoveAll(e =>
                string.Equals(e.Info.OwnerId, ownerId, StringComparison.OrdinalIgnoreCase));

            if (removed > 0)
            {
                RebuildLookupLocked();
            }

            return removed;
        }
    }

    public IReadOnlyList<RegisteredCommandInfo> GetAllCommands()
    {
        lock (_sync)
        {
            return _entries
                .Select(e => e.Info)
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    public bool HasCommand(string commandNameOrRawInput)
    {
        if (string.IsNullOrWhiteSpace(commandNameOrRawInput))
        {
            return false;
        }

        string trimmed = commandNameOrRawInput.Trim();
        if (trimmed.StartsWith('/') || trimmed.StartsWith('.'))
        {
            trimmed = trimmed[1..].Trim();
        }

        int sp = trimmed.IndexOf(' ');
        string name = (sp > 0 ? trimmed[..sp] : trimmed).ToLowerInvariant();
        if (name.Length == 0)
        {
            return false;
        }

        lock (_sync)
        {
            if (_lookup.ContainsKey(name))
            {
                return true;
            }
        }

        return IsProviderCommand(name);
    }

    public async ValueTask<bool> DispatchAsync(
        ICommandSender sender,
        string rawInput,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return false;
        }

        string trimmed = rawInput.Trim();
        if (trimmed.StartsWith('/') || trimmed.StartsWith('.'))
        {
            trimmed = trimmed[1..].Trim();
        }

        List<string> tokens = Tokenize(trimmed);
        if (tokens.Count == 0)
        {
            return false;
        }

        string cmdName = tokens[0].ToLowerInvariant();
        CommandEntry? entry;
        lock (_sync)
        {
            _lookup.TryGetValue(cmdName, out entry);
        }

        if (entry is null && FindProvider(cmdName) is { } provider)
        {
            // Providers perform their own permission checks.
            try
            {
                return await provider.TryExecuteAsync(sender, cmdName, tokens.Skip(1).ToArray(), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Command provider '{Provider}' failed on '/{Command}'.", provider.ProviderName, cmdName);
                sender.SendError($"Command '/{cmdName}' failed: {ex.Message}");
                return true;
            }
        }

        if (entry is null)
        {
            sender.SendError($"Unknown command '{cmdName}'. Type /help for available commands.");
            return false;
        }

        if (entry.Info.PlayerOnly && sender.IsConsole)
        {
            sender.SendError($"Command '/{entry.Info.Name}' can only be executed by an in-game player.");
            return true;
        }

        if (!string.IsNullOrEmpty(entry.Info.Permission) && !sender.HasPermission(entry.Info.Permission))
        {
            sender.SendError($"Missing permission '{entry.Info.Permission}' for command '/{entry.Info.Name}'.");
            return true;
        }

        string[] args = tokens.Count > 1 ? tokens.Skip(1).ToArray() : Array.Empty<string>();
        var ctx = new CommandContext(sender, entry.Info.Name, args, rawInput, _services, cancellationToken);

        try
        {
            await entry.Invoker(ctx).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Command '/{Command}' executed by '{Sender}' threw an exception.", entry.Info.Name, sender.Name);
            sender.SendError($"Command '/{entry.Info.Name}' failed: {ex.Message}");
        }

        return true;
    }

    private void RebuildLookupLocked()
    {
        _lookup.Clear();
        foreach (CommandEntry entry in _entries)
        {
            _lookup[entry.Info.Name] = entry;
            foreach (string alias in entry.Info.Aliases)
            {
                _lookup[alias] = entry;
            }
        }
    }

    private static Func<CommandContext, ValueTask> BuildInvoker(object instance, MethodInfo method)
    {
        Type ret = method.ReturnType;
        if (ret == typeof(void))
        {
            var del = (Action<CommandContext>)method.CreateDelegate(typeof(Action<CommandContext>), instance);
            return ctx =>
            {
                del(ctx);
                return ValueTask.CompletedTask;
            };
        }

        if (ret == typeof(ValueTask))
        {
            return (Func<CommandContext, ValueTask>)method.CreateDelegate(typeof(Func<CommandContext, ValueTask>), instance);
        }

        if (ret == typeof(Task))
        {
            var del = (Func<CommandContext, Task>)method.CreateDelegate(typeof(Func<CommandContext, Task>), instance);
            return ctx => new ValueTask(del(ctx));
        }

        throw new InvalidOperationException(
            $"Unsupported return type '{ret.Name}' for command method '{method.DeclaringType?.Name}.{method.Name}'. Expected void, Task, or ValueTask.");
    }

    public static List<string> Tokenize(string input)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == '"' && (i == 0 || input[i - 1] != '\\'))
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }

                continue;
            }

            current.Append(c);
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }
}
