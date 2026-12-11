namespace MfgEstimator.Api.Data;

/// <summary>Where customer files live. Local or network folder now; S3 in GovCloud is another implementation.</summary>
public interface IFileStore
{
    Task<string> SaveAsync(string folder, string fileName, Stream content, CancellationToken ct = default);
    Task<byte[]> ReadAsync(string path, CancellationToken ct = default);
}

public class FolderFileStore(IConfiguration config, IHostEnvironment env) : IFileStore
{
    private readonly string _root = Path.GetFullPath(config["FileStore:RootPath"] ?? "uploads", env.ContentRootPath);

    public async Task<string> SaveAsync(string folder, string fileName, Stream content, CancellationToken ct = default)
    {
        // Keep only the file name the browser sent, never a path.
        string safeName = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(safeName)) throw new ArgumentException("File name is empty.");
        string relative = Path.Combine(folder, $"{Guid.NewGuid():N}-{safeName}");
        string full = Resolve(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await using var target = File.Create(full);
        await content.CopyToAsync(target, ct);
        return relative.Replace('\\', '/');
    }

    public Task<byte[]> ReadAsync(string path, CancellationToken ct = default) => File.ReadAllBytesAsync(Resolve(path), ct);

    private string Resolve(string relative)
    {
        string full = Path.GetFullPath(relative, _root);
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Path is outside the file store.");
        return full;
    }
}
