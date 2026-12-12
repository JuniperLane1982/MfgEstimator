using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using MfgEstimator.Api.Ai;
using MfgEstimator.Api.Data;
using MfgEstimator.Core.Domain;
using MfgEstimator.Core.Similarity;

namespace MfgEstimator.Api.Similarity;

/// <summary>One earlier part that resembles the part being quoted, with the estimate it was quoted or made on.</summary>
public record SimilarJob(
    Component Component, Assembly Job, Estimate Estimate, decimal Score, decimal MeasuredScore, decimal? TextScore,
    IReadOnlyList<string> Reasons)
{
    public bool HasActuals => Estimate.ActualsRecordedAtUtc != null;
}

public record SimilarJobResult(string Method, string? Warning, int Compared, IReadOnlyList<SimilarJob> Jobs);

/// <summary>
/// Finds earlier parts like this one among components that have an approved estimate or recorded actuals.
/// Material, shape, size and features are always compared. When an Embedding model is chosen under AI settings,
/// a description of each part is embedded once, stored in the database and blended into the score.
/// The comparison runs in memory, which is fine for hundreds or a few thousand parts.
/// </summary>
public class SimilarJobSearch(AppDbContext db, IChatClientFactory clients, ILogger<SimilarJobSearch> log)
{
    public const string MeasuredOnly = "Material, shape, size and features";
    public const string WithEmbeddings = "Material, shape, size and features, plus the embedding model";
    private const int EmbedBatch = 32;

    public async Task<SimilarJobResult?> FindAsync(int componentId, int max = 5, bool finishedOnly = false,
        decimal minScore = 0.15m, bool includeControlled = true, CancellationToken ct = default)
    {
        var target = await db.Components.AsNoTracking().Include(c => c.Part).ThenInclude(p => p.Features)
            .FirstOrDefaultAsync(c => c.Id == componentId, ct);
        if (target is null) return null;
        var targetJob = await db.Assemblies.AsNoTracking().FirstAsync(a => a.Id == target.AssemblyId, ct);

        var estimates = await db.Estimates.AsNoTracking()
            .Where(e => e.ComponentId != componentId && (e.ActualsRecordedAtUtc != null || (!finishedOnly && e.Approved)))
            .Include(e => e.Operations).ThenInclude(o => o.ToolPasses).ToListAsync(ct);
        // One estimate per component: the one that was made if there is one, otherwise the newest approved.
        var best = estimates.GroupBy(e => e.ComponentId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.ActualsRecordedAtUtc != null).ThenByDescending(e => e.Version).First());
        var ids = best.Keys.ToList();
        var components = await db.Components.AsNoTracking().Where(c => ids.Contains(c.Id))
            .Include(c => c.Part).ThenInclude(p => p.Features).ToListAsync(ct);
        var jobIds = components.Select(c => c.AssemblyId).Distinct().ToList();
        var jobs = await db.Assemblies.AsNoTracking().Where(a => jobIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        components = components.Where(c => jobs.ContainsKey(c.AssemblyId) && c.PartId != target.PartId
            && (includeControlled || !jobs[c.AssemblyId].ControlledData)).ToList();

        string method = MeasuredOnly;
        string? warning = null;
        Dictionary<int, float[]> vectors = [];
        if (components.Count > 0)
        {
            try
            {
                var parts = components.Select(c => (c.Part, jobs[c.AssemblyId].ControlledData))
                    .Prepend((target.Part, targetJob.ControlledData)).ToList();
                (vectors, warning) = await EmbeddingsAsync(parts, ct);
                if (vectors.ContainsKey(target.PartId)) method = WithEmbeddings;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Embedding model failed; similar-job search used measured values only.");
                vectors = [];
                warning = $"The embedding model failed, so only measured values were compared: {ex.Message}";
            }
        }

        vectors.TryGetValue(target.PartId, out var targetVector);
        var found = components.Select(c =>
            {
                var measured = PartSimilarity.Compare(target.Part, c.Part);
                double? text = targetVector is not null && vectors.TryGetValue(c.PartId, out var v) ? PartSimilarity.Cosine(targetVector, v) : null;
                return new SimilarJob(c, jobs[c.AssemblyId], best[c.Id], PartSimilarity.Combine(measured.Score, text),
                    measured.Score, text is null ? null : Math.Round((decimal)text.Value, 3), measured.Reasons);
            })
            .Where(s => s.Score >= minScore)
            .OrderByDescending(s => s.Score).ThenByDescending(s => s.HasActuals).ThenByDescending(s => s.Estimate.Id)
            .Take(max).ToList();
        return new SimilarJobResult(method, warning, components.Count, found);
    }

