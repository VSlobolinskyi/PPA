using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using PpaSettlement.Data;

namespace PpaSettlement.Tests.ModelConformance;

[Trait("Kind", "model-conformance")]
public sealed class ModelConformanceTests
{
    /// <summary>
    /// Rule R3: the EF Core model has exactly the records of SPEC.md section 2, with their property names, C# types
    /// and nullability, the column precision and the unique keys stated. Only scalar properties are compared;
    /// navigation properties are allowed and not compared. Each difference is named.
    /// </summary>
    [Fact]
    public void SpecRecordsMatchModel()
    {
        var spec = SpecSection2.Read(RepositoryRoot.Find());
        using var context = new SettlementDbContextFactory().CreateDbContext([]);
        var model = context.GetService<IDesignTimeModel>().Model;

        var differences = Compare(spec, model);

        Assert.True(differences.Count == 0,
            "SPEC.md section 2 and the EF Core model differ:" + Environment.NewLine
            + string.Join(Environment.NewLine, differences));
    }

    public static List<string> Compare(IReadOnlyList<SpecRecord> spec, IModel model)
    {
        var differences = new List<string>();
        var entities = model.GetEntityTypes().Where(e => !e.IsOwned()).ToDictionary(e => e.ClrType.Name);

        foreach (var name in entities.Keys.Except(spec.Select(r => r.Name)).Order(StringComparer.Ordinal))
        {
            differences.Add($"{name}: an entity of the model, not a record of SPEC.md");
        }

        foreach (var record in spec)
        {
            if (!entities.TryGetValue(record.Name, out var entity))
            {
                differences.Add($"{record.Name}: a record of SPEC.md, not an entity of the model");
                continue;
            }
            CompareProperties(record, entity, differences);
            CompareUniqueKeys(record, entity, differences);
        }
        return differences;
    }

    private static void CompareProperties(SpecRecord record, IEntityType entity, List<string> differences)
    {
        var properties = entity.GetProperties().ToDictionary(p => p.Name);
        var fields = record.Fields.ToDictionary(f => f.Name);

        foreach (var name in properties.Keys.Except(fields.Keys).Order(StringComparer.Ordinal))
        {
            differences.Add($"{record.Name}.{name}: a property of the model, not a field of SPEC.md");
        }

        foreach (var field in record.Fields)
        {
            if (!properties.TryGetValue(field.Name, out var property))
            {
                differences.Add($"{record.Name}.{field.Name}: a field of SPEC.md, not a property of the model");
                continue;
            }

            var type = TypeText(property);
            if (type != field.Type)
            {
                differences.Add($"{record.Name}.{field.Name}: type {type} in the model, {field.Type} in SPEC.md");
            }

            if (record.ColumnTypes.TryGetValue(field.Name, out var columnType))
            {
                var actual = property.GetColumnType();
                if (!string.Equals(actual, columnType, StringComparison.OrdinalIgnoreCase))
                {
                    differences.Add(
                        $"{record.Name}.{field.Name}: column {actual} in the model, {columnType} in SPEC.md");
                }
            }
            else if (field.Type is "long" or "decimal")
            {
                differences.Add(
                    $"{record.Name}.{field.Name}: a {field.Type} that SPEC.md's precision sentence does not cover");
            }
        }

        var primaryKey = entity.FindPrimaryKey()?.Properties.Select(p => p.Name).ToList() ?? [];
        if (primaryKey is not ["Id"])
        {
            differences.Add($"{record.Name}: primary key ({string.Join(", ", primaryKey)}) in the model, (Id) in SPEC.md");
        }
    }

    private static void CompareUniqueKeys(SpecRecord record, IEntityType entity, List<string> differences)
    {
        var modelKeys = entity.GetIndexes().Where(i => i.IsUnique).Select(i => i.Properties)
            .Concat(entity.GetKeys().Where(k => !k.IsPrimaryKey()).Select(k => k.Properties))
            .Select(ps => KeyText(ps.Select(p => p.Name)))
            .ToHashSet();
        var specKeys = record.UniqueKey.Count == 0 ? [] : new HashSet<string> { KeyText(record.UniqueKey) };

        foreach (var key in specKeys.Except(modelKeys))
        {
            differences.Add($"{record.Name}: unique key {key} in SPEC.md, not in the model");
        }
        foreach (var key in modelKeys.Except(specKeys).Order(StringComparer.Ordinal))
        {
            differences.Add($"{record.Name}: unique key {key} in the model, not in SPEC.md");
        }
    }

    private static string KeyText(IEnumerable<string> names) => "(" + string.Join(", ", names) + ")";

    /// <summary>The property's C# type as SPEC.md writes it: <c>Guid</c>, <c>string</c>, <c>Guid?</c>, an enum's name.</summary>
    private static string TypeText(IProperty property)
    {
        var clr = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
        var name = clr == typeof(string) ? "string"
            : clr == typeof(int) ? "int"
            : clr == typeof(long) ? "long"
            : clr == typeof(decimal) ? "decimal"
            : clr.Name;
        return property.IsNullable ? name + "?" : name;
    }
}

/// <summary>The repository's root: the folder that holds <c>PpaSettlement.slnx</c>, found from the test assembly up.</summary>
public static class RepositoryRoot
{
    public static string Find()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PpaSettlement.slnx")))
            {
                return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException(
            $"No folder holding PpaSettlement.slnx above {AppContext.BaseDirectory}");
    }
}
