using System.Reflection;
using MicroCommerce.ServiceDefaults;

namespace MicroCommerce.Testing;

/// <summary>The domain depends on no persistence, transport, messaging, workflow or web framework (Principle II).</summary>
public static class DomainRules
{
    private const BindingFlags All =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>What the types next to <paramref name="aggregate"/> use that isn't .NET's own, Vogen's or their own.</summary>
    public static IReadOnlyList<string> Violations(Type aggregate) => aggregate.Assembly.GetTypes()
        .Where(t => t.Namespace == aggregate.Namespace)
        .SelectMany(t => UsedBy(t).Where(used => !IsAllowed(used, aggregate)).Select(used => $"{t.Name} uses {used.FullName}"))
        .Distinct()
        .ToList();

    private static IEnumerable<Type> UsedBy(Type type)
    {
        var methods = type.GetMethods(All).Cast<MethodBase>().Concat(type.GetConstructors(All)).ToList();
        return methods.SelectMany(m => m.GetParameters()).Select(p => p.ParameterType)
            .Concat(methods.OfType<MethodInfo>().Select(m => m.ReturnType))
            .Concat(methods.SelectMany(m => m.GetMethodBody()?.LocalVariables ?? []).Select(v => v.LocalType))
            .Concat(type.GetFields(All).Select(f => f.FieldType))
            .Concat(type.GetInterfaces())
            .Append(type.BaseType ?? typeof(object))
            .SelectMany(Parts);
    }

    /// <summary>For a list of Products: the list, and the Product.</summary>
    private static IEnumerable<Type> Parts(Type type) =>
        type.HasElementType ? Parts(type.GetElementType()!) : type.GetGenericArguments().SelectMany(Parts).Append(type);

    private static bool IsAllowed(Type used, Type aggregate) =>
        used.IsGenericParameter
        || used == typeof(DomainRuleViolationException)
        || (used.Assembly == aggregate.Assembly && used.Namespace == aggregate.Namespace)
        || used.Assembly.GetName().Name is { } name && (name.StartsWith("System", StringComparison.Ordinal) || name.StartsWith("Vogen", StringComparison.Ordinal));
}
