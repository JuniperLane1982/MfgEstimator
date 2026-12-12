using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MfgEstimator.Core.Domain;

namespace MfgEstimator.Core.Similarity;

/// <summary>A stored embedding of one part's description. One row per part, replaced when the text or model changes.</summary>
public class PartEmbedding
{
    public int Id { get; set; }
    public int PartId { get; set; }
    /// <summary>"provider/model" that made the vector. Vectors from different models are never compared.</summary>
    public string Model { get; set; } = "";
    /// <summary>Hash of the text that was embedded, so a changed part is embedded again.</summary>
    public string TextHash { get; set; } = "";
    /// <summary>The vector as little-endian 32-bit floats.</summary>
    public byte[] Vector { get; set; } = [];
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public record SimilarityScore(decimal Score, IReadOnlyList<string> Reasons);

/// <summary>
/// How alike two parts are, from what the app already knows about them: material, shape, size and features.
/// It needs no AI model. An embedding of the part description can be blended in when one is available.
/// </summary>
public static class PartSimilarity
{
    public const decimal MaterialWeight = 0.25m, ShapeWeight = 0.15m, SizeWeight = 0.25m, FeatureWeight = 0.35m;

    /// <summary>
    /// Score from 0 to 1. Anything not known for both parts scores nothing, so two parts that only share a
    /// material come out at 0.25, not as a perfect match.
    /// </summary>
    public static SimilarityScore Compare(Part a, Part b)
    {
        decimal score = 0;
        var reasons = new List<string>();

        if (!string.IsNullOrWhiteSpace(a.Material) && !string.IsNullOrWhiteSpace(b.Material))
        {
            if (string.Equals(a.Material.Trim(), b.Material.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                score += MaterialWeight;
                reasons.Add($"Same material ({b.Material.Trim()})");
            }
            else if (string.Equals(Family(a.Material), Family(b.Material), StringComparison.OrdinalIgnoreCase))
            {
                score += MaterialWeight * 0.6m;
                reasons.Add($"Same material family ({b.Material.Trim()})");
            }
        }

        var (sa, sb) = (ShapeKind(a.ShapeClass), ShapeKind(b.ShapeClass));
        if (sa is not null && sb is not null)
        {
            if (sa == sb)
            {
                score += ShapeWeight;
                reasons.Add($"Both {sa.ToLowerInvariant()}");
            }
            else if (sa == "Turned with milled features" || sb == "Turned with milled features")
                score += ShapeWeight * 0.5m;
        }

        if (Dims(a) is { } da && Dims(b) is { } db)
        {
            decimal alike = 0;
            for (int i = 0; i < 3; i++) alike += Math.Min(da[i], db[i]) / Math.Max(da[i], db[i]);
            alike /= 3;
            score += SizeWeight * alike;
            if (alike >= 0.75m) reasons.Add($"Similar size ({Size(db)} in against {Size(da)} in)");
        }

        var (fa, fb) = (FeatureVector(a), FeatureVector(b));
        if (fa.Count > 0 && fb.Count > 0)
        {
            decimal alike = (decimal)Cosine(fa, fb);
            score += FeatureWeight * alike;
            var shared = fa.Keys.Intersect(fb.Keys).Select(k => k.Split('|')[0]).Distinct().ToList();
            if (alike >= 0.5m && shared.Count > 0)
                reasons.Add($"Feature mix {Math.Round(alike * 100):0}% alike ({string.Join(", ", shared.Select(s => s.ToLowerInvariant()))})");
        }

        return new SimilarityScore(Math.Round(score, 3), reasons);
    }

    /// <summary>
    /// Share of the score that comes from the embedding when there is one. Kept low on purpose: embedding
    /// models score most part descriptions as fairly alike, so this needs tuning against real jobs.
    /// </summary>
    public const decimal TextWeight = 0.25m;

    /// <summary>Blends the measured score with an embedding score when there is one.</summary>
    public static decimal Combine(decimal structured, double? textCosine) =>
        textCosine is null ? structured : Math.Round((1 - TextWeight) * structured + TextWeight * (decimal)Math.Clamp(textCosine.Value, 0, 1), 3);

    /// <summary>
    /// The text that is embedded. It describes the work, not the customer: no part number, job name or customer.
    /// </summary>
    public static string Fingerprint(Part p)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(p.Description)) sb.Append(p.Description.Trim()).Append(". ");
        if (!string.IsNullOrWhiteSpace(p.Material)) sb.Append("Material: ").Append(p.Material.Trim()).Append(". ");
        if (!string.IsNullOrWhiteSpace(p.ShapeClass)) sb.Append("Shape: ").Append(p.ShapeClass).Append(". ");
        if (Dims(p) is { } d) sb.Append("Size: ").Append(Size(d)).Append(" in. ");
        if (p.StockRemovalIn3 is { } r) sb.Append("Material to remove: ").Append(N(r)).Append(" in3. ");
        if (p.MinInternalRadiusIn is { } rad) sb.Append("Smallest inside corner radius: ").Append(N(rad)).Append(" in. ");
        if (!string.IsNullOrWhiteSpace(p.SetupDirections)) sb.Append("Sides to machine: ").Append(p.SetupDirections).Append(". ");
        if (p.Features.Count > 0)
        {
            sb.Append("Features: ");
            sb.Append(string.Join("; ", p.Features
                .OrderBy(f => f.Type, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.DiameterIn).ThenBy(f => f.DepthIn)
                .Select(f =>
                {
                    var t = new StringBuilder().Append(f.Count).Append(" x ").Append(f.Type);
                    if (f.DiameterIn is { } dia) t.Append(" dia ").Append(N(dia));
                    if (f.DepthIn is { } dep) t.Append(" depth ").Append(N(dep));
                    if (f.Through is { } th) t.Append(th ? " through" : " blind");
                    if (f.AreaIn2 is { } ar) t.Append(" area ").Append(N(ar));
                    if (!string.IsNullOrWhiteSpace(f.ThreadCallout)) t.Append(" thread ").Append(f.ThreadCallout.Trim());
                    if (!string.IsNullOrWhiteSpace(f.Tolerance)) t.Append(" tolerance ").Append(f.Tolerance.Trim());
                    if (!string.IsNullOrWhiteSpace(f.GdtCallout)) t.Append(" GD&T ").Append(f.GdtCallout.Trim());
                    if (!string.IsNullOrWhiteSpace(f.Finish)) t.Append(" finish ").Append(f.Finish.Trim());
                    return t.ToString();
                })));
            sb.Append('.');
        }
        return sb.ToString().Trim();
    }

    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public static byte[] ToBytes(ReadOnlySpan<float> vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        for (int i = 0; i < vector.Length; i++)
            BitConverter.TryWriteBytes(bytes.AsSpan(i * sizeof(float)), vector[i]);
        return bytes;
    }