    /// <summary>
    /// Short notes on the most similar earlier parts, for the model behind a pipeline step to learn from.
    /// Parts of controlled jobs are left out unless that step's provider is approved for controlled data.
    /// </summary>
    public async Task<List<string>> NotesAsync(int componentId, string forStep, bool finishedOnly, int max = 5, CancellationToken ct = default)
    {
        var setting = await db.AiSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Step == forStep, ct);
        if (setting is null || !setting.Enabled || setting.Provider == AiSetting.HumanOnly) return [];
        bool approved = clients.Providers.FirstOrDefault(p => p.Key == setting.Provider)?.ApprovedForControlledData ?? false;
        var result = await FindAsync(componentId, max, finishedOnly, minScore: 0.2m, includeControlled: approved, ct);
        return result is null ? [] : result.Jobs.Select(Note).ToList();
    }

    public static string Note(SimilarJob s)
    {
        var e = s.Estimate;
        var part = s.Component.Part;
        string status = s.HasActuals ? "made, with actual times" : "quoted and approved, not made yet";
        return $"{part.PartNumber} in {part.Material ?? "unknown material"} ({Math.Round(s.Score * 100):0}% similar; {status}), " +
            $"quantity {e.ActualQuantity ?? e.Quantity}: " +
            string.Join("; ", e.Operations.OrderBy(o => o.Sequence).Select(o =>
                $"op {o.Sequence} on {o.MachineCode} ({o.Description}), setup planned {o.SetupMinutes:0.#} min" +
                (o.ActualSetupMinutes is { } setup ? $" actual {setup:0.#} min" : "") + ", tools " +
                string.Join(", ", o.ToolPasses.OrderBy(p => p.Sequence).Select(p =>
                    $"{p.ToolCode} {p.OperationType} {p.FeatureType} planned {Planned(p):0.##} min" +
                    (p.ActualMinutes is { } a ? $" actual {a:0.##} min" : ""))))) +
            (string.IsNullOrWhiteSpace(e.ActualsNote) ? "" : $". Shop note: {e.ActualsNote}");
    }

    public static decimal Planned(ToolPass p) =>
        (p.EstimatedCutMinutes + p.EstimatedNonCutMinutes) * (p.CalibrationFactor > 0 ? p.CalibrationFactor : 1m);

    /// <summary>
    /// Returns a vector for every part the chosen embedding model may see, embedding and storing any that are
    /// missing or out of date. Parts of controlled jobs only go to a provider approved for controlled data.
    /// </summary>
    private async Task<(Dictionary<int, float[]> Vectors, string? Warning)> EmbeddingsAsync(
        List<(Part Part, bool Controlled)> parts, CancellationToken ct)
    {
        var setting = await db.AiSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Step == PipelineStep.Embedding, ct);
        if (setting is null || !setting.Enabled || setting.Provider == AiSetting.HumanOnly || string.IsNullOrWhiteSpace(setting.Model))
            return ([], null);
        var provider = clients.Providers.FirstOrDefault(p => p.Key == setting.Provider);
        if (provider is null) return ([], $"AI provider '{setting.Provider}' is not configured, so only measured values were compared.");

        string? warning = null;
        var allowed = parts.Where(p => !p.Controlled || provider.ApprovedForControlledData).Select(p => p.Part)
            .DistinctBy(p => p.Id).ToList();
        if (allowed.Count < parts.DistinctBy(p => p.Part.Id).Count())
            warning = $"Provider '{provider.Key}' is not approved for controlled (ITAR/CUI) data, so controlled parts were compared on measured values only.";

        string model = $"{provider.Key}/{setting.Model}";
        var partIds = allowed.Select(p => p.Id).ToList();
        var stored = await db.PartEmbeddings.Where(e => partIds.Contains(e.PartId)).ToDictionaryAsync(e => e.PartId, ct);
        var texts = allowed.ToDictionary(p => p.Id, PartSimilarity.Fingerprint);
        var stale = allowed.Where(p => texts[p.Id].Length > 0 &&
            (!stored.TryGetValue(p.Id, out var e) || e.Model != model || e.TextHash != PartSimilarity.Hash(texts[p.Id]))).ToList();

        if (stale.Count > 0)
        {
            using var embedder = clients.CreateEmbedder(provider.Key, setting.Model);
            foreach (var batch in stale.Chunk(EmbedBatch))
            {
                var made = await embedder.GenerateAsync(batch.Select(p => texts[p.Id]).ToList(), cancellationToken: ct);
                if (made.Count != batch.Length) throw new InvalidOperationException("The embedding model returned the wrong number of vectors.");
                for (int i = 0; i < batch.Length; i++)
                {
                    if (!stored.TryGetValue(batch[i].Id, out var row))
                    {
                        row = new PartEmbedding { PartId = batch[i].Id };
                        db.PartEmbeddings.Add(row);
                        stored[batch[i].Id] = row;
                    }
                    row.Model = model;
                    row.TextHash = PartSimilarity.Hash(texts[batch[i].Id]);
                    row.Vector = PartSimilarity.ToBytes(made[i].Vector.Span);
                    row.CreatedAtUtc = DateTime.UtcNow;
                }
            }
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException ex)
            {
                // Another request stored the same part first. The vectors are still good for this search.
                log.LogInformation(ex, "Part embeddings were stored by another request.");
                foreach (var entry in db.ChangeTracker.Entries<PartEmbedding>().ToList()) entry.State = EntityState.Detached;
            }
        }

        return (stored.Where(kv => kv.Value.Model == model && kv.Value.Vector.Length > 0)
            .ToDictionary(kv => kv.Key, kv => PartSimilarity.FromBytes(kv.Value.Vector)), warning);
    }
}
