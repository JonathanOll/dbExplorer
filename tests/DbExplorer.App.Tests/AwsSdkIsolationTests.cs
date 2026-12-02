using System.Reflection;
using DbExplorer.Core.Model;

namespace DbExplorer.App.Tests;

/// <summary>
/// The AWS SDK must stay out of start-up: no type outside <c>DbExplorer.Core.Documents.DynamoDb</c> may name an SDK type in a
/// signature, field or base type, or loading that type would load the SDK.
/// </summary>
public class AwsSdkIsolationTests
{
    private const string SdkNamespace = "DbExplorer.Core.Documents.DynamoDb";

    private const BindingFlags Declared =
        BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    [Fact]
    public void NoTypeOutsideTheDynamoDbNamespace_MentionsAnAwsSdkType()
    {
        var offenders = new List<string>();
        foreach (var assembly in new[] { typeof(ConnectionConfig).Assembly, typeof(App).Assembly })
        {
            foreach (var type in AllTypes(assembly))
            {
                if (Outermost(type).Namespace == SdkNamespace) continue;
                offenders.AddRange(SdkMentions(type).Select(m => $"{type.FullName}: {m}"));
            }
        }

        Assert.Empty(offenders);

        // Control: the walker does see the SDK where it is allowed to be.
        var client = typeof(ConnectionConfig).Assembly.GetType(SdkNamespace + ".DynamoDbClient", throwOnError: true)!;
        Assert.NotEmpty(SdkMentions(client));
    }

    private static IEnumerable<Type> AllTypes(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types.OfType<Type>(); }
    }

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is { } outer) type = outer;
        return type;
    }

    private static IEnumerable<string> SdkMentions(Type type)
    {
        var found = new List<string>();

        void Check(string where, Type? t)
        {
            if (t is not null && MentionsSdk(t)) found.Add($"{where} ({t})");
        }

        Check("base type", type.BaseType);
        foreach (var i in type.GetInterfaces()) Check("interface", i);
        foreach (var f in type.GetFields(Declared)) Check("field " + f.Name, f.FieldType);
        foreach (var p in type.GetProperties(Declared)) Check("property " + p.Name, p.PropertyType);
        foreach (var c in type.GetConstructors(Declared))
            foreach (var p in c.GetParameters()) Check("constructor parameter " + p.Name, p.ParameterType);
        foreach (var m in type.GetMethods(Declared))
        {
            Check("return of " + m.Name, m.ReturnType);
            foreach (var p in m.GetParameters()) Check($"parameter {p.Name} of {m.Name}", p.ParameterType);
        }

        return found;
    }

    private static bool MentionsSdk(Type type)
    {
        if (type.IsGenericParameter) return false;
        if (type.HasElementType) return MentionsSdk(type.GetElementType()!);
        if (type.Assembly.GetName().Name?.StartsWith("AWSSDK.", StringComparison.Ordinal) == true) return true;
        return type.IsGenericType && type.GetGenericArguments().Any(MentionsSdk);
    }
}