    public static float[] FromBytes(byte[] bytes)
    {
        var vector = new float[bytes.Length / sizeof(float)];
        for (int i = 0; i < vector.Length; i++) vector[i] = BitConverter.ToSingle(bytes, i * sizeof(float));
        return vector;
    }

    /// <summary>Cosine similarity, or null when the vectors cannot be compared.</summary>
    public static double? Cosine(float[] a, float[] b)
    {
        if (a.Length == 0 || a.Length != b.Length) return null;
        double dot = 0, na = 0, nb = 0;
        for (int i = 0; i < a.Length; i++) { dot += a[i] * (double)b[i]; na += a[i] * (double)a[i]; nb += b[i] * (double)b[i]; }
        return na == 0 || nb == 0 ? null : dot / Math.Sqrt(na * nb);
    }

    private static double Cosine(Dictionary<string, double> a, Dictionary<string, double> b)
    {
        double dot = a.Sum(kv => b.TryGetValue(kv.Key, out var v) ? kv.Value * v : 0);
        double na = a.Values.Sum(v => v * v), nb = b.Values.Sum(v => v * v);
        return na == 0 || nb == 0 ? 0 : dot / Math.Sqrt(na * nb);
    }

    /// <summary>
    /// Feature counts by type, plus a finer count by type and size band, so a part with small tapped holes
    /// sits closer to another with small tapped holes than to one with large bores.
    /// </summary>
    private static Dictionary<string, double> FeatureVector(Part p)
    {
        var v = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in p.Features.Where(f => !string.IsNullOrWhiteSpace(f.Type)))
        {
            double weight = Math.Log(1 + Math.Max(1, f.Count));
            Add(f.Type.Trim(), weight);
            if ((f.DiameterIn ?? f.DepthIn) is { } size && size > 0) Add($"{f.Type.Trim()}|{Band(size)}", weight);
            if (!string.IsNullOrWhiteSpace(f.ThreadCallout)) Add("Thread", weight);
            if (!string.IsNullOrWhiteSpace(f.Tolerance) || !string.IsNullOrWhiteSpace(f.GdtCallout)) Add("Toleranced", weight * 0.5);
        }
        return v;

        void Add(string key, double w) => v[key] = v.GetValueOrDefault(key) + w;
    }

    private static string Band(decimal inches) => inches switch
    {
        < 0.125m => "tiny", < 0.3m => "small", < 0.75m => "medium", < 2m => "large", _ => "very large",
    };

    private static decimal[]? Dims(Part p) =>
        p.BoundingXIn is > 0 && p.BoundingYIn is > 0 && p.BoundingZIn is > 0
            ? new[] { p.BoundingXIn.Value, p.BoundingYIn.Value, p.BoundingZIn.Value }.OrderByDescending(x => x).ToArray()
            : null;

    private static string Size(decimal[] d) => string.Join(" x ", d.Select(N));
    private static string N(decimal d) => Math.Round(d, 3).ToString("0.###", CultureInfo.InvariantCulture);
    private static string Family(string material) => material.Trim().Split(' ', '-', ',')[0];

    private static string? ShapeKind(string? shapeClass)
    {
        if (string.IsNullOrWhiteSpace(shapeClass)) return null;
        if (shapeClass.StartsWith("Turned with milled", StringComparison.OrdinalIgnoreCase)) return "Turned with milled features";
        if (shapeClass.StartsWith("Turned", StringComparison.OrdinalIgnoreCase)) return "Turned";
        return "Milled";
    }
}
