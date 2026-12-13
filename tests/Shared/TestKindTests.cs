using System.Reflection;
using Xunit.v3;

namespace PpaSettlement.Testing;

/// <summary>
/// Every test carries exactly one <c>Kind</c> trait (SPEC.md section 10), on its method or its class, so the test
/// report can count passes per kind. Compiled into each test project, where it checks that project's tests.
/// </summary>
[Trait("Kind", "unit")]
public sealed class TestKindTests
{
    public const string KindTrait = "Kind";

    [Fact]
    public void EveryTestHasOneKind()
    {
        var wrong = TestsWithoutOneKind(typeof(TestKindTests).Assembly);

        Assert.True(wrong.Count == 0,
            "Each test needs exactly one Kind trait; these have none or several:"
            + Environment.NewLine + string.Join(Environment.NewLine, wrong));
    }

    /// <summary>Each test method in the assembly whose Kind traits are not exactly one, with the kinds it has.</summary>
    public static IReadOnlyList<string> TestsWithoutOneKind(Assembly assembly)
    {
        var assemblyKinds = Kinds(assembly.GetCustomAttributes(inherit: false));
        var wrong = new List<string>();
        foreach (var type in assembly.GetTypes())
        {
            var typeKinds = Kinds(type.GetCustomAttributes(inherit: true));
            var methods = type.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static
                | BindingFlags.DeclaredOnly);
            foreach (var method in methods)
            {
                var attributes = method.GetCustomAttributes(inherit: false);
                if (!attributes.OfType<IFactAttribute>().Any())
                {
                    continue;
                }
                var kinds = assemblyKinds.Concat(typeKinds).Concat(Kinds(attributes)).ToList();
                if (kinds.Count != 1)
                {
                    var has = kinds.Count == 0 ? "none" : string.Join(", ", kinds);
                    wrong.Add($"{type.FullName}.{method.Name} ({has})");
                }
            }
        }
        return wrong;
    }

    private static IEnumerable<string> Kinds(IEnumerable<object> attributes) =>
        attributes
            .OfType<ITraitAttribute>()
            .SelectMany(a => a.GetTraits())
            .Where(t => t.Key == KindTrait)
            .Select(t => t.Value);
}
