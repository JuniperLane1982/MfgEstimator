using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MfgEstimator.Core.Cad;

public record StepComponent(string Name, int Quantity);

/// <summary>A cylindrical face size found in the model. Could be a hole, a bore or a boss.</summary>
public record StepCylinder(decimal DiameterIn, int FaceCount);

public record StepSummary(List<StepComponent> Components, List<StepCylinder> Cylinders, string LengthUnit);

/// <summary>
/// Reads what a STEP (ISO 10303-21) file states directly, without a CAD kernel: the assembly's
/// product tree with instance counts, and the diameters of cylindrical faces. It does not
/// recognize pockets, depths or volumes; a feature recognition engine replaces it behind
/// the same summary later.
/// </summary>
public static partial class StepReader
{
    [GeneratedRegex(@"^#(\d+)\s*=\s*([A-Z0-9_]+)\s*\((.*)\)$", RegexOptions.Singleline)]
    private static partial Regex Entity();

    public static StepSummary Read(string text)
    {
        if (!text.Contains("ISO-10303-21")) throw new FormatException("This is not a STEP file.");
        int dataStart = text.IndexOf("DATA;", StringComparison.Ordinal);
        if (dataStart < 0) throw new FormatException("The STEP file has no DATA section.");

        var entities = new Dictionary<int, (string Type, List<string> Args)>();
        bool inches = false;
        foreach (var statement in SplitStatements(text[(dataStart + 5)..]))
        {
            if (statement.Contains("'INCH'", StringComparison.OrdinalIgnoreCase)) inches = true;
            var m = Entity().Match(statement);
            if (!m.Success) continue; // complex or header entities are not needed here
            entities[int.Parse(m.Groups[1].Value)] = (m.Groups[2].Value, SplitArgs(m.Groups[3].Value));
        }

        decimal toInches = inches ? 1m : 1m / 25.4m;
        return new StepSummary(ReadComponents(entities), ReadCylinders(entities, toInches), inches ? "in" : "mm");
    }

    private static List<StepComponent> ReadComponents(Dictionary<int, (string Type, List<string> Args)> e)
    {
        // PRODUCT_DEFINITION -> PRODUCT_DEFINITION_FORMATION -> PRODUCT gives each definition its name.
        string? NameOf(int definitionId)
        {
            if (!e.TryGetValue(definitionId, out var def) || def.Type != "PRODUCT_DEFINITION" || def.Args.Count < 3) return null;
            if (Ref(def.Args[2]) is not { } formationId || !e.TryGetValue(formationId, out var formation) || formation.Args.Count < 3) return null;
            if (Ref(formation.Args[2]) is not { } productId || !e.TryGetValue(productId, out var product) || product.Args.Count < 2) return null;
            var name = Unquote(product.Args[1]);
            return name.Length > 0 ? name : Unquote(product.Args[0]);
        }

        var definitions = e.Where(x => x.Value.Type == "PRODUCT_DEFINITION").Select(x => x.Key).ToList();
        var children = new Dictionary<int, List<int>>();   // parent definition -> child definitions, one per instance
        var hasParent = new HashSet<int>();
        foreach (var (_, (type, args)) in e)
        {
            if (type != "NEXT_ASSEMBLY_USAGE_OCCURRENCE" || args.Count < 5) continue;
            if (Ref(args[3]) is not { } parent || Ref(args[4]) is not { } child) continue;
            if (!children.TryGetValue(parent, out var list)) children[parent] = list = [];
            list.Add(child);
            hasParent.Add(child);
        }

        var counts = new Dictionary<int, int>();
        void Walk(int definition, int multiplier, int depth)
        {
            if (depth > 50) return; // guard against a malformed, cyclic tree
            if (!children.TryGetValue(definition, out var kids))
            {
                counts[definition] = counts.GetValueOrDefault(definition) + multiplier;
                return;
            }
            foreach (var group in kids.GroupBy(k => k)) Walk(group.Key, multiplier * group.Count(), depth + 1);
        }
        foreach (var root in definitions.Where(d => !hasParent.Contains(d))) Walk(root, 1, 0);

        return counts
            .Select(c => new StepComponent(NameOf(c.Key) ?? $"Component {c.Key}", c.Value))
            .GroupBy(c => c.Name)
            .Select(g => new StepComponent(g.Key, g.Sum(x => x.Quantity)))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<StepCylinder> ReadCylinders(Dictionary<int, (string Type, List<string> Args)> e, decimal toInches) =>
        e.Values
            .Where(x => x.Type == "CYLINDRICAL_SURFACE" && x.Args.Count >= 3)
            .Select(x => decimal.TryParse(x.Args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : 0m)
            .Where(r => r > 0)
            .GroupBy(r => Math.Round(r * 2m * toInches, 4))
            .Select(g => new StepCylinder(g.Key, g.Count()))
            .OrderBy(c => c.DiameterIn)
            .ToList();

    /// <summary>Splits on ';' outside quoted strings and collapses line breaks.</summary>
    private static IEnumerable<string> SplitStatements(string data)
    {
        var sb = new StringBuilder();
        bool quoted = false;
        foreach (char c in data)
        {
            if (c == '\'') quoted = !quoted;
            if (c == ';' && !quoted)
            {
                var s = sb.ToString().Trim();
                sb.Clear();
                if (s == "ENDSEC") yield break;
                if (s.Length > 0) yield return s;
            }
            else if (c is '\r' or '\n') { if (quoted) sb.Append(' '); }
            else sb.Append(c);
        }
    }

    /// <summary>Splits top-level arguments, respecting quotes and nested parentheses.</summary>
    private static List<string> SplitArgs(string args)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        int depth = 0;
        bool quoted = false;
        foreach (char c in args)
        {
            if (c == '\'') quoted = !quoted;
            if (!quoted)
            {
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (c == ',' && depth == 0) { result.Add(sb.ToString().Trim()); sb.Clear(); continue; }
            }
            sb.Append(c);
        }
        result.Add(sb.ToString().Trim());
        return result;
    }

    private static int? Ref(string arg) => arg.StartsWith('#') && int.TryParse(arg.AsSpan(1), out var id) ? id : null;
    private static string Unquote(string arg) => arg.Trim().Trim('\'').Replace("''", "'").Trim();
}
