namespace Boulder.Sdk.Extensibility;

/// <summary>Audit record describing a registered extensibility provider and any controlled replacement.</summary>
public sealed record ProviderRegistrationInfo(
    string ContractName,
    string OwnerId,
    string ImplementationType,
    int Priority,
    bool ReplacedPrevious,
    DateTimeOffset RegisteredAtUtc);

/// <summary>Allows a plugin to publish custom domain events into Boulder's EventBus.</summary>
public interface ICustomEventProvider
{
    string ProviderName { get; }
    void Initialize(Events.IEventBus eventBus);
}

/// <summary>Allows a plugin to attach custom per-tick or lifecycle behavior to world entities.</summary>
public interface IEntityBehaviorProvider
{
    string BehaviorName { get; }
    int Priority => 0;
    void OnEntityTick(string entityKind, int entityIndex);
}

/// <summary>Allows a plugin to supply dynamic commands beyond attribute-scanned modules.</summary>
public interface ICommandProvider
{
    string ProviderName { get; }
    IReadOnlyCollection<string> CommandNames { get; }
    ValueTask<bool> TryExecuteAsync(ICommandSender sender, string commandName, string[] args, CancellationToken ct = default);
}

/// <summary>Allows a plugin to run custom world processing passes (cleanup, biome transforms, structures).</summary>
public interface IWorldProcessor
{
    string ProcessorName { get; }
    int Priority => 0;
    void ProcessWorld(Engine.IWorld world);
}

/// <summary>Allows a plugin to inspect or transform items flowing through Boulder APIs.</summary>
public interface IItemProcessor
{
    string ProcessorName { get; }
    int Priority => 0;
    bool TryProcessItem(ref int itemType, ref int stack, ref byte prefix);
}

/// <summary>
/// Unified extensibility registry allowing plugins to register custom providers (events, entity behaviors,
/// commands, world/item processors, services) with explicit priority and controlled replacement semantics.
/// </summary>
public interface IExtensibilityRegistry
{
    /// <summary>
    /// Registers a provider implementation for <typeparamref name="TContract"/>.
    /// When <paramref name="replaceExisting"/> is true, previous registrations for the contract are
    /// explicitly superseded and recorded in diagnostics.
    /// </summary>
    void RegisterProvider<TContract>(
        string ownerId,
        TContract provider,
        int priority = 0,
        bool replaceExisting = false) where TContract : class;

    /// <summary>Returns all active providers registered for <typeparamref name="TContract"/> ordered by priority.</summary>
    IReadOnlyList<TContract> GetProviders<TContract>() where TContract : class;

    /// <summary>Returns the highest-priority active provider for <typeparamref name="TContract"/>, or null.</summary>
    TContract? GetPrimaryProvider<TContract>() where TContract : class;

    /// <summary>Returns audit records for all registered providers across all contracts.</summary>
    IReadOnlyList<ProviderRegistrationInfo> GetAllRegistrations();

    /// <summary>Returns the count of active providers owned by <paramref name="ownerId"/>.</summary>
    int GetOwnerProviderCount(string ownerId);
}
