using System.Text.RegularExpressions;

namespace PpaSettlement.Testing;

/// <summary>A field of a record as SPEC.md section 2 states it: its C# property name and its C# type text.</summary>
public sealed record SpecField(string Name, string Type);

/// <summary>
/// A unique key as SPEC.md section 2 states it: the field names it holds, in its order, and whether it holds only
/// where its field is set ("`CorrectsInvoiceId`, where it is set"), so rows with the field empty do not collide.
/// </summary>
public sealed record SpecUniqueKey(IReadOnlyList<string> Fields, bool WhereSet);

/// <summary>
/// A record of SPEC.md section 2: its writer as its <c>Writer:</c> line names it ("the seed job", "the reading
/// command"), its fields (<c>Id</c> and <c>TenantId</c> included), its unique keys, in the order the <c>Unique:</c>
/// line gives them (none when the section says none beyond <c>Id</c>), and, by field name, the column type the
/// precision sentence gives.
/// </summary>
public sealed record SpecRecord(
    string Name,
    string Writer,
    IReadOnlyList<SpecField> Fields,
    IReadOnlyList<SpecUniqueKey> UniqueKeys,
    IReadOnlyDictionary<string, string> ColumnTypes);

/// <summary>
/// Reads SPEC.md section 2 from the repository: each <c>### </c> heading that holds a <c>| Field | Type | Meaning |</c>
/// table is a record, so the closing "Commands, the seed job and the routes", whose table is another, is not.
/// </summary>
public static partial class SpecSection2
{
    /// <summary>
    /// The precision sentence's parts, by their words in SPEC.md section 2 ("Column precision: Wh as `bigint`; ratios
    /// `decimal(7,6)`; unit prices in yen per kWh `decimal(9,4)`; amounts in yen `decimal(18,0)`"), each to the
    /// property-name suffix of the fields it covers. The column type itself is read from the sentence. The longest
    /// suffix that fits a field wins, so <c>YenPerKwh</c> is taken before <c>Yen</c>. A <c>long</c> or <c>decimal</c>
    /// field that fits none is a difference.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> PrecisionSuffixes = new Dictionary<string, string>
    {
        ["Wh"] = "Wh",
        ["ratios"] = "Ratio",
        ["unit prices in yen per kWh"] = "YenPerKwh",
        ["amounts in yen"] = "Yen",
    };

    private static readonly string[] TypesWithPrecision = ["long", "decimal"];

    /// <summary>Reads the section from <c>SPEC.md</c> at the repository's root, never a copy.</summary>
    public static IReadOnlyList<SpecRecord> Read(string repositoryRoot) =>
        Parse(File.ReadAllText(Path.Combine(repositoryRoot, "SPEC.md")));

    public static IReadOnlyList<SpecRecord> Parse(string spec)
    {
        var lines = spec.ReplaceLineEndings("\n").Split('\n');
        var start = Array.FindIndex(lines, l => l.StartsWith("## 2. ", StringComparison.Ordinal));
        if (start < 0)
        {
            throw new InvalidDataException("SPEC.md has no heading \"## 2. \"");
        }
        var end = Array.FindIndex(lines, start + 1, l => l.StartsWith("## ", StringComparison.Ordinal));
        var section = lines[start..(end < 0 ? lines.Length : end)];

        var firstHeading = Array.FindIndex(section, l => l.StartsWith("### ", StringComparison.Ordinal));
        var preamble = Flatten(section[..(firstHeading < 0 ? section.Length : firstHeading)]);
        var (common, exempt, tenantField) = ReadCommonFields(preamble);
        var precision = ReadPrecision(preamble);

        var records = new List<SpecRecord>();
        for (var i = firstHeading; i >= 0 && i < section.Length;)
        {
            var next = Array.FindIndex(section, i + 1, l => l.StartsWith("### ", StringComparison.Ordinal));
            var block = section[i..(next < 0 ? section.Length : next)];
            var record = ReadRecord(block, common, exempt, tenantField, precision);
            if (record is not null)
            {
                records.Add(record);
            }
            i = next;
        }
        return records;
    }

