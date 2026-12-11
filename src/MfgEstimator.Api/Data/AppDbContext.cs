using Microsoft.EntityFrameworkCore;
using MfgEstimator.Core.Domain;
using MfgEstimator.Core.Tooling;

namespace MfgEstimator.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<ShopRates> ShopRates => Set<ShopRates>();
    public DbSet<Machine> Machines => Set<Machine>();
    public DbSet<Tool> Tools => Set<Tool>();
    public DbSet<CuttingData> CuttingData => Set<CuttingData>();
    public DbSet<AiSetting> AiSettings => Set<AiSetting>();
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();
    public DbSet<Assembly> Assemblies => Set<Assembly>();
    public DbSet<Component> Components => Set<Component>();
    public DbSet<Part> Parts => Set<Part>();
    public DbSet<Feature> Features => Set<Feature>();
    public DbSet<Estimate> Estimates => Set<Estimate>();
    public DbSet<Operation> Operations => Set<Operation>();
    public DbSet<ToolPass> ToolPasses => Set<ToolPass>();
    public DbSet<MfgEstimator.Core.Chat.PartChatMessage> PartChatMessages => Set<MfgEstimator.Core.Chat.PartChatMessage>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<ShopRates>().Property(x => x.Id).ValueGeneratedNever();
        b.Entity<Machine>().HasIndex(x => x.Code).IsUnique();
        b.Entity<Tool>().HasIndex(x => x.Code).IsUnique();
        b.Entity<CuttingData>().HasIndex(x => new { x.ToolCode, x.Material, x.Operation, x.FeatureType }).IsUnique();
        b.Entity<AiSetting>().HasIndex(x => x.Step).IsUnique();
        b.Entity<AppSetting>().HasKey(x => x.Key);
        b.Entity<Component>().Property(x => x.Sourcing).HasConversion<string>();
        b.Entity<MfgEstimator.Core.Chat.PartChatMessage>(e =>
        {
            e.Property(x => x.Text).HasMaxLength(int.MaxValue);
            e.HasIndex(x => x.ComponentId);
            e.HasOne<Component>().WithMany().HasForeignKey(x => x.ComponentId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder c)
    {
        // Rates, sizes and minutes: four decimals is enough for chip loads (0.0015 in).
        c.Properties<decimal>().HavePrecision(18, 4);
        c.Properties<string>().HaveMaxLength(400);
    }
}

public static class DbSeeder
{
    /// <summary>Creates the schema and first-run data: default rates, dummy tool library, AI settings.</summary>
    public static async Task SeedAsync(AppDbContext db)
    {
        // Scaffold stage: EnsureCreated. Switch to EF migrations before the first production deploy.
        await db.Database.EnsureCreatedAsync();

        if (!await db.ShopRates.AnyAsync()) db.ShopRates.Add(new ShopRates());

        if (!await db.Tools.AnyAsync())
        {
            db.Tools.AddRange(DummyToolLibrary.Tools);
            db.CuttingData.AddRange(DummyToolLibrary.CuttingData);
        }

        var steps = await db.AiSettings.Select(s => s.Step).ToListAsync();
        foreach (var step in PipelineStep.All.Except(steps))
            db.AiSettings.Add(new AiSetting { Step = step, Provider = AiSetting.HumanOnly, ChangedBy = "seed" });

        var keys = await db.AppSettings.Select(s => s.Key).ToListAsync();
        void Default(string key, string value)
        {
            if (!keys.Contains(key)) db.AppSettings.Add(new AppSetting { Key = key, Value = value });
        }
        Default(AppSetting.CustomerAccessEnabled, "false");
        Default(AppSetting.CompareMode, "false");
        Default(AppSetting.ToolLibrarySource, "BuiltIn");

        await db.SaveChangesAsync();
    }
}

public class DatabaseToolLibrarySource(AppDbContext db) : IToolLibrarySource
{
    public string Name => "BuiltIn";
    public async Task<IReadOnlyList<Tool>> GetToolsAsync(CancellationToken ct = default) =>
        await db.Tools.AsNoTracking().OrderBy(t => t.Code).ToListAsync(ct);
    public async Task<IReadOnlyList<CuttingData>> GetCuttingDataAsync(CancellationToken ct = default) =>
        await db.CuttingData.AsNoTracking().OrderBy(c => c.ToolCode).ThenBy(c => c.Material).ToListAsync(ct);
}
