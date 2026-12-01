using Microsoft.Extensions.Logging;

namespace Boulder.Engine.Otapi.Events;

/// <summary>An engine hook attached only while something needs it.</summary>
internal sealed class LazyDetour
{
    private readonly Func<bool> _needed;
    private readonly Action _attach;
    private readonly Action _detach;

    public LazyDetour(string name, Func<bool> needed, Action attach, Action detach)
    {
        Name = name;
        _needed = needed;
        _attach = attach;
        _detach = detach;
    }

    public string Name { get; }
    public bool IsAttached { get; private set; }

    public void Sync(bool engineActive, ILogger logger)
    {
        try
        {
            bool wanted = engineActive && _needed();
            if (wanted == IsAttached)
            {
                return;
            }

            if (wanted)
            {
                _attach();
            }
            else
            {
                _detach();
            }

            IsAttached = wanted;
            logger.LogInformation("Engine detour '{Detour}' {State}.", Name, wanted ? "attached" : "detached");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to change engine detour '{Detour}'. Events that depend on it will not fire.", Name);
        }
    }
}
