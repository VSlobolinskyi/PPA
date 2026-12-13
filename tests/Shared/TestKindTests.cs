using System.Reflection;
using Xunit.v3;

namespace PpaSettlement.Testing;

/// <summary>The test kinds of SPEC.md section 10, as the values of the <c>Kind</c> trait: the one list.</summary>
public static class TestKinds
{
    public const string Trait = "Kind";

    /// <summary>Each kind's trait value, lower case and hyphenated, beside SPEC.md section 10's name for it.</summary>
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        "unit",              // unit
        "property",          // property (FsCheck)
        "anchor",            // anchor (a worked example computed by hand)
        "pinned-run",        // pinned run
        "integration",       // integration (SQL Server in a container)
        "isolation",         // isolation (the cross-tenant test)
        "model-conformance", // model conformance
    };
}

/// <summary>
/// Every test carries exactly one <c>Kind</c> trait, one of <see cref="TestKinds.All"/>, so the test report can count
/// passes per kind. A test's traits are those xUnit reports for it: the assembly's, its concrete test class's and
/// every base class's, and the method's own. Compiled into each test project, where it checks that project's tests.
/// </summary>
[Trait("Kind", "unit")]
public sealed class TestKindTests
{
    [Fact]
    public void EveryTestHasOneKind()
    {
        var wrong = TestsWithoutOneKind(typeof(TestKindTests).Assembly);

        Assert.True(wrong.Count == 0,
            "Each test needs exactly one Kind trait, one of " + string.Join(", ", TestKinds.All)
            + "; these do not:" + Environment.NewLine + string.Join(Environment.NewLine, wrong));
    }

    /// <summary>
    /// Each test, as xUnit runs it (its concrete class and method), whose Kind traits are not exactly one known kind,
    /// with the kinds it has.
    /// </summary>
    public static IReadOnlyList<string> TestsWithoutOneKind(Assembly assembly)
    {
        var assemblyKinds = Kinds(assembly.GetCustomAttributes(inherit: false)).ToList();
        var wrong = new List<string>();
        // The classes xUnit runs tests under: concrete ones and static ones (abstract and sealed), never open generics.
        var testClasses = assembly.GetTypes()
            .Where(t => t.IsClass && (!t.IsAbstract || t.IsSealed) && !t.ContainsGenericParameters);
        foreach (var type in testClasses)
        {
            var classKinds = ClassChain(type).SelectMany(c => Kinds(c.GetCustomAttributes(inherit: false))).ToList();
            foreach (var method in MethodsRunUnder(type))
            {
                // inherit: true, so an override is a test when the method it overrides is one, as xUnit runs it.
                var attributes = method.GetCustomAttributes(inherit: true);
                if (!attributes.OfType<IFactAttribute>().Any())
                {
                    continue;
                }
                var kinds = assemblyKinds.Concat(classKinds).Concat(Kinds(attributes)).Distinct().ToList();
                if (kinds.Count != 1 || !TestKinds.All.Contains(kinds[0]))
                {
                    var has = kinds.Count == 0
                        ? "none"
                        : string.Join(", ", kinds.Select(k => TestKinds.All.Contains(k) ? k : $"{k}: not a kind"));
                    wrong.Add($"{type.FullName}.{method.Name} ({has})");
                }
            }
        }
        return wrong;
    }

    /// <summary>
    /// Every method a test class has, as xUnit sees it: public and non-public, instance and static, its own and its
    /// base classes'. A method overridden lower in the chain is taken once, as the override.
    /// </summary>
    private static IEnumerable<MethodInfo> MethodsRunUnder(Type type)
    {
        const BindingFlags all = BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.Instance | BindingFlags.Static;
        // Walked from the class itself up, so an override is met before the method it overrides; both share the
        // virtual method's first declaration, the key here.
        var seen = new HashSet<(Module, int)>();
        foreach (var method in ClassChain(type).SelectMany(c => c.GetMethods(all)))
        {
            var root = method.GetBaseDefinition();
            if (seen.Add((root.Module, root.MetadataToken)))
            {
                yield return method;
            }
        }
    }

    private static IEnumerable<Type> ClassChain(Type type)
    {
        for (var t = type; t is not null && t != typeof(object); t = t.BaseType)
        {
            yield return t;
        }
    }

    private static IEnumerable<string> Kinds(IEnumerable<object> attributes) =>
        attributes
            .OfType<ITraitAttribute>()
            .SelectMany(a => a.GetTraits())
            .Where(t => t.Key == TestKinds.Trait)
            .Select(t => t.Value);
}
