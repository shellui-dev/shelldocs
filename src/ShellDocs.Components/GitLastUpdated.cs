using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ShellDocs.Components;

/* Last commit date per content file, for LastUpdatedFromGit. One `git log` over the
   whole content root, started in the background at startup and parsed once. No git,
   no repository or a failing command gives an empty map, so pages show no date. */
internal sealed class GitLastUpdated
{
    /* Set by `shelldocs build` to the project's own content folder: the app it prerenders
       runs from a copy under obj/, which git ignores. Paths below it match the copy's. */
    public const string ContentRootVariable = "SHELLDOCS_GIT_CONTENT_ROOT";

    private const char RecordSeparator = '\u001e';
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly string _directory;
    private readonly string _git;
    private readonly ILogger? _logger;
    private readonly Lazy<Task<IReadOnlyDictionary<string, DateTimeOffset>>> _dates;

    public GitLastUpdated(string contentRoot, string git = "git", ILogger? logger = null)
    {
        var overrideRoot = Environment.GetEnvironmentVariable(ContentRootVariable);
        _directory = !string.IsNullOrWhiteSpace(overrideRoot) && Directory.Exists(overrideRoot)
            ? overrideRoot
            : contentRoot;
        _git = git;
        _logger = logger;
        _dates = new(() => Task.Run(ReadAsync));
    }

    // Starts the git run if it hasn't started; the first call costs nothing on the request path.
    public Task<IReadOnlyDictionary<string, DateTimeOffset>> LoadAsync() => _dates.Value;

    private async Task<IReadOnlyDictionary<string, DateTimeOffset>> ReadAsync()
    {
        if (!Directory.Exists(_directory)) return Empty;
        var psi = new ProcessStartInfo(_git)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var arg in new[]
        {
            "-C", Path.GetFullPath(_directory), "-c", "core.quotepath=off",
            "log", "--format=%x1e%cI", "--name-only", "--relative", "--no-color", "--", ".",
        })
            psi.ArgumentList.Add(arg);

        try
        {
            using var process = Process.Start(psi);
            if (process is null) return Empty;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(Timeout);
            try
            {
                await process.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                _logger?.LogWarning("ShellDocs: git log took longer than {Seconds}s; pages show no git date.", Timeout.TotalSeconds);
                return Empty;
            }
            var output = await stdout;
            await stderr;
            if (process.ExitCode != 0)
            {
                _logger?.LogInformation("ShellDocs: no git history for {Directory}; pages show no git date.", _directory);
                return Empty;
            }
            return Parse(output);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            _logger?.LogInformation("ShellDocs: git isn't available ({Message}); pages show no git date.", ex.Message);
            return Empty;
        }
    }

    /* `git log --format=%x1e%cI --name-only` output: each commit is a record-separator line
       with its committer date, then the files it touched. Newest first, so the first date
       seen for a file is its latest. */
    internal static IReadOnlyDictionary<string, DateTimeOffset> Parse(string output)
    {
        var dates = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        DateTimeOffset? current = null;
        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0) continue;
            if (line[0] == RecordSeparator)
            {
                current = DateTimeOffset.TryParse(line[1..].Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                    ? d
                    : null;
                continue;
            }
            if (current is { } date) dates.TryAdd(line.Replace('\\', '/'), date);
        }
        return dates;
    }

    private static readonly IReadOnlyDictionary<string, DateTimeOffset> Empty = new Dictionary<string, DateTimeOffset>();
}

// Starts the git run as the app starts, so the first page request doesn't wait for it.
internal sealed class GitLastUpdatedStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        _ = app.ApplicationServices.GetService<GitLastUpdated>()?.LoadAsync();
        next(app);
    };
}
