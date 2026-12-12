using System.Diagnostics;
using System.Text.Json;
using MfgEstimator.Core.Cad;

namespace MfgEstimator.Api.Cad;

public class CadOptions
{
    /// <summary>"OpenCascade" or "Basic".</summary>
    public string Engine { get; set; } = "OpenCascade";
    public OpenCascadeOptions OpenCascade { get; set; } = new();
}

public class OpenCascadeOptions
{
    /// <summary>The Python that has cadquery-ocp installed, for example tools/step-features/.venv/bin/python.</summary>
    public string? PythonPath { get; set; }
    public string ScriptPath { get; set; } = "../../tools/step-features/step_features.py";
    public int TimeoutSeconds { get; set; } = 120;
}

/// <summary>
/// Measures a STEP file with Open CASCADE by running tools/step-features/step_features.py as a separate
/// process. The kernel is native code; keeping it out of the API process means a bad file cannot crash the API.
/// The worker reads one local file and makes no network calls, so controlled files stay on this machine.
/// </summary>
public class OpenCascadeEngine(IConfiguration config, IHostEnvironment env) : IStepGeometryEngine
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly OpenCascadeOptions _options = config.GetSection("Cad:OpenCascade").Get<OpenCascadeOptions>() ?? new();

    public string Name => "Open CASCADE";

    private string? Python => string.IsNullOrWhiteSpace(_options.PythonPath) ? null : Path.GetFullPath(_options.PythonPath, env.ContentRootPath);
    private string Script => Path.GetFullPath(_options.ScriptPath, env.ContentRootPath);

    /// <summary>Null when ready, otherwise what is missing.</summary>
    public string? NotReadyReason =>
        Python is null ? "Cad:OpenCascade:PythonPath is not set."
        : !File.Exists(Python) ? $"Python was not found at {Python}."
        : !File.Exists(Script) ? $"The worker script was not found at {Script}."
        : null;

    public async Task<StepGeometry> AnalyzeAsync(string filePath, CancellationToken ct = default)
    {
        if (NotReadyReason is { } reason) throw new InvalidOperationException(reason);

        var start = new ProcessStartInfo(Python!)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        // Arguments go in as a list, never through a shell.
        start.ArgumentList.Add("-I");
        start.ArgumentList.Add(Script);
        start.ArgumentList.Add(filePath);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("The Open CASCADE worker did not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(_options.TimeoutSeconds, 1)));
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            if (ct.IsCancellationRequested) throw;
            throw new TimeoutException($"Open CASCADE took longer than {_options.TimeoutSeconds} seconds on this model.");
        }

        // The kernel prints its own messages to the same stream; the result is the last line that is JSON.
        Result? result = null;
        foreach (var line in (await stdout).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Reverse())
        {
            if (!line.StartsWith('{')) continue;
            try { result = JsonSerializer.Deserialize<Result>(line, Json); break; } catch (JsonException) { }
        }
        if (result is null)
        {
            string err = (await stderr).Trim();
            throw new InvalidOperationException("The Open CASCADE worker failed" +
                (err.Length > 0 ? ": " + err.Split('\n')[^1].Trim() : $" with exit code {process.ExitCode}."));
        }
        if (result.Error is not null) throw new FormatException(result.Error);
        if (result.Parts is not { Count: > 0 }) throw new FormatException("The STEP file holds no parts.");
        return new StepGeometry(Name, result.Parts, result.Warnings ?? []);
    }

    private record Result(string? Error, List<PartGeometry>? Parts, List<string>? Warnings);
}

/// <summary>Uses the configured engine, and falls back to the basic reader with a warning when it cannot run.</summary>
public class StepGeometryService(IConfiguration config, OpenCascadeEngine openCascade, ILogger<StepGeometryService> log)
{
    private readonly BasicStepEngine _basic = new();
    private readonly bool _useOpenCascade =
        !string.Equals(config["Cad:Engine"], "Basic", StringComparison.OrdinalIgnoreCase);

    public async Task<StepGeometry> AnalyzeAsync(string filePath, CancellationToken ct = default)
    {
        if (!_useOpenCascade) return await _basic.AnalyzeAsync(filePath, ct);

        string why;
        if (openCascade.NotReadyReason is { } notReady) why = "Open CASCADE is not set up on this server. " + notReady;
        else
        {
            try { return await openCascade.AnalyzeAsync(filePath, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                log.LogWarning(ex, "Open CASCADE could not measure {File}", Path.GetFileName(filePath));
                why = "Open CASCADE could not measure this model (" + ex.Message + ")";
            }
        }
        var basic = await _basic.AnalyzeAsync(filePath, ct);   // throws FormatException when it is not STEP at all
        basic.Warnings.Insert(0, why.TrimEnd('.') + ". The basic reader was used instead: hole depths, pockets and part size were not measured.");
        return basic;
    }
}
