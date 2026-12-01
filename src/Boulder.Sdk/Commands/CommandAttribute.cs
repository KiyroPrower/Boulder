namespace Boulder.Sdk.Commands;

[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class CommandAttribute : Attribute
{
    public CommandAttribute(string name)
    {
        Name = name;
    }

    public string Name { get; }
    public string[] Aliases { get; init; } = Array.Empty<string>();
    public string Permission { get; init; } = "";
    public string Description { get; init; } = "";
    public string Usage { get; init; } = "";
    public bool PlayerOnly { get; init; }
}