    private static SpecRecord? ReadRecord(
        string[] block, SpecField common, string exempt, SpecField tenantField, IReadOnlyList<(string Suffix, string Type)> precision)
    {
        var name = block[0]["### ".Length..].Trim();
        var header = Array.FindIndex(block, l => TableHeader().IsMatch(l));
        if (header < 0)
        {
            return null;
        }

        var fields = new List<SpecField> { common };
        if (name != exempt)
        {
            fields.Add(tenantField);
        }
        foreach (var line in block[(header + 2)..].TakeWhile(l => l.StartsWith('|')))
        {
            var row = FieldRow().Match(line);
            if (!row.Success)
            {
                throw new InvalidDataException($"SPEC.md section 2, {name}: a table row this test cannot read: {line}");
            }
            fields.Add(new SpecField(row.Groups["name"].Value, row.Groups["type"].Value));
        }

        var text = Flatten(block[1..header]);
        var writer = WriterLine().Match(text);
        if (!writer.Success)
        {
            throw new InvalidDataException($"SPEC.md section 2, {name}: no \"Writer:\" line this test can read");
        }

        var unique = UniqueLine().Match(text);
        if (!unique.Success)
        {
            throw new InvalidDataException($"SPEC.md section 2, {name}: no \"Unique:\" line this test can read");
        }
        IReadOnlyList<SpecUniqueKey> keys = unique.Groups["none"].Success
            ? []
            : unique.Groups["key"].Captures
                .Select(c => new SpecUniqueKey(
                    Backticked().Matches(c.Value).Select(m => m.Groups[1].Value).ToList(),
                    c.Value.EndsWith(WhereSet, StringComparison.Ordinal)))
                .ToList();

        var columnTypes = new Dictionary<string, string>();
        foreach (var field in fields.Where(f => TypesWithPrecision.Contains(f.Type)))
        {
            var match = precision.Where(p => field.Name.EndsWith(p.Suffix, StringComparison.Ordinal))
                .OrderByDescending(p => p.Suffix.Length)
                .Select(p => p.Type)
                .FirstOrDefault();
            if (match is not null)
            {
                columnTypes[field.Name] = match;
            }
        }
        return new SpecRecord(name, writer.Groups["writer"].Value, fields, keys, columnTypes);
    }

    /// <summary>"Every record has `Id` (`Guid`), and every record but `Tenant` carries `TenantId` (`Guid`, ...".</summary>
    private static (SpecField Common, string Exempt, SpecField Tenant) ReadCommonFields(string preamble)
    {
        var m = CommonFields().Match(preamble);
        if (!m.Success)
        {
            throw new InvalidDataException(
                "SPEC.md section 2: the sentence naming the fields every record has is not one this test can read");
        }
        return (new SpecField(m.Groups["id"].Value, m.Groups["idType"].Value), m.Groups["exempt"].Value,
            new SpecField(m.Groups["tenant"].Value, m.Groups["tenantType"].Value));
    }

    /// <summary>The precision sentence's parts, each as the suffix it covers and its column type.</summary>
    private static List<(string Suffix, string Type)> ReadPrecision(string preamble)
    {
        var m = PrecisionSentence().Match(preamble);
        if (!m.Success)
        {
            throw new InvalidDataException("SPEC.md section 2: no \"Column precision:\" sentence");
        }
        var parts = new List<(string, string)>();
        foreach (var part in m.Groups["parts"].Value.Split(';', StringSplitOptions.TrimEntries))
        {
            var p = PrecisionPart().Match(part);
            if (!p.Success || !PrecisionSuffixes.TryGetValue(p.Groups["words"].Value, out var suffix))
            {
                throw new InvalidDataException($"SPEC.md section 2: a precision this test does not know: {part}");
            }
            parts.Add((suffix, p.Groups["type"].Value));
        }
        return parts;
    }

    private static string Flatten(IEnumerable<string> lines) => string.Join(' ', lines.Select(l => l.Trim()));

    [GeneratedRegex(@"^\|\s*Field\s*\|\s*Type\s*\|\s*Meaning\s*\|")]
    private static partial Regex TableHeader();

    [GeneratedRegex(@"^\|\s*`(?<name>\w+)`\s*\|\s*`(?<type>[^`]+)`\s*\|")]
    private static partial Regex FieldRow();

    /// <summary>
    /// "Writer: the seed job." or "Writer: the invoicing command, with its invoice.": the writer is the words up to the
    /// first full stop or comma.
    /// </summary>
    [GeneratedRegex(@"Writer: (?<writer>[^.,]+)[.,]")]
    private static partial Regex WriterLine();

    /// <summary>The words after a key that holds only where its field is set.</summary>
    private const string WhereSet = ", where it is set";

    /// <summary>
    /// "Unique: none beyond `Id`", or one key or several separated by "; ", each a field (`CustomerId`) or a
    /// parenthesised list of fields ((`TenantId`, `Code`)), and either followed by ", where it is set" when the key
    /// holds only where its field is set: "Unique: (`TenantId`, `Number`); (`TenantId`, `Id`); `CorrectsInvoiceId`,
    /// where it is set".
    /// </summary>
    [GeneratedRegex(@"Unique: (?:(?<none>none beyond `Id`)|(?<key>(?:`\w+`|\((?:`\w+`(?:, )?)+\))(?:, where it is set)?)(?:; (?<key>(?:`\w+`|\((?:`\w+`(?:, )?)+\))(?:, where it is set)?))*)")]
    private static partial Regex UniqueLine();

    [GeneratedRegex(@"`(\w+)`")]
    private static partial Regex Backticked();

    [GeneratedRegex(
        @"Every record has `(?<id>\w+)` \(`(?<idType>[^`]+)`\), and every record but `(?<exempt>\w+)` carries `(?<tenant>\w+)` \(`(?<tenantType>[^`]+)`")]
    private static partial Regex CommonFields();

    [GeneratedRegex(@"Column precision: (?<parts>[^.]+)\.")]
    private static partial Regex PrecisionSentence();

    [GeneratedRegex(@"^(?<words>.+?) (?:as )?`(?<type>[^`]+)`$")]
    private static partial Regex PrecisionPart();
}
