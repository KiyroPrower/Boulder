using System.Reflection;
using Microsoft.Extensions.Logging;

namespace Boulder.Hooking;

/// <summary>
/// Safe reflection discovery and dynamic member invocation service with diagnostic logging for non-public access.
/// </summary>
public sealed class ReflectionService : IReflectionService
{
    private readonly ILogger<ReflectionService> _logger;

    public ReflectionService(ILogger<ReflectionService> logger)
    {
        _logger = logger;
    }

    public Type? FindType(string fullTypeName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullTypeName);
        Type? direct = Type.GetType(fullTypeName, throwOnError: false);
        if (direct is not null)
        {
            return direct;
        }

        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type? found = asm.GetType(fullTypeName, throwOnError: false, ignoreCase: false);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    public IReadOnlyList<Type> FindTypesInNamespace(string namespacePrefix, Assembly? assembly = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(namespacePrefix);
        IEnumerable<Assembly> source = assembly is not null ? new[] { assembly } : AppDomain.CurrentDomain.GetAssemblies();
        var results = new List<Type>();

        foreach (Assembly asm in source)
        {
            foreach (Type t in SafeGetTypes(asm))
            {
                if (t.Namespace is not null && t.Namespace.StartsWith(namespacePrefix, StringComparison.Ordinal))
                {
                    results.Add(t);
                }
            }
        }

        return results;
    }

    public IReadOnlyList<Type> FindTypesImplementing<TContract>(Assembly? assembly = null)
    {
        Type contract = typeof(TContract);
        IEnumerable<Assembly> source = assembly is not null ? new[] { assembly } : AppDomain.CurrentDomain.GetAssemblies();
        var results = new List<Type>();

        foreach (Assembly asm in source)
        {
            foreach (Type t in SafeGetTypes(asm))
            {
                if (!t.IsAbstract && !t.IsInterface && contract.IsAssignableFrom(t))
                {
                    results.Add(t);
                }
            }
        }

        return results;
    }

    public MethodInfo? FindMethod(Type type, string methodName, Type[]? parameterTypes = null, bool includeNonPublic = true)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(methodName);

        BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
        if (includeNonPublic)
        {
            flags |= BindingFlags.NonPublic;
        }

        MethodInfo? found = parameterTypes is not null
            ? type.GetMethod(methodName, flags, binder: null, parameterTypes, modifiers: null)
            : type.GetMethods(flags).FirstOrDefault(m => string.Equals(m.Name, methodName, StringComparison.Ordinal));

        if (found is not null && !found.IsPublic)
        {
            _logger.LogDebug("ReflectionService resolved non-public method {Type}.{Method}.", type.FullName, methodName);
        }

        return found;
    }

    public PropertyInfo? FindProperty(Type type, string propertyName, bool includeNonPublic = true)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static |
                             (includeNonPublic ? BindingFlags.NonPublic : BindingFlags.Default);
        return type.GetProperty(propertyName, flags);
    }

    public FieldInfo? FindField(Type type, string fieldName, bool includeNonPublic = true)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(fieldName);
        BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static |
                             (includeNonPublic ? BindingFlags.NonPublic : BindingFlags.Default);
        FieldInfo? field = type.GetField(fieldName, flags);
        if (field is not null && !field.IsPublic)
        {
            _logger.LogDebug("ReflectionService resolved non-public field {Type}.{Field}.", type.FullName, fieldName);
        }

        return field;
    }

    public object? InvokeMethod(object? instance, MethodInfo method, params object?[] args)
    {
        ArgumentNullException.ThrowIfNull(method);
        return method.Invoke(instance, args);
    }

    public object? GetFieldValue(object? instance, FieldInfo field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.GetValue(instance);
    }

    public void SetFieldValue(object? instance, FieldInfo field, object? value)
    {
        ArgumentNullException.ThrowIfNull(field);
        field.SetValue(instance, value);
    }

    public object? GetPropertyValue(object? instance, PropertyInfo property)
    {
        ArgumentNullException.ThrowIfNull(property);
        return property.GetValue(instance);
    }

    public void SetPropertyValue(object? instance, PropertyInfo property, object? value)
    {
        ArgumentNullException.ThrowIfNull(property);
        property.SetValue(instance, value);
    }

    private static IEnumerable<Type> SafeGetTypes(Assembly asm)
    {
        try
        {
            return asm.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t is not null)!;
        }
        catch
        {
            return Array.Empty<Type>();
        }
    }
}
