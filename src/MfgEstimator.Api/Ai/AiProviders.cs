using Amazon;
using Amazon.BedrockRuntime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using OllamaSharp;
using MfgEstimator.Api.Data;
using MfgEstimator.Core.Domain;
using MfgEstimator.Core.Planning;

namespace MfgEstimator.Api.Ai;

/// <summary>One entry of Ai:Providers in configuration. Credentials never live here or in the database.</summary>
public class AiProviderOptions
{
    public string Key { get; set; } = "";
    /// <summary>"Bedrock" or "Ollama". Add a case to ChatClientFactory to support another.</summary>
    public string Type { get; set; } = "";
    public string? Region { get; set; }
    public string? Endpoint { get; set; }
    /// <summary>Only approved providers may receive parts marked ITAR or CUI.</summary>
    public bool ApprovedForControlledData { get; set; }
    public List<string> Models { get; set; } = [];
}

public interface IChatClientFactory
{
    IReadOnlyList<AiProviderOptions> Providers { get; }
    IChatClient Create(string providerKey, string model);
    IEmbeddingGenerator<string, Embedding<float>> CreateEmbedder(string providerKey, string model);
}

/// <summary>The only place that knows about specific LLM vendors. Everything else uses IChatClient.</summary>
public class ChatClientFactory(IConfiguration config) : IChatClientFactory
{
    public IReadOnlyList<AiProviderOptions> Providers { get; } =
        config.GetSection("Ai:Providers").Get<List<AiProviderOptions>>() ?? [];

    public IChatClient Create(string providerKey, string model)
    {
        var p = Providers.FirstOrDefault(x => string.Equals(x.Key, providerKey, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"AI provider '{providerKey}' is not configured.");
        return p.Type switch
        {
            // Credentials come from the AWS default chain (instance role in GovCloud).
            "Bedrock" => new AmazonBedrockRuntimeClient(RegionEndpoint.GetBySystemName(p.Region ?? "us-gov-west-1"))
                .AsIChatClient(model),
            "Ollama" => new OllamaApiClient(new Uri(p.Endpoint ?? "http://localhost:11434"), model),
            _ => throw new InvalidOperationException($"AI provider type '{p.Type}' is not supported."),
        };
    }

    public IEmbeddingGenerator<string, Embedding<float>> CreateEmbedder(string providerKey, string model)
    {
        var p = Providers.FirstOrDefault(x => string.Equals(x.Key, providerKey, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"AI provider '{providerKey}' is not configured.");
        return p.Type switch
        {
            "Bedrock" => new AmazonBedrockRuntimeClient(RegionEndpoint.GetBySystemName(p.Region ?? "us-gov-west-1"))
                .AsIEmbeddingGenerator(model),
            "Ollama" => new OllamaApiClient(new Uri(p.Endpoint ?? "http://localhost:11434"), model),
            _ => throw new InvalidOperationException($"AI provider type '{p.Type}' is not supported."),
        };
    }
}

/// <summary>Picks the plan drafter from the current Admin setting, per request.</summary>
public class PlanDrafterFactory(AppDbContext db, IChatClientFactory clients)
{
    public async Task<IPlanDrafter> CreateAsync(bool controlledData, CancellationToken ct = default)
    {
        var setting = await db.AiSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Step == PipelineStep.PlanDrafter, ct);
        if (setting is null || !setting.Enabled || setting.Provider == AiSetting.HumanOnly || string.IsNullOrWhiteSpace(setting.Model))
            return new ManualPlanDrafter();

        var provider = clients.Providers.FirstOrDefault(p => p.Key == setting.Provider)
                       ?? throw new InvalidOperationException($"AI provider '{setting.Provider}' is not configured.");
        if (controlledData && !provider.ApprovedForControlledData)
            throw new InvalidOperationException(
                $"Provider '{provider.Key}' is not approved for controlled (ITAR/CUI) data.");

        return new LlmPlanDrafter(clients.Create(provider.Key, setting.Model), provider.Key, setting.Model);
    }
}
