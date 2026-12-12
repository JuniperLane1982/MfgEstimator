using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MfgEstimator.Api.Ai;
using MfgEstimator.Api.Auth;
using MfgEstimator.Api.Data;
using MfgEstimator.Core.Chat;
using MfgEstimator.Core.Domain;
using MfgEstimator.Core.Tooling;

namespace MfgEstimator.Api.Endpoints;

/// <summary>Ask the AI about one component. Estimators only: the context includes costs and rates.</summary>
public static class ChatEndpoints
{
    public const int MaxQuestionLength = 4000;
    public record Question(string Text);

    public static void MapPartChat(this WebApplication app)
    {
        var chat = app.MapGroup("/api/components/{id:int}/chat").RequireAuthorization(Policies.CanEstimate);

        chat.MapGet("", async (int id, AppDbContext db) =>
            await db.Components.AnyAsync(c => c.Id == id)
                ? Results.Ok(await db.PartChatMessages.AsNoTracking().Where(m => m.ComponentId == id).OrderBy(m => m.Id).ToListAsync())
                : Results.NotFound());

        chat.MapPost("", async (int id, Question input, AppDbContext db, IChatClientFactory clients,
            IToolLibrarySource toolSource, MfgEstimator.Api.Similarity.SimilarJobSearch similar, ClaimsPrincipal user, CancellationToken ct) =>
        {
            string question = input.Text?.Trim() ?? "";
            if (question.Length == 0) return Results.BadRequest(new { error = "Type a question first." });
            if (question.Length > MaxQuestionLength)
                return Results.BadRequest(new { error = $"Keep the question under {MaxQuestionLength} characters." });

            var component = await db.Components.AsNoTracking().Include(c => c.Part).ThenInclude(p => p.Features)
                .FirstOrDefaultAsync(c => c.Id == id, ct);
            if (component is null) return Results.NotFound();
            var job = await db.Assemblies.AsNoTracking().FirstAsync(a => a.Id == component.AssemblyId, ct);

            var setting = await db.AiSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Step == PipelineStep.Chat, ct);
            if (setting is null || !setting.Enabled || setting.Provider == AiSetting.HumanOnly || string.IsNullOrWhiteSpace(setting.Model))
                return Results.BadRequest(new { error = "No model is set for the chat. Choose one under AI settings." });
            var provider = clients.Providers.FirstOrDefault(p => p.Key == setting.Provider);
            if (provider is null) return Results.BadRequest(new { error = $"AI provider '{setting.Provider}' is not configured." });
            if (job.ControlledData && !provider.ApprovedForControlledData)
                return Results.BadRequest(new { error = $"Provider '{provider.Key}' is not approved for controlled (ITAR/CUI) data." });

            var estimate = await db.Estimates.AsNoTracking().Where(e => e.ComponentId == id)
                .Include(e => e.Operations).ThenInclude(o => o.ToolPasses)
                .OrderByDescending(e => e.Version).FirstOrDefaultAsync(ct);
            var ctx = await PricingContext.LoadAsync(db, toolSource);
            var history = await db.PartChatMessages.AsNoTracking().Where(m => m.ComponentId == id)
                .OrderByDescending(m => m.Id).Take(PartChat.HistoryTurns).ToListAsync(ct);

            string answer;
            try
            {
                answer = await new PartChat(clients.Create(provider.Key, setting.Model)).AskAsync(
                    new PartChatInput(job, component, estimate, estimate is null ? null : ctx.Price(estimate, component.Part),
                        ctx.Shop, ctx.Machines, ctx.Tools, ctx.CuttingData, await similar.NotesAsync(id, PipelineStep.Chat, finishedOnly: false, ct: ct)),
                    history, question, (float)setting.Temperature, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Results.Json(new { error = $"The chat model failed: {ex.Message}" }, statusCode: StatusCodes.Status502BadGateway);
            }

            var asked = new PartChatMessage { ComponentId = id, Role = PartChatMessage.User, Text = question, Author = user.Identity?.Name };
            var reply = new PartChatMessage { ComponentId = id, Role = PartChatMessage.Assistant, Text = answer, Provider = provider.Key, Model = setting.Model };
            db.PartChatMessages.AddRange(asked, reply);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new[] { asked, reply });
        });

        chat.MapDelete("", async (int id, AppDbContext db) =>
        {
            await db.PartChatMessages.Where(m => m.ComponentId == id).ExecuteDeleteAsync();
            return Results.NoContent();
        });
    }
}
